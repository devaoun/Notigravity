using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Media;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;
using MediaColor = System.Windows.Media.Color;
using MediaBrush = System.Windows.Media.Brush;
using MediaBrushes = System.Windows.Media.Brushes;
using MediaFontFamily = System.Windows.Media.FontFamily;

namespace AgyNotifier
{
    static class ChimePlayer
    {
        private static readonly byte[] WavDone = BuildWav(new double[] { 523.25, 783.99 }, new int[] { 120, 220 }, 0.14);
        private static readonly byte[] WavAsk = BuildWav(new double[] { 659.25, 0, 880.0 }, new int[] { 110, 55, 190 }, 0.14);
        private static readonly byte[] WavError = BuildWav(new double[] { 440.0, 0, 349.23 }, new int[] { 130, 50, 210 }, 0.16);

        public static void Play(string kind)
        {
            byte[] wav = null;
            if (kind == "done") wav = WavDone;
            else if (kind == "ask" || kind == "warning") wav = WavAsk;
            else if (kind == "error") wav = WavError;
            if (wav == null) return;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    using (MemoryStream ms = new MemoryStream(wav))
                    using (SoundPlayer sp = new SoundPlayer(ms))
                    {
                        sp.PlaySync();
                    }
                }
                catch { }
            });
        }

        private static byte[] BuildWav(double[] freqs, int[] durationsMs, double volume)
        {
            int sampleRate = 22050;
            List<short> samples = new List<short>();

            for (int n = 0; n < freqs.Length; n++)
            {
                int count = (sampleRate * durationsMs[n]) / 1000;
                double freq = freqs[n];
                for (int i = 0; i < count; i++)
                {
                    if (freq <= 0)
                    {
                        samples.Add(0);
                        continue;
                    }
                    double t = (double)i / sampleRate;
                    double progress = (double)i / count;
                    double attack = Math.Min(1.0, progress * 12.0);
                    double decay = Math.Pow(1.0 - progress, 1.8);
                    double env = attack * decay;
                    double wave = Math.Sin(2.0 * Math.PI * freq * t) * 0.8 +
                                  Math.Sin(4.0 * Math.PI * freq * t) * 0.2;
                    samples.Add((short)(wave * env * volume * 32767.0));
                }
            }

            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                int dataLen = samples.Count * 2;
                bw.Write(new char[] { 'R', 'I', 'F', 'F' });
                bw.Write(36 + dataLen);
                bw.Write(new char[] { 'W', 'A', 'V', 'E' });
                bw.Write(new char[] { 'f', 'm', 't', ' ' });
                bw.Write(16);
                bw.Write((short)1);
                bw.Write((short)1);
                bw.Write(sampleRate);
                bw.Write(sampleRate * 2);
                bw.Write((short)2);
                bw.Write((short)16);
                bw.Write(new char[] { 'd', 'a', 't', 'a' });
                bw.Write(dataLen);
                foreach (short s in samples) bw.Write(s);
                return ms.ToArray();
            }
        }
    }

    static class AssetLoader
    {
        private static byte[] LoadResourceBytes(string resourceName, string fallbackFile)
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream(resourceName))
                {
                    if (s != null)
                    {
                        using (MemoryStream ms = new MemoryStream())
                        {
                            s.CopyTo(ms);
                            return ms.ToArray();
                        }
                    }
                }
            }
            catch { }

            try
            {
                string path = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "assets", fallbackFile);
                if (File.Exists(path)) return File.ReadAllBytes(path);
            }
            catch { }
            return null;
        }

        public static BitmapImage LoadMarkWpf()
        {
            byte[] data = LoadResourceBytes("notigravity-mark.png", "notigravity-mark.png");
            if (data == null) return null;
            try
            {
                BitmapImage img = new BitmapImage();
                img.BeginInit();
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.StreamSource = new MemoryStream(data);
                img.EndInit();
                img.Freeze();
                return img;
            }
            catch { return null; }
        }

        public static Bitmap LoadMarkBitmap()
        {
            byte[] data = LoadResourceBytes("notigravity-mark.png", "notigravity-mark.png");
            if (data == null) return null;
            try
            {
                using (MemoryStream ms = new MemoryStream(data))
                using (Bitmap temp = new Bitmap(ms))
                {
                    return new Bitmap(temp);
                }
            }
            catch { return null; }
        }

        public static ImageSource LoadWindowIcon()
        {
            byte[] data = LoadResourceBytes("notigravity.ico", "notigravity.ico");
            if (data == null) return null;
            try
            {
                // BitmapImage only reads the first ICO frame (16x16), which makes the taskbar icon tiny.
                // Pick the largest frame via IconBitmapDecoder so WPF gets a full-resolution image.
                using (MemoryStream icoStream = new MemoryStream(data))
                {
                    IconBitmapDecoder decoder = new IconBitmapDecoder(
                        icoStream,
                        BitmapCreateOptions.PreservePixelFormat,
                        BitmapCacheOption.OnLoad);

                    BitmapFrame best = null;
                    for (int i = 0; i < decoder.Frames.Count; i++)
                    {
                        BitmapFrame f = decoder.Frames[i];
                        if (best == null || f.PixelWidth > best.PixelWidth)
                            best = f;
                    }
                    if (best == null) return null;

                    PngBitmapEncoder encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(best);
                    using (MemoryStream pngStream = new MemoryStream())
                    {
                        encoder.Save(pngStream);
                        pngStream.Position = 0;

                        BitmapImage img = new BitmapImage();
                        img.BeginInit();
                        img.CacheOption = BitmapCacheOption.OnLoad;
                        img.StreamSource = pngStream;
                        img.EndInit();
                        img.Freeze();
                        return img;
                    }
                }
            }
            catch { return null; }
        }

        public static byte[] LoadIcoFrameBytes(int desiredSize)
        {
            byte[] data = LoadResourceBytes("notigravity.ico", "notigravity.ico");
            if (data == null || data.Length < 6) return null;
            try
            {
                int count = BitConverter.ToUInt16(data, 4);
                int bestOffset = -1;
                int bestLen = 0;
                int bestSize = 0;
                for (int i = 0; i < count; i++)
                {
                    int entry = 6 + i * 16;
                    if (entry + 16 > data.Length) break;
                    int w = data[entry] == 0 ? 256 : data[entry];
                    int sz = (int)BitConverter.ToUInt32(data, entry + 8);
                    int off = (int)BitConverter.ToUInt32(data, entry + 12);
                    if (off < 0 || sz <= 0 || off + sz > data.Length) continue;

                    if (bestOffset < 0 ||
                        (w == desiredSize) ||
                        (bestSize != desiredSize && Math.Abs(w - desiredSize) < Math.Abs(bestSize - desiredSize)))
                    {
                        bestOffset = off;
                        bestLen = sz;
                        bestSize = w;
                    }
                }
                if (bestOffset < 0) return null;
                byte[] frame = new byte[bestLen];
                Buffer.BlockCopy(data, bestOffset, frame, 0, bestLen);
                return frame;
            }
            catch { return null; }
        }
    }

    public class NotifierWindow : Window
    {
        // Antigravity Native Palette (sampled from reference #111114 / #BCBDC6)
        private static readonly MediaColor ColBg = MediaColor.FromRgb(17, 17, 20);          // #111114
        private static readonly MediaColor ColSurface = MediaColor.FromRgb(23, 24, 29);     // #17181D
        private static readonly MediaColor ColSurfaceHover = MediaColor.FromRgb(30, 31, 38);// #1E1F26
        private static readonly MediaColor ColRecessed = MediaColor.FromRgb(20, 21, 25);    // #141519
        private static readonly MediaColor ColActivePill = MediaColor.FromRgb(38, 39, 48);  // #262730
        private static readonly MediaColor ColDivider = MediaColor.FromRgb(33, 34, 42);     // #21222A
        private static readonly MediaColor ColBorder = MediaColor.FromRgb(39, 40, 49);      // #272831
        private static readonly MediaColor ColWindowBorder = MediaColor.FromRgb(44, 46, 56);// #2C2E38

        private static readonly MediaColor ColTextPrimary = MediaColor.FromRgb(236, 238, 242);  // #ECEEF2
        private static readonly MediaColor ColTextSecondary = MediaColor.FromRgb(154, 156, 167);// #9A9CA7
        private static readonly MediaColor ColTextMuted = MediaColor.FromRgb(107, 109, 120);    // #6B6D78
        private static readonly MediaColor ColIcon = MediaColor.FromRgb(142, 144, 156);         // #8E909C

        // Restrained surgical semantic status accents
        private static readonly MediaColor ColDone = MediaColor.FromRgb(52, 211, 153);      // #34D399
        private static readonly MediaColor ColError = MediaColor.FromRgb(248, 113, 113);    // #F87171
        private static readonly MediaColor ColAsk = MediaColor.FromRgb(251, 191, 36);       // #FBBF24
        private static readonly MediaColor ColWorking = MediaColor.FromRgb(96, 165, 250);   // #60A5FA
        private static readonly MediaColor ColSession = MediaColor.FromRgb(167, 139, 250);  // #A78BFA
        private static readonly MediaColor ColIdle = MediaColor.FromRgb(107, 109, 120);     // #6B6D78
        private static readonly MediaColor ColCtxTrack = MediaColor.FromRgb(29, 29, 33);     // #1D1D21
        private static readonly MediaColor ColCtxPrimary = MediaColor.FromRgb(188, 187, 189);// #BCBBBD
        private static readonly MediaColor ColCtxSecondary = MediaColor.FromRgb(119, 119, 122);// #77777A

        private static readonly MediaFontFamily AppFont = new MediaFontFamily("Inter, Segoe UI Variable Text, Leelawadee UI, Segoe UI");

        private const string RunRegKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunRegName = "Notigravity";

        // Crisp 16x16 monochrome stroke icon geometries (Lucide/Antigravity style)
        private const string GeoPin = "M9.5,2.5 L13.5,6.5 L12,8 L10.5,7.5 L7.5,10.5 L8,12 L6.5,13.5 L4.5,11.5 L2,14 L4.5,11.5 L2.5,9.5 L4,8 L5.5,8.5 L8.5,5.5 L8,4 Z";
        private const string GeoBell = "M8,2 C5.8,2 4.2,3.6 4.2,5.8 L4.2,9.2 L3,11.2 L13,11.2 L11.8,9.2 L11.8,5.8 C11.8,3.6 10.2,2 8,2 Z M6.6,12.2 C6.8,13.1 7.3,13.6 8,13.6 C8.7,13.6 9.2,13.1 9.4,12.2";
        private const string GeoBellOff = "M2.5,2.5 L13.5,13.5 M6.2,3.1 C6.7,2.4 7.3,2 8,2 C10.2,2 11.8,3.6 11.8,5.8 L11.8,8.5 M4.3,6.4 L4.2,9.2 L3,11.2 L10.8,11.2 M6.6,12.2 C6.8,13.1 7.3,13.6 8,13.6 C8.7,13.6 9.2,13.1 9.4,12.2";
        private const string GeoGear = "M8,5.8 A2.2,2.2 0 1 0 8,10.2 A2.2,2.2 0 1 0 8,5.8 Z M6.8,2 L9.2,2 L9.5,3.6 C9.9,3.8 10.3,4 10.7,4.3 L12.2,3.7 L13.4,5.8 L12.1,6.9 C12.2,7.3 12.2,7.6 12.2,8 C12.2,8.4 12.2,8.7 12.1,9.1 L13.4,10.2 L12.2,12.3 L10.7,11.7 C10.3,12 9.9,12.2 9.5,12.4 L9.2,14 L6.8,14 L6.5,12.4 C6.1,12.2 5.7,12 5.3,11.7 L3.8,12.3 L2.6,10.2 L3.9,9.1 C3.8,8.7 3.8,8.4 3.8,8 C3.8,7.6 3.8,7.3 3.9,6.9 L2.6,5.8 L3.8,3.7 L5.3,4.3 C5.7,4 6.1,3.8 6.5,3.6 Z";
        private const string GeoMin = "M3.5,8 L12.5,8";
        private const string GeoMaximize = "M3.5,3.5 L12.5,3.5 L12.5,12.5 L3.5,12.5 Z";
        private const string GeoRestore = "M5.5,5.5 L12.5,5.5 L12.5,12.5 L5.5,12.5 Z M3.5,10.5 L3.5,3.5 L10.5,3.5";
        private const string GeoClose = "M4,4 L12,12 M12,4 L4,12";
        private const string GeoExpand = "M9.5,3 L13,3 L13,6.5 M13,3 L8.8,7.2 M6.5,13 L3,13 L3,9.5 M3,13 L7.2,8.8";
        private const string GeoCheck = "M3.2,8.3 L6.4,11.5 L12.8,4.8";
        private const string GeoAlert = "M8,3.2 L8,8.8 M8,11.6 L8,12.1";
        private const string GeoWarn = "M8,2.5 L13.8,12.8 L2.2,12.8 Z M8,6.3 L8,9.4 M8,11 L8,11.4";
        private const string GeoHelp = "M6,6 C6,4.8 6.9,4 8,4 C9.1,4 10,4.8 10,5.9 C10,7 9,7.4 8.3,8 C8,8.3 8,8.8 8,9.3 M8,11.5 L8,11.9";
        private const string GeoSpark = "M8,2.2 L9.3,6.7 L13.8,8 L9.3,9.3 L8,13.8 L6.7,9.3 L2.2,8 L6.7,6.7 Z";
        private const string GeoTerm = "M3.2,4.8 L6.4,8 L3.2,11.2 M7.6,11.2 L12.8,11.2";
        private const string GeoFolder = "M2.2,4.5 L6.2,4.5 L7.5,6 L13.8,6 L13.8,12 L2.2,12 Z";
        private const string GeoFile = "M4,2 L9.8,2 L12.5,4.7 L12.5,14 L4,14 Z M9.5,2 L9.5,5 L12.5,5";
        private const string GeoContext = "M8,2.2 L13.8,5.3 L8,8.4 L2.2,5.3 Z M2.2,8.1 L8,11.2 L13.8,8.1 M2.2,10.9 L8,14 L13.8,10.9";
        private const string GeoOpen = "M6.5,3 L13,3 L13,9.5 M13,3 L6.2,9.8 M4,5 L3,5 L3,13 L11,13 L11,12";
        private const string GeoStop = "M4.5,4.5 L11.5,4.5 L11.5,11.5 L4.5,11.5 Z";

        private AppSettings _settings;
        private List<NotifyEvent> _events = new List<NotifyEvent>();
        private LiveState _state = new LiveState();
        private List<LiveState> _tasks = new List<LiveState>();
        private string _activeFilter = "all";
        private string _lastSeenEventId = "";
        private bool _settingsOpen = false;
        private bool _isExiting = false;
        private bool _isAnimatingMode = false;
        private TranslateTransform _expandSlide;
        private Grid _hostGrid;

        private BitmapImage _markWpf;
        private Bitmap _markBitmap;

        private EventWaitHandle _wakeEvent;
        private RegisteredWaitHandle _wakeReg;
        private DispatcherTimer _refreshTimer;
        private DispatcherTimer _saveSettingsTimer;
        private WinForms.NotifyIcon _trayIcon;
        private string _lastTrayColorKey = "";

        // Performance caches: dirty-check file stamps, frozen geometries/brushes, in-place timestamps
        private long _lastStateTicks = -1;
        private long _lastStateLen = -1;
        private long _lastTasksTicks = -1;
        private long _lastTasksLen = -1;
        private long _lastEventsTicks = -1;
        private long _lastEventsLen = -1;
        private int _currentPage = 1;
        private int _totalPages = 1;
        private readonly List<KeyValuePair<TextBlock, long>> _timeLabels = new List<KeyValuePair<TextBlock, long>>();
        private readonly List<KeyValuePair<TextBlock, long>> _taskTimeLabels = new List<KeyValuePair<TextBlock, long>>();
        private static readonly Dictionary<string, Geometry> _geoCache = new Dictionary<string, Geometry>();
        private static readonly Dictionary<uint, SolidColorBrush> _brushCache = new Dictionary<uint, SolidColorBrush>();
        private Border _shadowLayer;

        // UI Elements
        private Border _rootBorder;
        private Border _expandedPanel;
        private Border _miniPill;
        private Border _settingsDrawer;
        private ScrollViewer _eventScrollViewer;
        private Thumb _resizeGrip;

        private Ellipse _statusDot;
        private TextBlock _statusBadgeText;
        private Border _statusBadgeBorder;
        private Button _pinBtn;
        private System.Windows.Shapes.Path _pinPath;
        private Button _soundBtn;
        private System.Windows.Shapes.Path _soundPath;
        private Button _gearBtn;
        private System.Windows.Shapes.Path _gearPath;
        private Button _maxBtn;
        private System.Windows.Shapes.Path _maxPath;
        private Border _headerWrap;
        private bool _isMaximized = false;
        private bool _wasMaximizedBeforeCollapse = false;
        private double _restoreLeft;
        private double _restoreTop;
        private double _restoreWidth;
        private double _restoreHeight;

        private Border _liveCard;
        private StackPanel _liveHeaderRow;
        private TextBlock _liveHeaderLabel;
        private StackPanel _liveTasksList;
        private StackPanel _ctxLimitBar;
        private StackPanel _openTargetBar;
        private Border _toastBanner;
        private TextBlock _toastText;
        private DispatcherTimer _toastTimer;

        private Ellipse _miniDot;
        private TextBlock _miniStatus;
        private Border _miniUnreadBadge;
        private TextBlock _miniUnreadText;

        private StackPanel _filterBar;
        private StackPanel _eventList;
        private TextBlock _footerCount;
        private Button _clearBtn;
        private StackPanel _pageBar;
        private Button _prevPageBtn;
        private Button _nextPageBtn;
        private TextBlock _pageLabel;
        private StackPanel _pageSizeBar;
        private Border _updateBanner;
        private TextBlock _updateBadgeText;
        private TextBlock _updateStatusText;
        private Button _checkUpdateBtn;
        private bool _updateAvailable = false;
        private string _updateUrl = "https://github.com/" + NotifierPaths.GitHubRepo + "/releases/latest";
        private bool _isCheckingUpdate = false;
        private CheckBox _chkAutoUpdate;

        private CheckBox _chkTopMost;
        private CheckBox _chkSound;
        private CheckBox _chkAutoLaunch;
        private CheckBox _chkAutoExpand;
        private CheckBox _chkAutoExpandOnNotify;
        private CheckBox _chkSession;
        private CheckBox _chkToolLog;
        private CheckBox _chkToolErrors;
        private CheckBox _chkStartup;
        private CheckBox _chkAutoPaste;
        private CheckBox _chkBringToFront;
        private CheckBox _chkAutoGame;
        private CheckBox _chkDnd;
        private WinForms.ToolStripMenuItem _trayDndItem;
        private Slider _sldOpacity;
        private TextBlock _lblOpacity;

        private IntPtr _hIconBig = IntPtr.Zero;
        private IntPtr _hIconSmall = IntPtr.Zero;

        private Storyboard _pulseStoryboard;

        public NotifierWindow()
        {
            _settings = NotifierPaths.LoadSettings();
            _markWpf = AssetLoader.LoadMarkWpf();
            _markBitmap = AssetLoader.LoadMarkBitmap();

            Title = "Notigravity";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = MediaBrushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = true;
            Topmost = _settings.alwaysOnTop;
            FontFamily = AppFont;
            SizeToContent = SizeToContent.WidthAndHeight;

            ImageSource wIcon = AssetLoader.LoadWindowIcon();
            if (wIcon != null) Icon = wIcon;

            if (_settings.windowWidth < 380 || _settings.windowWidth > 1100) _settings.windowWidth = 480;
            if (_settings.windowHeight < 440 || _settings.windowHeight > 1200) _settings.windowHeight = 680;

            BuildUI();
            ApplyPosition();
            ApplyMode();
            BuildTrayIcon();
            StartWakeListener();

            ReloadData(false, true);

            // Fallback timer (wake event already triggers instantaneously on every hook!)
            _refreshTimer = new DispatcherTimer();
            _refreshTimer.Interval = TimeSpan.FromSeconds(5);
            _refreshTimer.Tick += delegate { OnTickRefresh(); };
            _refreshTimer.Start();

            // Non-blocking background update check 8s after launch (if enabled)
            if (_settings.autoCheckUpdates)
            {
                DispatcherTimer startupUpdateTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
                startupUpdateTimer.Tick += delegate
                {
                    startupUpdateTimer.Stop();
                    CheckForUpdatesAsync(false);
                };
                startupUpdateTimer.Start();

                DispatcherTimer periodicUpdateTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(30) };
                periodicUpdateTimer.Tick += delegate
                {
                    if (_settings.autoCheckUpdates && !_updateAvailable)
                    {
                        CheckForUpdatesAsync(false);
                    }
                };
                periodicUpdateTimer.Start();
            }

            Closing += OnWindowClosing;
            LocationChanged += OnWindowLocationChanged;
            PreviewKeyDown += OnWindowPreviewKeyDown;
        }

        private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && _settingsOpen)
            {
                SetSettingsOpen(false);
                e.Handled = true;
            }
        }

        private void SetSettingsOpen(bool open)
        {
            _settingsOpen = open;
            if (_settingsDrawer != null)
                _settingsDrawer.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            UpdateHeaderToggles();
        }

        private void ScheduleSaveSettings()
        {
            if (_saveSettingsTimer == null)
            {
                _saveSettingsTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
                _saveSettingsTimer.Tick += delegate
                {
                    _saveSettingsTimer.Stop();
                    NotifierPaths.SaveSettings(_settings);
                };
            }
            _saveSettingsTimer.Stop();
            _saveSettingsTimer.Start();
        }

        private void BuildUI()
        {
            _hostGrid = new Grid();
            _hostGrid.Margin = new Thickness(12);

            // Separate static shadow sibling layer so pulsing dots & card updates NEVER re-blur the shadow!
            _shadowLayer = new Border
            {
                Background = BrushOf(ColBg),
                CornerRadius = new CornerRadius(12),
                IsHitTestVisible = false,
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 20,
                    ShadowDepth = 5,
                    Opacity = 0.68,
                    RenderingBias = RenderingBias.Performance
                }
            };
            _hostGrid.Children.Add(_shadowLayer);

            _rootBorder = new Border();
            _rootBorder.Background = MakeBgBrush(_settings.opacity);
            _rootBorder.BorderBrush = BrushOf(ColWindowBorder);
            _rootBorder.BorderThickness = new Thickness(1.2);
            _rootBorder.CornerRadius = new CornerRadius(12);
            _rootBorder.ClipToBounds = true;
            _rootBorder.MouseLeftButtonDown += OnDragStart;

            Grid contentStack = new Grid();
            BuildExpandedPanel();
            _expandSlide = new TranslateTransform(0, 0);
            _expandedPanel.RenderTransform = _expandSlide;
            BuildMiniPill();
            contentStack.Children.Add(_expandedPanel);
            contentStack.Children.Add(_miniPill);
            _rootBorder.Child = contentStack;

            _hostGrid.Children.Add(_rootBorder);
            Content = _hostGrid;

            // Gentle 1.4s pulse on lightweight status dot (isolated from shadow layer!)
            DoubleAnimation pulse = new DoubleAnimation(1.0, 0.3, TimeSpan.FromSeconds(1.2));
            pulse.AutoReverse = true;
            pulse.RepeatBehavior = RepeatBehavior.Forever;
            _pulseStoryboard = new Storyboard();
            Storyboard.SetTarget(pulse, _statusDot);
            Storyboard.SetTargetProperty(pulse, new PropertyPath(UIElement.OpacityProperty));
            _pulseStoryboard.Children.Add(pulse);
        }

        private void BuildExpandedPanel()
        {
            _expandedPanel = new Border();
            _expandedPanel.Width = _settings.windowWidth;
            _expandedPanel.Height = _settings.windowHeight;

            Grid outerGrid = new Grid();
            DockPanel dock = new DockPanel();
            dock.LastChildFill = true;

            // --- Header Bar (Antigravity hairline chrome) ---
            _headerWrap = new Border
            {
                Padding = new Thickness(14, 12, 10, 12),
                BorderBrush = new SolidColorBrush(ColDivider),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Background = MediaBrushes.Transparent,
                Cursor = Cursors.SizeAll
            };
            _headerWrap.MouseLeftButtonDown += OnDragStart;
            Border headerWrap = _headerWrap;

            Grid header = new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel brandStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            // Notigravity Nano Banana icon
            if (_markWpf != null)
            {
                System.Windows.Controls.Image logoImg = new System.Windows.Controls.Image
                {
                    Source = _markWpf,
                    Width = 18,
                    Height = 18,
                    Margin = new Thickness(0, 0, 7, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                RenderOptions.SetBitmapScalingMode(logoImg, BitmapScalingMode.HighQuality);
                brandStack.Children.Add(logoImg);
            }

            TextBlock titleText = new TextBlock
            {
                Text = "Notigravity",
                Foreground = new SolidColorBrush(ColTextPrimary),
                FontSize = 14.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            brandStack.Children.Add(titleText);

            // Subtle neutral status pill with tiny semantic dot
            _statusBadgeBorder = new Border
            {
                Margin = new Thickness(7, 0, 0, 0),
                Padding = new Thickness(7, 2.5, 8, 2.5),
                CornerRadius = new CornerRadius(10),
                Background = BrushOf(ColSurface),
                BorderBrush = BrushOf(ColBorder),
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center
            };
            StackPanel badgeRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _statusDot = new Ellipse
            {
                Width = 6.5,
                Height = 6.5,
                Fill = new SolidColorBrush(ColIdle),
                Margin = new Thickness(0, 0, 5.5, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            badgeRow.Children.Add(_statusDot);
            _statusBadgeText = new TextBlock
            {
                Text = "พร้อมทำงาน",
                FontSize = 10.5,
                FontWeight = FontWeights.Medium,
                Foreground = new SolidColorBrush(ColTextSecondary),
                VerticalAlignment = VerticalAlignment.Center
            };
            badgeRow.Children.Add(_statusBadgeText);
            _statusBadgeBorder.Child = badgeRow;
            brandStack.Children.Add(_statusBadgeBorder);

            header.Children.Add(brandStack);

            // Monochrome vector action buttons
            StackPanel actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(actions, 1);

            _pinPath = MakeVectorIcon(GeoPin, ColIcon, 13);
            _pinBtn = MakeIconButton(_pinPath, "ปักหมุดอยู่บนสุด (Always on Top)");
            _pinBtn.Click += delegate
            {
                _settings.alwaysOnTop = !_settings.alwaysOnTop;
                Topmost = _settings.alwaysOnTop;
                if (_chkTopMost != null) _chkTopMost.IsChecked = _settings.alwaysOnTop;
                UpdateHeaderToggles();
                NotifierPaths.SaveSettings(_settings);
            };
            actions.Children.Add(_pinBtn);

            _soundPath = MakeVectorIcon(GeoBell, ColIcon, 13);
            _soundBtn = MakeIconButton(_soundPath, "เปิด/ปิดเสียงแจ้งเตือน");
            _soundBtn.Click += delegate
            {
                _settings.soundEnabled = !_settings.soundEnabled;
                if (_chkSound != null) _chkSound.IsChecked = _settings.soundEnabled;
                UpdateHeaderToggles();
                NotifierPaths.SaveSettings(_settings);
            };
            actions.Children.Add(_soundBtn);

            _gearPath = MakeVectorIcon(GeoGear, ColIcon, 13);
            _gearBtn = MakeIconButton(_gearPath, "ตั้งค่า");
            _gearBtn.Click += delegate
            {
                SetSettingsOpen(!_settingsOpen);
            };
            actions.Children.Add(_gearBtn);

            Button miniBtn = MakeIconButton(MakeVectorIcon(GeoMin, ColIcon, 13), "ย่อเป็นแถบเล็ก");
            miniBtn.Click += delegate
            {
                if (_isMaximized)
                {
                    _wasMaximizedBeforeCollapse = true;
                    SetMaximized(false);
                    UpdateLayout();
                }
                else
                {
                    _wasMaximizedBeforeCollapse = false;
                }
                _settings.collapsed = true;
                NotifierPaths.SaveSettings(_settings);
                TransitionMode(true);
            };
            actions.Children.Add(miniBtn);

            _maxPath = MakeVectorIcon(GeoMaximize, ColIcon, 11.5);
            _maxBtn = MakeIconButton(_maxPath, "เปิดเต็มจอ");
            _maxBtn.Click += delegate
            {
                SetMaximized(!_isMaximized);
            };
            actions.Children.Add(_maxBtn);

            Button closeBtn = MakeIconButton(MakeVectorIcon(GeoClose, ColIcon, 12.5), "ซ่อนไปที่ System Tray");
            closeBtn.Click += delegate { HideToTray(); };
            actions.Children.Add(closeBtn);

            header.Children.Add(actions);
            headerWrap.Child = header;
            DockPanel.SetDock(headerWrap, Dock.Top);
            dock.Children.Add(headerWrap);

            // Full-width Update Banner right below header (never clips even at min 380px width!)
            _updateBanner = new Border
            {
                Padding = new Thickness(14, 7, 12, 7),
                Background = BrushOf(MediaColor.FromArgb(26, ColWorking.R, ColWorking.G, ColWorking.B)),
                BorderBrush = BrushOf(MediaColor.FromArgb(80, ColWorking.R, ColWorking.G, ColWorking.B)),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Visibility = Visibility.Collapsed
            };
            Grid updBannerGrid = new Grid();
            updBannerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            updBannerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            StackPanel updLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            updLeft.Children.Add(new Ellipse
            {
                Width = 6,
                Height = 6,
                Fill = BrushOf(ColWorking),
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            _updateBadgeText = new TextBlock
            {
                Text = "มีเวอร์ชันใหม่พร้อมอัปเดต",
                Foreground = BrushOf(ColTextPrimary),
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            updLeft.Children.Add(_updateBadgeText);
            updBannerGrid.Children.Add(updLeft);

            Button updNowBtn = MakeOpenChatButton("อัปเดตเลย", "ดาวน์โหลดและติดตั้งเวอร์ชันใหม่");
            updNowBtn.Margin = new Thickness(8, 0, 0, 0);
            updNowBtn.Click += delegate { RunUpdate(); };
            Grid.SetColumn(updNowBtn, 1);
            updBannerGrid.Children.Add(updNowBtn);
            _updateBanner.Child = updBannerGrid;
            DockPanel.SetDock(_updateBanner, Dock.Top);
            dock.Children.Add(_updateBanner);

            // --- Footer Bar (Antigravity hairline chrome) ---
            Border footerWrap = new Border
            {
                Padding = new Thickness(14, 8, 10, 9),
                BorderBrush = new SolidColorBrush(ColDivider),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Background = MediaBrushes.Transparent
            };
            Grid footer = new Grid();
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _footerCount = new TextBlock
            {
                Text = "0 รายการ",
                Foreground = BrushOf(ColTextMuted),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center
            };
            footer.Children.Add(_footerCount);

            // Compact Pagination Bar (center)
            _pageBar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed
            };
            _prevPageBtn = MakeGhostButton("‹");
            _prevPageBtn.Padding = new Thickness(7, 1.5, 7, 1.5);
            _prevPageBtn.FontSize = 13;
            _prevPageBtn.ToolTip = "หน้าก่อนหน้า";
            _prevPageBtn.Click += delegate
            {
                if (_currentPage > 1)
                {
                    _currentPage--;
                    RenderEventList();
                    if (_eventScrollViewer != null) _eventScrollViewer.ScrollToTop();
                }
            };
            _pageLabel = new TextBlock
            {
                Text = "1 / 1",
                Foreground = BrushOf(ColTextSecondary),
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 4, 0)
            };
            _nextPageBtn = MakeGhostButton("›");
            _nextPageBtn.Padding = new Thickness(7, 1.5, 7, 1.5);
            _nextPageBtn.FontSize = 13;
            _nextPageBtn.ToolTip = "หน้าถัดไป";
            _nextPageBtn.Click += delegate
            {
                if (_currentPage < _totalPages)
                {
                    _currentPage++;
                    RenderEventList();
                    if (_eventScrollViewer != null) _eventScrollViewer.ScrollToTop();
                }
            };
            _pageBar.Children.Add(_prevPageBtn);
            _pageBar.Children.Add(_pageLabel);
            _pageBar.Children.Add(_nextPageBtn);
            Grid.SetColumn(_pageBar, 1);
            footer.Children.Add(_pageBar);

            StackPanel footBtns = new StackPanel { Orientation = Orientation.Horizontal };
            Grid.SetColumn(footBtns, 2);

            Button markReadBtn = MakeGhostButton("อ่านทั้งหมด");
            markReadBtn.Click += delegate
            {
                bool changed = false;
                foreach (NotifyEvent ev in _events)
                {
                    if (!ev.read && MatchesFilter(ev, _activeFilter)) { ev.read = true; changed = true; }
                }
                if (changed)
                {
                    NotifierPaths.SaveEvents(_events);
                    _lastEventsTicks = -1;
                    RenderAll();
                }
            };
            footBtns.Children.Add(markReadBtn);

            Button testBtn = MakeGhostButton("ทดสอบ");
            testBtn.Click += OnTestButtonClick;
            footBtns.Children.Add(testBtn);

            _clearBtn = MakeGhostButton("ล้างทั้งหมด");
            _clearBtn.ToolTip = "ล้างรายการในกลุ่มที่เลือกอยู่";
            _clearBtn.Click += delegate { ClearGroup(_activeFilter); };
            footBtns.Children.Add(_clearBtn);

            footer.Children.Add(footBtns);
            footerWrap.Child = footer;
            DockPanel.SetDock(footerWrap, Dock.Bottom);
            dock.Children.Add(footerWrap);

            // --- Main Body Container ---
            DockPanel bodyDock = new DockPanel { Margin = new Thickness(14, 12, 14, 12), LastChildFill = true };

            // Multi-Task Live Panel (supports viewing multiple concurrent Antigravity jobs at once!)
            _liveCard = new Border
            {
                Background = MediaBrushes.Transparent,
                BorderBrush = MediaBrushes.Transparent,
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(10),
                Margin = new Thickness(0, 0, 0, 8)
            };

            StackPanel liveContainer = new StackPanel();

            Grid liveSectionHead = new Grid { Margin = new Thickness(2, 0, 2, 5) };
            _liveHeaderRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _liveHeaderLabel = new TextBlock
            {
                Text = "งานที่กำลังทำ",
                Foreground = BrushOf(ColTextMuted),
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            _liveHeaderRow.Children.Add(_liveHeaderLabel);
            liveSectionHead.Children.Add(_liveHeaderRow);
            liveContainer.Children.Add(liveSectionHead);

            ScrollViewer liveScroll = new ScrollViewer
            {
                MaxHeight = 260,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new Thickness(0, 0, 3, 0)
            };
            liveScroll.Resources.Add(typeof(ScrollBar), BuildDarkScrollBarStyle());
            _liveTasksList = new StackPanel();
            liveScroll.Content = _liveTasksList;
            liveContainer.Children.Add(liveScroll);

            _liveCard.Child = liveContainer;
            DockPanel.SetDock(_liveCard, Dock.Top);
            bodyDock.Children.Add(_liveCard);

            // Settings Drawer
            _settingsDrawer = BuildSettingsDrawer();
            _settingsDrawer.Visibility = Visibility.Collapsed;
            DockPanel.SetDock(_settingsDrawer, Dock.Top);
            bodyDock.Children.Add(_settingsDrawer);

            // Filter Segmented Strip
            _filterBar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 0, 0, 10)
            };
            DockPanel.SetDock(_filterBar, Dock.Top);
            bodyDock.Children.Add(_filterBar);

            // Scrollable Event List (fills available height so resizing works smoothly)
            _eventScrollViewer = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new Thickness(0, 0, 4, 0)
            };
            _eventScrollViewer.Resources.Add(typeof(ScrollBar), BuildDarkScrollBarStyle());
            _eventList = new StackPanel();
            _eventScrollViewer.Content = _eventList;
            bodyDock.Children.Add(_eventScrollViewer);

            dock.Children.Add(bodyDock);
            outerGrid.Children.Add(dock);

            // Subtle bottom-right resize grip
            _resizeGrip = BuildResizeGrip();
            outerGrid.Children.Add(_resizeGrip);

            // Subtle toast notification banner (shown briefly after clicking Open Chat)
            _toastBanner = new Border
            {
                Background = new SolidColorBrush(MediaColor.FromRgb(32, 34, 42)),
                BorderBrush = new SolidColorBrush(ColWindowBorder),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(10, 5, 10, 5),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 48),
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false
            };
            _toastText = new TextBlock
            {
                Text = "",
                Foreground = new SolidColorBrush(ColTextPrimary),
                FontSize = 11
            };
            _toastBanner.Child = _toastText;
            outerGrid.Children.Add(_toastBanner);

            _expandedPanel.Child = outerGrid;
            UpdateHeaderToggles();
        }

        private Border BuildSettingsDrawer()
        {
            Border b = new Border
            {
                Background = new SolidColorBrush(ColRecessed),
                BorderBrush = new SolidColorBrush(ColWindowBorder),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(11, 8, 11, 9),
                Margin = new Thickness(0, 0, 0, 9)
            };

            DockPanel container = new DockPanel { LastChildFill = true };

            // Sticky header row (stays visible even when scrolled down to Update)
            Grid headerRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel titleStack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            titleStack.Children.Add(new Ellipse
            {
                Width = 6,
                Height = 6,
                Fill = BrushOf(ColDone),
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            titleStack.Children.Add(new TextBlock
            {
                Text = "การตั้งค่า",
                Foreground = new SolidColorBrush(ColTextPrimary),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });
            Border verBadge = new Border
            {
                Background = BrushOf(ColActivePill),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            verBadge.Child = new TextBlock
            {
                Text = "v" + NotifierPaths.AppVersion,
                Foreground = BrushOf(ColTextMuted),
                FontSize = 9.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            titleStack.Children.Add(verBadge);
            headerRow.Children.Add(titleStack);

            StackPanel closeContent = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            closeContent.Children.Add(new TextBlock
            {
                Text = "ปิด",
                Foreground = BrushOf(ColTextSecondary),
                FontSize = 10.5,
                Margin = new Thickness(0, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            closeContent.Children.Add(MakeVectorIcon(GeoClose, ColTextSecondary, 10));

            Button closeSettingsBtn = new Button
            {
                Content = closeContent,
                Background = BrushOf(ColSurface),
                BorderBrush = BrushOf(ColBorder),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(7, 2.5, 6, 2.5),
                Cursor = Cursors.Hand,
                ToolTip = "ปิดการตั้งค่า (Esc)",
                VerticalAlignment = VerticalAlignment.Center
            };
            ControlTemplate closeTpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory closeBd = new FrameworkElementFactory(typeof(Border));
            closeBd.Name = "bd";
            closeBd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            closeBd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
            closeBd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
            closeBd.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            closeBd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));
            FrameworkElementFactory closeCp = new FrameworkElementFactory(typeof(ContentPresenter));
            closeCp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            closeCp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            closeBd.AppendChild(closeCp);
            closeTpl.VisualTree = closeBd;
            Trigger closeHover = new Trigger { Property = Button.IsMouseOverProperty, Value = true };
            closeHover.Setters.Add(new Setter(Border.BackgroundProperty, BrushOf(ColActivePill), "bd"));
            closeHover.Setters.Add(new Setter(Border.BorderBrushProperty, BrushOf(ColWindowBorder), "bd"));
            closeTpl.Triggers.Add(closeHover);
            closeSettingsBtn.Template = closeTpl;
            closeSettingsBtn.Click += delegate { SetSettingsOpen(false); };
            Grid.SetColumn(closeSettingsBtn, 1);
            headerRow.Children.Add(closeSettingsBtn);

            DockPanel.SetDock(headerRow, Dock.Top);
            container.Children.Add(headerRow);

            Border headerSep = new Border
            {
                Height = 1,
                Background = BrushOf(ColDivider),
                Margin = new Thickness(0, 0, 0, 6)
            };
            DockPanel.SetDock(headerSep, Dock.Top);
            container.Children.Add(headerSep);

            StackPanel sp = new StackPanel();

            _chkTopMost = MakeSettingCheck("แสดงทับหน้าต่างอื่นเสมอ (Always on Top)", _settings.alwaysOnTop, delegate(bool v)
            {
                _settings.alwaysOnTop = v;
                Topmost = v;
                UpdateHeaderToggles();
                NotifierPaths.SaveSettings(_settings);
            });
            _chkSound = MakeSettingCheck("เปิดเสียงแจ้งเตือน (เสร็จ / ถาม / Error)", _settings.soundEnabled, delegate(bool v)
            {
                _settings.soundEnabled = v;
                UpdateHeaderToggles();
                NotifierPaths.SaveSettings(_settings);
            });
            _chkAutoLaunch = MakeSettingCheck("เปิด Notigravity อัตโนมัติเมื่อมีแจ้งเตือน", _settings.autoLaunch, delegate(bool v)
            {
                _settings.autoLaunch = v;
                NotifierPaths.SaveSettings(_settings);
            });
            _chkAutoExpand = MakeSettingCheck("ขยายอัตโนมัติเมื่อ Antigravity ถามหรือมี Error", _settings.autoExpandOnAlert, delegate(bool v)
            {
                _settings.autoExpandOnAlert = v;
                NotifierPaths.SaveSettings(_settings);
            });
            _chkAutoExpandOnNotify = MakeSettingCheck("ขยายอัตโนมัติเมื่อหุบอยู่และมีแจ้งเตือนใหม่ (รวมถึงเสร็จสิ้น)", _settings.autoExpandOnNotify, delegate(bool v)
            {
                _settings.autoExpandOnNotify = v;
                NotifierPaths.SaveSettings(_settings);
            });
            _chkSession = MakeSettingCheck("แจ้งเตือนเมื่อเริ่มแชทใหม่ (SessionStart)", _settings.showSessionStart, delegate(bool v)
            {
                _settings.showSessionStart = v;
                NotifierPaths.SaveSettings(_settings);
            });
            _chkToolLog = MakeSettingCheck("บันทึกคำสั่ง run_command ในประวัติด้วย", _settings.logToolCommands, delegate(bool v)
            {
                _settings.logToolCommands = v;
                NotifierPaths.SaveSettings(_settings);
            });
            _chkToolErrors = MakeSettingCheck("บันทึก error ย่อยของ tool (งานยังไปต่อ)", _settings.notifyToolErrors, delegate(bool v)
            {
                _settings.notifyToolErrors = v;
                NotifierPaths.SaveSettings(_settings);
            });
            _chkStartup = MakeSettingCheck("เปิดโปรแกรมพร้อม Windows", IsStartupEnabled(), delegate(bool v)
            {
                SetStartupEnabled(v);
            });

            sp.Children.Add(_chkTopMost);
            sp.Children.Add(_chkSound);
            sp.Children.Add(_chkAutoLaunch);
            sp.Children.Add(_chkAutoExpand);
            sp.Children.Add(_chkAutoExpandOnNotify);
            sp.Children.Add(_chkSession);
            sp.Children.Add(_chkToolLog);
            sp.Children.Add(_chkToolErrors);
            sp.Children.Add(_chkStartup);

            _chkAutoPaste = MakeSettingCheck("วางลงช่องค้นหาอัตโนมัติ (Ctrl+K + Ctrl+V)", _settings.autoPasteSearch, delegate(bool v)
            {
                _settings.autoPasteSearch = v;
                NotifierPaths.SaveSettings(_settings);
            });
            sp.Children.Add(_chkAutoPaste);

            _chkBringToFront = MakeSettingCheck("เด้งขึ้นบนสุดเสมอเมื่อมีแจ้งเตือน", _settings.bringToFrontOnNotify, delegate(bool v)
            {
                _settings.bringToFrontOnNotify = v;
                NotifierPaths.SaveSettings(_settings);
            });
            sp.Children.Add(_chkBringToFront);

            _chkAutoGame = MakeSettingCheck("ไม่เด้งทับตอนเล่นเกม/เต็มจออัตโนมัติ (Game Mode)", _settings.autoDetectGaming, delegate(bool v)
            {
                _settings.autoDetectGaming = v;
                NotifierPaths.SaveSettings(_settings);
            });
            sp.Children.Add(_chkAutoGame);

            _chkDnd = MakeSettingCheck("โหมดห้ามรบกวน (ปิดเด้งและเสียงชั่วคราว)", _settings.manualDoNotDisturb, delegate(bool v)
            {
                _settings.manualDoNotDisturb = v;
                if (_trayDndItem != null) _trayDndItem.Checked = v;
                NotifierPaths.SaveSettings(_settings);
            });
            sp.Children.Add(_chkDnd);

            Grid opRow = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            opRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            opRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            opRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            opRow.Children.Add(new TextBlock
            {
                Text = "ความทึบ",
                Foreground = new SolidColorBrush(ColTextSecondary),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            });

            _sldOpacity = new Slider
            {
                Minimum = 0.72,
                Maximum = 1.0,
                Value = Math.Max(0.72, _settings.opacity),
                SmallChange = 0.04,
                VerticalAlignment = VerticalAlignment.Center
            };
            _lblOpacity = new TextBlock
            {
                Text = ((int)Math.Round(_settings.opacity * 100)).ToString() + "%",
                Foreground = new SolidColorBrush(ColTextSecondary),
                FontSize = 11,
                Width = 34,
                TextAlignment = TextAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            _sldOpacity.ValueChanged += delegate
            {
                double val = Math.Round(_sldOpacity.Value, 2);
                _settings.opacity = val;
                _rootBorder.Background = MakeBgBrush(val);
                _lblOpacity.Text = ((int)Math.Round(val * 100)).ToString() + "%";
                ScheduleSaveSettings();
            };
            Grid.SetColumn(_sldOpacity, 1);
            Grid.SetColumn(_lblOpacity, 2);
            opRow.Children.Add(_sldOpacity);
            opRow.Children.Add(_lblOpacity);
            sp.Children.Add(opRow);

            // Context Window Limit selector
            Grid ctxLimRow = new Grid { Margin = new Thickness(0, 7, 0, 0) };
            ctxLimRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            ctxLimRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            ctxLimRow.Children.Add(new TextBlock
            {
                Text = "เพดาน Context",
                Foreground = new SolidColorBrush(ColTextSecondary),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            });
            _ctxLimitBar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(_ctxLimitBar, 1);
            ctxLimRow.Children.Add(_ctxLimitBar);
            sp.Children.Add(ctxLimRow);
            RenderContextLimitButtons();

            // Default Open Chat action selector
            Grid openRow = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            openRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            openRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            openRow.Children.Add(new TextBlock
            {
                Text = "กดเปิดแชทด้วย",
                Foreground = new SolidColorBrush(ColTextSecondary),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            });
            _openTargetBar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(_openTargetBar, 1);
            openRow.Children.Add(_openTargetBar);
            sp.Children.Add(openRow);
            RenderOpenTargetButtons();

            // Items per page selector
            Grid pageSizeRow = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            pageSizeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            pageSizeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            pageSizeRow.Children.Add(new TextBlock
            {
                Text = "รายการต่อหน้า",
                Foreground = BrushOf(ColTextSecondary),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            });
            _pageSizeBar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(_pageSizeBar, 1);
            pageSizeRow.Children.Add(_pageSizeBar);
            sp.Children.Add(pageSizeRow);
            RenderPageSizeButtons();

            _chkAutoUpdate = MakeSettingCheck("เช็กอัปเดตจาก GitHub อัตโนมัติตอนเปิด", _settings.autoCheckUpdates, delegate(bool v)
            {
                _settings.autoCheckUpdates = v;
                NotifierPaths.SaveSettings(_settings);
            });
            _chkAutoUpdate.Margin = new Thickness(0, 6, 0, 2);
            sp.Children.Add(_chkAutoUpdate);

            // Version + Check/Run Update row
            Grid updRow = new Grid { Margin = new Thickness(0, 4, 0, 0) };
            updRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            updRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _updateStatusText = new TextBlock
            {
                Text = "Notigravity v" + NotifierPaths.AppVersion,
                Foreground = BrushOf(ColTextMuted),
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            updRow.Children.Add(_updateStatusText);

            _checkUpdateBtn = MakeGhostButton("เช็กอัปเดต");
            _checkUpdateBtn.FontSize = 10.5;
            _checkUpdateBtn.Padding = new Thickness(7, 2, 7, 2);
            _checkUpdateBtn.Click += delegate
            {
                if (_updateAvailable) RunUpdate();
                else CheckForUpdatesAsync(true);
            };
            Grid.SetColumn(_checkUpdateBtn, 1);
            updRow.Children.Add(_checkUpdateBtn);
            sp.Children.Add(updRow);

            // Wrap settings inside a dark ScrollViewer so every option (incl. Update) stays reachable at min window height!
            ScrollViewer settingsScroll = new ScrollViewer
            {
                MaxHeight = 250,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new Thickness(0, 0, 4, 0),
                Content = sp
            };
            settingsScroll.Resources.Add(typeof(ScrollBar), BuildDarkScrollBarStyle());
            container.Children.Add(settingsScroll);
            b.Child = container;
            return b;
        }

        private void CheckForUpdatesAsync(bool manual)
        {
            if (_isCheckingUpdate) return;
            _isCheckingUpdate = true;
            if (manual && _updateStatusText != null)
            {
                _updateStatusText.Text = "กำลังเช็กอัปเดต...";
                _updateStatusText.Foreground = BrushOf(ColTextSecondary);
            }

            ThreadPool.QueueUserWorkItem(delegate
            {
                bool found = false;
                string label = "";
                string targetUrl = "https://github.com/" + NotifierPaths.GitHubRepo;
                string errorMsg = "";

                try
                {
                    // Enable TLS 1.2 for GitHub API on .NET Framework 4.x
                    ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;

                    // 1. Check latest GitHub Release tag first
                    string relJson = FetchGitHubJson("https://api.github.com/repos/" + NotifierPaths.GitHubRepo + "/releases/latest");
                    if (!string.IsNullOrEmpty(relJson))
                    {
                        var ser = NotifierPaths.CreateSerializer();
                        var obj = ser.Deserialize<Dictionary<string, object>>(relJson);
                        if (obj != null)
                        {
                            object tagObj, urlObj;
                            string tag = obj.TryGetValue("tag_name", out tagObj) && tagObj != null ? tagObj.ToString().Trim() : "";
                            string html = obj.TryGetValue("html_url", out urlObj) && urlObj != null ? urlObj.ToString().Trim() : "";
                            if (!string.IsNullOrEmpty(html)) targetUrl = html;
                            if (!string.IsNullOrEmpty(tag) && IsNewerVersion(tag, NotifierPaths.AppVersion))
                            {
                                found = true;
                                label = tag.StartsWith("v") ? tag : "v" + tag;
                            }
                        }
                    }

                    // 2. If no newer Release tag, compare latest GitHub main commit SHA against local .git (for git-cloned installs!)
                    if (!found)
                    {
                        string localSha = ReadLocalGitHeadSha();
                        if (!string.IsNullOrEmpty(localSha))
                        {
                            string commitJson = FetchGitHubJson("https://api.github.com/repos/" + NotifierPaths.GitHubRepo + "/commits/main");
                            if (!string.IsNullOrEmpty(commitJson))
                            {
                                var ser = NotifierPaths.CreateSerializer();
                                var cObj = ser.Deserialize<Dictionary<string, object>>(commitJson);
                                object shaObj;
                                string remoteSha = cObj != null && cObj.TryGetValue("sha", out shaObj) && shaObj != null ? shaObj.ToString().Trim() : "";
                                if (!string.IsNullOrEmpty(remoteSha) &&
                                    !remoteSha.StartsWith(localSha, StringComparison.OrdinalIgnoreCase) &&
                                    !localSha.StartsWith(remoteSha, StringComparison.OrdinalIgnoreCase))
                                {
                                    found = true;
                                    label = remoteSha.Length >= 7 ? remoteSha.Substring(0, 7) : remoteSha;
                                    targetUrl = "https://github.com/" + NotifierPaths.GitHubRepo + "/commits/main";
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    errorMsg = ex.Message;
                }

                Dispatcher.BeginInvoke(new Action(delegate
                {
                    _isCheckingUpdate = false;
                    if (found)
                    {
                        _updateAvailable = true;
                        _updateUrl = targetUrl;
                        if (_updateBadgeText != null) _updateBadgeText.Text = "มีอัปเดตใหม่ (" + label + ")";
                        if (_updateBanner != null) _updateBanner.Visibility = Visibility.Visible;
                        if (_updateStatusText != null)
                        {
                            _updateStatusText.Text = "มีอัปเดตใหม่ (" + label + ")";
                            _updateStatusText.Foreground = BrushOf(ColWorking);
                        }
                        if (_checkUpdateBtn != null) _checkUpdateBtn.Content = "อัปเดตเลย";
                    }
                    else if (manual)
                    {
                        if (_updateStatusText != null)
                        {
                            _updateStatusText.Text = string.IsNullOrEmpty(errorMsg)
                                ? "เป็นเวอร์ชันล่าสุดแล้ว (v" + NotifierPaths.AppVersion + ")"
                                : "เช็กอัปเดตไม่ได้ (ตรวจสอบเน็ต)";
                            _updateStatusText.Foreground = BrushOf(string.IsNullOrEmpty(errorMsg) ? ColDone : ColAsk);
                        }
                    }
                }));
            });
        }

        private static string FetchGitHubJson(string url)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.UserAgent = "Notigravity/" + NotifierPaths.AppVersion;
                req.Accept = "application/vnd.github+json";
                req.Timeout = 4000;
                req.ReadWriteTimeout = 4000;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream s = resp.GetResponseStream())
                using (StreamReader sr = new StreamReader(s, new System.Text.UTF8Encoding(false)))
                {
                    return sr.ReadToEnd();
                }
            }
            catch (WebException wex)
            {
                HttpWebResponse hr = wex.Response as HttpWebResponse;
                if (hr != null && hr.StatusCode == HttpStatusCode.NotFound) return "";
                throw;
            }
        }

        private static string ReadLocalGitHeadSha()
        {
            try
            {
                string root = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".."));
                string headPath = System.IO.Path.Combine(root, ".git", "HEAD");
                if (!File.Exists(headPath)) return "";
                string head = File.ReadAllText(headPath).Trim();
                if (head.StartsWith("ref:", StringComparison.OrdinalIgnoreCase))
                {
                    string rel = head.Substring(4).Trim().Replace('/', '\\');
                    string refPath = System.IO.Path.Combine(root, ".git", rel);
                    if (File.Exists(refPath)) return File.ReadAllText(refPath).Trim();
                    return "";
                }
                return head;
            }
            catch { return ""; }
        }

        private static bool IsNewerVersion(string remoteTag, string currentVersion)
        {
            try
            {
                string rClean = remoteTag.TrimStart('v', 'V').Split('-')[0];
                string cClean = currentVersion.TrimStart('v', 'V').Split('-')[0];
                Version rv = new Version(rClean);
                Version cv = new Version(cClean);
                return rv.CompareTo(cv) > 0;
            }
            catch { return false; }
        }

        private void RunUpdate()
        {
            try
            {
                string root = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".."));
                string updateScript = System.IO.Path.Combine(root, "update.ps1");
                string gitDir = System.IO.Path.Combine(root, ".git");
                if (File.Exists(updateScript) && Directory.Exists(gitDir))
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = "powershell.exe",
                        Arguments = "-ExecutionPolicy Bypass -File \"" + updateScript + "\"",
                        WorkingDirectory = root,
                        UseShellExecute = true
                    });
                    ShowToast("กำลังอัปเดตและรีสตาร์ท Notigravity...");
                }
                else
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = _updateUrl,
                        UseShellExecute = true
                    });
                }
            }
            catch (Exception ex)
            {
                NotifierPaths.LogError("RunUpdate", ex);
                ShowToast("เปิดหน้าอัปเดตไม่สำเร็จ");
            }
        }

        private void RenderPageSizeButtons()
        {
            if (_pageSizeBar == null) return;
            _pageSizeBar.Children.Clear();
            int[] sizes = new int[] { 10, 20, 50 };
            for (int i = 0; i < sizes.Length; i++)
            {
                int sz = sizes[i];
                bool active = _settings.itemsPerPage == sz;
                Border pill = new Border
                {
                    Margin = new Thickness(4, 0, 0, 0),
                    Padding = new Thickness(8, 2, 8, 2),
                    CornerRadius = new CornerRadius(5),
                    Cursor = Cursors.Hand,
                    Background = BrushOf(active ? ColActivePill : ColSurface),
                    BorderBrush = BrushOf(active ? ColWindowBorder : ColBorder),
                    BorderThickness = new Thickness(1)
                };
                pill.Child = new TextBlock
                {
                    Text = sz.ToString(),
                    FontSize = 10,
                    FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = BrushOf(active ? ColTextPrimary : ColTextMuted)
                };
                int captured = sz;
                pill.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs args)
                {
                    args.Handled = true;
                    _settings.itemsPerPage = captured;
                    _currentPage = 1;
                    NotifierPaths.SaveSettings(_settings);
                    RenderPageSizeButtons();
                    RenderEventList();
                };
                _pageSizeBar.Children.Add(pill);
            }
        }

        private void RenderOpenTargetButtons()
        {
            if (_openTargetBar == null) return;
            _openTargetBar.Children.Clear();
            string[][] opts = new string[][]
            {
                new string[] { "app", "แอป Antigravity" },
                new string[] { "cli", "CLI (--conversation)" }
            };
            foreach (string[] o in opts)
            {
                string key = o[0];
                string label = o[1];
                bool active = _settings.openTarget == key;
                Border pill = new Border
                {
                    Margin = new Thickness(4, 0, 0, 0),
                    Padding = new Thickness(8, 2, 8, 2),
                    CornerRadius = new CornerRadius(5),
                    Cursor = Cursors.Hand,
                    Background = new SolidColorBrush(active ? ColActivePill : ColSurface),
                    BorderBrush = new SolidColorBrush(active ? ColWindowBorder : ColBorder),
                    BorderThickness = new Thickness(1)
                };
                pill.Child = new TextBlock
                {
                    Text = label,
                    FontSize = 10,
                    FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = new SolidColorBrush(active ? ColTextPrimary : ColTextMuted)
                };
                string captured = key;
                pill.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs args)
                {
                    args.Handled = true;
                    _settings.openTarget = captured;
                    NotifierPaths.SaveSettings(_settings);
                    RenderOpenTargetButtons();
                };
                _openTargetBar.Children.Add(pill);
            }
        }

        private void RenderContextLimitButtons()
        {
            if (_ctxLimitBar == null) return;
            _ctxLimitBar.Children.Clear();
            long[] values = new long[] { 200000, 262144, 524288, 1048576 };
            string[] labels = new string[] { "200k", "256k", "512k", "1M" };

            for (int i = 0; i < values.Length; i++)
            {
                long val = values[i];
                bool active = _settings.contextLimitTokens == val;
                Border pill = new Border
                {
                    Margin = new Thickness(4, 0, 0, 0),
                    Padding = new Thickness(7, 2, 7, 2),
                    CornerRadius = new CornerRadius(5),
                    Cursor = Cursors.Hand,
                    Background = new SolidColorBrush(active ? ColActivePill : ColSurface),
                    BorderBrush = new SolidColorBrush(active ? ColWindowBorder : ColBorder),
                    BorderThickness = new Thickness(1)
                };
                pill.Child = new TextBlock
                {
                    Text = labels[i],
                    FontSize = 10,
                    FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = new SolidColorBrush(active ? ColTextPrimary : ColTextMuted)
                };
                long captured = val;
                pill.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs args)
                {
                    args.Handled = true;
                    _settings.contextLimitTokens = captured;
                    NotifierPaths.SaveSettings(_settings);
                    RenderContextLimitButtons();
                    RenderAll();
                };
                _ctxLimitBar.Children.Add(pill);
            }
        }

        private CheckBox MakeSettingCheck(string label, bool initial, Action<bool> onChanged)
        {
            CheckBox cb = new CheckBox
            {
                Content = new TextBlock
                {
                    Text = label,
                    Foreground = new SolidColorBrush(ColTextSecondary),
                    FontSize = 11
                },
                IsChecked = initial,
                Margin = new Thickness(0, 2.5, 0, 2.5),
                Cursor = Cursors.Hand
            };
            cb.Checked += delegate { onChanged(true); };
            cb.Unchecked += delegate { onChanged(false); };
            return cb;
        }

        private void BuildMiniPill()
        {
            _miniPill = new Border
            {
                Background = MediaBrushes.Transparent, // Required in WPF so empty padding area is hit-testable!
                Padding = new Thickness(12, 8, 8, 8),
                Cursor = Cursors.SizeAll,
                Visibility = Visibility.Collapsed
            };
            _miniPill.MouseLeftButtonDown += OnDragStart;

            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Background = MediaBrushes.Transparent };

            if (_markWpf != null)
            {
                System.Windows.Controls.Image miniLogo = new System.Windows.Controls.Image
                {
                    Source = _markWpf,
                    Width = 16,
                    Height = 16,
                    Margin = new Thickness(0, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                RenderOptions.SetBitmapScalingMode(miniLogo, BitmapScalingMode.HighQuality);
                row.Children.Add(miniLogo);
            }

            _miniDot = new Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = new SolidColorBrush(ColIdle),
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            row.Children.Add(_miniDot);

            _miniStatus = new TextBlock
            {
                Text = "Notigravity · พร้อมทำงาน",
                Foreground = new SolidColorBrush(ColTextPrimary),
                FontSize = 12,
                FontWeight = FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = 185,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            row.Children.Add(_miniStatus);

            _miniUnreadBadge = new Border
            {
                Margin = new Thickness(8, 0, 0, 0),
                Padding = new Thickness(5.5, 1, 5.5, 1),
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(ColActivePill),
                BorderBrush = new SolidColorBrush(ColBorder),
                BorderThickness = new Thickness(1),
                Visibility = Visibility.Collapsed,
                VerticalAlignment = VerticalAlignment.Center
            };
            _miniUnreadText = new TextBlock
            {
                Text = "0",
                Foreground = new SolidColorBrush(ColTextPrimary),
                FontSize = 10,
                FontWeight = FontWeights.SemiBold
            };
            _miniUnreadBadge.Child = _miniUnreadText;
            row.Children.Add(_miniUnreadBadge);

            Button expandBtn = MakeIconButton(MakeVectorIcon(GeoExpand, ColIcon, 12), "ขยายหน้าต่าง");
            expandBtn.Margin = new Thickness(6, 0, 0, 0);
            expandBtn.Click += delegate
            {
                _settings.collapsed = false;
                NotifierPaths.SaveSettings(_settings);
                TransitionMode(false);
            };
            row.Children.Add(expandBtn);

            _miniPill.Child = row;
        }

        private Rect GetCurrentMonitorWorkArea()
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    WinForms.Screen scr = WinForms.Screen.FromHandle(hwnd);
                    System.Drawing.Rectangle wa = scr.WorkingArea;
                    PresentationSource src = PresentationSource.FromVisual(this);
                    if (src != null && src.CompositionTarget != null)
                    {
                        System.Windows.Media.Matrix m = src.CompositionTarget.TransformFromDevice;
                        System.Windows.Point tl = m.Transform(new System.Windows.Point(wa.Left, wa.Top));
                        System.Windows.Point br = m.Transform(new System.Windows.Point(wa.Right, wa.Bottom));
                        return new Rect(tl, br);
                    }
                    return new Rect(wa.Left, wa.Top, wa.Width, wa.Height);
                }
            }
            catch { }
            return SystemParameters.WorkArea;
        }

        private void SetMaximized(bool maximize)
        {
            if (maximize == _isMaximized) return;

            if (maximize)
            {
                if (_settings.collapsed)
                {
                    _settings.collapsed = false;
                    NotifierPaths.SaveSettings(_settings);
                    ApplyMode();
                }

                _restoreLeft = Left;
                _restoreTop = Top;
                _restoreWidth = _expandedPanel.Width > 0 ? _expandedPanel.Width : _settings.windowWidth;
                _restoreHeight = _expandedPanel.Height > 0 ? _expandedPanel.Height : _settings.windowHeight;
                _isMaximized = true;

                Rect work = GetCurrentMonitorWorkArea();
                _hostGrid.Margin = new Thickness(0);
                _shadowLayer.Visibility = Visibility.Collapsed;
                _rootBorder.CornerRadius = new CornerRadius(0);
                _rootBorder.BorderThickness = new Thickness(1);
                if (_resizeGrip != null) _resizeGrip.Visibility = Visibility.Collapsed;
                if (_headerWrap != null) _headerWrap.Cursor = Cursors.Arrow;

                _expandedPanel.Width = Math.Max(380, work.Width - 2);
                _expandedPanel.Height = Math.Max(440, work.Height - 2);
                Left = work.Left;
                Top = work.Top;
            }
            else
            {
                _isMaximized = false;
                _hostGrid.Margin = new Thickness(12);
                _shadowLayer.Visibility = Visibility.Visible;
                _shadowLayer.CornerRadius = new CornerRadius(12);
                _rootBorder.CornerRadius = new CornerRadius(12);
                _rootBorder.BorderThickness = new Thickness(1.2);
                if (_resizeGrip != null) _resizeGrip.Visibility = Visibility.Visible;
                if (_headerWrap != null) _headerWrap.Cursor = Cursors.SizeAll;

                double rw = _restoreWidth >= 380 ? _restoreWidth : _settings.windowWidth;
                double rh = _restoreHeight >= 440 ? _restoreHeight : _settings.windowHeight;
                _expandedPanel.Width = rw;
                _expandedPanel.Height = rh;
                Left = _restoreLeft;
                Top = _restoreTop;
            }

            UpdateHeaderToggles();
        }

        private void ApplyMode()
        {
            if (_settings.collapsed)
            {
                _isMaximized = false;
                _hostGrid.Margin = new Thickness(12);
                _shadowLayer.Visibility = Visibility.Visible;
                _expandedPanel.Visibility = Visibility.Collapsed;
                _miniPill.Visibility = Visibility.Visible;
                _miniPill.Opacity = 1.0;
                _rootBorder.Width = Double.NaN;
                _rootBorder.Height = Double.NaN;
                _shadowLayer.Width = Double.NaN;
                _shadowLayer.Height = Double.NaN;
                _rootBorder.HorizontalAlignment = HorizontalAlignment.Stretch;
                _rootBorder.VerticalAlignment = VerticalAlignment.Stretch;
                _shadowLayer.HorizontalAlignment = HorizontalAlignment.Stretch;
                _shadowLayer.VerticalAlignment = VerticalAlignment.Stretch;
                _rootBorder.CornerRadius = new CornerRadius(20);
                _rootBorder.BorderThickness = new Thickness(1.5);
                if (_shadowLayer != null) _shadowLayer.CornerRadius = new CornerRadius(20);
            }
            else
            {
                _expandedPanel.Visibility = Visibility.Visible;
                _expandedPanel.Opacity = 1.0;
                _expandSlide.Y = 0;
                _miniPill.Visibility = Visibility.Collapsed;
                _rootBorder.Width = Double.NaN;
                _rootBorder.Height = Double.NaN;
                _shadowLayer.Width = Double.NaN;
                _shadowLayer.Height = Double.NaN;
                _rootBorder.HorizontalAlignment = HorizontalAlignment.Stretch;
                _rootBorder.VerticalAlignment = VerticalAlignment.Stretch;
                _shadowLayer.HorizontalAlignment = HorizontalAlignment.Stretch;
                _shadowLayer.VerticalAlignment = VerticalAlignment.Stretch;
                if (_isMaximized)
                {
                    _hostGrid.Margin = new Thickness(0);
                    _shadowLayer.Visibility = Visibility.Collapsed;
                    _rootBorder.CornerRadius = new CornerRadius(0);
                    _rootBorder.BorderThickness = new Thickness(1);
                    if (_resizeGrip != null) _resizeGrip.Visibility = Visibility.Collapsed;
                    if (_headerWrap != null) _headerWrap.Cursor = Cursors.Arrow;
                }
                else
                {
                    _hostGrid.Margin = new Thickness(12);
                    _shadowLayer.Visibility = Visibility.Visible;
                    _rootBorder.CornerRadius = new CornerRadius(12);
                    _rootBorder.BorderThickness = new Thickness(1.2);
                    if (_shadowLayer != null) _shadowLayer.CornerRadius = new CornerRadius(12);
                    if (_resizeGrip != null) _resizeGrip.Visibility = Visibility.Visible;
                    if (_headerWrap != null) _headerWrap.Cursor = Cursors.SizeAll;
                }
            }
            UpdateHeaderToggles();
        }

        private void RestoreMaximizedFromCollapse()
        {
            _wasMaximizedBeforeCollapse = false;
            _settings.collapsed = false;
            _isMaximized = true;
            Rect work = GetCurrentMonitorWorkArea();
            _expandedPanel.Width = Math.Max(380, work.Width - 2);
            _expandedPanel.Height = Math.Max(440, work.Height - 2);
            Left = work.Left;
            Top = work.Top;
            ApplyMode();
        }

        private void TransitionMode(bool collapse)
        {
            if (_isAnimatingMode || !IsVisible)
            {
                if (!collapse && _wasMaximizedBeforeCollapse)
                {
                    RestoreMaximizedFromCollapse();
                    return;
                }
                ApplyMode();
                return;
            }

            if (!collapse && _wasMaximizedBeforeCollapse)
            {
                RestoreMaximizedFromCollapse();
                return;
            }

            _isAnimatingMode = true;
            Rect work = GetCurrentMonitorWorkArea();
            double expW = _settings.windowWidth;
            double expH = _settings.windowHeight;

            // Measure mini-pill natural size accurately even while _miniPill is Collapsed
            // (WPF returns DesiredSize = 0,0 when Measure is called directly on a Collapsed element!)
            double pillW = 220.0;
            double pillH = 40.0;
            UIElement pillChild = _miniPill.Child;
            if (pillChild != null)
            {
                pillChild.Measure(new System.Windows.Size(Double.PositiveInfinity, Double.PositiveInfinity));
                double padX = _miniPill.Padding.Left + _miniPill.Padding.Right + 3.0; // BorderThickness 1.5 * 2
                double padY = _miniPill.Padding.Top + _miniPill.Padding.Bottom + 3.0;
                pillW = Math.Max(120.0, pillChild.DesiredSize.Width + padX);
                pillH = Math.Max(34.0, pillChild.DesiredSize.Height + padY);
            }

            bool anchorRight = (Left + ActualWidth * 0.5) > (work.Left + work.Width * 0.5);
            HorizontalAlignment hAlign = anchorRight ? HorizontalAlignment.Right : HorizontalAlignment.Left;

            if (!collapse)
            {
                // EXPAND: smoothly unfold from pill (pillW x pillH) -> full window (expW x expH)
                double curLeft = Left;
                double curTop = Top;
                double curW = _rootBorder.ActualWidth > 20 ? _rootBorder.ActualWidth : pillW;
                double curH = _rootBorder.ActualHeight > 20 ? _rootBorder.ActualHeight : pillH;
                double anchorRightEdge = curLeft + curW;
                double expBorderW = expW + 2.4; // BorderThickness 1.2 * 2
                double expBorderH = expH + 2.4;

                double targetLeft = anchorRight ? (anchorRightEdge - expBorderW) : curLeft;
                double targetTop = curTop;
                if (targetLeft < work.Left + 4) targetLeft = work.Left + 4;
                if (targetLeft + expBorderW + 24 > work.Right) targetLeft = work.Right - expBorderW - 24;
                if (targetTop + expBorderH + 24 > work.Bottom) targetTop = Math.Max(work.Top + 4, work.Bottom - expBorderH - 24);

                // Size transparent host once — zero DWM window resize jitter!
                _hostGrid.Width = expBorderW;
                _hostGrid.Height = expBorderH;
                Left = targetLeft;
                Top = targetTop;

                _rootBorder.HorizontalAlignment = hAlign;
                _rootBorder.VerticalAlignment = VerticalAlignment.Top;
                _shadowLayer.HorizontalAlignment = hAlign;
                _shadowLayer.VerticalAlignment = VerticalAlignment.Top;
                _rootBorder.Width = curW;
                _rootBorder.Height = curH;
                _shadowLayer.Width = curW;
                _shadowLayer.Height = curH;
                _rootBorder.CornerRadius = new CornerRadius(14);
                _rootBorder.BorderThickness = new Thickness(1.2);
                _shadowLayer.CornerRadius = new CornerRadius(14);

                _miniPill.Visibility = Visibility.Collapsed;
                _expandedPanel.Visibility = Visibility.Visible;
                _expandedPanel.Opacity = 0.0;
                _expandSlide.Y = -10.0;

                CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                TimeSpan dur = TimeSpan.FromMilliseconds(260);

                DoubleAnimation wAnim = new DoubleAnimation(curW, expBorderW, dur) { EasingFunction = ease };
                DoubleAnimation hAnim = new DoubleAnimation(curH, expBorderH, dur) { EasingFunction = ease };
                DoubleAnimation fadeAnim = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(200))
                {
                    BeginTime = TimeSpan.FromMilliseconds(55),
                    EasingFunction = ease
                };
                DoubleAnimation slideAnim = new DoubleAnimation(-10.0, 0.0, TimeSpan.FromMilliseconds(240))
                {
                    EasingFunction = ease
                };

                hAnim.Completed += delegate
                {
                    _rootBorder.BeginAnimation(FrameworkElement.WidthProperty, null);
                    _rootBorder.BeginAnimation(FrameworkElement.HeightProperty, null);
                    _shadowLayer.BeginAnimation(FrameworkElement.WidthProperty, null);
                    _shadowLayer.BeginAnimation(FrameworkElement.HeightProperty, null);
                    _expandedPanel.BeginAnimation(UIElement.OpacityProperty, null);
                    _expandSlide.BeginAnimation(TranslateTransform.YProperty, null);
                    _hostGrid.Width = Double.NaN;
                    _hostGrid.Height = Double.NaN;
                    ApplyMode();
                    _isAnimatingMode = false;
                    _settings.windowLeft = Left;
                    _settings.windowTop = Top;
                    _settings.hasPosition = true;
                    ScheduleSaveSettings();
                };

                _rootBorder.BeginAnimation(FrameworkElement.WidthProperty, wAnim);
                _rootBorder.BeginAnimation(FrameworkElement.HeightProperty, hAnim);
                _shadowLayer.BeginAnimation(FrameworkElement.WidthProperty, wAnim);
                _shadowLayer.BeginAnimation(FrameworkElement.HeightProperty, hAnim);
                _expandedPanel.BeginAnimation(UIElement.OpacityProperty, fadeAnim);
                _expandSlide.BeginAnimation(TranslateTransform.YProperty, slideAnim);
            }
            else
            {
                // COLLAPSE: smoothly tuck full window -> mini pill
                double curW = _rootBorder.ActualWidth > 20 ? _rootBorder.ActualWidth : expW;
                double curH = _rootBorder.ActualHeight > 20 ? _rootBorder.ActualHeight : expH;
                double curLeft = Left;
                double curTop = Top;

                _hostGrid.Width = curW;
                _hostGrid.Height = curH;
                _rootBorder.HorizontalAlignment = hAlign;
                _rootBorder.VerticalAlignment = VerticalAlignment.Top;
                _shadowLayer.HorizontalAlignment = hAlign;
                _shadowLayer.VerticalAlignment = VerticalAlignment.Top;
                _rootBorder.Width = curW;
                _rootBorder.Height = curH;
                _shadowLayer.Width = curW;
                _shadowLayer.Height = curH;

                CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
                TimeSpan dur = TimeSpan.FromMilliseconds(210);

                DoubleAnimation wAnim = new DoubleAnimation(curW, pillW, dur) { EasingFunction = ease };
                DoubleAnimation hAnim = new DoubleAnimation(curH, pillH, dur) { EasingFunction = ease };
                DoubleAnimation fadeAnim = new DoubleAnimation(1.0, 0.0, TimeSpan.FromMilliseconds(110));
                DoubleAnimation slideAnim = new DoubleAnimation(0.0, -8.0, TimeSpan.FromMilliseconds(170)) { EasingFunction = ease };

                hAnim.Completed += delegate
                {
                    _rootBorder.BeginAnimation(FrameworkElement.WidthProperty, null);
                    _rootBorder.BeginAnimation(FrameworkElement.HeightProperty, null);
                    _shadowLayer.BeginAnimation(FrameworkElement.WidthProperty, null);
                    _shadowLayer.BeginAnimation(FrameworkElement.HeightProperty, null);
                    _expandedPanel.BeginAnimation(UIElement.OpacityProperty, null);
                    _expandSlide.BeginAnimation(TranslateTransform.YProperty, null);

                    double anchorRightEdge = curLeft + curW;
                    _hostGrid.Width = Double.NaN;
                    _hostGrid.Height = Double.NaN;
                    ApplyMode();
                    UpdateLayout();
                    double exactPillW = _rootBorder.ActualWidth > 20 ? _rootBorder.ActualWidth : pillW;
                    double newLeft = anchorRight ? (anchorRightEdge - exactPillW) : curLeft;
                    _miniPill.Opacity = 0.0;
                    Left = newLeft;
                    Top = curTop;
                    _miniPill.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(120)));

                    _isAnimatingMode = false;
                    _settings.windowLeft = Left;
                    _settings.windowTop = Top;
                    _settings.hasPosition = true;
                    ScheduleSaveSettings();
                };

                _rootBorder.BeginAnimation(FrameworkElement.WidthProperty, wAnim);
                _rootBorder.BeginAnimation(FrameworkElement.HeightProperty, hAnim);
                _shadowLayer.BeginAnimation(FrameworkElement.WidthProperty, wAnim);
                _shadowLayer.BeginAnimation(FrameworkElement.HeightProperty, hAnim);
                _expandedPanel.BeginAnimation(UIElement.OpacityProperty, fadeAnim);
                _expandSlide.BeginAnimation(TranslateTransform.YProperty, slideAnim);
            }
        }

        private void ApplyPosition()
        {
            Rect work = SystemParameters.WorkArea;
            double virtualLeft = SystemParameters.VirtualScreenLeft;
            double virtualTop = SystemParameters.VirtualScreenTop;
            double virtualRight = virtualLeft + SystemParameters.VirtualScreenWidth;
            double virtualBottom = virtualTop + SystemParameters.VirtualScreenHeight;
            double totalW = _settings.windowWidth + 26;
            if (_settings.hasPosition)
            {
                double x = _settings.windowLeft;
                double y = _settings.windowTop;
                // Validate against the whole virtual desktop, not only the primary monitor:
                // a widget saved on a secondary monitor must stay there across restarts.
                if (x < virtualLeft - 80 || x > virtualRight - 100) x = work.Right - totalW - 18;
                if (y < virtualTop - 20 || y > virtualBottom - 80) y = work.Top + 28;
                Left = x;
                Top = y;
            }
            else
            {
                Left = work.Right - totalW - 18;
                Top = work.Top + 28;
            }
        }

        private Thumb BuildResizeGrip()
        {
            ControlTemplate tpl = new ControlTemplate(typeof(Thumb));
            FrameworkElementFactory g = new FrameworkElementFactory(typeof(Grid));
            g.SetValue(Grid.BackgroundProperty, MediaBrushes.Transparent);
            FrameworkElementFactory p = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));
            p.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M11,4 L4,11 M11,8 L8,11"));
            p.SetValue(System.Windows.Shapes.Path.StrokeProperty, new SolidColorBrush(ColTextMuted));
            p.SetValue(System.Windows.Shapes.Path.StrokeThicknessProperty, 1.3);
            p.SetValue(System.Windows.Shapes.Path.OpacityProperty, 0.55);
            g.AppendChild(p);
            tpl.VisualTree = g;

            Thumb t = new Thumb
            {
                Width = 14,
                Height = 14,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 2, 2),
                Cursor = Cursors.SizeNWSE,
                ToolTip = "ลากเพื่อปรับขนาดหน้าต่าง",
                Template = tpl
            };
            t.DragDelta += delegate(object s, DragDeltaEventArgs e)
            {
                Rect work = GetCurrentMonitorWorkArea();
                double maxW = Math.Max(480, work.Width - 40);
                double maxH = Math.Max(680, work.Height - 40);
                double newW = Math.Max(380, Math.Min(maxW, _expandedPanel.Width + e.HorizontalChange));
                double newH = Math.Max(440, Math.Min(maxH, _expandedPanel.Height + e.VerticalChange));
                _expandedPanel.Width = newW;
                _expandedPanel.Height = newH;
                _settings.windowWidth = Math.Round(newW);
                _settings.windowHeight = Math.Round(newH);
            };
            t.DragCompleted += delegate
            {
                NotifierPaths.SaveSettings(_settings);
            };
            return t;
        }

        private void OnDragStart(object sender, MouseButtonEventArgs e)
        {
            if (e.Handled) return;
            if (e.OriginalSource is DependencyObject)
            {
                DependencyObject cur = e.OriginalSource as DependencyObject;
                while (cur != null)
                {
                    if (cur is Button || cur is CheckBox || cur is Slider || cur is Thumb || cur is ScrollBar) return;
                    cur = VisualTreeHelper.GetParent(cur);
                }
            }
            if (sender == _headerWrap && e.ClickCount == 2 && !_settings.collapsed)
            {
                e.Handled = true;
                SetMaximized(!_isMaximized);
                return;
            }
            if (_isMaximized) return;
            try
            {
                e.Handled = true;
                DragMove();
            }
            catch { }
        }

        private void OnWindowLocationChanged(object sender, EventArgs e)
        {
            if (!IsLoaded || _isAnimatingMode || _isMaximized) return;
            _settings.windowLeft = Left;
            _settings.windowTop = Top;
            _settings.hasPosition = true;
            ScheduleSaveSettings();
        }

        private void UpdateHeaderToggles()
        {
            _pinPath.Stroke = BrushOf(_settings.alwaysOnTop ? ColTextPrimary : ColTextMuted);
            _pinBtn.Background = _settings.alwaysOnTop ? BrushOf(ColActivePill) : MediaBrushes.Transparent;
            _soundPath.Data = GetGeo(_settings.soundEnabled ? GeoBell : GeoBellOff);
            _soundPath.Stroke = BrushOf(_settings.soundEnabled ? ColIcon : ColTextMuted);
            if (_gearBtn != null && _gearPath != null)
            {
                _gearPath.Stroke = BrushOf(_settingsOpen ? ColTextPrimary : ColIcon);
                _gearBtn.Background = _settingsOpen ? BrushOf(ColActivePill) : MediaBrushes.Transparent;
                _gearBtn.ToolTip = _settingsOpen ? "ปิดการตั้งค่า (Esc)" : "ตั้งค่า";
            }
            if (_maxBtn != null && _maxPath != null)
            {
                _maxPath.Data = GetGeo(_isMaximized ? GeoRestore : GeoMaximize);
                _maxPath.Stroke = BrushOf(_isMaximized ? ColTextPrimary : ColIcon);
                _maxBtn.ToolTip = _isMaximized ? "คืนขนาดเดิม" : "เปิดเต็มจอ";
            }
        }

        private void StartWakeListener()
        {
            bool createdNew;
            _wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, NotifierPaths.WakeEventName, out createdNew);
            _wakeReg = ThreadPool.RegisterWaitForSingleObject(_wakeEvent, delegate
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    ReloadData(true, false);
                }));
            }, null, Timeout.Infinite, false);
        }

        private void OnTickRefresh()
        {
            bool changed = ReloadData(true, false);
            if (!changed)
            {
                // Update ONLY relative timestamps in-place — ZERO visual tree rebuild!
                for (int i = 0; i < _taskTimeLabels.Count; i++)
                {
                    _taskTimeLabels[i].Key.Text = RelativeTime(_taskTimeLabels[i].Value);
                }
                for (int i = 0; i < _timeLabels.Count; i++)
                {
                    _timeLabels[i].Key.Text = RelativeTime(_timeLabels[i].Value);
                }
            }
        }

        private bool ReloadData(bool notifyNew, bool force)
        {
            long stTicks = 0, stLen = 0, tkTicks = 0, tkLen = 0, evTicks = 0, evLen = 0;
            try
            {
                if (File.Exists(NotifierPaths.StateFile))
                {
                    FileInfo fi = new FileInfo(NotifierPaths.StateFile);
                    stTicks = fi.LastWriteTimeUtc.Ticks;
                    stLen = fi.Length;
                }
                if (File.Exists(NotifierPaths.TasksFile))
                {
                    FileInfo fi = new FileInfo(NotifierPaths.TasksFile);
                    tkTicks = fi.LastWriteTimeUtc.Ticks;
                    tkLen = fi.Length;
                }
                if (File.Exists(NotifierPaths.EventsFile))
                {
                    FileInfo fi = new FileInfo(NotifierPaths.EventsFile);
                    evTicks = fi.LastWriteTimeUtc.Ticks;
                    evLen = fi.Length;
                }
            }
            catch { }

            bool stateDirty = force || stTicks != _lastStateTicks || stLen != _lastStateLen;
            bool tasksDirty = force || tkTicks != _lastTasksTicks || tkLen != _lastTasksLen;
            bool eventsDirty = force || evTicks != _lastEventsTicks || evLen != _lastEventsLen;
            if (!stateDirty && !tasksDirty && !eventsDirty) return false;

            _lastStateTicks = stTicks;
            _lastStateLen = stLen;
            _lastTasksTicks = tkTicks;
            _lastTasksLen = tkLen;
            _lastEventsTicks = evTicks;
            _lastEventsLen = evLen;

            if (stateDirty) _state = NotifierPaths.LoadState();
            if (tasksDirty) _tasks = NotifierPaths.LoadTasks();
            if (eventsDirty) _events = NotifierPaths.LoadEvents();

            // Fallback: only add state.json if it is actively working or waiting
            if (_tasks.Count == 0 && _state != null && !string.IsNullOrEmpty(_state.conversationId) &&
                (_state.status == "working" || _state.status == "waiting"))
            {
                _tasks.Add(_state);
            }

            NotifyEvent newest = _events.Count > 0 ? _events[_events.Count - 1] : null;
            bool isNew = eventsDirty && newest != null && newest.id != _lastSeenEventId;
            if (eventsDirty) _lastSeenEventId = newest != null ? newest.id : "";

            if (eventsDirty)
            {
                RenderAll();
            }
            else
            {
                RenderLiveState();
                UpdateTrayIconVisual();
            }

            if (notifyNew && isNew && newest != null)
            {
                bool isAlert = newest.kind == "ask" || newest.kind == "error" || newest.kind == "warning";
                bool isDone = newest.kind == "done";
                bool isVisibleNotify = isAlert || isDone || newest.kind == "session" || newest.kind == "canceled";

                bool suppress = ShouldSuppressForGamingOrDnd();

                if (!suppress)
                {
                    if (_settings.soundEnabled && (isAlert || isDone))
                    {
                        ChimePlayer.Play(newest.kind);
                    }

                    bool shouldAutoExpand =
                        (_settings.autoExpandOnAlert && isAlert) ||
                        (_settings.autoExpandOnNotify && isVisibleNotify);

                    if (shouldAutoExpand && _settings.collapsed)
                    {
                        _settings.collapsed = false;
                        NotifierPaths.SaveSettings(_settings);
                        TransitionMode(false);
                    }

                    if (_settings.bringToFrontOnNotify && isVisibleNotify)
                    {
                        BringToFrontNoActivate();
                    }
                    else if (shouldAutoExpand)
                    {
                        BringToFrontNoActivate();
                    }
                }

                FlashCard(ColorForKind(newest.kind));
            }
            return true;
        }

        private bool ShouldSuppressForGamingOrDnd()
        {
            if (_settings.manualDoNotDisturb) return true;
            if (_settings.autoDetectGaming && IsUserGamingOrFullscreen()) return true;
            return false;
        }

        private void BringToFrontNoActivate()
        {
            try
            {
                if (!IsVisible)
                {
                    Show();
                }
                if (WindowState == WindowState.Minimized)
                {
                    WindowState = WindowState.Normal;
                }

                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return;

                // Show & raise above every window WITHOUT stealing keyboard focus while typing
                SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
                if (!_settings.alwaysOnTop)
                {
                    // Drop persistent pin while remaining right in front of normal windows
                    SetWindowPos(hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                }
            }
            catch (Exception ex)
            {
                NotifierPaths.LogError("BringToFront", ex);
            }
        }

        private bool IsUserGamingOrFullscreen()
        {
            // 1. Official Windows notification state API (same signal Windows Focus Assist / DND uses)
            try
            {
                int quns;
                if (SHQueryUserNotificationState(out quns) == 0)
                {
                    // 2 = QUNS_BUSY (fullscreen app), 3 = QUNS_RUNNING_D3D_FULL_SCREEN (game), 4 = QUNS_PRESENTATION_MODE
                    if (quns == 2 || quns == 3 || quns == 4)
                    {
                        return true;
                    }
                }
            }
            catch { }

            // 2. Borderless-fullscreen check (modern games like Roblox/Valorant/Apex often run borderless windowed)
            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg == IntPtr.Zero) return false;
                IntPtr myHwnd = new WindowInteropHelper(this).Handle;
                if (fg == myHwnd) return false;

                uint fgPid;
                GetWindowThreadProcessId(fg, out fgPid);
                if (fgPid == 0) return false;

                string procName = "";
                try
                {
                    procName = System.Diagnostics.Process.GetProcessById((int)fgPid).ProcessName.ToLowerInvariant();
                }
                catch { return false; }

                // Skip desktop shell & common non-game apps
                if (procName == "explorer" || procName == "shellexperiencehost" || procName == "searchhost" ||
                    procName == "startmenuexperiencehost" || procName == "lockapp" || procName == "applicationframehost" ||
                    procName == "antigravity" || procName == "code" || procName == "devenv" ||
                    procName == "chrome" || procName == "msedge" || procName == "firefox" || procName == "brave" ||
                    procName == "opera" || procName == "discord" || procName == "spotify" ||
                    procName == "windowsterminal" || procName == "notepad" || procName == "agynotifier")
                {
                    return false;
                }

                WIN32_RECT wr;
                if (!GetWindowRect(fg, out wr)) return false;

                IntPtr mon = MonitorFromWindow(fg, 2); // MONITOR_DEFAULTTONEAREST
                if (mon == IntPtr.Zero) return false;

                MONITORINFO mi = new MONITORINFO();
                mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
                if (!GetMonitorInfo(mon, ref mi)) return false;

                int winW = wr.Right - wr.Left;
                int winH = wr.Bottom - wr.Top;
                int monW = mi.rcMonitor.Right - mi.rcMonitor.Left;
                int monH = mi.rcMonitor.Bottom - mi.rcMonitor.Top;

                // Window covers full monitor (including taskbar area) -> borderless fullscreen game/video
                if (winW >= monW - 2 && winH >= monH - 2 &&
                    wr.Left <= mi.rcMonitor.Left + 2 && wr.Top <= mi.rcMonitor.Top + 2)
                {
                    return true;
                }
            }
            catch { }

            return false;
        }

        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;

        [StructLayout(LayoutKind.Sequential)]
        private struct WIN32_RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int cbSize;
            public WIN32_RECT rcMonitor;
            public WIN32_RECT rcWork;
            public uint dwFlags;
        }

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out WIN32_RECT lpRect);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [DllImport("shell32.dll")]
        private static extern int SHQueryUserNotificationState(out int pquns);

        private void FlashCard(MediaColor color)
        {
            try
            {
                if (_liveTasksList != null && _liveTasksList.Children.Count > 0)
                {
                    Border top = _liveTasksList.Children[0] as Border;
                    if (top != null)
                    {
                        SolidColorBrush b = new SolidColorBrush(MediaColor.FromArgb(165, color.R, color.G, color.B));
                        top.BorderBrush = b;
                        ColorAnimation anim = new ColorAnimation(MediaColor.FromArgb(165, color.R, color.G, color.B), ColBorder, TimeSpan.FromSeconds(1.1));
                        b.BeginAnimation(SolidColorBrush.ColorProperty, anim);
                    }
                }
            }
            catch { }
        }

        private void RenderAll()
        {
            RenderLiveState();
            RenderFilters();
            RenderEventList();
            UpdateTrayIconVisual();
        }

        private static int TaskPriority(LiveState t)
        {
            if (t == null) return 99;
            if (t.status == "waiting") return 0; // needs user answer first!
            if (t.status == "working") return 1; // currently running
            if (t.status == "error") return 2;   // recent error
            if (t.status == "done") return 3;    // finished
            return 4;                            // idle / canceled
        }

        private void RenderLiveState()
        {
            // Keep ONLY actively running (working) or waiting (needs answer) tasks in the top list!
            List<LiveState> active = new List<LiveState>();
            int waitingCount = 0;
            int workingCount = 0;
            for (int i = 0; i < _tasks.Count; i++)
            {
                LiveState t = _tasks[i];
                if (t == null) continue;
                if (t.status == "waiting") { active.Add(t); waitingCount++; }
                else if (t.status == "working") { active.Add(t); workingCount++; }
            }

            active.Sort(delegate(LiveState a, LiveState b)
            {
                int pa = TaskPriority(a);
                int pb = TaskPriority(b);
                if (pa != pb) return pa.CompareTo(pb);
                return b.updatedAtMs.CompareTo(a.updatedAtMs);
            });

            // Aggregate status across active tasks, falling back to latest state.json when idle
            string st = "idle";
            string badge = "พร้อมทำงาน";
            if (waitingCount > 0)
            {
                st = "waiting";
                badge = workingCount > 0
                    ? string.Format("รอคำตอบ {0} · กำลังทำ {1}", waitingCount, workingCount)
                    : (waitingCount > 1 ? string.Format("รอคำตอบ {0}", waitingCount) : "รอคำตอบ");
            }
            else if (workingCount > 0)
            {
                st = "working";
                badge = workingCount > 1 ? string.Format("กำลังทำงาน {0}", workingCount) : "กำลังทำงาน";
            }
            else
            {
                st = string.IsNullOrEmpty(_state.status) ? "idle" : _state.status;
                badge = LabelForStatus(st);
            }

            MediaColor col = ColorForStatus(st);
            _statusDot.Fill = BrushOf(col);
            _miniDot.Fill = BrushOf(col);
            _statusBadgeText.Text = badge;

            MediaColor borderCol = (st == "idle" || st == "canceled")
                ? ColWindowBorder
                : MediaColor.FromArgb(205, col.R, col.G, col.B);
            _rootBorder.BorderBrush = BrushOf(borderCol);
            _rootBorder.BorderThickness = new Thickness(_settings.collapsed ? 1.5 : (_isMaximized ? 1.0 : 1.2));

            _miniStatus.Text = "Notigravity · " + badge;

            int unread = 0;
            foreach (NotifyEvent ev in _events) { if (!ev.read) unread++; }
            if (unread > 0)
            {
                _miniUnreadText.Text = unread > 99 ? "99+" : unread.ToString();
                _miniUnreadBadge.Visibility = Visibility.Visible;
            }
            else
            {
                _miniUnreadBadge.Visibility = Visibility.Collapsed;
            }

            if (st == "working" || st == "waiting") _pulseStoryboard.Begin();
            else
            {
                _pulseStoryboard.Stop();
                _statusDot.Opacity = 1.0;
            }

            // Render active-only top list; hide completely when nothing is running so history gets full space!
            _taskTimeLabels.Clear();
            _liveTasksList.Children.Clear();

            if (active.Count == 0)
            {
                _liveCard.Visibility = Visibility.Collapsed;
                return;
            }

            _liveCard.Visibility = Visibility.Visible;
            _liveHeaderLabel.Text = string.Format("งานที่กำลังทำ ({0})", active.Count);

            bool compact = active.Count > 1;
            for (int i = 0; i < active.Count; i++)
            {
                _liveTasksList.Children.Add(BuildLiveTaskCard(active[i], compact));
            }
        }

        private Border BuildLiveTaskCard(LiveState task, bool compact)
        {
            string st = string.IsNullOrEmpty(task.status) ? "idle" : task.status;
            MediaColor col = ColorForStatus(st);
            string proj = !string.IsNullOrEmpty(task.project) ? task.project : task.workspace;

            MediaColor cardBg = TintSurface(ColSurface, col, 0.09);
            Border card = new Border
            {
                Background = BrushOf(cardBg),
                BorderBrush = BrushOf(ColBorder),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(11, compact ? 8 : 10, 10, compact ? 8 : 10),
                Margin = new Thickness(0, 0, 0, compact ? 5 : 0)
            };

            StackPanel body = new StackPanel();

            Grid top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Grid titleRow = new Grid { VerticalAlignment = VerticalAlignment.Center };
            titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Ellipse taskDot = new Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = BrushOf(col),
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            titleRow.Children.Add(taskDot);

            TextBlock headlineTxt = new TextBlock
            {
                Text = !string.IsNullOrEmpty(task.headline) ? task.headline : LabelForStatus(st),
                Foreground = BrushOf(ColTextPrimary),
                FontSize = compact ? 12.2 : 13.2,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(headlineTxt, 1);
            titleRow.Children.Add(headlineTxt);

            if (!string.IsNullOrEmpty(proj))
            {
                Border projPill = new Border
                {
                    Margin = new Thickness(7, 0, 0, 0),
                    Padding = new Thickness(6, 1.5, 6, 1.5),
                    CornerRadius = new CornerRadius(5),
                    Background = BrushOf(MediaColor.FromArgb(24, 255, 255, 255)),
                    BorderBrush = BrushOf(MediaColor.FromArgb(28, 255, 255, 255)),
                    BorderThickness = new Thickness(1),
                    VerticalAlignment = VerticalAlignment.Center,
                    MaxWidth = 120
                };
                projPill.Child = new TextBlock
                {
                    Text = proj,
                    Foreground = BrushOf(ColTextPrimary),
                    FontSize = 10.5,
                    FontWeight = FontWeights.Medium,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                Grid.SetColumn(projPill, 2);
                titleRow.Children.Add(projPill);
            }
            top.Children.Add(titleRow);

            StackPanel right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
            TextBlock tLabel = new TextBlock
            {
                Text = task.updatedAtMs > 0 ? RelativeTime(task.updatedAtMs) : "",
                Foreground = BrushOf(ColTextMuted),
                FontSize = 10,
                VerticalAlignment = VerticalAlignment.Center
            };
            _taskTimeLabels.Add(new KeyValuePair<TextBlock, long>(tLabel, task.updatedAtMs));
            right.Children.Add(tLabel);

            LiveState captured = task;
            if (IsValidConversationId(task.conversationId))
            {
                Button openBtn = MakeOpenChatButton(compact ? "เปิด" : "เปิดแชท", "เปิดแชทนี้บน Antigravity");
                openBtn.Margin = new Thickness(6, 0, 0, 0);
                openBtn.Click += delegate
                {
                    string p = !string.IsNullOrEmpty(captured.project) ? captured.project : captured.workspace;
                    OpenChat(captured.conversationId, captured.chatTitle, p, captured.detail, _settings.openTarget);
                };
                right.Children.Add(openBtn);
            }

            if (!string.IsNullOrEmpty(task.conversationId))
            {
                Button dismissBtn = MakeIconButton(MakeVectorIcon(GeoClose, ColTextMuted, 9.5), "นำออกจากรายการติดตาม");
                dismissBtn.Width = 20;
                dismissBtn.Height = 20;
                dismissBtn.Margin = new Thickness(2, 0, 0, 0);
                dismissBtn.Click += delegate
                {
                    NotifierPaths.RemoveTask(captured.conversationId);
                    _lastTasksTicks = -1;
                    ReloadData(false, true);
                };
                right.Children.Add(dismissBtn);
            }

            Grid.SetColumn(right, 1);
            top.Children.Add(right);
            body.Children.Add(top);

            if (!string.IsNullOrEmpty(task.chatTitle))
            {
                body.Children.Add(new TextBlock
                {
                    Text = task.chatTitle,
                    Foreground = BrushOf(ColTextPrimary),
                    FontSize = 11.2,
                    FontWeight = FontWeights.Medium,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(14, 2.5, 0, 0)
                });
            }

            if (!string.IsNullOrEmpty(task.detail))
            {
                body.Children.Add(new TextBlock
                {
                    Text = task.detail,
                    Foreground = BrushOf(ColTextSecondary),
                    FontSize = compact ? 11.2 : 12,
                    TextWrapping = TextWrapping.Wrap,
                    MaxHeight = compact ? 19 : 40,
                    LineHeight = 17,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(14, 2.5, 0, 0)
                });
            }

            if (!string.IsNullOrEmpty(task.fileName))
            {
                Border filePill = new Border
                {
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(14, 5, 0, 0),
                    Padding = new Thickness(6, 1.5, 6, 1.5),
                    CornerRadius = new CornerRadius(5),
                    Background = BrushOf(ColRecessed),
                    BorderBrush = BrushOf(ColBorder),
                    BorderThickness = new Thickness(1),
                    ToolTip = !string.IsNullOrEmpty(task.filePath) ? task.filePath : task.fileName
                };
                StackPanel fRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                System.Windows.Shapes.Path fIcon = MakeVectorIcon(GeoFile, ColTextMuted, 9.5);
                fIcon.Margin = new Thickness(0, 0, 4, 0);
                fIcon.VerticalAlignment = VerticalAlignment.Center;
                fRow.Children.Add(fIcon);
                fRow.Children.Add(new TextBlock
                {
                    Text = task.fileName,
                    Foreground = BrushOf(ColTextSecondary),
                    FontSize = 10,
                    MaxWidth = 300,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                filePill.Child = fRow;
                body.Children.Add(filePill);
            }

            if (task.contextTokens > 0)
            {
                double pct = CalcCtxPercent(task.contextTokens);
                long limit = GetCtxLimit();
                StackPanel ctxBlock = new StackPanel
                {
                    Margin = new Thickness(14, compact ? 6 : 8, 0, 0),
                    ToolTip = FormatTokenBreakdown(task.contextTokens, task.inputTokens, task.cacheReadTokens, task.outputTokens)
                };
                Grid ctxTop = new Grid { Margin = new Thickness(0, 0, 0, 3.5) };
                ctxTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                ctxTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                ctxTop.Children.Add(new TextBlock
                {
                    Text = FormatPctText(pct) + " used",
                    Foreground = BrushOf(pct >= 90.0 ? ColError : (pct >= 75.0 ? ColAsk : ColTextPrimary)),
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold
                });
                TextBlock tokTxt = new TextBlock
                {
                    Text = FormatTokens(task.contextTokens) + " of " + FormatLimitLabel(limit) + " tokens",
                    Foreground = BrushOf(MediaColor.FromRgb(124, 126, 137)),
                    FontSize = 10
                };
                Grid.SetColumn(tokTxt, 1);
                ctxTop.Children.Add(tokTxt);
                ctxBlock.Children.Add(ctxTop);
                ctxBlock.Children.Add(BuildContextBar(task.contextTokens, task.inputTokens, task.cacheReadTokens, compact ? 4.5 : 5.5));
                body.Children.Add(ctxBlock);
            }

            card.Child = body;
            return card;
        }

        private void RenderFilters()
        {
            _filterBar.Children.Clear();
            string[][] defs = new string[][]
            {
                new string[] { "all", "ทั้งหมด" },
                new string[] { "done", "เสร็จ" },
                new string[] { "ask", "ถาม" },
                new string[] { "error", "Error" },
                new string[] { "session", "แชท" }
            };

            foreach (string[] d in defs)
            {
                string key = d[0];
                string label = d[1];
                int count = 0;
                foreach (NotifyEvent ev in _events)
                {
                    if (MatchesFilter(ev, key)) count++;
                }

                bool active = _activeFilter == key;
                Border pill = new Border
                {
                    Margin = new Thickness(0, 0, 4, 0),
                    Padding = new Thickness(9, 4, 9, 4),
                    CornerRadius = new CornerRadius(7),
                    Cursor = Cursors.Hand,
                    Background = active ? new SolidColorBrush(ColActivePill) : MediaBrushes.Transparent,
                    BorderBrush = active ? new SolidColorBrush(ColWindowBorder) : MediaBrushes.Transparent,
                    BorderThickness = new Thickness(1)
                };

                string text = count > 0 ? string.Format("{0} {1}", label, count) : label;
                pill.Child = new TextBlock
                {
                    Text = text,
                    FontSize = 11,
                    FontWeight = active ? FontWeights.Medium : FontWeights.Normal,
                    Foreground = active ? new SolidColorBrush(ColTextPrimary) : new SolidColorBrush(ColTextMuted)
                };

                string capturedKey = key;
                pill.MouseEnter += delegate
                {
                    if (_activeFilter != capturedKey) pill.Background = new SolidColorBrush(ColSurface);
                };
                pill.MouseLeave += delegate
                {
                    if (_activeFilter != capturedKey) pill.Background = MediaBrushes.Transparent;
                };
                pill.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs args)
                {
                    args.Handled = true;
                    _activeFilter = capturedKey;
                    _currentPage = 1;
                    RenderFilters();
                    RenderEventList();
                };

                // Right-click any filter tab to clear just that group!
                ContextMenu tabMenu = new ContextMenu();
                string capturedLabel = label;
                tabMenu.Items.Add(MakeMenuItem("ล้างกลุ่ม \"" + capturedLabel + "\"" + (count > 0 ? " (" + count + ")" : ""), delegate
                {
                    ClearGroup(capturedKey);
                }));
                pill.ContextMenu = tabMenu;

                _filterBar.Children.Add(pill);
            }
            UpdateClearButtonLabel();
        }

        private void UpdateClearButtonLabel()
        {
            if (_clearBtn == null) return;
            if (_activeFilter == "all") _clearBtn.Content = "ล้างทั้งหมด";
            else if (_activeFilter == "done") _clearBtn.Content = "ล้างเสร็จ";
            else if (_activeFilter == "ask") _clearBtn.Content = "ล้างถาม";
            else if (_activeFilter == "error") _clearBtn.Content = "ล้าง Error";
            else if (_activeFilter == "session") _clearBtn.Content = "ล้างแชท";
            else _clearBtn.Content = "ล้าง";
        }

        private void ClearGroup(string filterKey)
        {
            if (filterKey == "all")
            {
                _events.Clear();
                NotifierPaths.ClearEvents();
            }
            else
            {
                int removed = _events.RemoveAll(delegate(NotifyEvent ev) { return MatchesFilter(ev, filterKey); });
                if (removed <= 0) return;
                NotifierPaths.SaveEvents(_events);
            }
            _lastEventsTicks = -1;
            _currentPage = 1;
            RenderAll();
        }

        private void RenderEventList()
        {
            _eventList.Children.Clear();
            List<NotifyEvent> filtered = new List<NotifyEvent>();
            for (int i = _events.Count - 1; i >= 0; i--)
            {
                if (MatchesFilter(_events[i], _activeFilter)) filtered.Add(_events[i]);
            }

            _footerCount.Text = string.Format("{0} รายการ", filtered.Count);

            int pageSize = (_settings.itemsPerPage == 10 || _settings.itemsPerPage == 20 || _settings.itemsPerPage == 50)
                ? _settings.itemsPerPage
                : 10;
            _totalPages = Math.Max(1, (int)Math.Ceiling((double)filtered.Count / pageSize));
            if (_currentPage > _totalPages) _currentPage = _totalPages;
            if (_currentPage < 1) _currentPage = 1;

            if (_pageBar != null)
            {
                if (_totalPages > 1)
                {
                    _pageLabel.Text = string.Format("{0} / {1}", _currentPage, _totalPages);
                    _prevPageBtn.IsEnabled = _currentPage > 1;
                    _prevPageBtn.Opacity = _currentPage > 1 ? 1.0 : 0.3;
                    _nextPageBtn.IsEnabled = _currentPage < _totalPages;
                    _nextPageBtn.Opacity = _currentPage < _totalPages ? 1.0 : 0.3;
                    _pageBar.Visibility = Visibility.Visible;
                }
                else
                {
                    _pageBar.Visibility = Visibility.Collapsed;
                }
            }

            if (filtered.Count == 0)
            {
                Border empty = new Border { Padding = new Thickness(16, 44, 16, 44) };
                StackPanel sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                if (_markWpf != null)
                {
                    System.Windows.Controls.Image emptyLogo = new System.Windows.Controls.Image
                    {
                        Source = _markWpf,
                        Width = 30,
                        Height = 30,
                        Opacity = 0.25,
                        Margin = new Thickness(0, 0, 0, 10),
                        HorizontalAlignment = HorizontalAlignment.Center
                    };
                    RenderOptions.SetBitmapScalingMode(emptyLogo, BitmapScalingMode.HighQuality);
                    sp.Children.Add(emptyLogo);
                }
                sp.Children.Add(new TextBlock
                {
                    Text = "ยังไม่มีการแจ้งเตือน",
                    Foreground = new SolidColorBrush(ColTextSecondary),
                    FontSize = 12.5,
                    FontWeight = FontWeights.Medium,
                    HorizontalAlignment = HorizontalAlignment.Center
                });
                sp.Children.Add(new TextBlock
                {
                    Text = "เมื่อ Antigravity ทำงานเสร็จ มี Error หรือถามคำถาม\nจะแจ้งเตือนที่ Notigravity ทันที",
                    Foreground = new SolidColorBrush(ColTextMuted),
                    FontSize = 11,
                    TextAlignment = TextAlignment.Center,
                    Margin = new Thickness(0, 5, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Center
                });
                empty.Child = sp;
                _eventList.Children.Add(empty);
                return;
            }

            _timeLabels.Clear();
            int startIdx = (_currentPage - 1) * pageSize;
            int endIdx = Math.Min(filtered.Count, startIdx + pageSize);
            for (int i = startIdx; i < endIdx; i++)
            {
                _eventList.Children.Add(BuildEventCard(filtered[i]));
            }
        }

        private Border BuildEventCard(NotifyEvent ev)
        {
            MediaColor col = ColorForKind(ev.kind);

            // Calm flat Antigravity card with subtle status-tinted background
            double tintStrength = ev.read ? 0.045 : 0.085;
            MediaBrush cardBg = BrushOf(TintSurface(ColSurface, col, tintStrength));
            MediaBrush cardHoverBg = BrushOf(TintSurface(ColSurfaceHover, col, tintStrength + 0.03));

            Border card = new Border
            {
                Background = cardBg,
                BorderBrush = BrushOf(ColBorder),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 7),
                ToolTip = NotifierPaths.FromMs(ev.timestampMs).ToString("dd/MM/yyyy HH:mm:ss")
            };

            card.MouseEnter += delegate { card.Background = cardHoverBg; };
            card.MouseLeave += delegate { card.Background = cardBg; };

            StackPanel body = new StackPanel();

            Grid topRow = new Grid();
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Minimal stroke icon with subtle semantic color
            System.Windows.Shapes.Path iconGlyph = MakeVectorIcon(GeoForKind(ev.kind), col, 13.5);
            iconGlyph.Margin = new Thickness(0, 0, 9, 0);
            iconGlyph.VerticalAlignment = VerticalAlignment.Center;
            topRow.Children.Add(iconGlyph);

            TextBlock titleTxt = new TextBlock
            {
                Text = ev.title,
                Foreground = new SolidColorBrush(ev.read ? ColTextSecondary : ColTextPrimary),
                FontSize = 13,
                FontWeight = ev.read ? FontWeights.Normal : FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(titleTxt, 1);
            topRow.Children.Add(titleTxt);

            StackPanel rightMeta = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
            if (!ev.read)
            {
                rightMeta.Children.Add(new Ellipse
                {
                    Width = 6,
                    Height = 6,
                    Fill = new SolidColorBrush(col),
                    Margin = new Thickness(0, 0, 5, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            TextBlock relTimeTxt = new TextBlock
            {
                Text = RelativeTime(ev.timestampMs),
                Foreground = BrushOf(ColTextMuted),
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            _timeLabels.Add(new KeyValuePair<TextBlock, long>(relTimeTxt, ev.timestampMs));
            rightMeta.Children.Add(relTimeTxt);
            NotifyEvent openCaptured = ev;
            if (IsValidConversationId(ev.conversationId))
            {
                Button openBtn = MakeOpenChatButton("เปิด", "เปิดแชทนี้กลับขึ้นมา (คลิกขวาที่การ์ดเพื่อเลือก App / CLI)");
                openBtn.Margin = new Thickness(7, 0, 0, 0);
                openBtn.Click += delegate(object s, RoutedEventArgs args)
                {
                    args.Handled = true;
                    if (!openCaptured.read)
                    {
                        openCaptured.read = true;
                        NotifierPaths.SaveEvents(_events);
                        RenderAll();
                    }
                    string p = !string.IsNullOrEmpty(openCaptured.project) ? openCaptured.project : openCaptured.workspace;
                    OpenChat(openCaptured.conversationId, openCaptured.chatTitle, p, openCaptured.message, _settings.openTarget);
                };
                rightMeta.Children.Add(openBtn);
            }
            Grid.SetColumn(rightMeta, 2);
            topRow.Children.Add(rightMeta);
            body.Children.Add(topRow);

            if (!string.IsNullOrEmpty(ev.chatTitle))
            {
                StackPanel chatRow = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Margin = new Thickness(22.5, 4, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                System.Windows.Shapes.Path chatIcon = MakeVectorIcon(GeoSpark, ColTextMuted, 10);
                chatIcon.Margin = new Thickness(0, 0, 4.5, 0);
                chatIcon.VerticalAlignment = VerticalAlignment.Center;
                chatRow.Children.Add(chatIcon);
                chatRow.Children.Add(new TextBlock
                {
                    Text = ev.chatTitle,
                    Foreground = new SolidColorBrush(ColTextPrimary),
                    FontSize = 11.5,
                    FontWeight = FontWeights.Medium,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = 370
                });
                body.Children.Add(chatRow);
            }

            if (!string.IsNullOrEmpty(ev.message))
            {
                TextBlock msgTxt = new TextBlock
                {
                    Text = ev.message,
                    Foreground = new SolidColorBrush(ColTextSecondary),
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    LineHeight = 17.5,
                    Margin = new Thickness(22.5, 4, 0, 0),
                    MaxHeight = 54,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                body.Children.Add(msgTxt);
            }

            string evProj = !string.IsNullOrEmpty(ev.project) ? ev.project : ev.workspace;
            bool hasFile = !string.IsNullOrEmpty(ev.fileName);
            bool hasCtx = ev.contextTokens > 0;

            if (!string.IsNullOrEmpty(evProj) || hasFile)
            {
                WrapPanel leftMeta = new WrapPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(22.5, 6, 0, 0)
                };

                if (!string.IsNullOrEmpty(evProj))
                {
                    Border projPill = new Border
                    {
                        Margin = new Thickness(0, 0, 9, 0),
                        Padding = new Thickness(6, 1.5, 6.5, 1.5),
                        CornerRadius = new CornerRadius(5),
                        Background = BrushOf(MediaColor.FromArgb(22, 255, 255, 255)),
                        BorderBrush = BrushOf(MediaColor.FromArgb(28, 255, 255, 255)),
                        BorderThickness = new Thickness(1),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    StackPanel projTag = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    System.Windows.Shapes.Path folderIcon = MakeVectorIcon(GeoFolder, ColTextSecondary, 10.5);
                    folderIcon.Margin = new Thickness(0, 0, 4.5, 0);
                    folderIcon.VerticalAlignment = VerticalAlignment.Center;
                    projTag.Children.Add(folderIcon);
                    projTag.Children.Add(new TextBlock
                    {
                        Text = evProj,
                        Foreground = BrushOf(ColTextPrimary),
                        FontSize = 11,
                        FontWeight = FontWeights.Medium,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                    projPill.Child = projTag;
                    leftMeta.Children.Add(projPill);
                }

                if (hasFile)
                {
                    StackPanel fileTag = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Margin = new Thickness(0, 0, 8, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                        ToolTip = !string.IsNullOrEmpty(ev.filePath) ? ev.filePath : ev.fileName
                    };
                    System.Windows.Shapes.Path fileIcon = MakeVectorIcon(GeoFile, ColTextMuted, 10.5);
                    fileIcon.Margin = new Thickness(0, 0, 4, 0);
                    fileIcon.VerticalAlignment = VerticalAlignment.Center;
                    fileTag.Children.Add(fileIcon);
                    fileTag.Children.Add(new TextBlock
                    {
                        Text = ev.fileName,
                        Foreground = new SolidColorBrush(ColTextSecondary),
                        FontSize = 11,
                        MaxWidth = 270,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                    leftMeta.Children.Add(fileTag);
                }

                body.Children.Add(leftMeta);
            }

            if (hasCtx)
            {
                double pct = CalcCtxPercent(ev.contextTokens);
                long limit = GetCtxLimit();

                StackPanel ctxBlock = new StackPanel
                {
                    Margin = new Thickness(22.5, 8, 0, 0),
                    ToolTip = FormatTokenBreakdown(ev.contextTokens, ev.inputTokens, ev.cacheReadTokens, ev.outputTokens)
                };
                Grid ctxTop = new Grid { Margin = new Thickness(0, 0, 0, 4) };
                ctxTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                ctxTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                ctxTop.Children.Add(new TextBlock
                {
                    Text = FormatPctText(pct) + " used",
                    Foreground = new SolidColorBrush(pct >= 90.0 ? ColError : (pct >= 75.0 ? ColAsk : ColTextPrimary)),
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold
                });
                TextBlock tokTxt = new TextBlock
                {
                    Text = FormatTokens(ev.contextTokens) + " of " + FormatLimitLabel(limit) + " tokens",
                    Foreground = new SolidColorBrush(MediaColor.FromRgb(124, 126, 137)),
                    FontSize = 10
                };
                Grid.SetColumn(tokTxt, 1);
                ctxTop.Children.Add(tokTxt);
                ctxBlock.Children.Add(ctxTop);
                ctxBlock.Children.Add(BuildContextBar(ev.contextTokens, ev.inputTokens, ev.cacheReadTokens, 5.0));

                body.Children.Add(ctxBlock);
            }

            card.Child = body;

            NotifyEvent captured = ev;
            card.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs args)
            {
                DependencyObject cur = args.OriginalSource as DependencyObject;
                while (cur != null)
                {
                    if (cur is Button) return;
                    cur = VisualTreeHelper.GetParent(cur);
                }

                if (!captured.read)
                {
                    captured.read = true;
                    NotifierPaths.SaveEvents(_events);
                    RenderAll();
                }
            };

            if (IsValidConversationId(captured.conversationId))
            {
                ContextMenu cm = new ContextMenu();
                string projName = !string.IsNullOrEmpty(captured.project) ? captured.project : captured.workspace;
                cm.Items.Add(MakeMenuItem("วางในช่องค้นหา Antigravity (Ctrl+K)", delegate
                {
                    OpenChat(captured.conversationId, captured.chatTitle, projName, captured.message, "app");
                }));
                cm.Items.Add(MakeMenuItem("เปิดต่อใน Antigravity CLI (--conversation)", delegate
                {
                    OpenChat(captured.conversationId, captured.chatTitle, projName, captured.message, "cli");
                }));
                cm.Items.Add(new Separator());
                cm.Items.Add(MakeMenuItem("คัดลอก Conversation ID", delegate
                {
                    try { Clipboard.SetText(captured.conversationId); ShowToast("คัดลอก ID แล้ว"); } catch { }
                }));
                cm.Items.Add(MakeMenuItem("คัดลอกคำสั่ง agy --conversation", delegate
                {
                    try { Clipboard.SetText("agy --conversation " + captured.conversationId); ShowToast("คัดลอกคำสั่ง CLI แล้ว"); } catch { }
                }));
                card.ContextMenu = cm;
            }

            return card;
        }

        private static bool IsValidConversationId(string id)
        {
            if (string.IsNullOrEmpty(id) || id == "test-session") return false;
            if (id.Length < 8 || id.Length > 80) return false;
            foreach (char c in id)
            {
                bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '-' || c == '_';
                if (!ok) return false;
            }
            return true;
        }

        private Button MakeOpenChatButton(string label, string tooltip)
        {
            StackPanel content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            System.Windows.Shapes.Path ico = MakeVectorIcon(GeoOpen, ColTextSecondary, 10);
            ico.Margin = new Thickness(0, 0, 3.5, 0);
            ico.VerticalAlignment = VerticalAlignment.Center;
            content.Children.Add(ico);
            content.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 10,
                FontWeight = FontWeights.Medium,
                Foreground = new SolidColorBrush(ColTextSecondary),
                VerticalAlignment = VerticalAlignment.Center
            });

            Button btn = new Button
            {
                Content = content,
                Padding = new Thickness(6.5, 2, 6.5, 2),
                Background = new SolidColorBrush(ColRecessed),
                BorderBrush = new SolidColorBrush(ColBorder),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                ToolTip = tooltip,
                VerticalAlignment = VerticalAlignment.Center
            };

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "bd";
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;

            Trigger hover = new Trigger { Property = Button.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(ColActivePill), "bd"));
            hover.Setters.Add(new Setter(Border.BorderBrushProperty, new SolidColorBrush(ColWindowBorder), "bd"));
            tpl.Triggers.Add(hover);

            btn.Template = tpl;
            return btn;
        }

        private void OpenChat(string conversationId, string chatTitle, string project, string message, string target)
        {
            if (!IsValidConversationId(conversationId)) return;
            if (target == "cli") OpenChatInCli(conversationId);
            else OpenChatInApp(conversationId, chatTitle, project, message);
        }

        private static string PickSearchQuery(string conversationId, string chatTitle, string project, string message)
        {
            // 1. Exact sidebar title when available
            if (!string.IsNullOrEmpty(chatTitle)) return chatTitle.Trim();

            // 2. Prompt snippet (Antigravity Ctrl+K searches full text of prompts & responses!)
            if (!string.IsNullOrEmpty(message))
            {
                string m = message.Trim();
                m = m.Replace(" (ยังมีงานเบื้องหลังทำงานอยู่)", "").Trim();
                if (!m.StartsWith("Antigravity ทำงานเสร็จ") &&
                    !m.StartsWith("กำลังประมวลผล") &&
                    !m.StartsWith("ผู้ใช้ยกเลิก") &&
                    !m.StartsWith("เกิดข้อผิดพลาด") &&
                    !m.Contains("· โมเดล:") &&
                    m.Length >= 4)
                {
                    // Trim cleanly to a distinct phrase (~48 chars) that uniquely hits the chat
                    if (m.Length > 48)
                    {
                        int cut = m.LastIndexOf(' ', 48);
                        m = (cut >= 18 ? m.Substring(0, cut) : m.Substring(0, 48)).Trim();
                    }
                    return m;
                }
            }

            // 3. Project name
            if (!string.IsNullOrEmpty(project) && project != "นอกโปรเจ็กต์" && project != "ทั่วไป")
            {
                return project.Trim();
            }

            return conversationId;
        }

        private void OpenChatInApp(string conversationId, string chatTitle, string project, string message)
        {
            string searchQuery = PickSearchQuery(conversationId, chatTitle, project, message);
            try { Clipboard.SetText(searchQuery); } catch { }

            bool focused = FocusAntigravityWindow(chatTitle, project);
            if (!focused)
            {
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = "antigravity://",
                        UseShellExecute = true
                    });
                }
                catch (Exception ex)
                {
                    NotifierPaths.LogError("OpenAppUri", ex);
                }
            }

            if (_settings.autoPasteSearch)
            {
                        int initialWait = focused ? 130 : 950;
                        ThreadPool.QueueUserWorkItem(delegate
                        {
                            try
                            {
                                Thread.Sleep(initialWait);
                                FocusAntigravityWindow(chatTitle, project);
                                Thread.Sleep(60);
                        IntPtr fg = GetForegroundWindow();
                        uint fgPid;
                        uint fgTid = GetWindowThreadProcessId(fg, out fgPid);
                        try
                        {
                            System.Diagnostics.Process fgProc = System.Diagnostics.Process.GetProcessById((int)fgPid);
                            if (fgProc.ProcessName.IndexOf("Antigravity", StringComparison.OrdinalIgnoreCase) < 0)
                            {
                                return; // User switched away or focus blocked — keep query safely on clipboard
                            }
                        }
                        catch { return; }

                        // If Antigravity is currently in Thai (or non-English), switch to English so Ctrl+K works!
                        IntPtr originalHkl = GetKeyboardLayout(fgTid);
                        bool switchedLayout = false;
                        if (!IsEnglishLayout(originalHkl))
                        {
                            IntPtr enHkl = FindEnglishKeyboardLayout();
                            if (enHkl != IntPtr.Zero)
                            {
                                PostMessage(fg, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, enHkl);
                                switchedLayout = true;
                                Thread.Sleep(90);
                            }
                        }

                        try
                        {
                            // Open Antigravity Search Conversations modal (Ctrl+K)
                            SendCtrlCombo(VK_K);
                            Thread.Sleep(260);

                            // Replace any previous query and paste exact chat title / prompt snippet
                            SendCtrlCombo(VK_A);
                            Thread.Sleep(45);
                            SendCtrlCombo(VK_V);
                            Thread.Sleep(70);
                        }
                        finally
                        {
                            // Restore Thai (or exact original layout) right after pasting
                            if (switchedLayout && originalHkl != IntPtr.Zero)
                            {
                                PostMessage(fg, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, originalHkl);
                                Dispatcher.BeginInvoke(new Action(delegate
                                {
                                    ShowToast("วาง \"" + TruncateShort(searchQuery, 22) + "\" แล้ว · สลับกลับเป็นไทยให้แล้ว — กด Enter");
                                }));
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        NotifierPaths.LogError("AutoPasteSearch", ex);
                    }
                });
                ShowToast("วาง \"" + TruncateShort(searchQuery, 26) + "\" แล้ว — กด Enter เพื่อเปิดแชท");
            }
            else
            {
                ShowToast("เปิด Antigravity แล้ว · คัดลอก \"" + TruncateShort(searchQuery, 26) + "\"");
            }
        }

        private const byte VK_CONTROL = 0x11;
        private const byte VK_A = 0x41;
        private const byte VK_K = 0x4B;
        private const byte VK_V = 0x56;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint WM_INPUTLANGCHANGEREQUEST = 0x0050;
        private const uint KLF_ACTIVATE = 0x00000001;

        private static bool IsEnglishLayout(IntPtr hkl)
        {
            if (hkl == IntPtr.Zero) return true;
            int langId = (int)(hkl.ToInt64() & 0xFFFF);
            int primaryLang = langId & 0x3FF; // 0x09 = English, 0x1E = Thai
            return primaryLang == 0x09;
        }

        private static IntPtr FindEnglishKeyboardLayout()
        {
            try
            {
                foreach (WinForms.InputLanguage lang in WinForms.InputLanguage.InstalledInputLanguages)
                {
                    if (IsEnglishLayout(lang.Handle)) return lang.Handle;
                }
            }
            catch { }
            try
            {
                return LoadKeyboardLayout("00000409", KLF_ACTIVATE);
            }
            catch { return IntPtr.Zero; }
        }

        private static void SendCtrlCombo(byte vkKey)
        {
            keybd_event(VK_CONTROL, 0, 0, UIntPtr.Zero);
            try
            {
                Thread.Sleep(18);
                keybd_event(vkKey, 0, 0, UIntPtr.Zero);
                Thread.Sleep(18);
                keybd_event(vkKey, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
                Thread.Sleep(18);
            }
            finally
            {
                keybd_event(VK_CONTROL, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            }
        }

        [DllImport("user32.dll")]
        private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern IntPtr GetKeyboardLayout(uint idThread);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr LoadKeyboardLayout(string pwszKLID, uint Flags);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        private void OpenChatInCli(string conversationId)
        {
            try
            {
                string agyExe = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "agy", "bin", "agy.exe");
                if (!File.Exists(agyExe))
                {
                    ShowToast("ไม่พบ agy.exe — สลับไปแอป Antigravity แทน");
                    OpenChatInApp(conversationId, "", "", "");
                    return;
                }

                string wtExe = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Microsoft", "WindowsApps", "wt.exe");

                if (File.Exists(wtExe))
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = wtExe,
                        Arguments = "new-tab --title \"Notigravity\" \"" + agyExe + "\" --conversation " + conversationId,
                        UseShellExecute = true
                    });
                }
                else
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = agyExe,
                        Arguments = "--conversation " + conversationId,
                        UseShellExecute = true
                    });
                }
                ShowToast("เปิดแชทใน Antigravity CLI แล้ว");
            }
            catch (Exception ex)
            {
                NotifierPaths.LogError("OpenCli", ex);
                ShowToast("เปิด CLI ไม่สำเร็จ");
            }
        }

        private bool FocusAntigravityWindow(string chatTitle, string project)
        {
            try
            {
                System.Diagnostics.Process[] procs = System.Diagnostics.Process.GetProcessesByName("Antigravity");
                IntPtr best = IntPtr.Zero;
                IntPtr fallback = IntPtr.Zero;

                foreach (System.Diagnostics.Process p in procs)
                {
                    if (p.MainWindowHandle == IntPtr.Zero) continue;
                    if (fallback == IntPtr.Zero) fallback = p.MainWindowHandle;

                    string winTitle = p.MainWindowTitle ?? "";
                    if (!string.IsNullOrEmpty(chatTitle) && winTitle.IndexOf(chatTitle, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        best = p.MainWindowHandle;
                        break;
                    }
                    if (!string.IsNullOrEmpty(project) && project != "นอกโปรเจ็กต์" &&
                        winTitle.IndexOf(project, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        best = p.MainWindowHandle;
                    }
                }

                IntPtr target = best != IntPtr.Zero ? best : fallback;
                if (target != IntPtr.Zero)
                {
                    if (IsIconic(target)) ShowWindow(target, 9);
                    SetForegroundWindow(target);
                    return true;
                }
            }
            catch (Exception ex)
            {
                NotifierPaths.LogError("FocusWindow", ex);
            }
            return false;
        }

        private void ShowToast(string msg)
        {
            if (_toastBanner == null || _toastText == null) return;
            _toastText.Text = msg;
            _toastBanner.Visibility = Visibility.Visible;
            if (_toastTimer != null) _toastTimer.Stop();
            _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.6) };
            _toastTimer.Tick += delegate
            {
                _toastTimer.Stop();
                _toastBanner.Visibility = Visibility.Collapsed;
            };
            _toastTimer.Start();
        }

        private static string TruncateShort(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.Length <= max) return s;
            return s.Substring(0, max - 1) + "…";
        }

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        private void OnTestButtonClick(object sender, RoutedEventArgs e)
        {
            ContextMenu cm = new ContextMenu();
            cm.Items.Add(MakeMenuItem("ทดสอบ: ทำงานเสร็จสิ้น", delegate { TriggerTest("done"); }));
            cm.Items.Add(MakeMenuItem("ทดสอบ: ต้องการคำตอบ", delegate { TriggerTest("ask"); }));
            cm.Items.Add(MakeMenuItem("ทดสอบ: เกิดข้อผิดพลาด", delegate { TriggerTest("error"); }));
            cm.Items.Add(MakeMenuItem("ทดสอบ: สถานะกำลังทำงาน", delegate { TriggerTest("working"); }));
            cm.Items.Add(MakeMenuItem("ทดสอบ: เริ่มแชทใหม่", delegate { TriggerTest("session"); }));
            cm.PlacementTarget = sender as UIElement;
            cm.IsOpen = true;
        }

        private MenuItem MakeMenuItem(string header, Action onClick)
        {
            MenuItem mi = new MenuItem { Header = header };
            mi.Click += delegate { onClick(); };
            return mi;
        }

        private void TriggerTest(string kind)
        {
            try
            {
                string hookExe = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "AgyNotifyHook.exe");
                if (File.Exists(hookExe))
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = hookExe,
                        Arguments = "--test " + kind,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    });
                }
            }
            catch (Exception ex)
            {
                NotifierPaths.LogError("TriggerTest", ex);
            }
        }

        private static SolidColorBrush BrushOf(MediaColor color)
        {
            uint key = ((uint)color.A << 24) | ((uint)color.R << 16) | ((uint)color.G << 8) | color.B;
            SolidColorBrush b;
            if (!_brushCache.TryGetValue(key, out b))
            {
                b = new SolidColorBrush(color);
                b.Freeze();
                _brushCache[key] = b;
            }
            return b;
        }

        private static Geometry GetGeo(string data)
        {
            Geometry g;
            if (!_geoCache.TryGetValue(data, out g))
            {
                g = Geometry.Parse(data);
                g.Freeze();
                _geoCache[data] = g;
            }
            return g;
        }

        private SolidColorBrush MakeBgBrush(double opacity)
        {
            double clamped = Math.Max(0.72, Math.Min(1.0, opacity));
            byte a = (byte)Math.Round(clamped * 255.0);
            return BrushOf(MediaColor.FromArgb(a, ColBg.R, ColBg.G, ColBg.B));
        }

        private System.Windows.Shapes.Path MakeVectorIcon(string geometry, MediaColor color, double size)
        {
            return new System.Windows.Shapes.Path
            {
                Data = GetGeo(geometry),
                Stroke = BrushOf(color),
                StrokeThickness = 1.4,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Stretch = Stretch.Uniform,
                Width = size,
                Height = size
            };
        }

        private Style BuildDarkScrollBarStyle()
        {
            string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollBar'>" +
                "  <Setter Property='Width' Value='5'/>" +
                "  <Setter Property='MinWidth' Value='5'/>" +
                "  <Setter Property='Background' Value='Transparent'/>" +
                "  <Setter Property='Template'>" +
                "    <Setter.Value>" +
                "      <ControlTemplate TargetType='ScrollBar'>" +
                "        <Grid Background='Transparent' Width='5'>" +
                "          <Track x:Name='PART_Track' IsDirectionReversed='True'>" +
                "            <Track.DecreaseRepeatButton>" +
                "              <RepeatButton Command='ScrollBar.PageUpCommand' Opacity='0' Focusable='False'/>" +
                "            </Track.DecreaseRepeatButton>" +
                "            <Track.IncreaseRepeatButton>" +
                "              <RepeatButton Command='ScrollBar.PageDownCommand' Opacity='0' Focusable='False'/>" +
                "            </Track.IncreaseRepeatButton>" +
                "            <Track.Thumb>" +
                "              <Thumb>" +
                "                <Thumb.Template>" +
                "                  <ControlTemplate TargetType='Thumb'>" +
                "                    <Border x:Name='bd' Background='#2F313C' CornerRadius='2.5'/>" +
                "                    <ControlTemplate.Triggers>" +
                "                      <Trigger Property='IsMouseOver' Value='True'>" +
                "                        <Setter TargetName='bd' Property='Background' Value='#4A4D5E'/>" +
                "                      </Trigger>" +
                "                    </ControlTemplate.Triggers>" +
                "                  </ControlTemplate>" +
                "                </Thumb.Template>" +
                "              </Thumb>" +
                "            </Track.Thumb>" +
                "          </Track>" +
                "        </Grid>" +
                "      </ControlTemplate>" +
                "    </Setter.Value>" +
                "  </Setter>" +
                "</Style>";
            return (Style)XamlReader.Parse(xaml);
        }

        private Button MakeIconButton(UIElement content, string tooltip)
        {
            Button btn = new Button
            {
                Content = content,
                Width = 24,
                Height = 24,
                Margin = new Thickness(1, 0, 0, 0),
                Background = MediaBrushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                ToolTip = tooltip,
                VerticalContentAlignment = VerticalAlignment.Center,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "bd";
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;

            Trigger hover = new Trigger { Property = Button.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(ColSurfaceHover), "bd"));
            tpl.Triggers.Add(hover);

            btn.Template = tpl;
            return btn;
        }

        private Button MakeGhostButton(string label)
        {
            Button btn = new Button
            {
                Content = label,
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(2, 0, 0, 0),
                Background = MediaBrushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = new SolidColorBrush(ColTextSecondary),
                FontSize = 11,
                Cursor = Cursors.Hand
            };

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "bd";
            bd.SetValue(Border.BackgroundProperty, MediaBrushes.Transparent);
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;

            Trigger hover = new Trigger { Property = Button.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(ColSurfaceHover), "bd"));
            hover.Setters.Add(new Setter(Button.ForegroundProperty, new SolidColorBrush(ColTextPrimary)));
            tpl.Triggers.Add(hover);

            btn.Template = tpl;
            return btn;
        }

        private void BuildTrayIcon()
        {
            _trayIcon = new WinForms.NotifyIcon();
            _trayIcon.Text = "Notigravity";
            _trayIcon.Icon = CreateTrayIcon(System.Drawing.Color.FromArgb(107, 109, 120), false);
            _trayIcon.Visible = true;
            _trayIcon.MouseClick += delegate(object s, WinForms.MouseEventArgs e)
            {
                if (e.Button == WinForms.MouseButtons.Left)
                {
                    if (IsVisible) HideToTray();
                    else ShowFromTray();
                }
            };

            WinForms.ContextMenuStrip menu = new WinForms.ContextMenuStrip();
            menu.Items.Add("แสดง / ซ่อน Notigravity", null, delegate
            {
                if (IsVisible) HideToTray();
                else ShowFromTray();
            });
            menu.Items.Add("ย่อเป็นแถบเล็ก / ขยาย", null, delegate
            {
                bool collapse = !_settings.collapsed;
                if (collapse && _isMaximized)
                {
                    _wasMaximizedBeforeCollapse = true;
                    SetMaximized(false);
                    UpdateLayout();
                }
                else if (collapse)
                {
                    _wasMaximizedBeforeCollapse = false;
                }
                _settings.collapsed = collapse;
                NotifierPaths.SaveSettings(_settings);
                ShowFromTray();
                TransitionMode(collapse);
            });
            _trayDndItem = new WinForms.ToolStripMenuItem("โหมดห้ามรบกวน / เล่นเกม")
            {
                CheckOnClick = true,
                Checked = _settings.manualDoNotDisturb
            };
            _trayDndItem.Click += delegate
            {
                _settings.manualDoNotDisturb = _trayDndItem.Checked;
                if (_chkDnd != null) _chkDnd.IsChecked = _settings.manualDoNotDisturb;
                NotifierPaths.SaveSettings(_settings);
            };
            menu.Items.Add(_trayDndItem);
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add("ทดสอบ: ทำงานเสร็จ", null, delegate { TriggerTest("done"); });
            menu.Items.Add("ทดสอบ: รอคำตอบ", null, delegate { TriggerTest("ask"); });
            menu.Items.Add("ทดสอบ: Error", null, delegate { TriggerTest("error"); });
            menu.Items.Add(new WinForms.ToolStripSeparator());
            menu.Items.Add("ออกจากโปรแกรม", null, delegate
            {
                _isExiting = true;
                Close();
            });
            _trayIcon.ContextMenuStrip = menu;
        }

        private void UpdateTrayIconVisual()
        {
            string st = string.IsNullOrEmpty(_state.status) ? "idle" : _state.status;
            if (st == _lastTrayColorKey) return;
            _lastTrayColorKey = st;

            MediaColor mc = ColorForStatus(st);
            bool showDot = st != "idle";
            try
            {
                System.Drawing.Icon old = _trayIcon.Icon;
                _trayIcon.Icon = CreateTrayIcon(System.Drawing.Color.FromArgb(mc.R, mc.G, mc.B), showDot);
                _trayIcon.Text = "Notigravity · " + LabelForStatus(st);
                if (old != null) old.Dispose();
            }
            catch { }
        }

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool DestroyIcon(IntPtr handle);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern IntPtr CreateIconFromResourceEx(
            byte[] pbIconBits,
            uint cbIconBits,
            bool fIcon,
            uint dwVersion,
            int cxDesired,
            int cyDesired,
            uint uFlags);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int nIndex);

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            ApplyCrispWindowIcons();
        }

        private void ApplyCrispWindowIcons()
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return;

                // Use crisp high-res frames for taskbar (ICON_BIG) and title/alt-tab (ICON_SMALL)
                int bigSize = Math.Max(48, GetSystemMetrics(11));     // SM_CXICON
                int smallSize = Math.Max(32, GetSystemMetrics(49));   // SM_CXSMICON

                byte[] bigBytes = AssetLoader.LoadIcoFrameBytes(bigSize);
                if (bigBytes != null)
                {
                    IntPtr hBig = CreateIconFromResourceEx(bigBytes, (uint)bigBytes.Length, true, 0x00030000, bigSize, bigSize, 0);
                    if (hBig != IntPtr.Zero)
                    {
                        if (_hIconBig != IntPtr.Zero) DestroyIcon(_hIconBig);
                        _hIconBig = hBig;
                        SendMessage(hwnd, 0x0080, (IntPtr)1, _hIconBig); // WM_SETICON, ICON_BIG
                    }
                }

                byte[] smallBytes = AssetLoader.LoadIcoFrameBytes(smallSize);
                if (smallBytes != null)
                {
                    IntPtr hSmall = CreateIconFromResourceEx(smallBytes, (uint)smallBytes.Length, true, 0x00030000, smallSize, smallSize, 0);
                    if (hSmall != IntPtr.Zero)
                    {
                        if (_hIconSmall != IntPtr.Zero) DestroyIcon(_hIconSmall);
                        _hIconSmall = hSmall;
                        SendMessage(hwnd, 0x0080, (IntPtr)0, _hIconSmall); // WM_SETICON, ICON_SMALL
                    }
                }
            }
            catch { }
        }

        private System.Drawing.Icon CreateTrayIcon(System.Drawing.Color dotColor, bool showDot)
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.Clear(System.Drawing.Color.Transparent);

                // Dark rounded square matching Antigravity
                using (GraphicsPath gp = new GraphicsPath())
                {
                    float r = 7f, d = r * 2f;
                    gp.AddArc(1, 1, d, d, 180, 90);
                    gp.AddArc(31 - d, 1, d, d, 270, 90);
                    gp.AddArc(31 - d, 31 - d, d, d, 0, 90);
                    gp.AddArc(1, 31 - d, d, d, 90, 90);
                    gp.CloseFigure();
                    using (SolidBrush bg = new SolidBrush(System.Drawing.Color.FromArgb(255, 17, 17, 20)))
                    {
                        g.FillPath(bg, gp);
                    }
                    using (System.Drawing.Pen ring = new System.Drawing.Pen(System.Drawing.Color.FromArgb(255, 50, 52, 62), 1.5f))
                    {
                        g.DrawPath(ring, gp);
                    }
                }

                // Real Nano Banana Notigravity mark
                if (_markBitmap != null)
                {
                    g.DrawImage(_markBitmap, 4.5f, 4.5f, 23f, 23f);
                }

                // Optional tiny live status dot
                if (showDot)
                {
                    using (SolidBrush cut = new SolidBrush(System.Drawing.Color.FromArgb(255, 17, 17, 20)))
                    {
                        g.FillEllipse(cut, 20, 20, 12, 12);
                    }
                    using (SolidBrush dot = new SolidBrush(dotColor))
                    {
                        g.FillEllipse(dot, 22, 22, 8, 8);
                    }
                }

                IntPtr hIcon = bmp.GetHicon();
                System.Drawing.Icon cloned = (System.Drawing.Icon)System.Drawing.Icon.FromHandle(hIcon).Clone();
                DestroyIcon(hIcon);
                return cloned;
            }
        }

        private void HideToTray()
        {
            Hide();
        }

        private void ShowFromTray()
        {
            Show();
            WindowState = WindowState.Normal;
            Activate();
        }

        private void OnWindowClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (!_isExiting)
            {
                e.Cancel = true;
                HideToTray();
                return;
            }
            if (_saveSettingsTimer != null) _saveSettingsTimer.Stop();
            if (_refreshTimer != null) _refreshTimer.Stop();
            if (_wakeReg != null) _wakeReg.Unregister(null);
            if (_wakeEvent != null) _wakeEvent.Close();
            if (_markBitmap != null) _markBitmap.Dispose();
            if (_hIconBig != IntPtr.Zero) { DestroyIcon(_hIconBig); _hIconBig = IntPtr.Zero; }
            if (_hIconSmall != IntPtr.Zero) { DestroyIcon(_hIconSmall); _hIconSmall = IntPtr.Zero; }
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
        }

        private bool IsStartupEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegKey, false))
                {
                    return key != null && (key.GetValue(RunRegName) != null || key.GetValue("AgyNotifierWidget") != null);
                }
            }
            catch { return false; }
        }

        private void SetStartupEnabled(bool enable)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegKey, true))
                {
                    if (key == null) return;
                    key.DeleteValue("AgyNotifierWidget", false);
                    if (enable)
                    {
                        string exe = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "AgyNotifier.exe");
                        key.SetValue(RunRegName, "\"" + exe + "\"");
                    }
                    else
                    {
                        key.DeleteValue(RunRegName, false);
                    }
                }
            }
            catch (Exception ex)
            {
                NotifierPaths.LogError("StartupRegistry", ex);
            }
        }

        private static bool MatchesFilter(NotifyEvent ev, string filter)
        {
            if (filter == "all") return true;
            if (filter == "done") return ev.kind == "done" || ev.kind == "tool";
            if (filter == "ask") return ev.kind == "ask" || ev.kind == "warning";
            if (filter == "error") return ev.kind == "error";
            if (filter == "session") return ev.kind == "session" || ev.kind == "canceled";
            return true;
        }

        private static MediaColor TintSurface(MediaColor baseColor, MediaColor accent, double strength)
        {
            if (strength <= 0 || accent == ColIdle || accent == ColTextMuted) return baseColor;
            double s = Math.Min(1.0, strength);
            double inv = 1.0 - s;
            byte r = (byte)Math.Round(baseColor.R * inv + accent.R * s);
            byte g = (byte)Math.Round(baseColor.G * inv + accent.G * s);
            byte b = (byte)Math.Round(baseColor.B * inv + accent.B * s);
            return MediaColor.FromRgb(r, g, b);
        }

        private static MediaColor ColorForStatus(string status)
        {
            if (status == "working") return ColWorking;
            if (status == "waiting" || status == "paused") return ColAsk;
            if (status == "done") return ColDone;
            if (status == "error") return ColError;
            if (status == "canceled") return ColTextMuted;
            return ColIdle;
        }

        private static string LabelForStatus(string status)
        {
            if (status == "working") return "กำลังทำงาน";
            if (status == "waiting") return "รอคำตอบ";
            if (status == "paused") return "หยุดชั่วคราว";
            if (status == "done") return "เสร็จสิ้น";
            if (status == "error") return "มี Error";
            if (status == "canceled") return "ยกเลิกแล้ว";
            return "พร้อมทำงาน";
        }

        private static MediaColor ColorForKind(string kind)
        {
            if (kind == "done") return ColDone;
            if (kind == "error") return ColError;
            if (kind == "ask" || kind == "warning") return ColAsk;
            if (kind == "session") return ColSession;
            if (kind == "tool") return ColWorking;
            return ColIdle;
        }

        private static string GeoForKind(string kind)
        {
            if (kind == "done") return GeoCheck;
            if (kind == "error") return GeoAlert;
            if (kind == "ask") return GeoHelp;
            if (kind == "warning") return GeoWarn;
            if (kind == "session") return GeoSpark;
            if (kind == "tool") return GeoTerm;
            if (kind == "canceled") return GeoStop;
            return GeoCheck;
        }

        private long GetCtxLimit()
        {
            return _settings != null && _settings.contextLimitTokens > 0 ? _settings.contextLimitTokens : 524288;
        }

        private double CalcCtxPercent(long tokens)
        {
            long limit = GetCtxLimit();
            double pct = (tokens * 100.0) / limit;
            if (pct < 0) pct = 0;
            if (pct > 100.0) pct = 100.0;
            return pct;
        }

        private Border BuildContextBar(long ctx, long input, long cache, double height)
        {
            long limit = GetCtxLimit();
            double totalRatio = Math.Max(0.0, Math.Min(1.0, (double)ctx / limit));
            double pct = totalRatio * 100.0;

            // Exact Antigravity 2-tone monochrome bar (#BCBBBD + #77777A on #1D1D21 track)
            MediaColor seg1Col = ColCtxPrimary;
            MediaColor seg2Col = ColCtxSecondary;
            if (pct >= 90.0)
            {
                seg1Col = ColError;
                seg2Col = MediaColor.FromRgb(160, 68, 68);
            }
            else if (pct >= 75.0)
            {
                seg1Col = ColAsk;
                seg2Col = MediaColor.FromRgb(168, 128, 32);
            }

            // Use star-weighted Grid so the bar scales fluidly with window resize!
            double seg1Share = 0.0;
            double seg2Share = 0.0;
            if (totalRatio > 0.0)
            {
                if (input > 0 && cache > 0)
                {
                    double rawIn = totalRatio * ((double)input / (input + cache));
                    // Give fresh input a subtle readable pill tip (~14% of filled bar, capped at 5%) like Antigravity
                    seg1Share = Math.Max(rawIn, Math.Min(totalRatio * 0.16, 0.055));
                    seg2Share = Math.Max(0.0, totalRatio - seg1Share);
                }
                else
                {
                    seg1Share = totalRatio;
                }
            }
            double emptyShare = Math.Max(0.0, 1.0 - seg1Share - seg2Share);

            double radius = height / 2.0;
            Border track = new Border
            {
                Height = height,
                CornerRadius = new CornerRadius(radius),
                Background = new SolidColorBrush(ColCtxTrack),
                ClipToBounds = true
            };

            Grid bar = new Grid();
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0001, seg1Share), GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0001, seg2Share), GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0001, emptyShare), GridUnitType.Star) });

            if (seg1Share > 0.0)
            {
                Border s1 = new Border
                {
                    Background = new SolidColorBrush(seg1Col),
                    CornerRadius = seg2Share > 0 ? new CornerRadius(radius, 0, 0, radius) : new CornerRadius(radius)
                };
                Grid.SetColumn(s1, 0);
                bar.Children.Add(s1);
            }
            if (seg2Share > 0.0)
            {
                Border s2 = new Border
                {
                    Background = new SolidColorBrush(seg2Col),
                    CornerRadius = new CornerRadius(0, 0, 0, 0)
                };
                Grid.SetColumn(s2, 1);
                bar.Children.Add(s2);
            }

            track.Child = bar;
            return track;
        }

        private static string FormatPctText(double pct)
        {
            if (pct > 0 && pct < 1.0) return "<1%";
            return ((int)Math.Round(pct)).ToString() + "%";
        }

        private string FormatCtxPercent(long tokens)
        {
            return FormatPctText(CalcCtxPercent(tokens));
        }

        private static string FormatLimitLabel(long limit)
        {
            if (limit == 200000) return "200K";
            if (limit == 262144) return "256K";
            if (limit == 524288) return "512K";
            if (limit == 1048576) return "1M";
            return FormatTokens(limit);
        }

        private static string FormatTokens(long tokens)
        {
            if (tokens >= 1000000) return (tokens / 1000000.0).ToString("0.0") + "M";
            if (tokens >= 1000) return (tokens / 1000.0).ToString("0.0") + "K";
            return tokens.ToString();
        }

        private string FormatTokenBreakdown(long ctx, long input, long cache, long output)
        {
            long limit = GetCtxLimit();
            double pct = (ctx * 100.0) / limit;
            string s = string.Format("Context: {0:N0} / {1} tokens ({2:0.0}%)", ctx, FormatLimitLabel(limit), pct);
            List<string> parts = new List<string>();
            if (input > 0) parts.Add(string.Format("In {0:N0}", input));
            if (cache > 0) parts.Add(string.Format("Cache {0:N0}", cache));
            if (output > 0) parts.Add(string.Format("Out {0:N0}", output));
            if (parts.Count > 0) s += " · " + string.Join(" · ", parts.ToArray());
            return s;
        }

        private static string RelativeTime(long ms)
        {
            TimeSpan diff = DateTime.Now - NotifierPaths.FromMs(ms);
            if (diff.TotalSeconds < 10) return "เมื่อสักครู่";
            if (diff.TotalSeconds < 60) return ((int)diff.TotalSeconds).ToString() + " วิ";
            if (diff.TotalMinutes < 60) return ((int)diff.TotalMinutes).ToString() + " นาที";
            if (diff.TotalHours < 24) return ((int)diff.TotalHours).ToString() + " ชม.";
            return NotifierPaths.FromMs(ms).ToString("dd/MM HH:mm");
        }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            bool createdNew;
            Mutex running = new Mutex(true, NotifierPaths.RunningMutexName, out createdNew);
            if (!createdNew)
            {
                NotifierPaths.SignalWake();
                return;
            }

            try
            {
                Application app = new Application();
                NotifierWindow win = new NotifierWindow();
                app.Run(win);
            }
            finally
            {
                try { running.ReleaseMutex(); } catch { }
                running.Close();
            }
        }
    }
}
