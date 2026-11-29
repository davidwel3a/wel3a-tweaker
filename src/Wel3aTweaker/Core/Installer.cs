using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Win32;

namespace Wel3aTweaker.Core
{
    /// <summary>
    /// The tool installs itself: copies to Program Files, adds Start menu + desktop shortcuts and an
    /// "Add or remove programs" entry whose uninstall command is "Wel3aTweaker.exe --uninstall".
    /// </summary>
    public static class Installer
    {
        public const string AppName = "Wel3a Tweaker";
        private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Wel3aTweaker";

        public static string InstallDir =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), AppName);

        public static string InstalledExe => Path.Combine(InstallDir, "Wel3aTweaker.exe");

        public static string CurrentExe => Process.GetCurrentProcess().MainModule.FileName;

        public static bool RunningFromInstall =>
            string.Equals(Path.GetDirectoryName(CurrentExe)?.TrimEnd('\\'), InstallDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

        private static string StartMenuLink =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), AppName + ".lnk");

        private static string DesktopLink =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), AppName + ".lnk");

        public static string VersionText
        {
            get
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version;
                return $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
            }
        }

        public static void Install()
        {
            Directory.CreateDirectory(InstallDir);
            var src = CurrentExe;
            foreach (var file in new[] { src, src + ".config" })
                if (File.Exists(file)) File.Copy(file, Path.Combine(InstallDir, Path.GetFileName(file)), true);

            ShellLinks.Create(StartMenuLink, InstalledExe, InstallDir, AppName);
            ShellLinks.Create(DesktopLink, InstalledExe, InstallDir, AppName);
            WriteUninstallEntry();
        }

        public static void WriteUninstallEntry()
        {
            var h = RegistryHive.LocalMachine;
            Reg.Set(h, UninstallKey, "DisplayName", AppName, RegistryValueKind.String);
            Reg.Set(h, UninstallKey, "DisplayVersion", VersionText, RegistryValueKind.String);
            Reg.Set(h, UninstallKey, "Publisher", "Wel3a", RegistryValueKind.String);
            Reg.Set(h, UninstallKey, "DisplayIcon", InstalledExe, RegistryValueKind.String);
            Reg.Set(h, UninstallKey, "InstallLocation", InstallDir, RegistryValueKind.String);
            Reg.Set(h, UninstallKey, "UninstallString", "\"" + InstalledExe + "\" --uninstall", RegistryValueKind.String);
            Reg.Set(h, UninstallKey, "NoModify", 1, RegistryValueKind.DWord);
            Reg.Set(h, UninstallKey, "NoRepair", 1, RegistryValueKind.DWord);
            long kb = Directory.GetFiles(InstallDir).Sum(f => new FileInfo(f).Length) / 1024;
            Reg.Set(h, UninstallKey, "EstimatedSize", (int)kb, RegistryValueKind.DWord);
        }

        /// <summary>
        /// Removes shortcuts, the uninstall entry, the app's data and (a moment after we exit) its folder.
        /// Tweaks/boost should be reverted by the caller first.
        /// </summary>
        public static void Uninstall()
        {
            foreach (var link in new[] { StartMenuLink, DesktopLink })
                try { if (File.Exists(link)) File.Delete(link); } catch { }

            try
            {
                using (var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                    b.DeleteSubKeyTree(UninstallKey, false);
            }
            catch { }

            // The running exe can't delete itself: let cmd remove the folders two seconds after we exit.
            var targets = new[] { InstallDir, AppPaths.Dir }
                .Where(d => d.IndexOf("Wel3a", StringComparison.OrdinalIgnoreCase) >= 0 && Directory.Exists(d))
                .Select(d => "rmdir /s /q \"" + d + "\"");
            Process.Start(new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 3 > nul & " + string.Join(" & ", targets))
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WorkingDirectory = Path.GetTempPath(),
            });
        }
    }
}
