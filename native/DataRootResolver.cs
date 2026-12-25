using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace YunMingChaoFullscreen
{
    // Picks a writable data root before WebView2/logging is initialized.
    // Priority:
    //   1. explicit YMC_DATA_ROOT (tests / advanced users)
    //   2. HKCU\Software\YunMingChaoFullscreen\DataRoot (set by the installer)
    //   3. portable "YunMingChaoData" beside the exe (login data travels with the exe)
    //   4. %LOCALAPPDATA%\YunMingChaoFullscreen
    //   5. %TEMP%\YunMingChaoFullscreen
    // Some machines / security suites deny new executables access to AppData, so a
    // write probe is performed instead of assuming the folder is usable.
    internal static class DataRootResolver
    {
        private static string _cachedRoot;
        private static string _cachedNote;
        private static readonly object Gate = new object();

        internal static string ResolveRoot()
        {
            string note;
            return ResolveRoot(out note);
        }

        internal static string ResolveRoot(out string note)
        {
            lock (Gate)
            {
                if (!string.IsNullOrEmpty(_cachedRoot))
                {
                    note = _cachedNote;
                    return _cachedRoot;
                }
            }

            string chosen = null;
            string chosenNote = "";
            string overrideDir = Environment.GetEnvironmentVariable("YMC_DATA_ROOT");
            if (!string.IsNullOrEmpty(overrideDir))
            {
                string full;
                try { full = Path.GetFullPath(overrideDir); }
                catch { full = overrideDir; }
                if (TryPrepare(full))
                {
                    chosen = full;
                    chosenNote = "override";
                }
            }
            if (chosen == null)
            {
                string installedRoot = GetRegistryDataRoot();
                if (!string.IsNullOrEmpty(installedRoot) && TryPrepare(installedRoot))
                {
                    chosen = Path.GetFullPath(installedRoot);
                    chosenNote = "installer-userdata";
                }
            }
            if (chosen == null)
            {
                string exeDir;
                try { exeDir = AppDomain.CurrentDomain.BaseDirectory; }
                catch { exeDir = Path.GetDirectoryName(typeof(DataRootResolver).Assembly.Location) ?? "."; }
                string portable = Path.Combine(exeDir, "YunMingChaoData");
                if (TryPrepare(portable))
                {
                    chosen = Path.GetFullPath(portable);
                    chosenNote = "portable";
                }
            }
            if (chosen == null)
            {
                string local = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "YunMingChaoFullscreen");
                if (TryPrepare(local))
                {
                    chosen = Path.GetFullPath(local);
                    chosenNote = "localappdata";
                }
            }
            if (chosen == null)
            {
                string temp = Path.Combine(Path.GetTempPath(), "YunMingChaoFullscreen");
                if (TryPrepare(temp))
                {
                    chosen = Path.GetFullPath(temp);
                    chosenNote = "temp";
                }
            }
            if (chosen == null)
            {
                // Last resort: let the normal exception path produce a useful error.
                throw new InvalidOperationException(
                    "没有可写的数据目录。请把程序放到可写文件夹（例如 D:\\YunMingChao\\）后重试。");
            }

            lock (Gate)
            {
                _cachedRoot = chosen;
                _cachedNote = chosenNote;
            }
            note = chosenNote;
            return chosen;
        }

        internal const string RegistryKeyPath = @"Software\YunMingChaoFullscreen";

        internal static string GetRegistryDataRoot()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RegistryKeyPath, false))
                {
                    if (key == null) return null;
                    object value = key.GetValue("DataRoot");
                    return value as string;
                }
            }
            catch
            {
                return null;
            }
        }

        internal static bool UseSystemProxy()
        {
            // File-based setting in DataRoot works even if an antivirus / sandbox
            // blocks HKCU registry writes for unsigned executables.
            try
            {
                string file = Path.Combine(ResolveRoot(), "use-system-proxy.txt");
                if (File.Exists(file))
                {
                    string s = File.ReadAllText(file).Trim();
                    return s == "1" || s.Equals("true", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch { }
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RegistryKeyPath, false))
                {
                    if (key != null)
                    {
                        object value = key.GetValue("UseSystemProxy");
                        if (value != null) return Convert.ToInt32(value) != 0;
                    }
                }
            }
            catch { }
            // Default: direct connection. Domestic cloud gaming should never route
            // through an overseas VPN / HTTP proxy by accident.
            return false;
        }

        internal static void SetUseSystemProxy(bool enabled)
        {
            try
            {
                string file = Path.Combine(ResolveRoot(), "use-system-proxy.txt");
                File.WriteAllText(file, enabled ? "1" : "0");
            }
            catch { }
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RegistryKeyPath))
                {
                    if (key != null) key.SetValue("UseSystemProxy", enabled ? 1 : 0, RegistryValueKind.DWord);
                }
            }
            catch { }
        }

        internal static bool TryPrepare(string root)
        {
            if (string.IsNullOrEmpty(root)) return false;
            try
            {
                Directory.CreateDirectory(root);
                string probe = Path.Combine(root, ".ymc-write-test-" + Process.GetCurrentProcess().Id);
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
