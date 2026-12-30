using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace AgyNotifier
{
    class TranscriptSnapshot
    {
        public string fileName = "";
        public string filePath = "";
        public string projectHint = "";
        public long inputTokens = 0;
        public long cacheReadTokens = 0;
        public long outputTokens = 0;
        public string lastResponse = "";
        public long contextTokens { get { return inputTokens + cacheReadTokens; } }
    }

    static class HookProgram
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        [STAThread]
        static int Main(string[] args)
        {
            string eventOverride = "";
            string testKind = "";

            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--event" && i + 1 < args.Length) eventOverride = args[++i];
                else if (args[i] == "--test" && i + 1 < args.Length) testKind = args[++i];
            }

            string hookEvent = eventOverride;
            bool emitted = false;

            try
            {
                if (!string.IsNullOrEmpty(testKind))
                {
                    HandleTest(testKind);
                    return 0;
                }

                string rawJson = ReadStdinUtf8();
                if (string.IsNullOrWhiteSpace(rawJson))
                {
                    WriteResponse(hookEvent);
                    return 0;
                }

                // ULTRA-FAST PATH #1: PostToolUse skips JSON parse + mutex unless user opted in to tool logs/errors
                if (hookEvent == "PostToolUse")
                {
                    bool hasErrorKey =
                        rawJson.IndexOf("\"error\":\"", StringComparison.Ordinal) >= 0 ||
                        rawJson.IndexOf("\"error\": \"", StringComparison.Ordinal) >= 0;
                    bool hasRealError = hasErrorKey &&
                        !(rawJson.IndexOf("\"error\":\"\"", StringComparison.Ordinal) >= 0 ||
                          rawJson.IndexOf("\"error\": \"\"", StringComparison.Ordinal) >= 0);
                    bool isRunCmd = rawJson.IndexOf("\"run_command\"", StringComparison.Ordinal) >= 0;

                    if (!hasRealError && !isRunCmd)
                    {
                        WriteResponse(hookEvent);
                        return 0;
                    }

                    string sText = File.Exists(NotifierPaths.SettingsFile)
                        ? File.ReadAllText(NotifierPaths.SettingsFile, Utf8NoBom)
                        : "";
                    bool wantToolErrors = sText.IndexOf("\"notifyToolErrors\":true", StringComparison.Ordinal) >= 0 ||
                                          sText.IndexOf("\"notifyToolErrors\": true", StringComparison.Ordinal) >= 0;
                    bool wantToolLog = sText.IndexOf("\"logToolCommands\":true", StringComparison.Ordinal) >= 0 ||
                                       sText.IndexOf("\"logToolCommands\": true", StringComparison.Ordinal) >= 0;

                    if (!(hasRealError && wantToolErrors) && !(isRunCmd && wantToolLog))
                    {
                        WriteResponse(hookEvent);
                        return 0;
                    }
                }

                // ULTRA-FAST PATH #2: PreInvocation with invocationNum > 0 (only skip if THIS conversation is already working)
                if (hookEvent == "PreInvocation" &&
                    rawJson.IndexOf("\"invocationNum\":0", StringComparison.Ordinal) < 0 &&
                    rawJson.IndexOf("\"invocationNum\": 0", StringComparison.Ordinal) < 0)
                {
                    if (File.Exists(NotifierPaths.TasksFile))
                    {
                        string tText = File.ReadAllText(NotifierPaths.TasksFile, Utf8NoBom);
                        // Extract conversationId quickly from JSON to allow parallel chats to appear!
                        string fastCid = "";
                        int cidIdx = rawJson.IndexOf("\"conversationId\"", StringComparison.Ordinal);
                        if (cidIdx >= 0)
                        {
                            int q1 = rawJson.IndexOf('"', cidIdx + 16);
                            if (q1 >= 0)
                            {
                                int q2 = rawJson.IndexOf('"', q1 + 1);
                                if (q2 > q1) fastCid = rawJson.Substring(q1 + 1, q2 - q1 - 1);
                            }
                        }
                        if (!string.IsNullOrEmpty(fastCid) &&
                            tText.IndexOf("\"conversationId\":\"" + fastCid + "\"", StringComparison.Ordinal) >= 0 &&
                            tText.IndexOf("\"status\":\"working\"", StringComparison.Ordinal) >= 0)
                        {
                            // Still verify this exact conversation isn't waiting/done before skipping
                            int entryPos = tText.IndexOf("\"conversationId\":\"" + fastCid + "\"", StringComparison.Ordinal);
                            int objStart = tText.LastIndexOf("{\"status\":", entryPos, StringComparison.Ordinal);
                            if (objStart >= 0)
                            {
                                string head = tText.Substring(objStart, Math.Min(tText.Length - objStart, 24));
                                if (head.StartsWith("{\"status\":\"working\"", StringComparison.Ordinal))
                                {
                                    WriteResponse(hookEvent);
                                    return 0;
                                }
                            }
                        }
                    }
                }

                JavaScriptSerializer ser = NotifierPaths.CreateSerializer();
                Dictionary<string, object> payload = ser.Deserialize<Dictionary<string, object>>(rawJson);
                if (payload == null)
                {
                    WriteResponse(hookEvent);
                    return 0;
                }

                if (string.IsNullOrEmpty(hookEvent))
                {
                    hookEvent = GetStr(payload, "hookEventName");
                }

                AppSettings settings = NotifierPaths.LoadSettings();
                bool shouldWake = false;
                bool shouldAutoLaunch = false;

                string model = GetStr(payload, "modelName");
                string conversationId = GetStr(payload, "conversationId");
                string transcriptPath = GetStr(payload, "transcriptPath");
                string lastUserInput = CleanPreview(GetStr(payload, "lastUserInput"), 180);

                // Extract fast transcript snapshot (48KB tail first, pre-filtered)
                TranscriptSnapshot snap = (hookEvent == "SessionStart")
                    ? new TranscriptSnapshot()
                    : ReadTranscriptSnapshotFast(transcriptPath, conversationId, ser, hookEvent == "Stop");

                Dictionary<string, object> toolCall = GetDict(payload, "toolCall");
                string directFilePath = ExtractToolCallFilePath(toolCall, ser);
                if (!string.IsNullOrEmpty(directFilePath))
                {
                    snap.filePath = directFilePath;
                    snap.fileName = SafeFileName(directFilePath);
                    string hint = InferProjectFromPath(directFilePath);
                    if (!string.IsNullOrEmpty(hint)) snap.projectHint = hint;
                }

                // Resolve Antigravity Project Name & Chat Title with fast local cache
                string agyProjectId = "";
                string agyProjectName = "";
                string agyChatTitle = "";
                bool allowHttp = hookEvent != "PreInvocation";
                ResolveAntigravityMetadataCached(conversationId, payload, ser, allowHttp, out agyProjectId, out agyProjectName, out agyChatTitle);

                string project = !string.IsNullOrEmpty(agyProjectName)
                    ? agyProjectName
                    : ExtractProjectName(payload, snap.projectHint);

                if (hookEvent == "SessionStart")
                {
                    string detail = !string.IsNullOrEmpty(model) ? "โมเดล: " + model : "เริ่มต้นเซสชันใหม่";
                    if (!string.IsNullOrEmpty(project)) detail = project + " · " + detail;

                    SaveLiveState("idle", "เริ่มแชทใหม่แล้ว", detail, project, agyProjectId, agyChatTitle, model, conversationId, snap);
                    shouldWake = true;

                    if (settings.showSessionStart)
                    {
                        Append("SessionStart", "session", "เริ่มแชทใหม่", detail, project, agyProjectId, agyChatTitle, "", conversationId, snap, settings.maxHistory);
                        shouldAutoLaunch = true;
                    }
                }
                else if (hookEvent == "PreInvocation")
                {
                    string detail = !string.IsNullOrEmpty(lastUserInput) ? lastUserInput : "กำลังประมวลผลคำขอของคุณ...";
                    SaveLiveState("working", "กำลังทำงาน...", detail, project, agyProjectId, agyChatTitle, model, conversationId, snap);
                    shouldWake = true;
                }
                else if (hookEvent == "PreToolUse")
                {
                    string toolName = toolCall != null ? GetStr(toolCall, "name") : "";
                    if (toolName == "ask_question")
                    {
                        string questionPreview = ExtractQuestionPreview(toolCall);
                        if (string.IsNullOrEmpty(questionPreview))
                        {
                            questionPreview = "Antigravity มีคำถามรอการยืนยันจากคุณ";
                        }

                        SaveLiveState("waiting", "รอคำตอบจากคุณ", questionPreview, project, agyProjectId, agyChatTitle, model, conversationId, snap);
                        Append("PreToolUse", "ask", "ต้องการคำตอบจากคุณ", questionPreview, project, agyProjectId, agyChatTitle, toolName, conversationId, snap, settings.maxHistory);
                        shouldWake = true;
                        shouldAutoLaunch = true;
                    }
                }
                else if (hookEvent == "PostToolUse")
                {
                    string toolName = toolCall != null ? GetStr(toolCall, "name") : "tool";
                    string err = CleanPreview(GetStr(payload, "error"), 320);

                    if (!string.IsNullOrEmpty(err))
                    {
                        // Recoverable PostToolUse errors happen while the agent keeps working (e.g. bad MCP arg).
                        // Do NOT overwrite live state to "error", do NOT drop the active task, and only log quietly if opted in.
                        if (settings.notifyToolErrors)
                        {
                            string cmdHint = "";
                            if (toolCall != null)
                            {
                                Dictionary<string, object> tArgs = GetDict(toolCall, "args");
                                if (tArgs != null)
                                {
                                    string cmd = GetStr(tArgs, "CommandLine");
                                    if (!string.IsNullOrEmpty(cmd)) cmdHint = " (" + CleanPreview(cmd, 80) + ")";
                                }
                            }

                            string title = "tool ผิดพลาด (งานยังไปต่อ): " + toolName;
                            string msg = err + cmdHint;
                            Append("PostToolUse", "tool", title, msg, project, agyProjectId, agyChatTitle, toolName, conversationId, snap, settings.maxHistory);
                            shouldWake = true;
                        }
                    }
                    else if (settings.logToolCommands && toolName == "run_command")
                    {
                        string cmd = "";
                        if (toolCall != null)
                        {
                            Dictionary<string, object> tArgs = GetDict(toolCall, "args");
                            if (tArgs != null)
                            {
                                cmd = CleanPreview(GetStr(tArgs, "toolSummary"), 100);
                                if (string.IsNullOrEmpty(cmd)) cmd = CleanPreview(GetStr(tArgs, "CommandLine"), 140);
                            }
                        }
                        if (!string.IsNullOrEmpty(cmd))
                        {
                            Append("PostToolUse", "tool", "รันคำสั่งเสร็จ: " + toolName, cmd, project, agyProjectId, agyChatTitle, toolName, conversationId, snap, settings.maxHistory);
                            shouldWake = true;
                        }
                    }
                }
                else if (hookEvent == "Stop")
                {
                    string reason = GetStr(payload, "terminationReason");
                    string err = CleanPreview(GetStr(payload, "error"), 320);
                    bool fullyIdle = GetBool(payload, "fullyIdle", true);

                    if (reason == "ERROR" || !string.IsNullOrEmpty(err))
                    {
                        string msg = !string.IsNullOrEmpty(err) ? err : (!string.IsNullOrEmpty(lastUserInput) ? lastUserInput : "เกิดข้อผิดพลาดระหว่างทำงาน");
                        string errKind, errStatus, errTitle;
                        ClassifyStopError(err, out errKind, out errStatus, out errTitle);
                        SaveLiveState(errStatus, errTitle, msg, project, agyProjectId, agyChatTitle, model, conversationId, snap);
                        Append("Stop", errKind, errTitle, msg, project, agyProjectId, agyChatTitle, "", conversationId, snap, settings.maxHistory);
                        shouldWake = true;
                        shouldAutoLaunch = true;
                    }
                    else if (reason == "USER_CANCELED")
                    {
                        string msg = !string.IsNullOrEmpty(lastUserInput) ? lastUserInput : "ผู้ใช้ยกเลิกการทำงาน";
                        SaveLiveState("canceled", "ยกเลิกการทำงานแล้ว", msg, project, agyProjectId, agyChatTitle, model, conversationId, snap);
                        Append("Stop", "canceled", "ยกเลิกการทำงาน", msg, project, agyProjectId, agyChatTitle, "", conversationId, snap, settings.maxHistory);
                        shouldWake = true;
                    }
                    else if (reason == "MAX_INVOCATIONS" || reason == "MAX_FORCED_INVOCATIONS" || reason == "MAX_TOKEN_BUDGET_EXCEEDED")
                    {
                        string title = "หยุดทำงาน (ถึงขีดจำกัด)";
                        string msg = reason + (!string.IsNullOrEmpty(lastUserInput) ? " · " + lastUserInput : "");
                        SaveLiveState("paused", title, msg, project, agyProjectId, agyChatTitle, model, conversationId, snap);
                        Append("Stop", "warning", title, msg, project, agyProjectId, agyChatTitle, "", conversationId, snap, settings.maxHistory);
                        shouldWake = true;
                        shouldAutoLaunch = true;
                    }
                    else
                    {
                        string questionPreview;
                        if (LooksLikeQuestionForUser(snap.lastResponse, out questionPreview))
                        {
                            string msg = !string.IsNullOrEmpty(questionPreview) ? questionPreview : lastUserInput;
                            if (string.IsNullOrEmpty(msg)) msg = "Antigravity มีคำถามรอคำตอบจากคุณ";
                            if (!fullyIdle) msg += " (ยังมีงานเบื้องหลังทำงานอยู่)";
                            SaveLiveState("waiting", "รอคำตอบจากคุณ", msg, project, agyProjectId, agyChatTitle, model, conversationId, snap);
                            Append("Stop", "ask", "ต้องการคำตอบจากคุณ", msg, project, agyProjectId, agyChatTitle, "", conversationId, snap, settings.maxHistory);
                        }
                        else
                        {
                            string msg = lastUserInput;
                            if (string.IsNullOrEmpty(msg))
                            {
                                LiveState prev = NotifierPaths.LoadState();
                                if (prev != null && prev.conversationId == conversationId &&
                                    !string.IsNullOrEmpty(prev.detail) &&
                                    !prev.detail.StartsWith("กำลังประมวลผล"))
                                {
                                    msg = prev.detail;
                                }
                                else
                                {
                                    msg = "Antigravity ทำงานเสร็จเรียบร้อยแล้ว";
                                }
                            }
                            if (!fullyIdle) msg += " (ยังมีงานเบื้องหลังทำงานอยู่)";
                            SaveLiveState("done", "ทำงานเสร็จสิ้น", msg, project, agyProjectId, agyChatTitle, model, conversationId, snap);
                            Append("Stop", "done", "ทำงานเสร็จสิ้น", msg, project, agyProjectId, agyChatTitle, "", conversationId, snap, settings.maxHistory);
                        }
                        shouldWake = true;
                        shouldAutoLaunch = true;
                    }
                }

                if (shouldAutoLaunch && settings.autoLaunch) EnsureWidgetRunning();
                if (shouldWake) NotifierPaths.SignalWake();

                WriteResponse(hookEvent);
                emitted = true;
                return 0;
            }
            catch (Exception ex)
            {
                NotifierPaths.LogError("Hook(" + hookEvent + ")", ex);
                if (!emitted) WriteResponse(hookEvent);
                return 0;
            }
        }

        static void HandleTest(string testKind)
        {
            AppSettings settings = NotifierPaths.LoadSettings();
            string kind = testKind.ToLowerInvariant();
            string title = "ทดสอบ: ทำงานเสร็จสิ้น";
            string msg = "สร้างระบบแจ้งเตือน Notigravity สำเร็จแล้ว";
            string status = "done";

            string samplePath = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "src", "AgyNotifier.cs"));
            TranscriptSnapshot snap = new TranscriptSnapshot
            {
                fileName = "AgyNotifier.cs",
                filePath = samplePath,
                projectHint = "agy-notifier",
                inputTokens = 2580,
                cacheReadTokens = 118420,
                outputTokens = 940
            };

            if (kind == "error")
            {
                title = "ทดสอบ: เกิดข้อผิดพลาด";
                msg = "ตัวอย่างแจ้งเตือนเมื่อรันคำสั่งหรือทำงานล้มเหลว (exit status 1)";
                status = "error";
                snap.fileName = "build.ps1";
            }
            else if (kind == "ask")
            {
                title = "ทดสอบ: ต้องการคำตอบจากคุณ";
                msg = "ต้องการให้ Deploy ขึ้น Production เลยหรือไม่ครับ?";
                status = "waiting";
                snap.fileName = "hooks.json";
            }
            else if (kind == "working")
            {
                SaveLiveState("working", "กำลังทำงาน...", "กำลังวิเคราะห์โค้ดและอัปเดต UI", "Notigravity Dev", "demo-proj", "Antigravity Notification Window Development", "Gemini", "test-session", snap);
                NotifierPaths.SignalWake();
                return;
            }
            else if (kind == "session")
            {
                kind = "session";
                title = "ทดสอบ: เริ่มแชทใหม่";
                msg = "Notigravity Dev · พร้อมรับงานใหม่แล้ว";
                status = "idle";
                snap.fileName = "";
                snap.inputTokens = 0;
                snap.cacheReadTokens = 0;
                snap.outputTokens = 0;
            }

            SaveLiveState(status, title, msg, "Notigravity Dev", "demo-proj", "Antigravity Notification Window Development", "Gemini", "test-session", snap);
            Append("Test", kind, title, msg, "Notigravity Dev", "demo-proj", "Antigravity Notification Window Development", "", "test-session", snap, settings.maxHistory);
            if (settings.autoLaunch) EnsureWidgetRunning();
            NotifierPaths.SignalWake();
        }

        static void SaveLiveState(string status, string headline, string detail, string project, string projectId, string chatTitle, string model, string conversationId, TranscriptSnapshot snap)
        {
            NotifierPaths.SaveState(new LiveState
            {
                status = status,
                headline = headline,
                detail = detail,
                workspace = project,
                project = project,
                projectId = projectId,
                chatTitle = chatTitle,
                fileName = snap != null ? snap.fileName : "",
                filePath = snap != null ? snap.filePath : "",
                contextTokens = snap != null ? snap.contextTokens : 0,
                inputTokens = snap != null ? snap.inputTokens : 0,
                cacheReadTokens = snap != null ? snap.cacheReadTokens : 0,
                outputTokens = snap != null ? snap.outputTokens : 0,
                model = model,
                conversationId = conversationId,
                updatedAtMs = NotifierPaths.NowMs()
            });
        }

        static void Append(string eventName, string kind, string title, string message, string project, string projectId, string chatTitle, string toolName, string conversationId, TranscriptSnapshot snap, int maxHistory)
        {
            NotifyEvent ev = new NotifyEvent
            {
                id = Guid.NewGuid().ToString("N").Substring(0, 12),
                timestampMs = NotifierPaths.NowMs(),
                eventName = eventName,
                kind = kind,
                title = title,
                message = message,
                workspace = project,
                project = project,
                projectId = projectId,
                chatTitle = chatTitle,
                fileName = snap != null ? snap.fileName : "",
                filePath = snap != null ? snap.filePath : "",
                contextTokens = snap != null ? snap.contextTokens : 0,
                inputTokens = snap != null ? snap.inputTokens : 0,
                cacheReadTokens = snap != null ? snap.cacheReadTokens : 0,
                outputTokens = snap != null ? snap.outputTokens : 0,
                toolName = toolName,
                conversationId = conversationId,
                read = false
            };
            NotifierPaths.AppendEvent(ev, maxHistory);
        }

        static void ResolveAntigravityMetadataCached(string conversationId, Dictionary<string, object> payload, JavaScriptSerializer ser, bool allowHttp, out string projectId, out string projectName, out string chatTitle)
        {
            projectId = "";
            projectName = "";
            chatTitle = "";

            string envProjId = Environment.GetEnvironmentVariable("ANTIGRAVITY_PROJECT_ID");
            string envConvId = Environment.GetEnvironmentVariable("ANTIGRAVITY_CONVERSATION_ID");
            if (!string.IsNullOrEmpty(envProjId) && (string.IsNullOrEmpty(envConvId) || envConvId == conversationId))
            {
                projectId = envProjId;
            }

            string wsPath = GetFirstWorkspacePath(payload);
            string cacheKey = !string.IsNullOrEmpty(conversationId) ? "c:" + conversationId : "";
            string wsKey = !string.IsNullOrEmpty(wsPath) ? "w:" + NormalizeLocalPath(wsPath).ToLowerInvariant() : "";

            Dictionary<string, object> cache = LoadSmallCache(ser);
            bool cacheDirty = false;

            if (!string.IsNullOrEmpty(cacheKey))
            {
                Dictionary<string, object> entry = GetDict(cache, cacheKey);
                if (entry != null)
                {
                    string cid = GetStr(entry, "pid");
                    string pn = GetStr(entry, "pn");
                    string ct = GetStr(entry, "ct");
                    if (!string.IsNullOrEmpty(cid)) projectId = cid;
                    if (!string.IsNullOrEmpty(pn)) projectName = pn;
                    if (!string.IsNullOrEmpty(ct)) chatTitle = ct;
                }
            }

            // 1. Official ConversationService/GetConversation API (only if env vars exist and missing chatTitle or not cached)
            if (allowHttp && string.IsNullOrEmpty(chatTitle))
            {
                string lsAddr = Environment.GetEnvironmentVariable("ANTIGRAVITY_LS_ADDRESS");
                string csrf = Environment.GetEnvironmentVariable("ANTIGRAVITY_CSRF_TOKEN");
                if (!string.IsNullOrEmpty(lsAddr) && !string.IsNullOrEmpty(csrf) && !string.IsNullOrEmpty(conversationId))
                {
                    try
                    {
                        string fastAddr = lsAddr.StartsWith("localhost:", StringComparison.OrdinalIgnoreCase)
                            ? "127.0.0.1:" + lsAddr.Substring(10)
                            : lsAddr;
                        HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://" + fastAddr + "/product.v1.ConversationService/GetConversation");
                        req.Method = "POST";
                        req.ContentType = "application/json";
                        req.Headers.Add("Connect-Protocol-Version", "1");
                        req.Headers.Add("x-antigravity-csrf-token", csrf);
                        req.Proxy = null;
                        req.ServicePoint.Expect100Continue = false;
                        req.Timeout = 700;
                        req.ReadWriteTimeout = 700;

                        byte[] bodyBytes = Utf8NoBom.GetBytes("{\"conversationId\":\"" + conversationId + "\"}");
                        req.ContentLength = bodyBytes.Length;
                        using (Stream reqStream = req.GetRequestStream()) reqStream.Write(bodyBytes, 0, bodyBytes.Length);

                        using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                        using (Stream respStream = resp.GetResponseStream())
                        using (StreamReader sr = new StreamReader(respStream, Utf8NoBom))
                        {
                            Dictionary<string, object> conv = ser.Deserialize<Dictionary<string, object>>(sr.ReadToEnd());
                            if (conv != null)
                            {
                                Dictionary<string, object> meta = GetDict(conv, "metadata");
                                if (meta != null)
                                {
                                    string pid = GetStr(meta, "projectId");
                                    if (!string.IsNullOrEmpty(pid)) projectId = pid;
                                }
                                Dictionary<string, object> ann = GetDict(conv, "annotations");
                                if (ann != null) chatTitle = CleanPreview(GetStr(ann, "title"), 120);
                                if (string.IsNullOrEmpty(chatTitle))
                                {
                                    Dictionary<string, object> st = GetDict(conv, "state");
                                    if (st != null) chatTitle = CleanPreview(GetStr(st, "summary"), 120);
                                }
                                cacheDirty = true;
                            }
                        }
                    }
                    catch { }
                }
            }

            // 2. Cached workspace -> project lookup
            if (string.IsNullOrEmpty(projectName) && !string.IsNullOrEmpty(wsKey))
            {
                Dictionary<string, object> we = GetDict(cache, wsKey);
                if (we != null)
                {
                    string pn = GetStr(we, "pn");
                    string pid = GetStr(we, "pid");
                    if (!string.IsNullOrEmpty(pn)) projectName = pn;
                    if (string.IsNullOrEmpty(projectId) && !string.IsNullOrEmpty(pid)) projectId = pid;
                }
            }

            // 3. Scan ~/.gemini/config/projects/*.json only if still unresolved
            if (string.IsNullOrEmpty(projectName))
            {
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string projectsDir = Path.Combine(home, ".gemini", "config", "projects");
                if (Directory.Exists(projectsDir))
                {
                    if (!string.IsNullOrEmpty(projectId) && projectId != "outside-of-project")
                    {
                        string exactFile = Path.Combine(projectsDir, projectId + ".json");
                        if (File.Exists(exactFile))
                        {
                            projectName = ReadProjectNameFromFile(exactFile, ser);
                            if (!string.IsNullOrEmpty(projectName)) cacheDirty = true;
                        }
                    }

                    if (string.IsNullOrEmpty(projectName) && !string.IsNullOrEmpty(wsPath))
                    {
                        string normWs = NormalizeLocalPath(wsPath);
                        string[] files = Directory.GetFiles(projectsDir, "*.json");
                        foreach (string f in files)
                        {
                            try
                            {
                                Dictionary<string, object> proj = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(f, Utf8NoBom));
                                if (proj == null) continue;
                                string pName = GetStr(proj, "name");
                                if (string.IsNullOrEmpty(pName)) continue;
                                if (MatchesProjectResource(proj, normWs))
                                {
                                    projectName = pName;
                                    if (string.IsNullOrEmpty(projectId)) projectId = GetStr(proj, "id");
                                    cache[wsKey] = new Dictionary<string, object> { { "pid", projectId }, { "pn", projectName } };
                                    cacheDirty = true;
                                    break;
                                }
                            }
                            catch { }
                        }
                    }
                }
            }

            if (string.IsNullOrEmpty(projectName) && projectId == "outside-of-project" && string.IsNullOrEmpty(wsPath))
            {
                projectName = "นอกโปรเจ็กต์";
            }

            if (cacheDirty && !string.IsNullOrEmpty(cacheKey))
            {
                cache[cacheKey] = new Dictionary<string, object>
                {
                    { "pid", projectId },
                    { "pn", projectName },
                    { "ct", chatTitle }
                };
                SaveSmallCache(cache, ser);
            }
        }

        static Dictionary<string, object> LoadSmallCache(JavaScriptSerializer ser)
        {
            try
            {
                if (!File.Exists(NotifierPaths.CacheFile)) return new Dictionary<string, object>();
                string txt = File.ReadAllText(NotifierPaths.CacheFile, Utf8NoBom);
                Dictionary<string, object> d = ser.Deserialize<Dictionary<string, object>>(txt);
                return d != null ? d : new Dictionary<string, object>();
            }
            catch { return new Dictionary<string, object>(); }
        }

        static void SaveSmallCache(Dictionary<string, object> cache, JavaScriptSerializer ser)
        {
            try
            {
                NotifierPaths.EnsureDataDir();
                // Keep cache bounded
                if (cache.Count > 120) return;
                File.WriteAllText(NotifierPaths.CacheFile, ser.Serialize(cache), Utf8NoBom);
            }
            catch { }
        }

        static TranscriptSnapshot ReadTranscriptSnapshotFast(string transcriptPath, string conversationId, JavaScriptSerializer ser, bool captureLastResponse)
        {
            string path = transcriptPath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                if (!string.IsNullOrEmpty(conversationId))
                {
                    string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                    string candidate = Path.Combine(home, ".gemini", "antigravity", "brain", conversationId, ".system_generated", "logs", "transcript.jsonl");
                    if (File.Exists(candidate)) path = candidate;
                }
            }
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return new TranscriptSnapshot();

            // Fast first pass: 48 KB tail (covers 95% of turns); retry 256 KB only if tokens missing
            TranscriptSnapshot snap = ScanTail(path, 48 * 1024, ser, captureLastResponse);
            if (snap.contextTokens == 0)
            {
                snap = ScanTail(path, 256 * 1024, ser, captureLastResponse);
            }
            return snap;
        }

        static TranscriptSnapshot ScanTail(string path, int maxBytes, JavaScriptSerializer ser, bool captureLastResponse)
        {
            TranscriptSnapshot snap = new TranscriptSnapshot();
            try
            {
                List<string> tailLines = ReadTailLines(path, maxBytes);
                bool foundTokens = false;
                bool foundResponse = false;
                string lastEditedPath = "";
                string lastReadPath = "";
                HashSet<string> turnFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                bool crossedUserInput = false;

                for (int i = tailLines.Count - 1; i >= 0; i--)
                {
                    string ln = tailLines[i];
                    if (ln.Length < 10) continue;

                    // Fast string pre-filter — skip heavy JSON deserialization for irrelevant lines!
                    bool isUser = ln.IndexOf("\"USER_INPUT\"", StringComparison.Ordinal) >= 0;
                    bool isPlanner = ln.IndexOf("\"PLANNER_RESPONSE\"", StringComparison.Ordinal) >= 0;
                    if (!isUser && !isPlanner) continue;

                    if (isUser && !crossedUserInput)
                    {
                        crossedUserInput = true;
                        if (foundTokens) break;
                        continue;
                    }

                    bool hasTokens = !foundTokens && ln.IndexOf("\"input_tokens\"", StringComparison.Ordinal) >= 0;
                    bool hasTools = !crossedUserInput && ln.IndexOf("\"tool_calls\"", StringComparison.Ordinal) >= 0;
                    bool hasContent = captureLastResponse && !foundResponse && !crossedUserInput &&
                        ln.IndexOf("\"tool_calls\"", StringComparison.Ordinal) < 0 &&
                        ln.IndexOf("\"content\"", StringComparison.Ordinal) >= 0;
                    if (!hasTokens && !hasTools && !hasContent) continue;

                    Dictionary<string, object> obj = null;
                    try { obj = ser.Deserialize<Dictionary<string, object>>(ln); }
                    catch { continue; }
                    if (obj == null) continue;

                    if (hasContent)
                    {
                        string content = GetStr(obj, "content");
                        if (!string.IsNullOrWhiteSpace(content))
                        {
                            snap.lastResponse = content;
                            foundResponse = true;
                        }
                    }

                    if (hasTokens)
                    {
                        long inTok = GetLong(obj, "input_tokens", 0);
                        long cacheTok = GetLong(obj, "cache_read_tokens", 0);
                        long outTok = GetLong(obj, "output_tokens", 0);
                        if (inTok > 0 || cacheTok > 0 || outTok > 0)
                        {
                            snap.inputTokens = inTok;
                            snap.cacheReadTokens = cacheTok;
                            snap.outputTokens = outTok;
                            foundTokens = true;
                        }
                    }

                    if (hasTools)
                    {
                        object tcsObj;
                        if (obj.TryGetValue("tool_calls", out tcsObj))
                        {
                            ArrayList tcs = tcsObj as ArrayList;
                            if (tcs != null)
                            {
                                for (int j = tcs.Count - 1; j >= 0; j--)
                                {
                                    Dictionary<string, object> tc = tcs[j] as Dictionary<string, object>;
                                    if (tc == null) continue;
                                    string tName = GetStr(tc, "name");
                                    string fp = ExtractToolCallFilePath(tc, ser);
                                    if (string.IsNullOrEmpty(fp)) continue;

                                    string fn = SafeFileName(fp);
                                    if (string.IsNullOrEmpty(fn)) continue;
                                    turnFiles.Add(fn);

                                    if (tName == "edit_file" || tName == "write_file")
                                    {
                                        if (string.IsNullOrEmpty(lastEditedPath)) lastEditedPath = fp;
                                    }
                                    else if (tName == "read_file")
                                    {
                                        if (string.IsNullOrEmpty(lastReadPath)) lastReadPath = fp;
                                    }
                                }
                            }
                        }
                    }

                    if (foundTokens && crossedUserInput) break;
                }

                string chosen = !string.IsNullOrEmpty(lastEditedPath) ? lastEditedPath : lastReadPath;
                if (!string.IsNullOrEmpty(chosen))
                {
                    snap.filePath = chosen;
                    string baseName = SafeFileName(chosen);
                    int extraFiles = Math.Max(0, turnFiles.Count - 1);
                    snap.fileName = extraFiles > 0 ? baseName + " +" + extraFiles.ToString() : baseName;
                    snap.projectHint = InferProjectFromPath(chosen);
                }
            }
            catch (Exception ex)
            {
                NotifierPaths.LogError("ReadTranscript", ex);
            }
            return snap;
        }

        static List<string> ReadTailLines(string path, int maxBytes)
        {
            List<string> lines = new List<string>();
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                long start = Math.Max(0, fs.Length - maxBytes);
                fs.Seek(start, SeekOrigin.Begin);
                int len = (int)(fs.Length - start);
                byte[] buf = new byte[len];
                int total = 0;
                while (total < len)
                {
                    int n = fs.Read(buf, total, len - total);
                    if (n <= 0) break;
                    total += n;
                }
                string text = Utf8NoBom.GetString(buf, 0, total);
                string[] parts = text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                int skip = start > 0 && parts.Length > 1 ? 1 : 0;
                for (int i = skip; i < parts.Length; i++) lines.Add(parts[i]);
            }
            return lines;
        }

        static string ReadProjectNameFromFile(string path, JavaScriptSerializer ser)
        {
            try
            {
                Dictionary<string, object> proj = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(path, Utf8NoBom));
                return proj != null ? GetStr(proj, "name") : "";
            }
            catch { return ""; }
        }

        static bool MatchesProjectResource(Dictionary<string, object> proj, string normWs)
        {
            Dictionary<string, object> pr = GetDict(proj, "projectResources");
            if (pr == null) return false;
            object resObj;
            if (!pr.TryGetValue("resources", out resObj)) return false;
            ArrayList arr = resObj as ArrayList;
            if (arr == null) return false;

            foreach (object item in arr)
            {
                Dictionary<string, object> rd = item as Dictionary<string, object>;
                if (rd == null) continue;
                string uri = GetStr(rd, "folderUri");
                if (string.IsNullOrEmpty(uri))
                {
                    Dictionary<string, object> gf = GetDict(rd, "gitFolder");
                    if (gf != null) uri = GetStr(gf, "folderUri");
                }
                if (string.IsNullOrEmpty(uri)) continue;

                string localFromUri = FileUriToLocalPath(uri);
                if (!string.IsNullOrEmpty(localFromUri) &&
                    string.Equals(localFromUri, normWs, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        static string FileUriToLocalPath(string uri)
        {
            try
            {
                if (uri.StartsWith("file:///", StringComparison.OrdinalIgnoreCase))
                {
                    return NormalizeLocalPath(Uri.UnescapeDataString(uri.Substring(8)));
                }
            }
            catch { }
            return "";
        }

        static string NormalizeLocalPath(string p) { return p.Replace('/', '\\').TrimEnd('\\'); }

        static string GetFirstWorkspacePath(Dictionary<string, object> payload)
        {
            object pathsObj;
            if (payload.TryGetValue("workspacePaths", out pathsObj))
            {
                ArrayList arr = pathsObj as ArrayList;
                if (arr != null && arr.Count > 0 && arr[0] != null) return arr[0].ToString();
            }
            return "";
        }

        static string ExtractToolCallFilePath(Dictionary<string, object> toolCall, JavaScriptSerializer ser)
        {
            if (toolCall == null) return "";
            Dictionary<string, object> args = GetDict(toolCall, "args");
            if (args == null) return "";

            string[] keys = new string[] { "Path", "TargetFile", "AbsolutePath", "path", "file_path" };
            foreach (string k in keys)
            {
                string raw = GetStr(args, k);
                if (!string.IsNullOrEmpty(raw))
                {
                    string unquoted = UnquotePath(raw, ser);
                    if (!string.IsNullOrEmpty(unquoted)) return unquoted;
                }
            }
            return "";
        }

        static string UnquotePath(string raw, JavaScriptSerializer ser)
        {
            string s = raw.Trim();
            if (s.StartsWith("\"") && s.EndsWith("\"") && s.Length >= 2)
            {
                try
                {
                    object parsed = ser.DeserializeObject(s);
                    if (parsed != null) s = parsed.ToString();
                }
                catch { s = s.Trim('"').Replace("\\\\", "\\"); }
            }
            return s.Trim();
        }

        static string SafeFileName(string fullPath)
        {
            try { return Path.GetFileName(fullPath.TrimEnd('\\', '/')); }
            catch { return ""; }
        }

        static string InferProjectFromPath(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath)) return "";
            string norm = fullPath.Replace('/', '\\');
            string lower = norm.ToLowerInvariant();
            string marker = "\\antigravity\\scratch\\";
            int idx = lower.IndexOf(marker);
            if (idx >= 0)
            {
                string rest = norm.Substring(idx + marker.Length);
                int slash = rest.IndexOf('\\');
                string proj = slash > 0 ? rest.Substring(0, slash) : rest;
                if (!string.IsNullOrEmpty(proj) && proj.IndexOf('.') < 0) return proj;
            }
            return "";
        }

        static string ExtractProjectName(Dictionary<string, object> payload, string projectHint)
        {
            string ws = GetFirstWorkspacePath(payload);
            if (!string.IsNullOrEmpty(ws))
            {
                string name = Path.GetFileName(ws.TrimEnd('\\', '/'));
                if (!string.IsNullOrEmpty(name)) return name;
            }
            if (!string.IsNullOrEmpty(projectHint)) return projectHint;

            string cwd = GetStr(payload, "cwd");
            if (!string.IsNullOrEmpty(cwd))
            {
                string norm = cwd.Replace('/', '\\').TrimEnd('\\');
                string lower = norm.ToLowerInvariant();
                if (lower.Contains("\\antigravity\\brain\\") && lower.EndsWith("\\scratch")) return "ทั่วไป";
                string name = Path.GetFileName(norm);
                if (!string.IsNullOrEmpty(name)) return name;
            }
            return "ทั่วไป";
        }

        static string ExtractQuestionPreview(Dictionary<string, object> toolCall)
        {
            if (toolCall == null) return "";
            Dictionary<string, object> args = GetDict(toolCall, "args");
            if (args == null) return "";
            object qsObj;
            if (args.TryGetValue("questions", out qsObj))
            {
                ArrayList qs = qsObj as ArrayList;
                if (qs != null && qs.Count > 0)
                {
                    List<string> texts = new List<string>();
                    foreach (object item in qs)
                    {
                        Dictionary<string, object> qd = item as Dictionary<string, object>;
                        if (qd != null)
                        {
                            string qt = GetStr(qd, "question");
                            if (!string.IsNullOrEmpty(qt)) texts.Add(qt.Trim());
                        }
                    }
                    if (texts.Count > 0) return CleanPreview(string.Join(" • ", texts.ToArray()), 260);
                }
            }
            return "";
        }

        private static bool LooksLikeQuestionForUser(string content, out string questionPreview)
        {
            questionPreview = "";
            if (string.IsNullOrWhiteSpace(content)) return false;

            // Remove fenced code blocks so code/ternary '?' never triggers false positives
            string stripped = System.Text.RegularExpressions.Regex.Replace(
                content, @"```[\s\S]*?```", "", System.Text.RegularExpressions.RegexOptions.Multiline);

            string[] rawLines = stripped.Replace("\r", "").Split('\n');
            List<string> lines = new List<string>();
            foreach (string raw in rawLines)
            {
                string t = raw.Trim();
                if (string.IsNullOrEmpty(t)) continue;
                if (t == "---" || t == "***" || t == "___") continue;
                if (t.StartsWith("<truncated ", StringComparison.OrdinalIgnoreCase)) continue;
                lines.Add(t);
            }
            if (lines.Count == 0) return false;

            // 1. Check trailing list items themselves FIRST — numbered/bulleted lists are often questions!
            int idx = lines.Count - 1;
            int trailingListCount = 0;
            int firstListQuestionIdx = -1;
            while (idx >= 0 && IsListLine(lines[idx]))
            {
                if (HasQuestionMark(lines[idx])) firstListQuestionIdx = idx;
                trailingListCount++;
                idx--;
            }

            if (firstListQuestionIdx >= 0)
            {
                // Pick all trailing list question lines (up to 2) for a clear preview, prefixed with section header if present
                List<string> qParts = new List<string>();
                for (int j = firstListQuestionIdx; j < lines.Count; j++)
                {
                    if (HasQuestionMark(lines[j]))
                    {
                        qParts.Add(StripMarkdownMarkers(lines[j]));
                        if (qParts.Count >= 2) break;
                    }
                }
                string preview = string.Join(" · ", qParts.ToArray());
                if (idx >= 0 && !IsListLine(lines[idx]))
                {
                    string header = StripHeadingAndMarkers(lines[idx]);
                    if (!string.IsNullOrEmpty(header) && header.Length <= 80)
                        preview = header + " · " + preview;
                }
                questionPreview = CleanPreview(preview, 260);
                return true;
            }

            if (idx < 0) return false;

            string targetLine = lines[idx];
            string cleaned = StripMarkdownAndUrls(targetLine);
            bool isQuestion = false;

            if (!targetLine.StartsWith("#", StringComparison.Ordinal))
            {
                if (HasQuestionMark(targetLine))
                {
                    isQuestion = true;
                }
                else if (trailingListCount >= 2)
                {
                    string lower = cleaned.ToLowerInvariant();
                    bool endsWithPrompt = cleaned.EndsWith(":", StringComparison.Ordinal) ||
                                          cleaned.EndsWith("：", StringComparison.Ordinal) ||
                                          cleaned.EndsWith("ครับ", StringComparison.Ordinal) ||
                                          cleaned.EndsWith("ค่ะ", StringComparison.Ordinal) ||
                                          cleaned.EndsWith("คะ", StringComparison.Ordinal);
                    bool hasChoiceWord =
                        lower.Contains("แบบไหน") || lower.Contains("ข้อไหน") || lower.Contains("ทางไหน") ||
                        lower.Contains("อย่างไหน") || lower.Contains("อย่างไร") || lower.Contains("ยังไง") ||
                        lower.Contains("เลือก") || lower.Contains("which ") || lower.Contains("choose ") ||
                        lower.Contains("prefer ");
                    if (endsWithPrompt && hasChoiceWord) isQuestion = true;
                }

                // Check one line up if the final line is a brief trailing parenthetical note
                if (!isQuestion && idx > 0 && IsNoteLine(targetLine))
                {
                    string prevLine = lines[idx - 1];
                    if (!prevLine.StartsWith("#", StringComparison.Ordinal) && HasQuestionMark(prevLine))
                    {
                        targetLine = prevLine;
                        idx = idx - 1;
                        isQuestion = true;
                    }
                }
            }

            if (isQuestion)
            {
                // Build concise preview: prepend short preceding context line when the question itself is brief
                string preview = StripMarkdownMarkers(targetLine);
                if (preview.Length < 55 && idx > 0 && !lines[idx - 1].StartsWith("#", StringComparison.Ordinal) && !IsListLine(lines[idx - 1]))
                {
                    string ctx = StripMarkdownMarkers(lines[idx - 1]);
                    if (!string.IsNullOrEmpty(ctx)) preview = ctx + " · " + preview;
                }
                questionPreview = CleanPreview(preview, 260);
                return true;
            }

            // 2. Catch multi-section interview replies ending with "ตอบทั้ง N ข้อได้เลยครับ ..."
            //    even when the actual '?' questions appear slightly above a GUESS/note block.
            int tailStart = Math.Max(0, lines.Count - 2);
            bool hasAnswerCue = false;
            int cueIdx = -1;
            for (int i = lines.Count - 1; i >= tailStart; i--)
            {
                if (lines[i].StartsWith("#", StringComparison.Ordinal)) continue;
                string cl = StripMarkdownAndUrls(lines[i]).ToLowerInvariant();
                if (cl.Contains("ตอบทั้ง") || cl.Contains("ช่วยตอบ") || cl.Contains("รบกวนตอบ") ||
                    cl.Contains("ตอบคำถาม") || cl.Contains("ตอบข้อ") ||
                    cl.Contains("please answer") || cl.Contains("answer the questions"))
                {
                    hasAnswerCue = true;
                    cueIdx = i;
                    break;
                }
            }

            if (hasAnswerCue)
            {
                string firstQ = "";
                string qHeader = "";
                for (int i = 0; i < cueIdx; i++)
                {
                    if (lines[i].StartsWith("#", StringComparison.Ordinal) && lines[i].Contains("คำถาม"))
                    {
                        qHeader = StripHeadingAndMarkers(lines[i]);
                    }
                    else if (!lines[i].StartsWith("#", StringComparison.Ordinal) && HasQuestionMark(lines[i]))
                    {
                        if (string.IsNullOrEmpty(firstQ)) firstQ = StripMarkdownMarkers(lines[i]);
                    }
                }
                if (!string.IsNullOrEmpty(firstQ))
                {
                    string cueText = StripMarkdownMarkers(lines[cueIdx]);
                    string prefix = !string.IsNullOrEmpty(qHeader) ? qHeader + " · " : "";
                    questionPreview = CleanPreview(prefix + cueText + " — " + firstQ, 260);
                    return true;
                }
            }

            return false;
        }

        private static bool HasQuestionMark(string line)
        {
            string cleaned = StripMarkdownAndUrls(line);
            return cleaned.IndexOf('?') >= 0 || cleaned.IndexOf('？') >= 0;
        }

        private static string StripHeadingAndMarkers(string line)
        {
            string s = System.Text.RegularExpressions.Regex.Replace(line, @"^#{1,6}\s+", "");
            return StripMarkdownMarkers(s);
        }

        private static bool IsListLine(string line)
        {
            if (string.IsNullOrEmpty(line)) return false;
            return System.Text.RegularExpressions.Regex.IsMatch(line, @"^(\d+[.)]|[-*•])\s+");
        }

        private static bool IsNoteLine(string line)
        {
            if (string.IsNullOrEmpty(line)) return false;
            return (line.StartsWith("(", StringComparison.Ordinal) && line.EndsWith(")", StringComparison.Ordinal)) ||
                   (line.StartsWith("*(", StringComparison.Ordinal) && line.EndsWith(")*", StringComparison.Ordinal));
        }

        private static string StripMarkdownAndUrls(string line)
        {
            string s = System.Text.RegularExpressions.Regex.Replace(line, @"`[^`]*`", "");
            s = System.Text.RegularExpressions.Regex.Replace(s, @"\]\([^\)]*\)", "]");
            s = System.Text.RegularExpressions.Regex.Replace(s, @"https?://\S+|file://\S+", "");
            return s.Trim();
        }

        private static string StripMarkdownMarkers(string line)
        {
            string s = System.Text.RegularExpressions.Regex.Replace(line, @"\[([^\]]+)\]\([^\)]+\)", "$1");
            s = s.Replace("**", "").Replace("`", "").Replace("__", "");
            return s.Trim();
        }

        private static void ClassifyStopError(string err, out string kind, out string liveStatus, out string title)
        {
            if (string.IsNullOrEmpty(err))
            {
                kind = "error";
                liveStatus = "error";
                title = "งานหยุดเพราะเกิด Error";
                return;
            }

            string lower = err.ToLowerInvariant();

            // 1. Temporary Rate Limit / Quota exhaustion
            if (lower.IndexOf("rate limit", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("rate_limit", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("ratelimit", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("too many requests", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("resource_exhausted", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("resource exhausted", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("resourceexhausted", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("quota", StringComparison.Ordinal) >= 0 ||
                ContainsStatusCode(lower, "429"))
            {
                kind = "warning";
                liveStatus = "paused";
                title = "ติด Rate Limit / โควตา";
                return;
            }

            // 2. Transient Network / Service unavailable / Timeout
            if (lower.IndexOf("timed out", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("timeout", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("deadline exceeded", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("deadline_exceeded", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("econnrefused", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("econnreset", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("etimedout", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("enotfound", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("socket hang up", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("connection reset", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("connection refused", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("connection closed", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("broken pipe", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("service unavailable", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("unavailable", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("bad gateway", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("gateway timeout", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("internal server error", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("overloaded", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("temporarily", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("try again", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("network error", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("fetch failed", StringComparison.Ordinal) >= 0 ||
                ContainsStatusCode(lower, "502") ||
                ContainsStatusCode(lower, "503") ||
                ContainsStatusCode(lower, "504"))
            {
                kind = "warning";
                liveStatus = "paused";
                title = "Service / เน็ตขัดข้อง";
                return;
            }

            // 3. Fatal / Unknown Stop error
            kind = "error";
            liveStatus = "error";
            title = "งานหยุดเพราะเกิด Error";
        }

        private static bool ContainsStatusCode(string text, string code)
        {
            int idx = 0;
            while (true)
            {
                idx = text.IndexOf(code, idx, StringComparison.Ordinal);
                if (idx < 0) return false;
                bool leftOk = (idx == 0) || !char.IsDigit(text[idx - 1]);
                int end = idx + code.Length;
                bool rightOk = (end >= text.Length) || !char.IsDigit(text[end]);
                if (leftOk && rightOk) return true;
                idx = end;
            }
        }

        static void WriteResponse(string hookEvent)
        {
            string outJson = hookEvent == "PreToolUse" ? "{\"decision\":\"allow\"}\n" : "{}\n";
            byte[] bytes = Utf8NoBom.GetBytes(outJson);
            using (Stream stdout = Console.OpenStandardOutput())
            {
                stdout.Write(bytes, 0, bytes.Length);
                stdout.Flush();
            }
        }

        static string ReadStdinUtf8()
        {
            using (Stream stdin = Console.OpenStandardInput())
            using (MemoryStream ms = new MemoryStream(2048))
            {
                byte[] buffer = new byte[4096];
                int read;
                while ((read = stdin.Read(buffer, 0, buffer.Length)) > 0) ms.Write(buffer, 0, read);
                return Utf8NoBom.GetString(ms.ToArray());
            }
        }

        static bool IsWidgetRunning()
        {
            try
            {
                Mutex m = Mutex.OpenExisting(NotifierPaths.RunningMutexName);
                m.Close();
                return true;
            }
            catch { return false; }
        }

        static void EnsureWidgetRunning()
        {
            try
            {
                if (IsWidgetRunning()) return;
                string dir = AppDomain.CurrentDomain.BaseDirectory;
                string exe = Path.Combine(dir, "AgyNotifier.exe");
                if (!File.Exists(exe)) return;
                Process.Start(new ProcessStartInfo { FileName = exe, WorkingDirectory = dir, UseShellExecute = true });
            }
            catch (Exception ex) { NotifierPaths.LogError("AutoLaunch", ex); }
        }

        static string CleanPreview(string text, int maxLen)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string s = text.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ").Trim();
            while (s.Contains("  ")) s = s.Replace("  ", " ");
            if (s.Length > maxLen) return s.Substring(0, maxLen - 1) + "…";
            return s;
        }

        static string GetStr(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null) return v.ToString();
            return "";
        }

        static long GetLong(Dictionary<string, object> d, string key, long defVal)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null)
            {
                long parsed;
                if (long.TryParse(v.ToString(), out parsed)) return parsed;
            }
            return defVal;
        }

        static bool GetBool(Dictionary<string, object> d, string key, bool defVal)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null)
            {
                bool parsed;
                if (bool.TryParse(v.ToString(), out parsed)) return parsed;
            }
            return defVal;
        }

        static Dictionary<string, object> GetDict(Dictionary<string, object> d, string key)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v)) return v as Dictionary<string, object>;
            return null;
        }
    }
}
