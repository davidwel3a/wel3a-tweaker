using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Wel3aTweaker.Core
{
    public static class Fmt
    {
        /// <summary>Left-to-right mark: keeps "15.9 GB" in order inside Arabic (RTL) text.</summary>
        public const string Lrm = "‎";

        public static string Bytes(long b)
        {
            var inv = CultureInfo.InvariantCulture;
            string s;
            if (b >= 1L << 30) s = (b / (double)(1L << 30)).ToString("0.0", inv) + " GB";
            else if (b >= 1L << 20) s = (b / (double)(1L << 20)).ToString("0", inv) + " MB";
            else if (b >= 1024) s = (b / 1024.0).ToString("0", inv) + " KB";
            else s = b + " B";
            return Lrm + s + Lrm;
        }

        public static string Percent(double pct) => Lrm + pct.ToString("0", CultureInfo.InvariantCulture) + "%" + Lrm;
    }

    // ------------------------------------------------------------------ power plans
    public static class PowerPlan
    {
        public const string Ultimate = "e9a42b02-d5df-448d-aa00-03f14749eb61";
        public const string High = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
        public const string Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";

        private static readonly Regex GuidRx = new Regex(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");

        private static string Run(string args)
        {
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "powercfg.exe"), args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using (var p = Process.Start(psi))
            {
                var output = p.StandardOutput.ReadToEnd();
                p.WaitForExit(15000);
                return output;
            }
        }

        public static string GetActive() => GuidRx.Match(Run("/getactivescheme")).Value.ToLowerInvariant();

        /// <summary>Display name of the active plan, e.g. "Balanced".</summary>
        public static string GetActiveName()
        {
            var m = Regex.Match(Run("/getactivescheme"), @"\((.+)\)\s*$");
            return m.Success ? m.Groups[1].Value.Trim() : "—";
        }

        public static List<string> List() =>
            GuidRx.Matches(Run("/list")).Cast<Match>().Select(m => m.Value.ToLowerInvariant()).ToList();

        public static bool SetActive(string guid)
        {
            Run("/setactive " + guid);
            return GetActive() == guid;
        }

        private static string Duplicate(string source)
        {
            var m = GuidRx.Match(Run("-duplicatescheme " + source));
            if (!m.Success) return null;
            var g = m.Value.ToLowerInvariant();
            return List().Contains(g) ? g : null;
        }

        /// <summary>Returns a performance plan GUID, creating "Ultimate Performance" if needed. null if the PC refuses.</summary>
        public static string EnsurePerformancePlan()
        {
            var plans = List();
            var saved = Settings.Get("power.perfPlan");
            if (saved != null && plans.Contains(saved)) return saved;
            if (plans.Contains(Ultimate)) return Ultimate;

            var created = Duplicate(Ultimate);
            if (created != null) { Settings.Set("power.perfPlan", created); return created; }

            if (plans.Contains(High)) return High;
            created = Duplicate(High);
            if (created != null) { Settings.Set("power.perfPlan", created); return created; }
            return null;
        }

        public static bool IsPerformanceActive()
        {
            var a = GetActive();
            return a == Ultimate || a == High || (a.Length > 0 && a == Settings.Get("power.perfPlan"));
        }
    }

    // ------------------------------------------------------------------ services
    public static class Svc
    {
        public static bool IsRunning(string name)
        {
            try { using (var sc = new ServiceController(name)) return sc.Status == ServiceControllerStatus.Running; }
            catch { return false; }
        }

        /// <returns>true if the service is stopped afterwards.</returns>
        public static bool Stop(string name)
        {
            try
            {
                using (var sc = new ServiceController(name))
                {
                    if (sc.Status == ServiceControllerStatus.Stopped) return true;
                    sc.Stop();
                    sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15));
                    return true;
                }
            }
            catch { return false; }
        }

        /// <summary>Starts a service, retrying once (some, like Windows Search, are slow or still stopping).</summary>
        public static bool Start(string name)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    using (var sc = new ServiceController(name))
                    {
                        if (sc.Status == ServiceControllerStatus.Running) return true;
                        if (sc.Status == ServiceControllerStatus.StopPending)
                            sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(20));
                        if (sc.Status == ServiceControllerStatus.Stopped) sc.Start();
                        sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(30));
                        return true;
                    }
                }
                catch { System.Threading.Thread.Sleep(2000); }
            }
            return IsRunning(name);
        }
    }

    // ------------------------------------------------------------------ memory
    public static class Memory
    {
        public static (long total, long available) Status()
        {
            var m = new Native.MEMORYSTATUSEX();
            if (!Native.GlobalMemoryStatusEx(m)) return (0, 0);
            return ((long)m.ullTotalPhys, (long)m.ullAvailPhys);
        }

        /// <summary>
        /// Trims idle working sets, flushes the modified list and purges the standby list
        /// (same thing RAMMap / ISLC do). Meant to be run BEFORE the game starts.
        /// </summary>
        public static bool Clean()
        {
            const int SystemMemoryListInformation = 80;
            Native.EnablePrivilege("SeProfileSingleProcessPrivilege");
            Native.EnablePrivilege("SeIncreaseQuotaPrivilege");

            int cmd = 2; // MemoryEmptyWorkingSets
            Native.NtSetSystemInformation(SystemMemoryListInformation, ref cmd, sizeof(int));
            cmd = 3;     // MemoryFlushModifiedList
            Native.NtSetSystemInformation(SystemMemoryListInformation, ref cmd, sizeof(int));
            cmd = 4;     // MemoryPurgeStandbyList
            return Native.NtSetSystemInformation(SystemMemoryListInformation, ref cmd, sizeof(int)) == 0;
        }
    }

    /// <summary>Total CPU usage between two calls (kernel time includes idle time).</summary>
    public class CpuMeter
    {
        private long _idle, _total;

        public CpuMeter() { Next(); }

        public double Next()
        {
            if (!Native.GetSystemTimes(out var idle, out var kernel, out var user)) return 0;
            long total = kernel + user;
            long dIdle = idle - _idle, dTotal = total - _total;
            _idle = idle; _total = total;
            return dTotal <= 0 ? 0 : Math.Max(0, Math.Min(100, (dTotal - dIdle) * 100.0 / dTotal));
        }
    }

    // ------------------------------------------------------------------ system info
    public static class SysInfo
    {
        public static string Cpu()
        {
            try
            {
                var name = Reg.Get(RegistryHive.LocalMachine, @"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString") as string;
                return (Regex.Replace(name ?? L.T("غير معروف", "Unknown"), @"\s+", " ").Trim()) + $"  ·  {Environment.ProcessorCount} threads";
            }
            catch { return L.T("غير معروف", "Unknown"); }
        }

        public static string Gpu()
        {
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController"))
                {
                    var names = s.Get().Cast<ManagementBaseObject>()
                        .Select(m => m["Name"]?.ToString())
                        .Where(n => !string.IsNullOrWhiteSpace(n) && n.IndexOf("Basic Display", StringComparison.OrdinalIgnoreCase) < 0)
                        .Distinct().ToList();
                    return names.Count == 0 ? L.T("غير معروف", "Unknown") : string.Join("\n", names);
                }
            }
            catch { return L.T("غير معروف", "Unknown"); }
        }

        public static string Os()
        {
            try
            {
                const string k = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
                var product = Reg.Get(RegistryHive.LocalMachine, k, "ProductName") as string ?? "Windows";
                var display = Reg.Get(RegistryHive.LocalMachine, k, "DisplayVersion") as string ?? "";
                int.TryParse(Reg.Get(RegistryHive.LocalMachine, k, "CurrentBuild") as string, out var build);
                if (build >= 22000) product = product.Replace("Windows 10", "Windows 11");
                return $"{product} {display}  ·  build {build}".Trim();
            }
            catch { return "Windows"; }
        }
    }

    // ------------------------------------------------------------------ restore point
    public static class RestorePoint
    {
        /// <returns>null on success, otherwise an error message.</returns>
        public static string Create(string description)
        {
            const string freqKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore";
            const string freqName = "SystemRestorePointCreationFrequency";
            object oldFreq = null;
            try
            {
                // Windows silently skips a restore point if one was made in the last 24h; lift that for this one call.
                oldFreq = Reg.Get(RegistryHive.LocalMachine, freqKey, freqName);
                Reg.Set(RegistryHive.LocalMachine, freqKey, freqName, 0, RegistryValueKind.DWord);

                using (var mc = new ManagementClass(new ManagementScope(@"\\.\root\default"), new ManagementPath("SystemRestore"), null))
                {
                    var inParams = mc.GetMethodParameters("CreateRestorePoint");
                    inParams["Description"] = description;
                    inParams["RestorePointType"] = 12; // MODIFY_SETTINGS
                    inParams["EventType"] = 100;       // BEGIN_SYSTEM_CHANGE
                    var result = mc.InvokeMethod("CreateRestorePoint", inParams, null);
                    var rv = Convert.ToUInt32(result["ReturnValue"]);
                    if (rv == 0) return null;
                    if (rv == 1058) return L.T("حماية النظام (System Protection) مقفولة على الجهاز ده. تقدر تفتحها من: إعدادات النظام ← System Protection.",
                                               "System Protection is turned off on this PC. You can turn it on in System settings → System Protection.");
                    return L.T("ويندوز رجّع كود خطأ ", "Windows returned error code ") + rv;
                }
            }
            catch (Exception ex) { return ex.Message; }
            finally
            {
                try
                {
                    if (oldFreq == null) Reg.Delete(RegistryHive.LocalMachine, freqKey, freqName);
                    else Reg.Set(RegistryHive.LocalMachine, freqKey, freqName, oldFreq, RegistryValueKind.DWord);
                }
                catch { }
            }
        }
    }
}
