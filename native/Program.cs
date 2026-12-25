using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("云鸣潮全屏版")]
[assembly: AssemblyDescription("云·鸣潮 Windows 无边框全屏客户端")]
[assembly: AssemblyProduct("云鸣潮全屏版")]
[assembly: AssemblyCompany("Local")]
[assembly: AssemblyCopyright("Copyright © 2026")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]

namespace YunMingChaoFullscreen
{
    internal static class Program
    {
        internal const string AppVersion = "1.1.0";
        internal const string ProductName = "云鸣潮全屏版";
        private const string SingleInstanceName = "Local\\YunMingChaoFullscreen.SingleInstance.v1";
        private const string ShowMessageName = "YunMingChaoFullscreen.ShowMe.v1";

        internal static int ShowMeMessage;
        private static Mutex _instanceMutex;
        private static bool _headlessCheck;
        private static string _bootstrapLogPath;

        [STAThread]
        private static int Main(string[] args)
        {
            string checkPath = null;
            bool checkMode = false;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string arg = args[i] ?? string.Empty;
                    if (arg == "--startup-check")
                    {
                        checkMode = true;
                    }
                    else if (arg.StartsWith("--startup-check=", StringComparison.Ordinal))
                    {
                        checkMode = true;
                        checkPath = arg.Substring("--startup-check=".Length).Trim('"');
                    }
                }
            }
            _headlessCheck = checkMode;
            if (checkMode && string.IsNullOrEmpty(checkPath))
                checkPath = Path.Combine(Path.GetTempPath(), "ymc-startup-check.log");
            _bootstrapLogPath = checkMode ? checkPath : GetBootstrapLogPath();
            BootstrapLog("Main entered check=" + checkMode);

            if (checkMode)
            {
                string[] extended = new string[(args == null ? 0 : args.Length) + 1];
                if (args != null) Array.Copy(args, extended, args.Length);
                extended[extended.Length - 1] = "--diag-only";
                args = extended;
            }

            bool createdNew = false;
            try
            {
                _instanceMutex = new Mutex(true, SingleInstanceName, out createdNew);
            }
            catch (Exception ex)
            {
                createdNew = true;
                BootstrapLog("Mutex exception: " + ex.GetType().Name + ": " + ex.Message);
            }
            BootstrapLog("Mutex createdNew=" + createdNew);

            ShowMeMessage = NativeMethods.RegisterWindowMessage(ShowMessageName);
            if (!createdNew)
            {
                // Already running: bring the existing fullscreen window back instead of opening a second copy.
                NativeMethods.PostMessage(NativeMethods.HWND_BROADCAST, ShowMeMessage, IntPtr.Zero, IntPtr.Zero);
                BootstrapLog("Existing instance notified; this process exits");
                return 0;
            }

            // Register the resolver before any WebView2 type is touched. AppHost is loaded through
            // reflection so the CLR cannot resolve its WebView2 references too early.
            AppDomain.CurrentDomain.AssemblyResolve += ResolveManagedAssembly;
            BootstrapLog("Assembly resolver registered");
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
            {
                HandleFatal(e.Exception);
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
            {
                HandleFatal(e.ExceptionObject as Exception);
            };

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            BootstrapLog("WinForms initialized");

            try
            {
                Assembly self = Assembly.GetExecutingAssembly();
                Type hostType = self.GetType("YunMingChaoFullscreen.AppHost", true);
                BootstrapLog("AppHost type loaded");
                MethodInfo run = hostType.GetMethod("Run", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                BootstrapLog("Invoking AppHost.Run");
                run.Invoke(null, new object[] { args });
                BootstrapLog("AppHost.Run returned");
            }
            catch (TargetInvocationException wrapped)
            {
                BootstrapLog("Fatal (wrapped): " + wrapped);
                HandleFatal(wrapped.InnerException ?? wrapped);
            }
            catch (Exception ex)
            {
                BootstrapLog("Fatal: " + ex);
                HandleFatal(ex);
            }
            finally
            {
                BootstrapLog("Main finally");
                GC.KeepAlive(_instanceMutex);
            }
            if (checkMode) BootstrapLog("Startup check finished");
            return 0;
        }

        private static string GetBootstrapLogPath()
        {
            try
            {
                string dir = Environment.GetEnvironmentVariable("YMC_LOG_DIR");
                if (string.IsNullOrEmpty(dir))
                {
                    dir = Path.Combine(DataRootResolver.ResolveRoot(), "logs");
                }
                return Path.Combine(dir, "bootstrap.log");
            }
            catch
            {
                try { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ymc-bootstrap.log"); }
                catch { return Path.Combine(Path.GetTempPath(), "ymc-bootstrap.log"); }
            }
        }

        private static void BootstrapLog(string message)
        {
            if (string.IsNullOrEmpty(_bootstrapLogPath)) return;
            try
            {
                string dir = Path.GetDirectoryName(_bootstrapLogPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                if (File.Exists(_bootstrapLogPath) && new FileInfo(_bootstrapLogPath).Length > 1024 * 1024)
                    File.Delete(_bootstrapLogPath);
                File.AppendAllText(
                    _bootstrapLogPath,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + message + "\r\n",
                    new UTF8Encoding(false));
            }
            catch { }
        }

        private static Assembly ResolveManagedAssembly(object sender, ResolveEventArgs args)
        {
            string simpleName;
            try
            {
                simpleName = new AssemblyName(args.Name).Name;
            }
            catch
            {
                return null;
            }
            if (!string.Equals(simpleName, "Microsoft.Web.WebView2.Core", StringComparison.OrdinalIgnoreCase))
                return null;

            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("YMC.WebView2.Core.dll"))
            {
                if (stream == null) return null;
                byte[] bytes = new byte[stream.Length];
                int offset = 0;
                while (offset < bytes.Length)
                {
                    int read = stream.Read(bytes, offset, bytes.Length - offset);
                    if (read <= 0) break;
                    offset += read;
                }
                return Assembly.Load(bytes);
            }
        }

        private static void HandleFatal(Exception ex)
        {
            if (ex == null) return;
            string logFile = SafeCrashLog(ex);
            if (_headlessCheck) return;
            string text = ex.Message ?? ex.GetType().Name;
            if (text.IndexOf("WebView2", StringComparison.OrdinalIgnoreCase) >= 0 ||
                ex.GetType().Name.IndexOf("WebView2", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                MessageBox.Show(
                    "未能启动 Microsoft Edge WebView2 运行环境。\r\n\r\n" +
                    "请确认系统已安装 Microsoft Edge WebView2 Runtime 后重新打开本程序。\r\n" +
                    "错误日志：" + logFile,
                    "云鸣潮全屏版",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
            else
            {
                MessageBox.Show(
                    "启动失败：" + text + "\r\n\r\n错误日志：" + logFile,
                    "云鸣潮全屏版",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private static string SafeCrashLog(Exception ex)
        {
            try
            {
                string baseDir = Environment.GetEnvironmentVariable("YMC_LOG_DIR");
                if (string.IsNullOrEmpty(baseDir))
                {
                    baseDir = Path.Combine(DataRootResolver.ResolveRoot(), "logs");
                }
                Directory.CreateDirectory(baseDir);
                string path = Path.Combine(baseDir, "crash.log");
                string line = "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "] " + ex + "\r\n\r\n";
                File.AppendAllText(path, line, new UTF8Encoding(false));
                return path;
            }
            catch
            {
                return "(无法写入日志)";
            }
        }
    }
}
