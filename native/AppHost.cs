using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace YunMingChaoFullscreen
{
    internal static class AppLog
    {
        private static readonly object Gate = new object();
        private static string _file;
        private static UTF8Encoding _utf8 = new UTF8Encoding(false);

        internal static string FilePath
        {
            get { return _file; }
        }

        internal static void Init(string file)
        {
            _file = file;
            string dir = Path.GetDirectoryName(file);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            lock (Gate)
            {
                try
                {
                    if (File.Exists(file) && new FileInfo(file).Length > 2 * 1024 * 1024)
                    {
                        string old = file + ".1";
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(file, old);
                    }
                }
                catch { }
            }
            Info("---- application start ----");
        }

        internal static void Info(string message)
        {
            if (string.IsNullOrEmpty(_file)) return;
            lock (Gate)
            {
                try
                {
                    File.AppendAllText(
                        _file,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + message + "\r\n",
                        _utf8);
                }
                catch { }
            }
        }
    }

    internal sealed class SmokeOptions
    {
        internal bool Enabled;
        internal bool SetMarker;
        internal bool ExpectMarker;
        internal bool KeepAlive;
        internal bool TestPopup;
        internal int WaitMs = 14000;
        internal string OutputDir;

        internal static SmokeOptions Parse(string[] args)
        {
            SmokeOptions options = new SmokeOptions();
            string dirArg = null;
            bool waitArgSet = false;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string arg = args[i] ?? string.Empty;
                    if (arg == "--smoke-test") options.Enabled = true;
                    else if (arg.StartsWith("--smoke-test=", StringComparison.Ordinal))
                    {
                        options.Enabled = true;
                        dirArg = arg.Substring("--smoke-test=".Length).Trim('"');
                    }
                    else if (arg == "--smoke-set-marker") options.SetMarker = true;
                    else if (arg == "--smoke-expect-marker") options.ExpectMarker = true;
                    else if (arg == "--smoke-keep-alive") options.KeepAlive = true;
                    else if (arg == "--smoke-popup") options.TestPopup = true;
                    else if (arg.StartsWith("--smoke-wait=", StringComparison.Ordinal))
                    {
                        int parsed;
                        if (int.TryParse(arg.Substring("--smoke-wait=".Length), out parsed))
                        {
                            options.WaitMs = parsed;
                            waitArgSet = true;
                        }
                    }
                }
            }
            if (!options.Enabled) return options;

            if (!waitArgSet)
            {
                int envWait;
                if (int.TryParse(Environment.GetEnvironmentVariable("YMC_SMOKE_WAIT_MS"), out envWait))
                    options.WaitMs = envWait;
            }
            if (options.WaitMs < 1500) options.WaitMs = 1500;
            if (options.WaitMs > 120000) options.WaitMs = 120000;

            if (string.IsNullOrEmpty(dirArg)) dirArg = Environment.GetEnvironmentVariable("YMC_SMOKE_DIR");
            if (string.IsNullOrEmpty(dirArg))
                dirArg = Path.Combine(Path.GetTempPath(), "YunMingChaoSmoke-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            options.OutputDir = Path.GetFullPath(dirArg);
            Directory.CreateDirectory(options.OutputDir);
            return options;
        }
    }

    internal static class RuntimeBootstrap
    {
        private static UTF8Encoding _utf8 = new UTF8Encoding(false);

        internal static string EnsureLoader(string rootDir, out string note)
        {
            note = string.Empty;
            string overrideDir = Environment.GetEnvironmentVariable("YMC_RUNTIME_DIR");
            string[] candidates = new string[]
            {
                string.IsNullOrEmpty(overrideDir) ? null : overrideDir,
                Path.Combine(rootDir, "Runtime", "webview2-1.0.4402.50"),
                Path.Combine(Path.GetTempPath(), "YunMingChaoFullscreen", "Runtime", "webview2-1.0.4402.50")
            };
            Exception last = null;
            for (int i = 0; i < candidates.Length; i++)
            {
                string dir = candidates[i];
                if (string.IsNullOrEmpty(dir)) continue;
                try
                {
                    Directory.CreateDirectory(dir);
                    string dest = Path.Combine(dir, "WebView2Loader.dll");
                    byte[] bytes;
                    using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("YMC.WebView2Loader.dll"))
                    {
                        if (stream == null) throw new InvalidOperationException("缺少内嵌 WebView2Loader 资源");
                        bytes = new byte[stream.Length];
                        int offset = 0;
                        while (offset < bytes.Length)
                        {
                            int read = stream.Read(bytes, offset, bytes.Length - offset);
                            if (read <= 0) break;
                            offset += read;
                        }
                    }
                    bool ok = File.Exists(dest) && new FileInfo(dest).Length == bytes.Length;
                    if (!ok)
                    {
                        string temp = dest + "." + Process.GetCurrentProcess().Id + ".tmp";
                        File.WriteAllBytes(temp, bytes);
                        if (File.Exists(dest)) File.Delete(dest);
                        File.Move(temp, dest);
                    }
                    NativeMethods.SetDllDirectory(dir);
                    note = dir;
                    return dir;
                }
                catch (Exception ex)
                {
                    last = ex;
                }
            }
            throw new InvalidOperationException("无法释放 WebView2 加载器: " + (last == null ? "未知错误" : last.Message), last);
        }
    }

    internal static class AppHost
    {
        internal const string StartUrl = "https://mc.kurogames.com/cloud/";
        internal const string DefaultTitle = "云·鸣潮 全屏版";

        internal static void Run(string[] args)
        {
            Stopwatch startupClock = Stopwatch.StartNew();
            string rootNote;
            string rootDir = DataRootResolver.ResolveRoot(out rootNote);

            string userData = Environment.GetEnvironmentVariable("YMC_USER_DATA");
            if (string.IsNullOrEmpty(userData)) userData = Path.Combine(rootDir, "UserData");
            userData = Path.GetFullPath(userData);
            Directory.CreateDirectory(userData);

            string logDir = Environment.GetEnvironmentVariable("YMC_LOG_DIR");
            if (string.IsNullOrEmpty(logDir)) logDir = Path.Combine(rootDir, "logs");
            AppLog.Init(Path.Combine(logDir, "app.log"));
            NetworkMonitor.WarmDnsInBackground();

            // Give our own process tree CPU precedence over ordinary background work.
            // This is process-local and never changes system-wide settings.
            string priority = "Normal";
            try
            {
                Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.High;
                priority = "High";
            }
            catch
            {
                try
                {
                    Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.AboveNormal;
                    priority = "AboveNormal";
                }
                catch { }
            }

            string runtimeNote;
            string runtimeDir = RuntimeBootstrap.EnsureLoader(rootDir, out runtimeNote);
            CoreWebView2Environment.SetLoaderDllFolderPath(runtimeDir);

            string browserVersion;
            try
            {
                browserVersion = CoreWebView2Environment.GetAvailableBrowserVersionString();
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("未检测到可用的 WebView2 Runtime: " + ex.Message, ex);
            }

            SmokeOptions smoke = SmokeOptions.Parse(args);
            AppLog.Info("version=" + Program.AppVersion + " webview2=" + browserVersion +
                        " priority=" + priority + " userData=" + userData + " runtime=" + runtimeDir +
                        " rootKind=" + rootNote + " smoke=" + (smoke.Enabled ? smoke.OutputDir : "off"));
            if (Array.IndexOf(args ?? new string[0], "--diag-only") >= 0)
            {
                AppLog.Info("diag-only startup path completed without creating a window");
                return;
            }

            using (KioskForm form = new KioskForm(startupClock, userData, rootDir, browserVersion, priority, smoke))
            {
                Application.Run(form);
            }
            AppLog.Info("process exit");
        }
    }

    internal sealed class KioskForm : Form
    {
        private const string StartUrl = AppHost.StartUrl;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private readonly Stopwatch _startupClock;
        private readonly string _userDataFolder;
        private readonly string _rootDir;
        private readonly string _browserVersion;
        private readonly string _priorityName;
        private readonly SmokeOptions _smoke;

        private readonly Panel _panel;
        private CoreWebView2Environment _environment;
        private CoreWebView2Controller _controller;
        private CoreWebView2 _core;
        private string _injectedScript;

        private readonly Timer _retryTimer;
        private readonly Timer _smokeTimer;
        private readonly Timer _navWatchdogTimer;
        private readonly Timer _priorityTimer;
        private int _retryCount;
        private int _successfulNavigations;
        private bool _lastNavigationSuccess;
        private bool _navigationPending;
        private int _navigationTimeouts;
        private long _lastNavigationMs = -1;
        private long _firstContentMs = -1;
        private bool _hadContent;
        private readonly List<Form> _childWindows = new List<Form>();
        private readonly Stopwatch _navigationClock = new Stopwatch();
        private readonly DateTime _createdUtc = DateTime.UtcNow;

        private NotifyIcon _trayIcon;
        private Icon _trayIconImage;
        private ContextMenuStrip _trayMenu;
        private bool _topMostActive;
        private bool _displayHook;
        private bool _networkHook;
        private bool _sleepPrevented;
        private bool _useSystemProxy;

        private bool _closing;
        private bool _allowClose;
        private bool _exitStarted;
        private bool _recovering;
        private bool _smokeDone;
        private bool _smokeTimerStarted;
        private DateTime _lastRecoveryUtc = DateTime.MinValue;
        private long _windowShownMs = -1;
        private NetworkMonitor _networkMonitor;
        private bool _monitorDegraded;
        private int _monitorLastFailures;
        private int _lastBoosted = -1;

        internal KioskForm(
            Stopwatch startupClock,
            string userDataFolder,
            string rootDir,
            string browserVersion,
            string priorityName,
            SmokeOptions smoke)
        {
            _startupClock = startupClock;
            _userDataFolder = userDataFolder;
            _rootDir = rootDir;
            _browserVersion = browserVersion;
            _priorityName = priorityName;
            _smoke = smoke;

            Text = AppHost.DefaultTitle;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.FromArgb(5, 7, 11);
            DoubleBuffered = true;
            KeyPreview = true;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            _panel = new Panel();
            _panel.Dock = DockStyle.Fill;
            _panel.BackColor = Color.FromArgb(5, 7, 11);
            _panel.Margin = Padding.Empty;
            _panel.Resize += delegate { UpdateControllerBounds(); };
            Controls.Add(_panel);

            _retryTimer = new Timer();
            _retryTimer.Interval = 2000;
            _retryTimer.Tick += OnRetryTick;

            _smokeTimer = new Timer();
            _smokeTimer.Tick += OnSmokeTick;

            _navWatchdogTimer = new Timer();
            _navWatchdogTimer.Interval = 2000;
            _navWatchdogTimer.Tick += OnNavigationWatchdogTick;

            _priorityTimer = new Timer();
            _priorityTimer.Interval = 4000;
            _priorityTimer.Tick += OnPriorityTick;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                Rectangle bounds = Screen.PrimaryScreen.Bounds;
                Bounds = bounds;
                WindowState = FormWindowState.Maximized;
            }
            catch { }
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            try
            {
                EnforceFullscreen(true);
                SetTopMost(true);
                _windowShownMs = _startupClock.ElapsedMilliseconds;
                AppLog.Info("window shown ms=" + _windowShownMs + " bounds=" + BoundsToString(Bounds) +
                            " screen=" + BoundsToString(Screen.PrimaryScreen.Bounds));

                NativeMethods.SetThreadExecutionState(
                    NativeMethods.ES_CONTINUOUS | NativeMethods.ES_DISPLAY_REQUIRED | NativeMethods.ES_SYSTEM_REQUIRED);
                _sleepPrevented = true;
                _useSystemProxy = DataRootResolver.UseSystemProxy();

                InitializeTray();
                SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
                _displayHook = true;
                NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;
                _networkHook = true;

                await InitializeWebViewAsync();
                if (!_closing)
                {
                    _navWatchdogTimer.Start();
                    _networkMonitor = new NetworkMonitor(OnConnectivityProbe, _useSystemProxy);
                    _networkMonitor.Start();
                    _priorityTimer.Start();
                }
            }
            catch (Exception ex)
            {
                AppLog.Info("startup failure: " + ex);
                MessageBox.Show(
                    "无法初始化云·鸣潮全屏窗口。\r\n\r\n" + ex.Message +
                    "\r\n\r\n请确认已安装 Microsoft Edge WebView2 Runtime。",
                    "云鸣潮全屏版",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                _allowClose = true;
                _closing = true;
                Close();
            }
        }

        private void InitializeTray()
        {
            try
            {
                _trayIconImage = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                _trayMenu = new ContextMenuStrip();
                ToolStripMenuItem backItem = new ToolStripMenuItem("返回全屏游戏");
                backItem.Click += delegate { ActivateKiosk(); };
                ToolStripMenuItem proxyItem = new ToolStripMenuItem("使用系统代理（梯子）");
                proxyItem.Checked = _useSystemProxy;
                proxyItem.CheckOnClick = false;
                proxyItem.Click += delegate
                {
                    bool next = !_useSystemProxy;
                    string msg = next
                        ? "开启后会通过系统代理（梯子）访问云·鸣潮。国内云游戏走梯子通常会导致延迟高、画质变糊。\r\n\r\n确定开启并重启客户端吗？"
                        : "关闭后直连云·鸣潮（推荐，延迟最低、画质更清晰）。\r\n\r\n是否现在重启客户端使直连生效？";
                    DialogResult r = MessageBox.Show(this, msg, "云·鸣潮 网络模式",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                    if (r == DialogResult.Yes)
                    {
                        DataRootResolver.SetUseSystemProxy(next);
                        AppLog.Info("proxy mode changed useSystemProxy=" + next + "; restarting");
                        RestartApp();
                    }
                    else
                    {
                        AppLog.Info("proxy mode change cancelled by user");
                    }
                };
                ToolStripMenuItem directTipItem = new ToolStripMenuItem(
                    _useSystemProxy ? "当前：系统代理" : "当前：直连（不走梯子）");
                directTipItem.Enabled = false;
                ToolStripMenuItem reloadItem = new ToolStripMenuItem("重新连接云·鸣潮");
                reloadItem.Click += delegate { ReloadFromTray(); };
                ToolStripMenuItem exitItem = new ToolStripMenuItem("退出（保存登录）");
                exitItem.Click += delegate { BeginExit(); };
                _trayMenu.Items.Add(backItem);
                _trayMenu.Items.Add(reloadItem);
                _trayMenu.Items.Add(new ToolStripSeparator());
                _trayMenu.Items.Add(proxyItem);
                _trayMenu.Items.Add(directTipItem);
                _trayMenu.Items.Add(new ToolStripSeparator());
                _trayMenu.Items.Add(exitItem);
                _trayIcon = new NotifyIcon();
                _trayIcon.Icon = _trayIconImage;
                _trayIcon.Text = "云·鸣潮 全屏版";
                _trayIcon.ContextMenuStrip = _trayMenu;
                _trayIcon.Visible = true;
                _trayIcon.DoubleClick += delegate { ActivateKiosk(); };
            }
            catch (Exception ex)
            {
                AppLog.Info("tray init failed: " + ex.Message);
            }
        }

        private string BuildBrowserArguments()
        {
            string args = string.Join(" ", new string[]
            {
                "--enable-quic",
                "--enable-tcp-fast-open",
                "--disk-cache-size=1073741824",
                "--media-cache-size=536870912",
                "--enable-zero-copy",
                "--enable-gpu-rasterization",
                "--enable-oop-rasterization",
                "--enable-accelerated-video-decode",
                "--force_high_performance_gpu",
                "--autoplay-policy=no-user-gesture-required",
                "--disable-background-timer-throttling",
                "--disable-renderer-backgrounding",
                "--disable-backgrounding-occluded-windows",
                "--disable-features=CalculateNativeWinOcclusion",
                "--disable-platform-accessibility-integration",
                "--lang=zh-CN"
            });
            if (!_useSystemProxy)
            {
                args += " --no-proxy-server --proxy-bypass-list=*";
            }
            return args;
        }

        private async Task<CoreWebView2Environment> CreateEnvironmentAsync()
        {
            CoreWebView2EnvironmentOptions options =
                new CoreWebView2EnvironmentOptions(BuildBrowserArguments(), "zh-CN", null, false);
            options.EnableTrackingPrevention = true;
            options.AreBrowserExtensionsEnabled = false;
            options.IsCustomCrashReportingEnabled = false;
            CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, _userDataFolder, options);
            env.BrowserProcessExited += delegate
            {
                if (!_closing)
                {
                    AppLog.Info("environment browser process exited");
                    ScheduleRecovery("browser-exit");
                }
            };
            return env;
        }

        private string LoadInjectedScript()
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("YMC.injected.js"))
            {
                if (stream == null) return string.Empty;
                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                {
                    return reader.ReadToEnd();
                }
            }
        }

        private async Task InitializeWebViewAsync()
        {
            if (_closing) return;
            if (_environment == null) _environment = await CreateEnvironmentAsync();
            if (_closing) return;

            CoreWebView2Controller controller =
                await _environment.CreateCoreWebView2ControllerAsync(_panel.Handle);
            if (_closing)
            {
                try { controller.Close(); } catch { }
                return;
            }

            _controller = controller;
            _controller.DefaultBackgroundColor = Color.FromArgb(255, 5, 7, 11);
            _controller.AllowExternalDrop = false;
            _controller.Bounds = _panel.ClientRectangle;
            _controller.IsVisible = true;
            _controller.AcceleratorKeyPressed += OnAcceleratorKeyPressed;
            _controller.ZoomFactorChanged += delegate
            {
                try
                {
                    if (_controller != null && Math.Abs(_controller.ZoomFactor - 1.0) > 0.001)
                        _controller.ZoomFactor = 1.0;
                }
                catch { }
            };

            CoreWebView2 core = _controller.CoreWebView2;
            _core = core;

            ConfigureSettings(core);
            core.NavigationStarting += OnNavigationStarting;
            core.NavigationCompleted += OnNavigationCompleted;
            core.NewWindowRequested += OnNewWindowRequested;
            core.PermissionRequested += OnPermissionRequested;
            core.DownloadStarting += OnDownloadStarting;
            core.ProcessFailed += OnProcessFailed;
            core.ContainsFullScreenElementChanged += delegate
            {
                try
                {
                    EnforceFullscreen(false);
                    UpdateControllerBounds();
                    AppLog.Info("html fullscreen element=" + core.ContainsFullScreenElement);
                }
                catch { }
            };

            if (string.IsNullOrEmpty(_injectedScript)) _injectedScript = LoadInjectedScript();
            if (!string.IsNullOrEmpty(_injectedScript))
                await core.AddScriptToExecuteOnDocumentCreatedAsync(_injectedScript);
            if (_closing) return;

            try
            {
                _controller.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
            }
            catch { }

            _navigationClock.Restart();
            _navigationPending = true;
            AppLog.Info("navigate start url=" + StartUrl + " env=" + _browserVersion);
            core.Navigate(StartUrl);
        }

        private static void ConfigureSettings(CoreWebView2 core)
        {
            CoreWebView2Settings s = core.Settings;
            s.AreDefaultContextMenusEnabled = false;
            s.AreDevToolsEnabled = false;
            s.AreBrowserAcceleratorKeysEnabled = false;
            s.IsStatusBarEnabled = false;
            s.IsZoomControlEnabled = false;
            s.IsPinchZoomEnabled = false;
            s.IsSwipeNavigationEnabled = false;
            // Keep the account/password helpers inside the same persistent profile so
            // an expired server session still has the phone number/password ready.
            s.IsGeneralAutofillEnabled = true;
            s.IsPasswordAutosaveEnabled = true;
            s.IsBuiltInErrorPageEnabled = false;
            s.AreHostObjectsAllowed = false;
            s.IsWebMessageEnabled = false;
            s.IsScriptEnabled = true;
            s.IsReputationCheckingRequired = true;
            try
            {
                core.Profile.IsGeneralAutofillEnabled = true;
                core.Profile.IsPasswordAutosaveEnabled = true;
            }
            catch { }
        }

        private static string HostOf(string rawUri)
        {
            try
            {
                Uri u = new Uri(rawUri);
                return u.Host.ToLowerInvariant();
            }
            catch
            {
                return string.Empty;
            }
        }

        private static string SafeUri(string rawUri)
        {
            try
            {
                Uri u = new Uri(rawUri);
                if (u.Scheme == "about") return rawUri;
                return u.Scheme + "://" + u.Host + u.AbsolutePath;
            }
            catch
            {
                return "(invalid-uri)";
            }
        }

        private static bool IsAllowedMainFrameUri(string rawUri)
        {
            Uri u;
            if (!Uri.TryCreate(rawUri, UriKind.Absolute, out u)) return false;
            if (u.Scheme.Equals("about", StringComparison.OrdinalIgnoreCase) && rawUri == "about:blank") return true;
            if (!u.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)) return false;
            string h = u.Host.ToLowerInvariant();
            if (h == "kurogames.com" || h.EndsWith(".kurogames.com")) return true;
            if (h == "kurogames.com.cn" || h.EndsWith(".kurogames.com.cn")) return true;
            if (h == "aki-game.com" || h.EndsWith(".aki-game.com")) return true;
            if (h == "aki-game2.com" || h.EndsWith(".aki-game2.com")) return true;
            if (h == "vlinkcloud.cn" || h.EndsWith(".vlinkcloud.cn")) return true;
            if (h == "qq.com" || h.EndsWith(".qq.com")) return true;
            if (h == "alipay.com" || h.EndsWith(".alipay.com") ||
                h == "tenpay.com" || h.EndsWith(".tenpay.com")) return true;
            return false;
        }

        private static bool IsTrustedOrigin(string rawUri)
        {
            Uri u;
            if (!Uri.TryCreate(rawUri, UriKind.Absolute, out u)) return false;
            if (!u.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)) return false;
            string h = u.Host.ToLowerInvariant();
            return h == "kurogames.com" || h.EndsWith(".kurogames.com") ||
                   h == "kurogame.com" || h.EndsWith(".kurogame.com") ||
                   h == "aki-game.com" || h.EndsWith(".aki-game.com") ||
                   h == "aki-game2.com" || h.EndsWith(".aki-game2.com") ||
                   h == "vlinkcloud.cn" || h.EndsWith(".vlinkcloud.cn") ||
                   h == "gamematrix.qq.com" || h == "pay.qq.com" ||
                   h == "alipay.com" || h.EndsWith(".alipay.com") ||
                   h == "tenpay.com" || h.EndsWith(".tenpay.com") ||
                   h == "weixin.qq.com" || h.EndsWith(".weixin.qq.com") ||
                   h == "qq.com" || h.EndsWith(".qq.com");
        }

        private void OnNavigationStarting(object sender, CoreWebView2NavigationStartingEventArgs e)
        {
            if (_closing) return;
            string uri = e.Uri ?? string.Empty;
            if (!IsAllowedMainFrameUri(uri))
            {
                e.Cancel = true;
                AppLog.Info("navigation blocked host=" + HostOf(uri) + " path=" + SafeUri(uri));
                return;
            }
            // After the landing page has loaded once, never auto-cancel/reload internal
            // navigations (queue, login redirect, game view, OAuth).
            _navigationClock.Restart();
            _navigationPending = !_hadContent;
            AppLog.Info("navigation start " + SafeUri(uri));
        }

        private void OnNavigationCompleted(object sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            bool tracked = _navigationPending || !_hadContent;
            _navigationPending = false;
            _lastNavigationSuccess = e.IsSuccess;
            _lastNavigationMs = _navigationClock.ElapsedMilliseconds;
            if (e.IsSuccess)
            {
                _retryCount = 0;
                _retryTimer.Stop();
                _successfulNavigations++;
                if (!_hadContent)
                {
                    _hadContent = true;
                    _firstContentMs = _startupClock.ElapsedMilliseconds;
                }
                AppLog.Info("navigation complete ms=" + _lastNavigationMs + " sinceStart=" + _firstContentMs +
                            " url=" + SafeUri(_core == null ? string.Empty : _core.Source));
                if (_smoke.Enabled && !_smokeTimerStarted)
                {
                    _smokeTimerStarted = true;
                    _smokeTimer.Interval = _smoke.WaitMs;
                    _smokeTimer.Start();
                }
            }
            else if (tracked)
            {
                AppLog.Info("initial navigation failed status=" + e.WebErrorStatus + " ms=" + _lastNavigationMs);
                ScheduleRetry();
            }
            else
            {
                AppLog.Info("subsequent navigation result success=" + e.IsSuccess +
                            " status=" + e.WebErrorStatus + " (no auto-reload)");
            }
        }

        private void ScheduleRetry()
        {
            if (_closing || _recovering || _hadContent) return;
            _retryCount++;
            int delay = Math.Min(5000, 1500 + _retryCount * 500);
            _retryTimer.Stop();
            _retryTimer.Interval = delay;
            _retryTimer.Start();
            AppLog.Info("retry scheduled in ms=" + delay + " attempt=" + _retryCount);
        }

        private void OnRetryTick(object sender, EventArgs e)
        {
            _retryTimer.Stop();
            if (_closing || _recovering || _core == null || _hadContent) return;
            try
            {
                AppLog.Info("initial load retry navigate url=" + StartUrl);
                _core.Navigate(StartUrl);
            }
            catch (Exception ex)
            {
                AppLog.Info("retry navigate failed: " + ex.Message);
                ScheduleRetry();
            }
        }

        private void OnNavigationWatchdogTick(object sender, EventArgs e)
        {
            // Watchdog ONLY guards the very first landing-page load. Once the page is up
            // and the user is logging in / queuing / playing, never call Stop() or
            // Navigate(StartUrl), because that would kick them out of the game session.
            if (_closing || _recovering || _hadContent || !_navigationPending || _core == null) return;
            if (_navigationClock.ElapsedMilliseconds < 30000) return;
            _navigationTimeouts++;
            _navigationPending = false;
            _lastNavigationSuccess = false;
            AppLog.Info("initial navigation stalled for ms=" + _navigationClock.ElapsedMilliseconds + "; retry");
            try { _core.Stop(); } catch { }
            ScheduleRetry();
        }

        private void OnPriorityTick(object sender, EventArgs e)
        {
            if (_closing) return;
            int boosted = ProcessTuner.BoostWebViewDescendants();
            if (boosted != _lastBoosted)
            {
                _lastBoosted = boosted;
                AppLog.Info("webview2 descendants boosted=" + boosted);
            }
            if (boosted > 0 && _priorityTimer.Interval != 15000)
                _priorityTimer.Interval = 15000;
        }

        private void OnNewWindowRequested(object sender, CoreWebView2NewWindowRequestedEventArgs e)
        {
            e.Handled = true;
            string uri = e.Uri ?? "about:blank";
            AppLog.Info("popup requested uri=" + SafeUri(uri) + " userInitiated=" + e.IsUserInitiated + " name=" + (e.Name ?? ""));
            CoreWebView2Deferral deferral = null;
            try { deferral = e.GetDeferral(); } catch { }
            if (deferral != null)
            {
                Task ignored = OpenPopupWindowAsync(e, uri, deferral);
            }
            else
            {
                FallbackPopupInMain(uri);
            }
        }

        private async Task OpenPopupWindowAsync(CoreWebView2NewWindowRequestedEventArgs e, string uri, CoreWebView2Deferral deferral)
        {
            PopupForm popup = null;
            try
            {
                if (_closing || _environment == null || IsDisposed) return;
                popup = new PopupForm(this, _environment);
                lock (_childWindows) { _childWindows.Add(popup); }
                popup.FormClosed += delegate { OnChildWindowClosed(popup); };
                popup.Show();
                popup.ActivateWindow();

                CoreWebView2 popupCore = await popup.CreateWebViewAsync();
                if (popupCore == null || _closing)
                {
                    try { popup.Close(); } catch { }
                    return;
                }
                e.NewWindow = popupCore;
                AppLog.Info("popup opened in visible fullscreen child window");
            }
            catch (Exception ex)
            {
                AppLog.Info("popup window failed: " + ex.Message + "; falling back to main window");
                try { if (popup != null && !popup.IsDisposed) popup.Close(); } catch { }
                FallbackPopupInMain(uri);
            }
            finally
            {
                try { deferral.Complete(); } catch { }
            }
        }

        private void OnChildWindowClosed(Form popup)
        {
            lock (_childWindows) { _childWindows.Remove(popup); }
            if (_closing || IsDisposed) return;
            AppLog.Info("child window closed; returning focus to main window");
            try { BeginInvoke(new Action(ActivateKiosk)); } catch { }
        }

        private void CloseAllChildWindows()
        {
            List<Form> list;
            lock (_childWindows) { list = new List<Form>(_childWindows); _childWindows.Clear(); }
            foreach (Form f in list)
            {
                try { if (f != null && !f.IsDisposed) f.Close(); } catch { }
            }
        }

        private void FallbackPopupInMain(string uri)
        {
            if (_closing || _core == null) return;
            if (!string.IsNullOrEmpty(uri) && IsAllowedMainFrameUri(uri))
            {
                AppLog.Info("popup fallback navigate main window to allowed uri");
                try { _core.Navigate(uri); } catch { }
            }
        }

        private void OnPermissionRequested(object sender, CoreWebView2PermissionRequestedEventArgs e)
        {
            string kind = e.PermissionKind.ToString();
            bool allow = IsTrustedOrigin(e.Uri) &&
                         (kind == "Autoplay" || kind == "ClipboardRead" || kind == "PointerLock");
            e.State = allow ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
            e.SavesInProfile = false;
            e.Handled = true;
        }

        private void OnDownloadStarting(object sender, CoreWebView2DownloadStartingEventArgs e)
        {
            e.Cancel = true;
            AppLog.Info("download blocked");
        }

        private void OnProcessFailed(object sender, CoreWebView2ProcessFailedEventArgs e)
        {
            AppLog.Info("process failed kind=" + e.ProcessFailedKind + " reason=" + e.Reason);
            if (_closing) return;
            CoreWebView2ProcessFailedKind kind = e.ProcessFailedKind;
            if (kind == CoreWebView2ProcessFailedKind.RenderProcessExited ||
                kind == CoreWebView2ProcessFailedKind.RenderProcessUnresponsive ||
                kind == CoreWebView2ProcessFailedKind.FrameRenderProcessExited ||
                kind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
            {
                ScheduleRecovery("process-failed:" + kind);
            }
        }

        private void ScheduleRecovery(string reason)
        {
            if (_closing || _recovering) return;
            if ((DateTime.UtcNow - _lastRecoveryUtc).TotalMilliseconds < 5000) return;
            _lastRecoveryUtc = DateTime.UtcNow;
            AppLog.Info("recovery scheduled reason=" + reason);
            Task ignored = RecoverWebViewAsync(reason);
        }

        private async Task RecoverWebViewAsync(string reason)
        {
            if (_recovering || _closing) return;
            _recovering = true;
            try
            {
                _retryTimer.Stop();
                CloseControllerOnly();
                _environment = null;
                await Task.Delay(1500);
                if (_closing) return;
                try
                {
                    await InitializeWebViewAsync();
                }
                catch (Exception ex)
                {
                    AppLog.Info("recovery init failed: " + ex.Message);
                }
                if (!_closing && _core == null)
                {
                    await Task.Delay(2500);
                    if (!_closing) await InitializeWebViewAsync();
                }
            }
            catch (Exception ex)
            {
                AppLog.Info("recovery error: " + ex);
            }
            finally
            {
                _recovering = false;
            }
        }

        private void CloseControllerOnly()
        {
            _navigationPending = false;
            CoreWebView2Controller old = _controller;
            _controller = null;
            _core = null;
            if (old != null)
            {
                try { old.AcceleratorKeyPressed -= OnAcceleratorKeyPressed; } catch { }
                try { old.Close(); } catch { }
                // Give the WebView2 browser process a moment to commit its profile
                // (cookies, localStorage, IndexedDB) before the host exits.
                try { System.Threading.Thread.Sleep(300); } catch { }
            }
        }

        private static bool IsBlockedBrowserShortcut(bool ctrl, bool alt, bool shift, Keys key)
        {
            if (key == Keys.F3 || key == Keys.F5 || key == Keys.F7 || key == Keys.F11 || key == Keys.F12)
                return true;
            if (key == Keys.BrowserBack || key == Keys.BrowserForward || key == Keys.BrowserHome ||
                key == Keys.BrowserRefresh || key == Keys.BrowserSearch || key == Keys.BrowserStop ||
                key == Keys.BrowserFavorites)
                return true;

            if (alt)
            {
                if (key == Keys.Left || key == Keys.Right || key == Keys.Home || key == Keys.D)
                    return true;
            }
            if (ctrl)
            {
                Keys code = key & Keys.KeyCode;
                if (shift)
                {
                    return code != Keys.Z;
                }
                if (code != Keys.A && code != Keys.C && code != Keys.V && code != Keys.X &&
                    code != Keys.Z && code != Keys.Y)
                    return true;
            }
            return false;
        }

        private void OnAcceleratorKeyPressed(object sender, CoreWebView2AcceleratorKeyPressedEventArgs e)
        {
            if (_closing) return;
            if (e.KeyEventKind != CoreWebView2KeyEventKind.KeyDown &&
                e.KeyEventKind != CoreWebView2KeyEventKind.SystemKeyDown)
                return;

            bool ctrl = (NativeMethods.GetKeyState(0x11) & 0x8000) != 0;
            bool alt = (NativeMethods.GetKeyState(0x12) & 0x8000) != 0;
            bool shift = (NativeMethods.GetKeyState(0x10) & 0x8000) != 0;
            Keys key = (Keys)((int)e.VirtualKey);

            // Alt+F4 is the clean, prompt-free exit. Flush the profile before closing.
            if (alt && key == Keys.F4)
            {
                e.Handled = true;
                AppLog.Info("exit hotkey alt+f4");
                BeginExit();
                return;
            }
            if (IsBlockedBrowserShortcut(ctrl, alt, shift, key))
            {
                e.Handled = true;
            }
        }

        private void UpdateControllerBounds()
        {
            if (_controller == null) return;
            try
            {
                Rectangle bounds = _panel.ClientRectangle;
                if (bounds.Width > 0 && bounds.Height > 0) _controller.Bounds = bounds;
            }
            catch { }
        }

        private void EnforceFullscreen(bool force)
        {
            try
            {
                Rectangle bounds = Screen.PrimaryScreen.Bounds;
                if (!force && WindowState == FormWindowState.Maximized && Bounds == bounds)
                {
                    UpdateControllerBounds();
                    return;
                }
                if (WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
                Bounds = bounds;
                WindowState = FormWindowState.Maximized;
                UpdateControllerBounds();
            }
            catch { }
        }

        private void SetTopMost(bool topMost)
        {
            if (_topMostActive == topMost || !IsHandleCreated) return;
            _topMostActive = topMost;
            NativeMethods.SetWindowPos(
                Handle,
                topMost ? NativeMethods.HWND_TOPMOST : NativeMethods.HWND_NOTOPMOST,
                0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }

        private void ActivateKiosk()
        {
            if (_closing) return;
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            EnforceFullscreen(true);
            Show();
            SetTopMost(true);
            Activate();
            NativeMethods.SetForegroundWindow(Handle);
            if (_controller != null)
            {
                try
                {
                    _controller.NotifyParentWindowPositionChanged();
                    _controller.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
                }
                catch { }
            }
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            if (_closing) return;
            EnforceFullscreen(false);
            SetTopMost(true);
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (_closing) return;
            // Step aside for Alt+Tab / Task Manager; the game itself is not throttled.
            SetTopMost(false);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Program.ShowMeMessage)
            {
                try { BeginInvoke(new Action(ActivateKiosk)); } catch { }
                return;
            }
            base.WndProc(ref m);
        }

        private void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            try { BeginInvoke(new Action(delegate { EnforceFullscreen(true); if (_topMostActive) SetTopMost(true); })); } catch { }
        }

        private void OnNetworkAvailabilityChanged(object sender, NetworkAvailabilityEventArgs e)
        {
            if (!e.IsAvailable) return;
            try
            {
                BeginInvoke(new Action(delegate
                {
                    ResumePendingNavigation("adapter available");
                }));
            }
            catch { }
        }

        private void OnConnectivityProbe(NetworkMonitorState state)
        {
            if (_closing || IsDisposed) return;
            try
            {
                BeginInvoke(new Action(delegate
                {
                    if (_closing || IsDisposed) return;
                    if (state.IsDegraded != _monitorDegraded)
                    {
                        _monitorDegraded = state.IsDegraded;
                        if (state.IsDegraded)
                        {
                            AppLog.Info("connectivity degraded rtt=" + state.LastRttMs + " error=" + state.LastError);
                        }
                        else
                        {
                            AppLog.Info("connectivity restored lastRtt=" + state.LastRttMs +
                                        " outageMs=" + state.LastOutageMs + " outages=" + state.OutageCount);
                            ResumePendingNavigation("connectivity restored");
                        }
                    }
                    else if (!state.IsDegraded && state.ConsecutiveFailures == 1 && _monitorLastFailures == 0)
                    {
                        AppLog.Info("connectivity probe failed once rtt=" + state.LastRttMs + " error=" + state.LastError);
                    }
                    _monitorLastFailures = state.ConsecutiveFailures;
                    if (_smoke.Enabled)
                    {
                        AppLog.Info("probe ok=" + state.LastProbeOk + " rttMs=" + state.LastRttMs +
                                    " failures=" + state.ConsecutiveFailures + " degraded=" + state.IsDegraded);
                    }
                }));
            }
            catch { }
        }

        private void ResumePendingNavigation(string reason)
        {
            if (_closing || _core == null || _recovering || _hadContent) return;
            if (!_retryTimer.Enabled && !_navigationPending && _lastNavigationSuccess) return;
            AppLog.Info("initial load resume navigation reason=" + reason);
            _retryTimer.Stop();
            _retryCount = 0;
            if (_navigationPending)
            {
                _navigationPending = false;
                try { _core.Stop(); } catch { }
            }
            try { _core.Navigate(StartUrl); } catch { }
        }

        private void ReloadFromTray()
        {
            if (_closing || _recovering || _core == null) return;
            AppLog.Info("manual reload from tray (current url=" + SafeUri(_core.Source) + ")");
            _retryTimer.Stop();
            _retryCount = 0;
            try { _core.Reload(); } catch { }
        }

        private void RestartApp()
        {
            if (_closing) return;
            try
            {
                string exe = Application.ExecutablePath;
                // Launch via cmd after a short delay so this process has exited and
                // released the single-instance mutex before the new one starts.
                ProcessStartInfo psi = new ProcessStartInfo(
                    "cmd.exe",
                    "/c ping -n 4 127.0.0.1 >nul & start \"\" \"" + exe + "\"");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                AppLog.Info("restart launch failed: " + ex.Message);
            }
            BeginExit();
        }

        private async void BeginExit()
        {
            if (_exitStarted) return;
            _exitStarted = true;
            _closing = true;
            AppLog.Info("exit requested");
            try
            {
                _retryTimer.Stop();
                _navWatchdogTimer.Stop();
                _priorityTimer.Stop();
                _smokeTimer.Stop();
                CloseAllChildWindows();
                if (_networkMonitor != null)
                {
                    _networkMonitor.Dispose();
                    _networkMonitor = null;
                }
                await Task.Delay(350);
            }
            catch (Exception ex)
            {
                AppLog.Info("exit flush error: " + ex.Message);
            }
            _allowClose = true;
            try
            {
                if (!IsDisposed) Close();
            }
            catch { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.WindowsShutDown || e.CloseReason == CloseReason.TaskManagerClosing)
            {
                _closing = true;
                _allowClose = true;
            }
            if (!_allowClose)
            {
                e.Cancel = true;
                BeginExit();
                return;
            }
            _closing = true;
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _closing = true;
            CloseAllChildWindows();
            try { _retryTimer.Stop(); _navWatchdogTimer.Stop(); _priorityTimer.Stop(); _smokeTimer.Stop(); } catch { }
            if (_networkMonitor != null)
            {
                try { _networkMonitor.Dispose(); } catch { }
                _networkMonitor = null;
            }
            if (_displayHook)
            {
                try { SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged; } catch { }
                _displayHook = false;
            }
            if (_networkHook)
            {
                try { NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged; } catch { }
                _networkHook = false;
            }
            if (_sleepPrevented)
            {
                try { NativeMethods.SetThreadExecutionState(NativeMethods.ES_CONTINUOUS); } catch { }
                _sleepPrevented = false;
            }
            try
            {
                if (_trayIcon != null)
                {
                    _trayIcon.Visible = false;
                    _trayIcon.Dispose();
                    _trayIcon = null;
                }
                if (_trayMenu != null)
                {
                    _trayMenu.Dispose();
                    _trayMenu = null;
                }
                if (_trayIconImage != null)
                {
                    _trayIconImage.Dispose();
                    _trayIconImage = null;
                }
            }
            catch { }
            CloseControllerOnly();
            _environment = null;
            AppLog.Info("form closed");
            base.OnFormClosed(e);
        }

        // ------------------------------------------------------------------
        // Smoke-test instrumentation (dormant unless --smoke-test is passed)
        // ------------------------------------------------------------------

        private async void OnSmokeTick(object sender, EventArgs e)
        {
            _smokeTimer.Stop();
            if (_smokeDone || _closing) return;
            _smokeDone = true;
            try
            {
                await RunSmokeReportAsync();
            }
            catch (Exception ex)
            {
                AppLog.Info("smoke error: " + ex);
                try
                {
                    File.WriteAllText(
                        Path.Combine(_smoke.OutputDir, "smoke-error.txt"),
                        ex.ToString(),
                        Utf8NoBom);
                }
                catch { }
            }
            if (!_smoke.KeepAlive) BeginExit();
        }

        private static string J(string value)
        {
            if (value == null) return "null";
            StringBuilder b = new StringBuilder();
            b.Append('"');
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '"': b.Append("\\\""); break;
                    case '\\': b.Append("\\\\"); break;
                    case '\b': b.Append("\\b"); break;
                    case '\f': b.Append("\\f"); break;
                    case '\n': b.Append("\\n"); break;
                    case '\r': b.Append("\\r"); break;
                    case '\t': b.Append("\\t"); break;
                    default:
                        if (c < 32) b.Append("\\u" + ((int)c).ToString("x4"));
                        else b.Append(c);
                        break;
                }
            }
            b.Append('"');
            return b.ToString();
        }

        private static string Jb(bool value)
        {
            return value ? "true" : "false";
        }

        private static string BoundsJson(Rectangle r)
        {
            return "{\"x\":" + r.X + ",\"y\":" + r.Y + ",\"width\":" + r.Width + ",\"height\":" + r.Height + "}";
        }

        private static string BoundsToString(Rectangle r)
        {
            return r.X + "," + r.Y + " " + r.Width + "x" + r.Height;
        }

        private void CaptureDesktop(string file)
        {
            Rectangle screen = Screen.PrimaryScreen.Bounds;
            using (Bitmap bitmap = new Bitmap(screen.Width, screen.Height, PixelFormat.Format24bppRgb))
            using (Graphics graphics = Graphics.FromImage(bitmap))
            {
                graphics.CopyFromScreen(screen.Location, Point.Empty, screen.Size, CopyPixelOperation.SourceCopy);
                bitmap.Save(file, ImageFormat.Png);
            }
        }

        private const string PageProbeScript = @"
(function () {
  var out = {};
  try {
    out.href = String(location.href);
    out.title = String(document.title || '');
    out.innerWidth = window.innerWidth;
    out.innerHeight = window.innerHeight;
    out.outerWidth = window.outerWidth;
    out.outerHeight = window.outerHeight;
    out.devicePixelRatio = window.devicePixelRatio;
    out.screenWidth = screen.width;
    out.screenHeight = screen.height;
    out.visibilityState = String(document.visibilityState || '');
    out.bodyTextSample = String((document.body && document.body.innerText) || '').slice(0, 300);
    var frames = document.querySelectorAll('iframe');
    var frameList = [];
    for (var i = 0; i < frames.length; i++) frameList.push(String(frames[i].src || ''));
    out.iframes = frameList;
    out.ymcHints = document.querySelectorAll('link[data-ymc=preconnect]').length;

    function key(k, mods) {
      try {
        var init = { key: k, bubbles: true, cancelable: true };
        if (mods) for (var name in mods) init[name] = mods[name];
        var ev = new KeyboardEvent('keydown', init);
        window.dispatchEvent(ev);
        return ev.defaultPrevented;
      } catch (err) { return 'ERR:' + err; }
    }
    function mouse(type, opts) {
      try {
        var ev = new MouseEvent(type, opts);
        document.dispatchEvent(ev);
        return ev.defaultPrevented;
      } catch (err) { return 'ERR:' + err; }
    }
    out.blockedKeys = {
      F11: key('F11'),
      F12: key('F12'),
      F5: key('F5'),
      ctrlR: key('r', { ctrlKey: true }),
      ctrlP: key('p', { ctrlKey: true }),
      ctrlW: key('w', { ctrlKey: true }),
      ctrlShiftI: key('I', { ctrlKey: true, shiftKey: true }),
      altLeft: key('ArrowLeft', { altKey: true })
    };
    out.allowedKeys = {
      escape: key('Escape'),
      tab: key('Tab'),
      w: key('w'),
      ctrlC: key('c', { ctrlKey: true }),
      ctrlV: key('v', { ctrlKey: true }),
      ctrlA: key('a', { ctrlKey: true }),
      ctrlZ: key('z', { ctrlKey: true })
    };
    out.blockedMouse = {
      contextmenu: mouse('contextmenu', { bubbles: true, cancelable: true }),
      auxBack: mouse('auxclick', { bubbles: true, cancelable: true, button: 3 }),
      ctrlWheel: mouse('wheel', { bubbles: true, cancelable: true, ctrlKey: true, deltaY: 120 })
    };
    out.cookieVisible = String(document.cookie || '');
    out.testCookiePresent = String(document.cookie || '').indexOf('ymc_persist_probe=ymc_persist_ok_v1') >= 0;
    try { out.testLocalStoragePresent = localStorage.getItem('ymc_persist_probe') === 'ymc_persist_ok_v1'; }
    catch (e) { out.testLocalStoragePresent = false; }
    try {
      var canvas = document.createElement('canvas');
      var gl = canvas.getContext('webgl2') || canvas.getContext('webgl');
      out.webglAvailable = !!gl;
      out.webglRenderer = '';
      if (gl) {
        var ext = gl.getExtension('WEBGL_debug_renderer_info');
        if (ext) out.webglRenderer = String(gl.getParameter(ext.UNMASKED_RENDERER_WEBGL) || '');
        else out.webglRenderer = String(gl.getParameter(gl.RENDERER) || '');
      }
    } catch (e) { out.webglAvailable = false; out.webglRenderer = 'ERR:' + e; }
  } catch (err) { out.error = String(err); }
  return out;
})()";

        private const string MarkerScript = @"
(function () {
  document.cookie = 'ymc_persist_probe=ymc_persist_ok_v1; max-age=2592000; path=/; Secure; SameSite=Lax';
  try { localStorage.setItem('ymc_persist_probe', 'ymc_persist_ok_v1'); } catch (e) {}
  return true;
})()";

        private async Task<string> SafeExecuteAsync(string script)
        {
            CoreWebView2 core = _core;
            if (core == null) return "null";
            try { return await core.ExecuteScriptAsync(script); }
            catch (Exception ex) { return "{\"probeError\":" + J(ex.Message) + "}"; }
        }

        private async Task RunSmokeReportAsync()
        {
            CoreWebView2 core = _core;
            if (core == null) return;

            string markerSetResult = "null";
            if (_smoke.SetMarker)
                markerSetResult = await SafeExecuteAsync(MarkerScript);

            string pageJson = await SafeExecuteAsync(PageProbeScript);
            if (string.IsNullOrEmpty(pageJson)) pageJson = "null";

            int popupCountAfterOpen = 0;
            bool popupVisible = false;
            string popupBounds = "";
            if (_smoke.TestPopup)
            {
                try { await core.ExecuteScriptAsync("window.open('https://mc.kurogames.com/cloud/favicon.ico', '_blank');"); }
                catch (Exception ex) { AppLog.Info("popup test script error: " + ex.Message); }
                await Task.Delay(3000);
                Form child = null;
                lock (_childWindows)
                {
                    popupCountAfterOpen = _childWindows.Count;
                    if (_childWindows.Count > 0) child = _childWindows[0];
                }
                if (child != null)
                {
                    popupVisible = child.Visible && child.WindowState == FormWindowState.Maximized;
                    popupBounds = child.Bounds.ToString();
                    try { child.Close(); } catch { }
                    await Task.Delay(500);
                }
            }

            int cookieCount = -1;
            try
            {
                IReadOnlyList<CoreWebView2Cookie> cookies = await core.CookieManager.GetCookiesAsync(StartUrl);
                if (cookies != null) cookieCount = cookies.Count;
            }
            catch { }

            string screenshotFile = Path.Combine(_smoke.OutputDir, "desktop.png");
            bool screenshotOk = false;
            try
            {
                CaptureDesktop(screenshotFile);
                screenshotOk = File.Exists(screenshotFile);
            }
            catch (Exception ex)
            {
                AppLog.Info("smoke screenshot failed: " + ex.Message);
            }

            CoreWebView2Settings s = core.Settings;
            StringBuilder b = new StringBuilder();
            b.Append("{\r\n");
            b.Append("  \"appVersion\": " + J(Program.AppVersion) + ",\r\n");
            b.Append("  \"timestamp\": " + J(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")) + ",\r\n");
            b.Append("  \"startupToWindowShownMs\": " + _windowShownMs + ",\r\n");
            b.Append("  \"startupToOneFrameLoadedMs\": " + _firstContentMs + ",\r\n");
            b.Append("  \"environment\": {\r\n");
            b.Append("    \"webView2Version\": " + J(_browserVersion) + ",\r\n");
            b.Append("    \"userDataFolder\": " + J(_userDataFolder) + ",\r\n");
            b.Append("    \"logFile\": " + J(AppLog.FilePath) + ",\r\n");
            b.Append("    \"processPriority\": " + J(_priorityName) + ",\r\n");
            b.Append("    \"webViewDescendantsBoosted\": " + _lastBoosted + ",\r\n");
            b.Append("    \"os\": " + J(Environment.OSVersion.VersionString) + ",\r\n");
            b.Append("    \"is64BitProcess\": " + Jb(Environment.Is64BitProcess) + ",\r\n");
            b.Append("    \"runtimeArgs\": " + J(BuildBrowserArguments()) + "\r\n");
            b.Append("  },\r\n");
            b.Append("  \"window\": {\r\n");
            b.Append("    \"handle\": " + Handle.ToInt64() + ",\r\n");
            b.Append("    \"bounds\": " + BoundsJson(Bounds) + ",\r\n");
            b.Append("    \"screen\": " + BoundsJson(Screen.PrimaryScreen.Bounds) + ",\r\n");
            b.Append("    \"clientSize\": " + J(ClientSize.Width + "x" + ClientSize.Height) + ",\r\n");
            b.Append("    \"windowState\": " + J(WindowState.ToString()) + ",\r\n");
            b.Append("    \"formBorderStyle\": " + J(FormBorderStyle.ToString()) + ",\r\n");
            b.Append("    \"topMostActive\": " + Jb(_topMostActive) + ",\r\n");
            b.Append("    \"focused\": " + Jb(ContainsFocus) + ",\r\n");
            b.Append("    \"coversFullDisplay\": " + Jb(Bounds == Screen.PrimaryScreen.Bounds && WindowState == FormWindowState.Maximized) + "\r\n");
            b.Append("  },\r\n");
            b.Append("  \"webView\": {\r\n");
            b.Append("    \"controllerBounds\": " + (_controller == null ? "null" : BoundsJson(_controller.Bounds)) + ",\r\n");
            b.Append("    \"zoomFactor\": " + (_controller == null ? "null" : _controller.ZoomFactor.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)) + ",\r\n");
            b.Append("    \"settings\": {\r\n");
            b.Append("      \"areDefaultContextMenusEnabled\": " + Jb(s.AreDefaultContextMenusEnabled) + ",\r\n");
            b.Append("      \"areDevToolsEnabled\": " + Jb(s.AreDevToolsEnabled) + ",\r\n");
            b.Append("      \"areBrowserAcceleratorKeysEnabled\": " + Jb(s.AreBrowserAcceleratorKeysEnabled) + ",\r\n");
            b.Append("      \"isStatusBarEnabled\": " + Jb(s.IsStatusBarEnabled) + ",\r\n");
            b.Append("      \"isZoomControlEnabled\": " + Jb(s.IsZoomControlEnabled) + ",\r\n");
            b.Append("      \"isPinchZoomEnabled\": " + Jb(s.IsPinchZoomEnabled) + ",\r\n");
            b.Append("      \"isSwipeNavigationEnabled\": " + Jb(s.IsSwipeNavigationEnabled) + ",\r\n");
            b.Append("      \"isGeneralAutofillEnabled\": " + Jb(s.IsGeneralAutofillEnabled) + ",\r\n");
            b.Append("      \"isPasswordAutosaveEnabled\": " + Jb(s.IsPasswordAutosaveEnabled) + ",\r\n");
            b.Append("      \"isBuiltInErrorPageEnabled\": " + Jb(s.IsBuiltInErrorPageEnabled) + ",\r\n");
            b.Append("      \"isWebMessageEnabled\": " + Jb(s.IsWebMessageEnabled) + "\r\n");
            b.Append("    }\r\n");
            b.Append("  },\r\n");
            b.Append("  \"navigation\": {\r\n");
            b.Append("    \"source\": " + J(SafeUri(core.Source)) + ",\r\n");
            b.Append("    \"successfulCount\": " + _successfulNavigations + ",\r\n");
            b.Append("    \"lastSuccess\": " + Jb(_lastNavigationSuccess) + ",\r\n");
            b.Append("    \"lastDurationMs\": " + _lastNavigationMs + ",\r\n");
            b.Append("    \"watchdogTimeouts\": " + _navigationTimeouts + "\r\n");
            b.Append("  },\r\n");
            b.Append("  \"connectivity\": ");
            NetworkMonitor monitor = _networkMonitor;
            if (monitor == null)
            {
                b.Append("null,\r\n");
            }
            else
            {
                NetworkMonitorState ns = monitor.GetSnapshot();
                b.Append("{\r\n");
                b.Append("    \"degraded\": " + Jb(ns.IsDegraded) + ",\r\n");
                b.Append("    \"lastProbeOk\": " + Jb(ns.LastProbeOk) + ",\r\n");
                b.Append("    \"lastRttMs\": " + ns.LastRttMs + ",\r\n");
                b.Append("    \"consecutiveFailures\": " + ns.ConsecutiveFailures + ",\r\n");
                b.Append("    \"successCount\": " + ns.SuccessCount + ",\r\n");
                b.Append("    \"failureCount\": " + ns.FailureCount + ",\r\n");
                b.Append("    \"outageCount\": " + ns.OutageCount + ",\r\n");
                b.Append("    \"lastOutageMs\": " + ns.LastOutageMs + ",\r\n");
                b.Append("    \"lastError\": " + J(ns.LastError) + "\r\n");
                b.Append("  },\r\n");
            }
            b.Append("  \"persistence\": {\r\n");
            b.Append("    \"cookieCount\": " + cookieCount + ",\r\n");
            b.Append("    \"persistenceMode\": \"WebView2 persistent profile\",\r\n");
            b.Append("    \"markerSet\": " + Jb(_smoke.SetMarker) + ",\r\n");
            b.Append("    \"markerSetResult\": " + J(markerSetResult) + ",\r\n");
            b.Append("    \"expectMarker\": " + Jb(_smoke.ExpectMarker) + "\r\n");
            b.Append("  },\r\n");
            b.Append("  \"popupTest\": {\r\n");
            b.Append("    \"tested\": " + Jb(_smoke.TestPopup) + ",\r\n");
            b.Append("    \"childWindowCount\": " + popupCountAfterOpen + ",\r\n");
            b.Append("    \"childVisibleMaximized\": " + Jb(popupVisible) + ",\r\n");
            b.Append("    \"childBounds\": " + J(popupBounds) + "\r\n");
            b.Append("  },\r\n");
            b.Append("  \"screenshot\": " + J(screenshotFile) + ",\r\n");
            b.Append("  \"page\": ").Append(pageJson).Append("\r\n");
            b.Append("}\r\n");

            string reportFile = Path.Combine(_smoke.OutputDir, "smoke-report.json");
            File.WriteAllText(reportFile, b.ToString(), Utf8NoBom);
            AppLog.Info("smoke report written=" + reportFile + " screen=" + BoundsToString(Screen.PrimaryScreen.Bounds) +
                        " bounds=" + BoundsToString(Bounds) + " priority=" + _priorityName +
                        " screenshot=" + screenshotOk);
        }

        // Real, visible borderless-fullscreen child window used for window.open / target=_blank
        // (login OAuth popups, payment, or any game page that opens in a new tab).
        // It shares the main CoreWebView2Environment so cookies / session storage / localStorage
        // are shared, and delegates via NewWindowRequestedEventArgs.NewWindow so window.opener
        // postMessage keeps working.
        private sealed class PopupForm : Form
        {
            private readonly KioskForm _owner;
            private readonly CoreWebView2Environment _env;
            private readonly Panel _panel;
            private CoreWebView2Controller _controller;
            private CoreWebView2 _core;
            private bool _closing;
            private bool _topMost;

            internal PopupForm(KioskForm owner, CoreWebView2Environment env)
            {
                _owner = owner;
                _env = env;
                Text = "云·鸣潮";
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                WindowState = FormWindowState.Maximized;
                Bounds = Screen.PrimaryScreen.Bounds;
                BackColor = Color.FromArgb(5, 7, 11);
                ShowInTaskbar = true;
                MinimizeBox = false;
                MaximizeBox = false;
                try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

                _panel = new Panel();
                _panel.Dock = DockStyle.Fill;
                _panel.Margin = Padding.Empty;
                _panel.BackColor = BackColor;
                Controls.Add(_panel);
            }

            protected override void OnShown(EventArgs e)
            {
                base.OnShown(e);
                Bounds = Screen.PrimaryScreen.Bounds;
                WindowState = FormWindowState.Maximized;
                UpdateBounds2();
            }

            internal void ActivateWindow()
            {
                Show();
                SetTop(true);
                Activate();
                NativeMethods.SetForegroundWindow(Handle);
            }

            protected override void OnActivated(EventArgs e)
            {
                base.OnActivated(e);
                SetTop(true);
                UpdateBounds2();
            }

            protected override void OnDeactivate(EventArgs e)
            {
                base.OnDeactivate(e);
                if (!_closing) SetTop(false);
            }

            protected override void OnResize(EventArgs e)
            {
                base.OnResize(e);
                UpdateBounds2();
            }

            private void SetTop(bool top)
            {
                if (_topMost == top || !IsHandleCreated) return;
                _topMost = top;
                NativeMethods.SetWindowPos(Handle,
                    top ? NativeMethods.HWND_TOPMOST : NativeMethods.HWND_NOTOPMOST,
                    0, 0, 0, 0,
                    NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
            }

            private void UpdateBounds2()
            {
                if (_controller == null) return;
                try
                {
                    Rectangle r = _panel.ClientRectangle;
                    if (r.Width > 0 && r.Height > 0) _controller.Bounds = r;
                }
                catch { }
            }

            internal async Task<CoreWebView2> CreateWebViewAsync()
            {
                CoreWebView2Controller controller = await _env.CreateCoreWebView2ControllerAsync(_panel.Handle);
                if (_closing || IsDisposed)
                {
                    try { controller.Close(); } catch { }
                    return null;
                }
                _controller = controller;
                _controller.DefaultBackgroundColor = Color.FromArgb(255, 5, 7, 11);
                _controller.AllowExternalDrop = false;
                _controller.Bounds = _panel.ClientRectangle;
                _controller.IsVisible = true;
                _controller.AcceleratorKeyPressed += OnAccel;
                _controller.ZoomFactorChanged += delegate
                {
                    try
                    {
                        if (_controller != null && Math.Abs(_controller.ZoomFactor - 1.0) > 0.001)
                            _controller.ZoomFactor = 1.0;
                    }
                    catch { }
                };

                CoreWebView2 core = controller.CoreWebView2;
                _core = core;
                ConfigureSettings(core);
                core.NavigationStarting += delegate(object s, CoreWebView2NavigationStartingEventArgs args)
                {
                    if (!IsAllowedMainFrameUri(args.Uri ?? ""))
                    {
                        args.Cancel = true;
                        AppLog.Info("popup navigation blocked host=" + HostOf(args.Uri));
                    }
                };
                core.NewWindowRequested += _owner.OnNewWindowRequested;
                core.PermissionRequested += _owner.OnPermissionRequested;
                core.DownloadStarting += _owner.OnDownloadStarting;
                core.WindowCloseRequested += delegate
                {
                    try { BeginInvoke(new Action(ClosePopup)); } catch { }
                };
                core.ContainsFullScreenElementChanged += delegate { UpdateBounds2(); };

                string script = _owner._injectedScript;
                if (string.IsNullOrEmpty(script)) script = _owner.LoadInjectedScript();
                if (!string.IsNullOrEmpty(script))
                    await core.AddScriptToExecuteOnDocumentCreatedAsync(script);
                if (_closing) return null;

                try { _controller.MoveFocus(CoreWebView2MoveFocusReason.Programmatic); } catch { }
                ActivateWindow();
                return core;
            }

            private void OnAccel(object sender, CoreWebView2AcceleratorKeyPressedEventArgs e)
            {
                if (_closing) return;
                if (e.KeyEventKind != CoreWebView2KeyEventKind.KeyDown &&
                    e.KeyEventKind != CoreWebView2KeyEventKind.SystemKeyDown) return;
                bool ctrl = (NativeMethods.GetKeyState(0x11) & 0x8000) != 0;
                bool alt = (NativeMethods.GetKeyState(0x12) & 0x8000) != 0;
                bool shift = (NativeMethods.GetKeyState(0x10) & 0x8000) != 0;
                Keys key = (Keys)((int)e.VirtualKey);
                if (alt && key == Keys.F4)
                {
                    e.Handled = true;
                    AppLog.Info("popup closed by alt+f4");
                    ClosePopup();
                    return;
                }
                if (IsBlockedBrowserShortcut(ctrl, alt, shift, key)) e.Handled = true;
            }

            private void ClosePopup()
            {
                if (_closing) return;
                _closing = true;
                try { Close(); } catch { }
            }

            protected override void OnFormClosing(FormClosingEventArgs e)
            {
                _closing = true;
                base.OnFormClosing(e);
            }

            protected override void OnFormClosed(FormClosedEventArgs e)
            {
                _closing = true;
                CoreWebView2Controller old = _controller;
                _controller = null;
                _core = null;
                if (old != null)
                {
                    try { old.AcceleratorKeyPressed -= OnAccel; } catch { }
                    try { old.Close(); } catch { }
                }
                base.OnFormClosed(e);
            }
        }
    }
}
