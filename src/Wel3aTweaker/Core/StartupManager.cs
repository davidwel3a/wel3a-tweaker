using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace Wel3aTweaker.Core
{
    public class StartupItem : INotifyPropertyChanged
    {
        public string Name { get; set; }
        public string Publisher { get; set; }
        public string Command { get; set; }
        public string ExePath { get; set; }
        public string Location { get; set; }
        public long RunningBytes { get; set; }
        public string RunningText => RunningBytes > 0 ? L.T("شغال · ", "Running · ") + Fmt.Bytes(RunningBytes) : "";
        public string Details => string.IsNullOrEmpty(Publisher) ? Location : L.Ltr(Publisher) + "  ·  " + Location;

        // where it lives, and where Windows keeps its on/off flag
        internal RegistryHive ApprovedHive;
        internal string ApprovedKey;
        internal string ApprovedName;

        private System.Windows.Media.ImageSource _icon;
        public System.Windows.Media.ImageSource Icon { get => _icon; set { _icon = value; Raise(nameof(Icon)); } }

        private bool _enabled;
        public bool Enabled { get => _enabled; set { _enabled = value; Raise(nameof(Enabled)); } }

        private bool _busy;
        public bool IsIdle => !_busy;
        public bool IsBusy { get => _busy; set { _busy = value; Raise(nameof(IsIdle)); } }

        public event PropertyChangedEventHandler PropertyChanged;
        private void Raise(string n) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
    }

    /// <summary>
    /// Startup apps, enabled/disabled exactly the way Task Manager does it (the StartupApproved keys),
    /// so the two always agree and nothing is deleted.
    /// </summary>
    public static class StartupManager
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunKey32 = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
        private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

        public static List<StartupItem> Load()
        {
            var running = RunningMemory();
            var items = new List<StartupItem>();

            AddRegistry(items, running, RegistryHive.CurrentUser, RunKey, Approved + "Run", L.T("المستخدم", "Current user"));
            AddRegistry(items, running, RegistryHive.LocalMachine, RunKey, Approved + "Run", L.T("كل المستخدمين", "All users"));
            AddRegistry(items, running, RegistryHive.LocalMachine, RunKey32, Approved + "Run32", L.T("كل المستخدمين", "All users"));
            AddFolder(items, running, Environment.GetFolderPath(Environment.SpecialFolder.Startup),
                      RegistryHive.CurrentUser, L.T("فولدر Startup", "Startup folder"));
            AddFolder(items, running, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup),
                      RegistryHive.LocalMachine, L.T("فولدر Startup", "Startup folder"));

            return items.OrderByDescending(i => i.Enabled).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static void SetEnabled(StartupItem item, bool enabled)
        {
            // Task Manager's format: 12 bytes; first byte 02 = enabled, 03 = disabled (+ FILETIME of when).
            var data = new byte[12];
            data[0] = enabled ? (byte)2 : (byte)3;
            if (!enabled) BitConverter.GetBytes(DateTime.Now.ToFileTime()).CopyTo(data, 4);
            Reg.Set(item.ApprovedHive, item.ApprovedKey, item.ApprovedName, data, RegistryValueKind.Binary);
            item.Enabled = IsEnabled(item.ApprovedHive, item.ApprovedKey, item.ApprovedName);
        }

        private static bool IsEnabled(RegistryHive hive, string key, string name)
        {
            var v = Reg.Get(hive, key, name) as byte[];
            return v == null || v.Length == 0 || (v[0] & 1) == 0;
        }

        private static void AddRegistry(List<StartupItem> items, Dictionary<string, long> running,
                                        RegistryHive hive, string key, string approvedKey, string location)
        {
            foreach (var name in Reg.ValueNames(hive, key))
            {
                if (string.IsNullOrEmpty(name)) continue;
                var cmd = Reg.Get(hive, key, name) as string;
                if (string.IsNullOrWhiteSpace(cmd)) continue;
                var exe = ExeFromCommand(cmd);
                items.Add(Make(name, cmd, exe, location, running, hive, approvedKey, name));
            }
        }

        private static void AddFolder(List<StartupItem> items, Dictionary<string, long> running,
                                      string folder, RegistryHive hive, string location)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
            foreach (var file in Directory.GetFiles(folder))
            {
                var fileName = Path.GetFileName(file);
                if (fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                var exe = fileName.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? ShellLinks.ResolveTarget(file) : file;
                items.Add(Make(Path.GetFileNameWithoutExtension(file), file, exe, location, running,
                               hive, Approved + "StartupFolder", fileName));
            }
        }

        private static StartupItem Make(string name, string cmd, string exe, string location, Dictionary<string, long> running,
                                        RegistryHive hive, string approvedKey, string approvedName)
        {
            string display = name, publisher = "";
            if (exe != null && File.Exists(exe))
            {
                try
                {
                    var info = FileVersionInfo.GetVersionInfo(exe);
                    if (!string.IsNullOrWhiteSpace(info.FileDescription)) display = info.FileDescription.Trim();
                    publisher = info.CompanyName?.Trim() ?? "";
                }
                catch { }
            }
            long mem = 0;
            if (exe != null) running.TryGetValue(Path.GetFileNameWithoutExtension(exe), out mem);
            return new StartupItem
            {
                Name = display,
                Publisher = publisher,
                Command = cmd,
                ExePath = exe,
                Location = location,
                RunningBytes = mem,
                ApprovedHive = hive,
                ApprovedKey = approvedKey,
                ApprovedName = approvedName,
                Enabled = IsEnabled(hive, approvedKey, approvedName),
            };
        }

        /// <summary>"C:\x\app.exe" --flag  →  C:\x\app.exe</summary>
        internal static string ExeFromCommand(string cmd)
        {
            cmd = Environment.ExpandEnvironmentVariables(cmd.Trim());
            if (cmd.StartsWith("\""))
            {
                int end = cmd.IndexOf('"', 1);
                if (end > 1) return cmd.Substring(1, end - 1);
            }
            int i = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (i > 0) return cmd.Substring(0, i + 4);
            return cmd.Split(' ')[0];
        }

        private static Dictionary<string, long> RunningMemory()
        {
            var d = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    d.TryGetValue(p.ProcessName, out var b);
                    d[p.ProcessName] = b + p.WorkingSet64;
                }
                catch { }
                finally { p.Dispose(); }
            }
            return d;
        }
    }
}
