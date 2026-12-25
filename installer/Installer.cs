using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("云鸣潮全屏版 安装程序")]
[assembly: AssemblyDescription("云鸣潮全屏版 Windows 安装器")]
[assembly: AssemblyProduct("云鸣潮全屏版")]
[assembly: AssemblyCompany("Kelvde")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]

namespace YunMingChaoInstaller
{
    internal static class Program
    {
        internal const string AppVersion = "1.1.0";
        internal const string AppDisplayName = "云鸣潮全屏版";
        internal const string AppExeName = "云鸣潮全屏版.exe";
        internal const string RegKeySoftware = @"Software\YunMingChaoFullscreen";
        internal const string RegKeyUninstall = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\YunMingChaoFullscreen";
        internal const string TempUninstallMarker = "--ymc-uninstall-run";

        [STAThread]
        private static int Main(string[] args)
        {
            args = args ?? new string[0];
            bool silent = HasArg(args, "/S") || HasArg(args, "--silent") || HasArg(args, "/s");
            bool uninstall = HasArg(args, "/U") || HasArg(args, "--uninstall") || HasArg(args, "/u");
            bool purge = HasArg(args, "/PURGE") || HasArg(args, "--purge");
            string targetDir = GetArgValue(args, "/D=");
            if (string.IsNullOrEmpty(targetDir)) targetDir = GetArgValue(args, "--dir=");
            bool helperRun = HasArg(args, TempUninstallMarker);

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            try
            {
                if (uninstall)
                    return RunUninstall(silent, purge, targetDir, helperRun);
                if (silent)
                {
                    Install(targetDir, true, false, null);
                    return 0;
                }
                Application.Run(new SetupForm(targetDir));
                return 0;
            }
            catch (Exception ex)
            {
                if (silent)
                {
                    try
                    {
                        string log = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ymc-installer-error.log");
                        File.AppendAllText(log, DateTime.Now.ToString("s") + " target=" + targetDir + "\r\n" + ex + "\r\n\r\n");
                    }
                    catch { }
                }
                else
                {
                    MessageBox.Show("操作未完成：" + ex.Message, AppDisplayName,
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                return 1;
            }
        }

        internal static string DefaultInstallDir()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs",
                AppDisplayName);
        }

        internal static string DefaultUserDataRoot()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "YunMingChaoFullscreen");
        }

        private static bool HasArg(string[] args, string value)
        {
            foreach (string a in args)
                if (string.Equals(a, value, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static string GetArgValue(string[] args, string prefix)
        {
            foreach (string a in args)
            {
                if (a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return a.Substring(prefix.Length).Trim('"');
            }
            return null;
        }

        internal static void Install(string targetDir, bool createDesktop, bool launchAfter, IProgress<int> progress)
        {
            if (string.IsNullOrEmpty(targetDir)) targetDir = DefaultInstallDir();
            targetDir = Path.GetFullPath(targetDir.Trim().Trim('"'));
            Action<int> report = p => { if (progress != null) progress.Report(p); };

            report(5);
            StopInstalledAppProcesses(targetDir);

            Directory.CreateDirectory(targetDir);
            string appExePath = Path.Combine(targetDir, AppExeName);

            report(20);
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Payload.AppExe"))
            {
                if (s == null) throw new InvalidOperationException("安装包内嵌资源缺失");
                WriteStreamAtomic(appExePath, s);
            }
            report(55);

            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Payload.ReadmeTxt"))
            {
                if (s != null)
                    WriteStreamAtomic(Path.Combine(targetDir, "使用说明.txt"), s);
            }

            string selfPath = Application.ExecutablePath;
            string uninstallExe = Path.Combine(targetDir, "Uninstall.exe");
            if (!string.Equals(Path.GetFullPath(selfPath), Path.GetFullPath(uninstallExe), StringComparison.OrdinalIgnoreCase))
            {
                using (Stream fs = File.OpenRead(selfPath))
                    WriteStreamAtomic(uninstallExe, fs);
            }
            report(70);

            // Login data lives in <InstallDir>\YunMingChaoData (same rule as portable mode).
            string userDataRoot = Path.Combine(targetDir, "YunMingChaoData");
            try { Directory.CreateDirectory(userDataRoot); } catch { }

            // Registry is best-effort: antivirus / sandbox policies may deny registry
            // writes to unsigned apps. Shortcuts and files must still be installed.
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RegKeySoftware))
                {
                    if (key != null)
                    {
                        key.SetValue("InstallLocation", targetDir, RegistryValueKind.String);
                        key.SetValue("DataRoot", userDataRoot, RegistryValueKind.String);
                    }
                }
            }
            catch { }

            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RegKeyUninstall))
                {
                    if (key != null)
                    {
                        key.SetValue("DisplayName", AppDisplayName, RegistryValueKind.String);
                        key.SetValue("DisplayVersion", AppVersion, RegistryValueKind.String);
                        key.SetValue("Publisher", "Kelvde (Unofficial Client)", RegistryValueKind.String);
                        key.SetValue("DisplayIcon", appExePath, RegistryValueKind.String);
                        key.SetValue("InstallLocation", targetDir, RegistryValueKind.String);
                        key.SetValue("UninstallString", "\"" + uninstallExe + "\" /U", RegistryValueKind.String);
                        key.SetValue("QuietUninstallString", "\"" + uninstallExe + "\" /U /S", RegistryValueKind.String);
                        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                        key.SetValue("EstimatedSize", (int)(new FileInfo(appExePath).Length / 1024), RegistryValueKind.DWord);
                    }
                }
            }
            catch { }
            report(82);

            CreateShortcuts(appExePath, uninstallExe, createDesktop);
            report(92);

            if (launchAfter && File.Exists(appExePath))
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo(appExePath);
                    psi.UseShellExecute = false;
                    psi.WorkingDirectory = targetDir;
                    Process.Start(psi);
                }
                catch { }
            }
            report(100);
        }

        private static void WriteStreamAtomic(string destination, Stream source)
        {
            string temp = destination + ".installing-" + Process.GetCurrentProcess().Id;
            using (FileStream fs = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                source.CopyTo(fs);
                fs.Flush(true);
            }
            if (File.Exists(destination)) File.Delete(destination);
            File.Move(temp, destination);
        }

        private static void StopInstalledAppProcesses(string targetDir)
        {
            string prefix = Path.GetFullPath(targetDir).TrimEnd('\\') + "\\";
            foreach (Process p in Process.GetProcessesByName("云鸣潮全屏版"))
            {
                try
                {
                    string path = p.MainModule == null ? null : p.MainModule.FileName;
                    if (!string.IsNullOrEmpty(path) && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        try { p.CloseMainWindow(); } catch { }
                        if (!p.WaitForExit(2500))
                        {
                            try { p.Kill(); } catch { }
                        }
                    }
                }
                catch { }
            }
            Thread.Sleep(400);
        }

        internal static void CreateShortcut(string lnkPath, string targetPath, string workingDir, string description)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(lnkPath));
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) throw new InvalidOperationException("无法创建快捷方式（WScript.Shell 不可用）");
            object shell = Activator.CreateInstance(shellType);
            object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
            Type st = shortcut.GetType();
            st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { targetPath });
            st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { workingDir });
            st.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { description });
            st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { targetPath + ",0" });
            st.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
        }

        private static string TestDesktopOverride()
        {
            string v = Environment.GetEnvironmentVariable("YMC_TEST_DESKTOP");
            return string.IsNullOrEmpty(v) ? null : v;
        }

        private static string DesktopDir()
        {
            string ov = TestDesktopOverride();
            return string.IsNullOrEmpty(ov) ? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) : ov;
        }

        internal static string StartMenuFolder()
        {
            string ov = Environment.GetEnvironmentVariable("YMC_TEST_STARTMENU");
            if (!string.IsNullOrEmpty(ov)) return ov;
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppDisplayName);
        }

        private static void CreateShortcuts(string appExePath, string uninstallExe, bool createDesktop)
        {
            int okCount = 0;
            Exception lastErr = null;
            string sm = StartMenuFolder();
            try
            {
                Directory.CreateDirectory(sm);
                CreateShortcut(Path.Combine(sm, AppDisplayName + ".lnk"), appExePath,
                    Path.GetDirectoryName(appExePath), "云·鸣潮 全屏版");
                CreateShortcut(Path.Combine(sm, "卸载 " + AppDisplayName + ".lnk"), uninstallExe,
                    Path.GetDirectoryName(appExePath), "卸载 " + AppDisplayName);
                okCount++;
            }
            catch (Exception ex) { lastErr = ex; }

            if (createDesktop)
            {
                try
                {
                    string desktop = DesktopDir();
                    CreateShortcut(Path.Combine(desktop, AppDisplayName + ".lnk"), appExePath,
                        Path.GetDirectoryName(appExePath), "云·鸣潮 全屏版");
                    okCount++;
                }
                catch (Exception ex) { lastErr = ex; }
            }

            if (okCount == 0 && lastErr != null) throw lastErr;
        }

        private static int RunUninstall(bool silent, bool purge, string targetDir, bool helperRun)
        {
            string installedDir = targetDir;
            if (string.IsNullOrEmpty(installedDir))
            {
                try
                {
                    using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RegKeySoftware, false))
                        if (key != null) installedDir = key.GetValue("InstallLocation") as string;
                }
                catch { }
            }
            if (string.IsNullOrEmpty(installedDir))
                installedDir = Path.GetDirectoryName(Application.ExecutablePath);

            bool purgeUserData = purge;
            if (!silent)
            {
                DialogResult r = MessageBox.Show(
                    "确定要卸载“" + AppDisplayName + "”吗？",
                    AppDisplayName, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r != DialogResult.Yes) return 0;

                DialogResult d = MessageBox.Show(
                    "是否同时删除保存在本机的登录数据（账号 Cookie / 自动登录信息）？\r\n\r\n" +
                    "选“是”：彻底删除登录数据（下次需重新登录）。\r\n" +
                    "选“否”：保留登录数据，以后重装可直接使用。",
                    "保留登录数据？", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (d == DialogResult.Cancel) return 0;
                purgeUserData = (d == DialogResult.Yes);
            }

            if (!helperRun)
            {
                string baseName = "ymc-uninstall-" + Guid.NewGuid().ToString("N") + ".exe";
                string tempCopy = Path.Combine(Path.GetTempPath(), baseName);
                try
                {
                    File.Copy(Application.ExecutablePath, tempCopy, true);
                }
                catch
                {
                    string parentDir = Directory.GetParent(Path.GetFullPath(installedDir).TrimEnd('\\')).FullName;
                    tempCopy = Path.Combine(parentDir, baseName);
                    File.Copy(Application.ExecutablePath, tempCopy, true);
                }
                string args = "\"" + TempUninstallMarker + "\" /U " + (silent ? "/S " : "") + (purgeUserData ? "/PURGE " : "") +
                              "/D=\"" + installedDir + "\"";
                ProcessStartInfo psi = new ProcessStartInfo(tempCopy, args);
                psi.UseShellExecute = false;
                psi.WorkingDirectory = Path.GetDirectoryName(tempCopy);
                Process.Start(psi);
                return 0;
            }

            StopInstalledAppProcesses(installedDir);
            Thread.Sleep(500);

            RemoveShortcuts();

            try { Registry.CurrentUser.DeleteSubKeyTree(RegKeyUninstall, false); } catch { }

            string dataRoot = null;
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RegKeySoftware, false))
                    if (key != null) dataRoot = key.GetValue("DataRoot") as string;
            }
            catch { }
            if (string.IsNullOrEmpty(dataRoot)) dataRoot = DefaultUserDataRoot();

            if (purgeUserData)
            {
                try { Registry.CurrentUser.DeleteSubKeyTree(RegKeySoftware, false); } catch { }
            }

            string dataFolderName = "YunMingChaoData";
            if (!purgeUserData && !string.IsNullOrEmpty(dataRoot) &&
                Directory.Exists(dataRoot) &&
                string.Equals(Path.GetDirectoryName(Path.GetFullPath(dataRoot).TrimEnd('\\')), Path.GetFullPath(installedDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                dataFolderName = Path.GetFileName(dataRoot.TrimEnd('\\'));
            }

            RemoveInstallDir(installedDir, purgeUserData ? null : dataFolderName);

            if (purgeUserData && !string.IsNullOrEmpty(dataRoot))
            {
                TryDeleteDirRetry(dataRoot);
            }

            try
            {
                string self = Application.ExecutablePath;
                ProcessStartInfo del = new ProcessStartInfo("cmd.exe",
                    "/c ping -n 3 127.0.0.1 >nul & del /f /q \"" + self + "\"");
                del.CreateNoWindow = true;
                del.WindowStyle = ProcessWindowStyle.Hidden;
                del.UseShellExecute = false;
                Process.Start(del);
            }
            catch { }

            if (!silent)
            {
                MessageBox.Show("卸载完成。", AppDisplayName, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            return 0;
        }

        private static void RemoveShortcuts()
        {
            try
            {
                string desktop = Path.Combine(DesktopDir(), AppDisplayName + ".lnk");
                if (File.Exists(desktop)) File.Delete(desktop);
            }
            catch { }
            try
            {
                string sm = StartMenuFolder();
                if (Directory.Exists(sm)) Directory.Delete(sm, true);
            }
            catch { }
        }

        private static void RemoveInstallDir(string dir, string keepFolderName)
        {
            for (int attempt = 0; attempt < 4; attempt++)
            {
                try
                {
                    if (string.IsNullOrEmpty(keepFolderName))
                    {
                        TryDeleteDirRetry(dir);
                        return;
                    }
                    if (!Directory.Exists(dir)) return;
                    foreach (string entry in Directory.GetFileSystemEntries(dir))
                    {
                        string name = Path.GetFileName(entry.TrimEnd('\\'));
                        if (string.Equals(name, keepFolderName, StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (Directory.Exists(entry)) Directory.Delete(entry, true);
                        else File.Delete(entry);
                    }
                    // Non-recursive delete: never touch keepFolderName (login data).
                    if (Directory.Exists(dir)) Directory.Delete(dir, false);
                    return;
                }
                catch
                {
                    Thread.Sleep(400);
                }
            }
        }

        private static void TryDeleteDirRetry(string dir)
        {
            for (int i = 0; i < 5; i++)
            {
                try
                {
                    if (Directory.Exists(dir)) Directory.Delete(dir, true);
                    if (!Directory.Exists(dir)) return;
                }
                catch { }
                Thread.Sleep(500);
            }
        }

        internal sealed class SetupForm : Form
        {
            private readonly TextBox _dirBox = new TextBox();
            private readonly CheckBox _desktopBox = new CheckBox();
            private readonly CheckBox _launchBox = new CheckBox();
            private readonly Button _installButton = new Button();
            private readonly Button _closeButton = new Button();
            private readonly Button _browseButton = new Button();
            private readonly ProgressBar _bar = new ProgressBar();
            private readonly Label _statusLabel = new Label();
            private bool _installing;

            internal SetupForm(string initialDir)
            {
                Text = "安装 云鸣潮全屏版";
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MaximizeBox = false;
                MinimizeBox = true;
                StartPosition = FormStartPosition.CenterScreen;
                ClientSize = new Size(540, 360);
                BackColor = Color.White;
                Font = new Font("Microsoft YaHei UI", 9.5f);
                try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

                Panel header = new Panel();
                header.Location = new Point(0, 0);
                header.Size = new Size(540, 84);
                header.BackColor = Color.FromArgb(14, 44, 74);
                Controls.Add(header);

                Label title = new Label();
                title.Text = "云鸣潮全屏版 安装向导";
                title.Font = new Font("Microsoft YaHei UI", 15f, FontStyle.Bold);
                title.ForeColor = Color.White;
                title.Location = new Point(24, 14);
                title.Size = new Size(480, 34);
                header.Controls.Add(title);

                Label sub = new Label();
                sub.Text = "版本 " + AppVersion + "  ·  无边框全屏  ·  自动保存登录  ·  默认直连优化";
                sub.ForeColor = Color.FromArgb(190, 225, 255);
                sub.Location = new Point(26, 50);
                sub.Size = new Size(480, 22);
                header.Controls.Add(sub);

                Label dirLabel = new Label();
                dirLabel.Text = "安装位置：";
                dirLabel.Location = new Point(24, 108);
                dirLabel.Size = new Size(120, 24);
                Controls.Add(dirLabel);

                _dirBox.Location = new Point(26, 136);
                _dirBox.Size = new Size(396, 28);
                _dirBox.Text = string.IsNullOrEmpty(initialDir) ? DefaultInstallDir() : initialDir;
                Controls.Add(_dirBox);

                _browseButton.Text = "浏览...";
                _browseButton.Location = new Point(432, 134);
                _browseButton.Size = new Size(84, 30);
                _browseButton.Click += delegate
                {
                    using (FolderBrowserDialog dlg = new FolderBrowserDialog())
                    {
                        dlg.Description = "选择安装文件夹";
                        if (Directory.Exists(_dirBox.Text)) dlg.SelectedPath = _dirBox.Text;
                        if (dlg.ShowDialog(this) == DialogResult.OK)
                            _dirBox.Text = Path.Combine(dlg.SelectedPath, AppDisplayName);
                    }
                };
                Controls.Add(_browseButton);

                _desktopBox.Text = "在桌面创建快捷方式";
                _desktopBox.Location = new Point(26, 180);
                _desktopBox.Size = new Size(240, 26);
                _desktopBox.Checked = true;
                Controls.Add(_desktopBox);

                _launchBox.Text = "安装完成后立即启动游戏";
                _launchBox.Location = new Point(26, 210);
                _launchBox.Size = new Size(260, 26);
                _launchBox.Checked = true;
                Controls.Add(_launchBox);

                Label tip = new Label();
                tip.Text = "登录数据将保存在用户目录（重装/升级不会清除）。无需管理员权限。";
                tip.ForeColor = Color.DimGray;
                tip.Location = new Point(26, 242);
                tip.Size = new Size(490, 24);
                Controls.Add(tip);

                _bar.Location = new Point(26, 274);
                _bar.Size = new Size(490, 10);
                _bar.Style = ProgressBarStyle.Continuous;
                Controls.Add(_bar);

                _statusLabel.Text = "准备就绪，点击“立即安装”开始。";
                _statusLabel.Location = new Point(26, 288);
                _statusLabel.Size = new Size(360, 24);
                Controls.Add(_statusLabel);

                _installButton.Text = "立即安装";
                _installButton.Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
                _installButton.BackColor = Color.FromArgb(24, 122, 205);
                _installButton.ForeColor = Color.White;
                _installButton.FlatStyle = FlatStyle.Flat;
                _installButton.Location = new Point(26, 316);
                _installButton.Size = new Size(150, 34);
                _installButton.Click += OnInstallClick;
                Controls.Add(_installButton);

                _closeButton.Text = "关闭";
                _closeButton.Location = new Point(186, 316);
                _closeButton.Size = new Size(100, 34);
                _closeButton.Click += delegate { if (!_installing) Close(); };
                Controls.Add(_closeButton);
            }

            private async void OnInstallClick(object sender, EventArgs e)
            {
                if (_installing) return;
                string dir = _dirBox.Text.Trim();
                if (string.IsNullOrEmpty(dir))
                {
                    MessageBox.Show("请选择安装目录。", AppDisplayName);
                    return;
                }
                _installing = true;
                _installButton.Enabled = false;
                _closeButton.Enabled = false;
                _browseButton.Enabled = false;
                _dirBox.Enabled = false;

                bool desktop = _desktopBox.Checked;
                bool launch = _launchBox.Checked;
                Progress<int> progress = new Progress<int>(p => { _bar.Value = Math.Min(100, p); });

                try
                {
                    _statusLabel.Text = "正在安装...";
                    await Task.Run(delegate { Install(dir, desktop, launch, progress); });
                    _bar.Value = 100;
                    _statusLabel.Text = "安装完成！";
                    DialogResult r = MessageBox.Show(this,
                        "云鸣潮全屏版 安装完成！\r\n\r\n" +
                        "安装位置：" + Path.GetFullPath(dir) + "\r\n" +
                        "退出游戏：按 Alt+F4\r\n\r\n" +
                        "现在打开云鸣潮全屏版吗？",
                        "安装完成", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                    if (r == DialogResult.Yes && !launch)
                    {
                        try
                        {
                            ProcessStartInfo psi = new ProcessStartInfo(Path.Combine(dir, AppExeName));
                            psi.UseShellExecute = true;
                            Process.Start(psi);
                        }
                        catch { }
                    }
                    Close();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "安装失败：" + ex.Message, "安装错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    _statusLabel.Text = "安装失败。";
                    _installing = false;
                    _installButton.Enabled = true;
                    _closeButton.Enabled = true;
                    _browseButton.Enabled = true;
                    _dirBox.Enabled = true;
                }
            }

            protected override void OnFormClosing(FormClosingEventArgs e)
            {
                if (_installing) e.Cancel = true;
                base.OnFormClosing(e);
            }
        }
    }
}
