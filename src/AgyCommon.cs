using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace AgyNotifier
{
    public class NotifyEvent
    {
        public string id { get; set; }
        public long timestampMs { get; set; }
        public string eventName { get; set; }   // SessionStart, PreToolUse, PostToolUse, Stop, Test
        public string kind { get; set; }        // done, error, ask, session, warning, canceled, tool
        public string title { get; set; }
        public string message { get; set; }
        public string workspace { get; set; }
        public string project { get; set; }
        public string projectId { get; set; }
        public string chatTitle { get; set; }
        public string fileName { get; set; }
        public string filePath { get; set; }
        public long contextTokens { get; set; }
        public long inputTokens { get; set; }
        public long cacheReadTokens { get; set; }
        public long outputTokens { get; set; }
        public string toolName { get; set; }
        public string conversationId { get; set; }
        public bool read { get; set; }
    }

    public class LiveState
    {
        public string status { get; set; }      // idle, working, waiting, done, error, canceled
        public string headline { get; set; }
        public string detail { get; set; }
        public string workspace { get; set; }
        public string project { get; set; }
        public string projectId { get; set; }
        public string chatTitle { get; set; }
        public string fileName { get; set; }
        public string filePath { get; set; }
        public long contextTokens { get; set; }
        public long inputTokens { get; set; }
        public long cacheReadTokens { get; set; }
        public long outputTokens { get; set; }
        public string model { get; set; }
        public string conversationId { get; set; }
        public long updatedAtMs { get; set; }
    }

    public class AppSettings
    {
        public double windowLeft { get; set; }
        public double windowTop { get; set; }
        public double windowWidth { get; set; }
        public double windowHeight { get; set; }
        public bool hasPosition { get; set; }
        public bool collapsed { get; set; }
        public bool alwaysOnTop { get; set; }
        public bool soundEnabled { get; set; }
        public bool autoLaunch { get; set; }
        public bool autoExpandOnAlert { get; set; }
        public bool autoExpandOnNotify { get; set; }
        public bool logToolCommands { get; set; }
        public bool notifyToolErrors { get; set; }
        public bool showSessionStart { get; set; }
        public double opacity { get; set; }
        public int maxHistory { get; set; }
        public long contextLimitTokens { get; set; }
        public string openTarget { get; set; } // "app" or "cli"
        public bool autoPasteSearch { get; set; }
        public bool bringToFrontOnNotify { get; set; }
        public bool autoDetectGaming { get; set; }
        public bool manualDoNotDisturb { get; set; }
        public int itemsPerPage { get; set; }
        public bool autoCheckUpdates { get; set; }

        public AppSettings()
        {
            windowLeft = -1;
            windowTop = -1;
            windowWidth = 480;
            windowHeight = 680;
            hasPosition = false;
            collapsed = false;
            alwaysOnTop = true;
            soundEnabled = true;
            autoLaunch = true;
            autoExpandOnAlert = true;
            autoExpandOnNotify = false;
            logToolCommands = false;
            notifyToolErrors = false;
            showSessionStart = true;
            opacity = 0.96;
            maxHistory = 200;
            contextLimitTokens = 524288; // 512K default (Antigravity Gemini cap)
            openTarget = "app";
            autoPasteSearch = true;
            bringToFrontOnNotify = true;
            autoDetectGaming = true;
            manualDoNotDisturb = false;
            itemsPerPage = 10;
            autoCheckUpdates = true;
        }
    }

    public static class NotifierPaths
    {
        public const string AppVersion = "1.1.9";
        public const string GitHubRepo = "devaoun/Notigravity";
        public const string FileMutexName = @"Local\AgyNotifierFileMutex";
        public const string WakeEventName = @"Local\AgyNotifierWake";
        public const string RunningMutexName = @"Local\AgyNotifierRunning";

        public static string DataDir
        {
            get
            {
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                return Path.Combine(home, ".gemini", "antigravity", "notifier");
            }
        }

        public static string EventsFile { get { return Path.Combine(DataDir, "events.jsonl"); } }
        public static string StateFile { get { return Path.Combine(DataDir, "state.json"); } }
        public static string TasksFile { get { return Path.Combine(DataDir, "tasks.json"); } }
        public static string SettingsFile { get { return Path.Combine(DataDir, "settings.json"); } }
        public static string CacheFile { get { return Path.Combine(DataDir, "conv-cache.json"); } }
        public static string LogFile { get { return Path.Combine(DataDir, "notify.log"); } }

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        private static readonly JavaScriptSerializer SharedSer = CreateSerializer();

        public static void EnsureDataDir()
        {
            if (!Directory.Exists(DataDir))
            {
                Directory.CreateDirectory(DataDir);
            }
        }

        public static long NowMs()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }

        public static DateTime FromMs(long ms)
        {
            return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(ms).ToLocalTime();
        }

        public static JavaScriptSerializer CreateSerializer()
        {
            JavaScriptSerializer ser = new JavaScriptSerializer();
            ser.MaxJsonLength = 8 * 1024 * 1024;
            return ser;
        }

        public static void LogError(string context, Exception ex)
        {
            try
            {
                EnsureDataDir();
                string line = string.Format("[{0:yyyy-MM-dd HH:mm:ss}] {1}: {2}{3}",
                    DateTime.Now, context, ex.Message, Environment.NewLine);
                File.AppendAllText(LogFile, line, new UTF8Encoding(false));
            }
            catch
            {
                // Ignore logging failures
            }
        }

        public static AppSettings LoadSettings()
        {
            try
            {
                EnsureDataDir();
                if (!File.Exists(SettingsFile))
                {
                    AppSettings def = new AppSettings();
                    SaveSettings(def);
                    return def;
                }
                string json = File.ReadAllText(SettingsFile, new UTF8Encoding(false));
                JavaScriptSerializer ser = CreateSerializer();
                AppSettings s = ser.Deserialize<AppSettings>(json);
                if (s == null) return new AppSettings();
                if (s.opacity < 0.6 || s.opacity > 1.0) s.opacity = 0.96;
                if (s.maxHistory < 20 || s.maxHistory > 1000) s.maxHistory = 200;
                if (s.contextLimitTokens < 50000 || s.contextLimitTokens > 5000000) s.contextLimitTokens = 524288;
                if (s.openTarget != "app" && s.openTarget != "cli") s.openTarget = "app";
                if (s.itemsPerPage != 10 && s.itemsPerPage != 20 && s.itemsPerPage != 50) s.itemsPerPage = 10;
                return s;
            }
            catch
            {
                return new AppSettings();
            }
        }

        public static void SaveSettings(AppSettings s)
        {
            WithFileLock(delegate
            {
                EnsureDataDir();
                JavaScriptSerializer ser = CreateSerializer();
                string json = ser.Serialize(s);
                WriteAllTextAtomic(SettingsFile, json);
            });
        }

        public static LiveState LoadState()
        {
            try
            {
                if (!File.Exists(StateFile))
                {
                    return new LiveState
                    {
                        status = "idle",
                        headline = "พร้อมทำงาน",
                        detail = "รอเหตุการณ์จาก Antigravity",
                        workspace = "",
                        updatedAtMs = NowMs()
                    };
                }
                string json = File.ReadAllText(StateFile, new UTF8Encoding(false));
                JavaScriptSerializer ser = CreateSerializer();
                LiveState st = ser.Deserialize<LiveState>(json);
                if (st == null || string.IsNullOrEmpty(st.status))
                {
                    return new LiveState { status = "idle", headline = "พร้อมทำงาน", detail = "", updatedAtMs = NowMs() };
                }
                return st;
            }
            catch
            {
                return new LiveState { status = "idle", headline = "พร้อมทำงาน", detail = "", updatedAtMs = NowMs() };
            }
        }

        public static void SaveState(LiveState state)
        {
            WithFileLock(delegate
            {
                EnsureDataDir();
                string json = SharedSer.Serialize(state);
                WriteAllTextAtomic(StateFile, json);

                // Also update multi-task live tracker
                if (state != null && !string.IsNullOrEmpty(state.conversationId))
                {
                    UpsertTaskUnlocked(state);
                }
            });
        }

        public static List<LiveState> LoadTasks()
        {
            List<LiveState> list = new List<LiveState>();
            WithFileLock(delegate
            {
                list = LoadTasksUnlocked();
            });
            return list;
        }

        public static void RemoveTask(string conversationId)
        {
            if (string.IsNullOrEmpty(conversationId)) return;
            WithFileLock(delegate
            {
                List<LiveState> list = LoadTasksUnlocked();
                bool removed = list.RemoveAll(delegate(LiveState t) { return t.conversationId == conversationId; }) > 0;
                if (removed) SaveTasksUnlocked(list);
            });
        }

        public static void ClearFinishedTasks()
        {
            WithFileLock(delegate
            {
                List<LiveState> list = LoadTasksUnlocked();
                list.RemoveAll(delegate(LiveState t) { return t.status != "working" && t.status != "waiting"; });
                SaveTasksUnlocked(list);
            });
        }

        private static List<LiveState> LoadTasksUnlocked()
        {
            try
            {
                if (!File.Exists(TasksFile)) return new List<LiveState>();
                string json = File.ReadAllText(TasksFile, Utf8NoBom);
                List<LiveState> items = SharedSer.Deserialize<List<LiveState>>(json);
                return items != null ? items : new List<LiveState>();
            }
            catch
            {
                return new List<LiveState>();
            }
        }

        private static void SaveTasksUnlocked(List<LiveState> items)
        {
            EnsureDataDir();
            WriteAllTextAtomic(TasksFile, SharedSer.Serialize(items));
        }

        private static void UpsertTaskUnlocked(LiveState state)
        {
            List<LiveState> list = LoadTasksUnlocked();
            long now = NowMs();

            list.RemoveAll(delegate(LiveState t)
            {
                if (t == null || string.IsNullOrEmpty(t.conversationId)) return true;
                if (t.conversationId == state.conversationId) return true;
                // Only keep active (working / waiting) tasks in tasks.json
                bool active = t.status == "working" || t.status == "waiting";
                if (!active) return true;
                // Auto-expire stuck "working" tasks after 3 hours
                if ((now - t.updatedAtMs) > (3L * 60L * 60L * 1000L)) return true;
                return false;
            });

            // Finished / error / canceled / idle tasks move straight down to history (events.jsonl)
            if (state.status == "working" || state.status == "waiting")
            {
                list.Add(state);
            }

            list.Sort(delegate(LiveState a, LiveState b) { return b.updatedAtMs.CompareTo(a.updatedAtMs); });
            if (list.Count > 12) list.RemoveRange(12, list.Count - 12);
            SaveTasksUnlocked(list);
        }

        public static List<NotifyEvent> LoadEvents()
        {
            List<NotifyEvent> result = new List<NotifyEvent>();
            WithFileLock(delegate
            {
                if (!File.Exists(EventsFile)) return;
                JavaScriptSerializer ser = CreateSerializer();
                string[] lines = File.ReadAllLines(EventsFile, new UTF8Encoding(false));
                foreach (string raw in lines)
                {
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    try
                    {
                        NotifyEvent ev = ser.Deserialize<NotifyEvent>(raw);
                        if (ev != null && !string.IsNullOrEmpty(ev.title))
                        {
                            result.Add(ev);
                        }
                    }
                    catch
                    {
                        // Skip malformed line
                    }
                }
            });
            return result;
        }

        public static void AppendEvent(NotifyEvent ev, int maxHistory)
        {
            WithFileLock(delegate
            {
                EnsureDataDir();
                string line = SharedSer.Serialize(ev) + Environment.NewLine;

                // O(1) fast append; compact only when file grows large (> 384 KB)
                long existingLen = 0;
                if (File.Exists(EventsFile))
                {
                    existingLen = new FileInfo(EventsFile).Length;
                }

                if (existingLen < 384 * 1024)
                {
                    File.AppendAllText(EventsFile, line, Utf8NoBom);
                    return;
                }

                // Compact when file exceeds 384 KB
                List<string> lines = new List<string>();
                string[] existing = File.ReadAllLines(EventsFile, Utf8NoBom);
                for (int i = 0; i < existing.Length; i++)
                {
                    if (!string.IsNullOrWhiteSpace(existing[i])) lines.Add(existing[i]);
                }
                lines.Add(line.TrimEnd('\r', '\n'));
                if (lines.Count > maxHistory)
                {
                    lines.RemoveRange(0, lines.Count - maxHistory);
                }
                WriteAllTextAtomic(EventsFile, string.Join(Environment.NewLine, lines.ToArray()) + Environment.NewLine);
            });
        }

        public static void SaveEvents(List<NotifyEvent> events)
        {
            WithFileLock(delegate
            {
                EnsureDataDir();
                JavaScriptSerializer ser = CreateSerializer();
                List<string> lines = new List<string>();
                foreach (NotifyEvent ev in events)
                {
                    lines.Add(ser.Serialize(ev));
                }
                string content = lines.Count > 0 ? string.Join(Environment.NewLine, lines.ToArray()) + Environment.NewLine : "";
                WriteAllTextAtomic(EventsFile, content);
            });
        }

        public static void ClearEvents()
        {
            WithFileLock(delegate
            {
                EnsureDataDir();
                WriteAllTextAtomic(EventsFile, "");
            });
        }

        public static void SignalWake()
        {
            try
            {
                EventWaitHandle ev = EventWaitHandle.OpenExisting(WakeEventName);
                ev.Set();
                ev.Close();
            }
            catch
            {
                // Widget may not be running
            }
        }

        public static void WithFileLock(Action action)
        {
            bool acquired = false;
            Mutex mutex = null;
            try
            {
                mutex = new Mutex(false, FileMutexName);
                try
                {
                    acquired = mutex.WaitOne(1500);
                }
                catch (AbandonedMutexException)
                {
                    acquired = true;
                }
                action();
            }
            finally
            {
                if (acquired && mutex != null)
                {
                    try { mutex.ReleaseMutex(); } catch { }
                }
                if (mutex != null)
                {
                    mutex.Close();
                }
            }
        }

        private static void WriteAllTextAtomic(string path, string content)
        {
            string tmp = path + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
            File.WriteAllText(tmp, content, new UTF8Encoding(false));
            if (File.Exists(path))
            {
                File.Replace(tmp, path, null);
            }
            else
            {
                File.Move(tmp, path);
            }
        }
    }
}
