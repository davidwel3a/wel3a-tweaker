using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Wel3aTweaker.Core
{
    public class BoostOptions
    {
        public bool CloseApps = true;
        public bool StopServices = true;
        public bool PowerPlan = true;
        public bool FreeRam = true;
        public bool FlushDns = true;
        public bool HighPriority = true;
        public bool GpuPreference = true;
        public bool AutoRestore = true;
        public bool ReopenApps = true;
        public List<string> AppsToClose = new List<string>();
        /// <summary>Apps kept running but pushed to "Below normal" priority while playing (e.g. Discord).</summary>
        public List<string> AppsToLower = new List<string>();
        /// <summary>Set when boosting while the game is already running: the game is never closed or trimmed.</summary>
        public string GameProcess;
    }

    /// <summary>A background app in the booster list. Mode: 0 = leave it, 1 = lower its priority, 2 = close it.</summary>
    public class ProcInfo : INotifyPropertyChanged
    {
        public string Name { get; set; }
        public long Bytes { get; set; }
        public string SizeText => Fmt.Bytes(Bytes);

        private int _mode;
        public int Mode
        {
            get => _mode;
            set
            {
                _mode = value;
                Raise(nameof(Mode)); Raise(nameof(IsNone)); Raise(nameof(IsLower)); Raise(nameof(IsClose));
            }
        }

        // Radio buttons bind to these; a "false" coming from the other buttons of the group is ignored.
        public bool IsNone { get => _mode == 0; set { if (value) Mode = 0; } }
        public bool IsLower { get => _mode == 1; set { if (value) Mode = 1; } }
        public bool IsClose { get => _mode == 2; set { if (value) Mode = 2; } }

        public event PropertyChangedEventHandler PropertyChanged;
        private void Raise(string n) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
    }

    public class GameEntry : INotifyPropertyChanged
    {
        public string Name { get; set; }
        /// <summary>What we launch: an .exe, a shortcut, or a launcher link (steam://, com.epicgames.launcher://…).</summary>
        public string Path { get; set; }
        public string Args { get; set; } = "";
        /// <summary>The game's real .exe when known (for the icon, GPU preference and process name).</summary>
        public string ExePath { get; set; } = "";
        /// <summary>Steam / Epic / Riot / GOG / Ubisoft / Manual.</summary>
        public string Source { get; set; } = "Manual";

        private string _proc;
        /// <summary>Process name (no .exe) used to set priority and detect when the game closes.</summary>
        public string ProcessName
        {
            get => _proc;
            set { _proc = value; Raise(nameof(ProcessName)); Raise(nameof(Subtitle)); }
        }

        private System.Windows.Media.ImageSource _icon;
        public System.Windows.Media.ImageSource Icon { get => _icon; set { _icon = value; Raise(nameof(Icon)); } }

        public string Initial => string.IsNullOrEmpty(Name) ? "?" : Name.Substring(0, 1).ToUpperInvariant();

        public string SourceText => Source == "Manual" || Source == "يدوي" ? L.T("يدوي", "Manual") : Source;

        public string Subtitle => string.IsNullOrEmpty(ProcessName) ? SourceText : SourceText + "  ·  " + L.Ltr(ProcessName + ".exe");
        public bool IsUri => Path != null && Path.Contains("://");

        public event PropertyChangedEventHandler PropertyChanged;
        private void Raise(string n) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));

        public string Serialize() => string.Join("*", Name, Path, ProcessName ?? "", Args ?? "", ExePath ?? "", Source ?? "");

        public static GameEntry Parse(string s)
        {
            var p = s.Split('*');
            if (p.Length < 2) return null;
            string At(int i, string def = "") => p.Length > i ? p[i] : def;
            var source = At(5, "Manual");
            if (source == "يدوي" || source == "") source = "Manual";
            return new GameEntry { Name = p[0], Path = p[1], ProcessName = At(2), Args = At(3), ExePath = At(4), Source = source };
        }

        public static GameEntry FromFile(string file)
        {
            var g = new GameEntry { Name = System.IO.Path.GetFileNameWithoutExtension(file), Path = file, ProcessName = "" };
            var exe = g.ResolveExe();
            if (exe != null) { g.ExePath = exe; g.ProcessName = System.IO.Path.GetFileNameWithoutExtension(exe); }
            return g;
        }

        /// <summary>The real .exe behind this entry (follows .lnk shortcuts). null for .url / launcher links without a known exe.</summary>
        public string ResolveExe()
        {
            if (!string.IsNullOrEmpty(ExePath) && File.Exists(ExePath)) return ExePath;
            if (IsUri) return null;
            var ext = System.IO.Path.GetExtension(Path).ToLowerInvariant();
            if (ext == ".exe") return Path;
            if (ext != ".lnk") return null;
            var target = ShellLinks.ResolveTarget(Path);
            return target != null && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? target : null;
        }
    }

    /// <summary>What happened during one play session (shown when the game closes).</summary>
    public class SessionReport
    {
        public class Usage
        {
            public string Name { get; set; }
            public string Value { get; set; }
        }

        public string Game;
        public DateTime Start, End;
        public TimeSpan Duration => End - Start;
        public double AvgCpu, PeakCpu, AvgRam, PeakRam;
        public long RamFreed;
        public double GameCpuPercent;
        public List<Usage> TopBackground = new List<Usage>();
    }

    public static class Booster
    {
        /// <summary>Background services that are safe to pause while gaming (restarted on restore).</summary>
        private static readonly Dictionary<string, (string ar, string en)> PauseServices = new Dictionary<string, (string, string)>
        {
            ["wuauserv"] = ("تحديثات ويندوز", "Windows Update"),
            ["BITS"] = ("التحميل في الخلفية (BITS)", "Background downloads (BITS)"),
            ["DoSvc"] = ("Delivery Optimization", "Delivery Optimization"),
            ["WSearch"] = ("فهرسة البحث", "Search indexing"),
        };

        private static string ServiceLabel(string name) =>
            PauseServices.TryGetValue(name, out var n) ? L.T(n.ar, n.en) : name;

        /// <summary>Pre-selected for closing the first time if they are running.</summary>
        public static readonly string[] SuggestedApps =
        {
            "OneDrive", "ms-teams", "Teams", "Skype", "PhoneExperienceHost", "YourPhone",
            "AdobeARM", "AdobeCollabSync", "Widgets", "WidgetService", "Copilot",
        };

        /// <summary>Never offered for closing: Windows itself, security, drivers, game launchers and anti-cheats.</summary>
        private static readonly HashSet<string> Protected = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Idle", "System", "Registry", "Memory Compression", "smss", "csrss", "wininit", "winlogon", "services",
            "lsass", "LsaIso", "svchost", "explorer", "dwm", "fontdrvhost", "sihost", "ctfmon", "taskhostw",
            "RuntimeBroker", "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost", "SearchApp", "SearchUI",
            "TextInputHost", "conhost", "dllhost", "ApplicationFrameHost", "LockApp", "ShellHost", "SystemSettingsBroker",
            "SecurityHealthSystray", "SecurityHealthService", "MsMpEng", "NisSrv", "MpDefenderCoreService", "smartscreen",
            "audiodg", "WmiPrvSE", "spoolsv", "WUDFHost", "UserOOBEBroker", "Wel3aTweaker",
            "NVDisplay.Container", "nvcontainer", "RadeonSoftware", "AMDRSServ", "igfxEM",
            "steam", "steamwebhelper", "steamservice", "EpicGamesLauncher", "EpicWebHelper", "Battle.net", "Agent",
            "Riot Client", "RiotClientServices", "RiotClientUx", "RiotClientUxRender", "RiotClientCrashHandler", "vgc", "vgtray",
            "LeagueClient", "LeagueClientUx", "LeagueClientUxRender",
            "EasyAntiCheat", "EasyAntiCheat_EOS",
            "BEService", "FACEIT", "faceitclient", "EADesktop", "EABackgroundService", "UbisoftConnect", "upc",
            "GalaxyClient", "XboxPcApp", "GameBar", "GameBarFTServer", "gamingservices", "gamingservicesnet",
        };

        public static bool IsActive => Settings.GetBool("boost.active", false);

        /// <param name="gameProcesses">The user's own games: never offered for closing.</param>
        public static List<ProcInfo> ListApps(IEnumerable<string> gameProcesses)
        {
            var self = Process.GetCurrentProcess();
            int session = self.SessionId, selfId = self.Id;
            var games = new HashSet<string>(gameProcesses.Where(x => !string.IsNullOrWhiteSpace(x)), StringComparer.OrdinalIgnoreCase);
            var groups = new Dictionary<string, ProcInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id == selfId || p.SessionId != session) continue;
                    var name = p.ProcessName;
                    if (Protected.Contains(name) || games.Contains(name) || IsLikelyGame(name)) continue;
                    if (!groups.TryGetValue(name, out var info))
                        groups[name] = info = new ProcInfo { Name = name };
                    info.Bytes += p.WorkingSet64;
                }
                catch { }
                finally { p.Dispose(); }
            }
            return groups.Values.Where(x => x.Bytes >= 10L << 20).OrderByDescending(x => x.Bytes).ToList();
        }

        /// <summary>Unreal / anti-cheat style game executables, so a running game is never offered for closing.</summary>
        private static bool IsLikelyGame(string name) =>
            name.EndsWith("-Win64-Shipping", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith("-WinGDK-Shipping", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith("_BE", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith("_EAC", StringComparison.OrdinalIgnoreCase);

        private static bool IsStoreApp(string path) =>
            path.IndexOf(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) >= 0;

        // ================================================================ boost

        public static void Boost(BoostOptions o, Action<string> log)
        {
            var (_, availBefore) = Memory.Status();
            log(L.T("بدأنا البوست...", "Starting the boost..."));

            bool wasActive = IsActive;
            var closed = wasActive ? Settings.GetList("boost.closed") : new List<string>();
            var lowered = wasActive ? Settings.GetList("boost.lowered") : new List<string>();
            var services = wasActive ? Settings.GetList("boost.services") : new List<string>();
            var prevPlan = wasActive ? Settings.Get("boost.prevPlan") : null;
            bool IsGame(string n) => string.Equals(n, o.GameProcess, StringComparison.OrdinalIgnoreCase);

            // 1) close the apps the user picked
            if (o.CloseApps)
            {
                int count = 0;
                foreach (var name in o.AppsToClose.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (IsGame(name)) continue;
                    var procs = Process.GetProcessesByName(name);
                    if (procs.Length == 0) continue;
                    string path = null; long bytes = 0; int killed = 0;
                    foreach (var p in procs)
                    {
                        try { bytes += p.WorkingSet64; if (path == null) path = p.MainModule?.FileName; } catch { }
                        try { p.Kill(); p.WaitForExit(2000); killed++; } catch { }
                        finally { p.Dispose(); }
                    }
                    if (killed > 0)
                    {
                        count++;
                        log("✔ " + L.T($"قفلنا {name} ({Fmt.Bytes(bytes)})", $"Closed {name} ({Fmt.Bytes(bytes)})"));
                        // Store apps (WindowsApps) can't be reopened from their exe path; Windows restarts them itself.
                        if (path != null && !IsStoreApp(path) && !closed.Contains(path, StringComparer.OrdinalIgnoreCase)) closed.Add(path);
                    }
                    else log("✖ " + L.T($"معرفناش نقفل {name}", $"Couldn't close {name}"));
                }

                // 2) lower the priority of the apps the user wants to keep (Discord for voice, etc.)
                foreach (var name in o.AppsToLower.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (IsGame(name)) continue;
                    var procs = Process.GetProcessesByName(name);
                    if (procs.Length == 0) continue;
                    string original = null; int changed = 0;
                    foreach (var p in procs)
                    {
                        try
                        {
                            if (original == null) original = p.PriorityClass.ToString();
                            if (p.PriorityClass == ProcessPriorityClass.Normal || p.PriorityClass == ProcessPriorityClass.AboveNormal)
                            {
                                p.PriorityClass = ProcessPriorityClass.BelowNormal;
                                changed++;
                            }
                        }
                        catch { }
                        finally { p.Dispose(); }
                    }
                    if (changed > 0)
                    {
                        count++;
                        log("✔ " + L.T($"خفّضنا أولوية {name} (فاضل شغال)", $"Lowered {name}'s priority (still running)"));
                        if (!lowered.Any(x => x.StartsWith(name + "=", StringComparison.OrdinalIgnoreCase)))
                            lowered.Add(name + "=" + (original ?? "Normal"));
                    }
                }
                if (count == 0) log("• " + L.T("مفيش برامج من اللي اخترتها شغالة", "None of the selected apps are running"));
            }

            // 3) pause background services
            if (o.StopServices)
            {
                foreach (var s in PauseServices.Keys)
                {
                    if (!Svc.IsRunning(s)) continue;
                    if (Svc.Stop(s))
                    {
                        log("✔ " + L.T("وقفنا مؤقتاً: ", "Paused: ") + ServiceLabel(s));
                        if (!services.Contains(s)) services.Add(s);
                    }
                    else log("• " + ServiceLabel(s) + L.T(": ويندوز مرضيش يوقفها، مش مشكلة", ": Windows wouldn't pause it, that's fine"));
                }
            }

            // 4) power plan
            if (o.PowerPlan)
            {
                if (PowerPlan.IsPerformanceActive()) log("• " + L.T("خطة الطاقة أصلاً على أعلى أداء", "Power plan is already on maximum performance"));
                else
                {
                    var current = PowerPlan.GetActive();
                    var perf = PowerPlan.EnsurePerformancePlan();
                    if (perf != null && PowerPlan.SetActive(perf))
                    {
                        if (prevPlan == null) prevPlan = current;
                        log("✔ " + L.T("خطة الطاقة: Ultimate Performance", "Power plan: Ultimate Performance"));
                    }
                    else log("✖ " + L.T("الجهاز ده مش بيسمح بتغيير خطة الطاقة", "This PC doesn't allow changing the power plan"));
                }
            }

            // 5) DNS
            if (o.FlushDns)
            {
                try { Native.DnsFlushResolverCache(); log("✔ " + L.T("مسحنا كاش الـ DNS", "Flushed the DNS cache")); }
                catch { log("✖ " + L.T("معرفناش نمسح كاش الـ DNS", "Couldn't flush the DNS cache")); }
            }

            // 6) RAM (last, after closing apps, so it frees the most)
            long freed = 0;
            if (o.FreeRam && !string.IsNullOrEmpty(o.GameProcess))
            {
                // In-game: trim only background apps. Trimming the game (or purging the cache it reads from)
                // would make it stutter while it pulls everything back into memory.
                int trimmed = TrimBackground(o.GameProcess);
                Thread.Sleep(600);
                var (_, availAfter) = Memory.Status();
                freed = Math.Max(0, availAfter - availBefore);
                log("✔ " + L.T($"فضّينا رامات {trimmed} برنامج في الخلفية من غير ما نلمس اللعبة (فاضي {Fmt.Bytes(availAfter)})",
                               $"Trimmed memory of {trimmed} background apps without touching the game ({Fmt.Bytes(availAfter)} free)"));
            }
            else if (o.FreeRam)
            {
                bool ok = false;
                try { ok = Memory.Clean(); } catch { }
                Thread.Sleep(600);
                var (_, availAfter) = Memory.Status();
                freed = Math.Max(0, availAfter - availBefore);
                if (ok) log("✔ " + L.T($"فضّينا الرامات: بقى فاضي {Fmt.Bytes(availAfter)}" + (freed > 0 ? $" (+{Fmt.Bytes(freed)})" : ""),
                                       $"Freed memory: {Fmt.Bytes(availAfter)} free" + (freed > 0 ? $" (+{Fmt.Bytes(freed)})" : "")));
                else log("✖ " + L.T("معرفناش نفضّي الرامات", "Couldn't free memory"));
            }

            Settings.SetList("boost.closed", closed);
            Settings.SetList("boost.lowered", lowered);
            Settings.SetList("boost.services", services);
            Settings.Set("boost.prevPlan", prevPlan);
            Settings.Set("boost.freed", freed.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Settings.SetBool("boost.active", true);
            log("✔ " + L.T("الجهاز جاهز للعب", "Your PC is ready to play"));
        }

        /// <summary>Empties the working sets of the user's background apps, skipping the game, Windows and anti-cheats.</summary>
        private static int TrimBackground(string gameProcess)
        {
            const uint PROCESS_SET_QUOTA = 0x0100, PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
            var self = Process.GetCurrentProcess();
            int session = self.SessionId, selfId = self.Id, count = 0;
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id == selfId || p.SessionId != session) continue;
                    var name = p.ProcessName;
                    if (Protected.Contains(name) || IsLikelyGame(name) ||
                        string.Equals(name, gameProcess, StringComparison.OrdinalIgnoreCase)) continue;
                    var h = Native.OpenProcess(PROCESS_SET_QUOTA | PROCESS_QUERY_LIMITED_INFORMATION, false, p.Id);
                    if (h == IntPtr.Zero) continue;
                    try { if (Native.EmptyWorkingSet(h)) count++; }
                    finally { Native.CloseHandle(h); }
                }
                catch { }
                finally { p.Dispose(); }
            }
            return count;
        }

        // ================================================================ launch & watch

        public static void LaunchGame(GameEntry g, BoostOptions o, Action<string> log)
        {
            var exe = g.ResolveExe();
            if (o.GpuPreference && exe != null)
            {
                try
                {
                    // Same setting as Settings > Display > Graphics > "High performance"
                    Reg.Set(RegistryHive.CurrentUser, @"Software\Microsoft\DirectX\UserGpuPreferences", exe, "GpuPreference=2;", RegistryValueKind.String);
                    log("✔ " + L.T("اللعبة هتشتغل على كارت الشاشة القوي", "The game will run on the high-performance GPU"));
                }
                catch { }
            }

            var dir = g.IsUri ? null : System.IO.Path.GetDirectoryName(g.Path);
            ShellLauncher.Launch(g.Path, g.Args ?? "", dir);
            log("• " + L.T($"بنفتح {g.Name}...", $"Launching {g.Name}..."));
            // Riot games: the client only opens the game's page (Riot disabled auto-launch),
            // so the window starts RiotClient.AutoPlay right after this to press Play.
        }

        /// <summary>
        /// Starts a program as the normal (non-admin) user, in its own folder.
        /// Steam / Discord overlays and some launchers break when a game runs elevated,
        /// and many games can't find their files unless the working directory is their folder.
        /// </summary>
        public static void LaunchAsUser(string path) =>
            ShellLauncher.Launch(path, "", System.IO.Path.GetDirectoryName(path));

        private static Dictionary<string, double> CpuSnapshot()
        {
            var d = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    var name = p.ProcessName;
                    d.TryGetValue(name, out var t);
                    d[name] = t + p.TotalProcessorTime.TotalSeconds;
                }
                catch { /* protected / exited */ }
                finally { p.Dispose(); }
            }
            return d;
        }

        /// <summary>
        /// Waits for the game, gives it High priority, samples CPU/RAM while it runs and,
        /// when it closes, reports the session and restores everything.
        /// </summary>
        public static async Task WatchGame(string processName, string gameName, BoostOptions o, Action<string> log,
                                           Action<SessionReport> onReport, CancellationToken ct)
        {
            // Launchers can take a while (login, updates, pressing Play), so give the game 15 minutes to show up.
            const int waitMinutes = 15;
            log("• " + L.T($"مستنيين {processName}.exe يفتح (لحد {waitMinutes} دقيقة)...", $"Waiting for {processName}.exe to start (up to {waitMinutes} min)..."));
            var waitStart = DateTime.Now;
            while (Process.GetProcessesByName(processName).Length == 0)
            {
                if ((DateTime.Now - waitStart).TotalMinutes > waitMinutes)
                {
                    log("✖ " + L.T($"اللعبة مفتحتش خلال {waitMinutes} دقيقة.", $"The game didn't start within {waitMinutes} minutes."));
                    if (o.AutoRestore) Restore(log);
                    else log("• " + L.T("دوس \"إرجاع\" لما تخلص.", "Press \"Restore\" when you're done."));
                    return;
                }
                await Task.Delay(2000, ct);
            }

            log("✔ " + L.T("اللعبة شغّالة. العب براحتك، هنرجّع كل حاجة أول ما تقفلها.", "The game is running. Enjoy — everything goes back to normal when you close it."));

            var report = new SessionReport { Game = gameName, Start = DateTime.Now };
            long.TryParse(Settings.Get("boost.freed"), out report.RamFreed);
            var cpu = new CpuMeter();
            var cpuStart = await Task.Run(() => CpuSnapshot(), ct);
            double cpuSum = 0, ramSum = 0; int samples = 0;

            var boosted = new HashSet<int>();
            int goneChecks = 0;
            while (true)
            {
                var procs = Process.GetProcessesByName(processName);
                if (procs.Length == 0)
                {
                    if (++goneChecks >= 2) break;
                }
                else
                {
                    goneChecks = 0;
                    if (o.HighPriority)
                        foreach (var p in procs)
                        {
                            if (boosted.Contains(p.Id)) continue;
                            boosted.Add(p.Id);
                            try { p.PriorityClass = ProcessPriorityClass.High; log("✔ " + L.T("أولوية اللعبة: High", "Game priority: High")); }
                            catch { log("• " + L.T("اللعبة (أو الـ anti-cheat) مش سامحة نغيّر الأولوية، عادي", "The game (or its anti-cheat) doesn't allow changing priority, that's fine")); }
                        }

                    // sample the whole PC while the game runs
                    var c = cpu.Next();
                    var (total, avail) = Memory.Status();
                    var r = total > 0 ? (total - avail) * 100.0 / total : 0;
                    cpuSum += c; ramSum += r; samples++;
                    report.PeakCpu = Math.Max(report.PeakCpu, c);
                    report.PeakRam = Math.Max(report.PeakRam, r);
                }
                foreach (var p in procs) p.Dispose();
                await Task.Delay(3000, ct);
            }

            report.End = DateTime.Now.AddSeconds(-6); // the two "gone" checks
            if (report.End < report.Start) report.End = report.Start;
            if (samples > 0) { report.AvgCpu = cpuSum / samples; report.AvgRam = ramSum / samples; }

            // which background apps used the CPU while you played
            var cpuEnd = CpuSnapshot();
            double seconds = Math.Max(1, report.Duration.TotalSeconds) * Environment.ProcessorCount;
            var self = Process.GetCurrentProcess().ProcessName;
            var usage = cpuEnd
                .Select(kv => new { kv.Key, Delta = kv.Value - (cpuStart.TryGetValue(kv.Key, out var s) ? s : 0) })
                .Where(x => x.Delta > 0.5)
                .ToList();
            var game = usage.FirstOrDefault(x => string.Equals(x.Key, processName, StringComparison.OrdinalIgnoreCase));
            if (game != null) report.GameCpuPercent = game.Delta * 100 / seconds;
            report.TopBackground = usage
                .Where(x => !string.Equals(x.Key, processName, StringComparison.OrdinalIgnoreCase)
                            && x.Key != "Idle" && x.Key != self)
                .OrderByDescending(x => x.Delta)
                .Take(5)
                .Select(x => new SessionReport.Usage
                {
                    Name = x.Key,
                    Value = (x.Delta * 100 / seconds).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "% CPU",
                })
                .ToList();

            log("• " + L.T("اللعبة اتقفلت", "The game was closed"));
            if (report.Duration.TotalSeconds >= 30) onReport?.Invoke(report);
            if (o.AutoRestore) Restore(log);
        }

        // ================================================================ restore

        public static void Restore(Action<string> log)
        {
            if (!IsActive) { log("• " + L.T("مفيش بوست شغال", "No boost is active")); return; }
            log(L.T("بنرجّع كل حاجة زي ما كانت...", "Restoring everything..."));

            var prevPlan = Settings.Get("boost.prevPlan");
            if (!string.IsNullOrEmpty(prevPlan))
            {
                if (PowerPlan.List().Contains(prevPlan) && PowerPlan.SetActive(prevPlan)) log("✔ " + L.T("رجّعنا خطة الطاقة", "Power plan restored"));
                else log("✖ " + L.T("معرفناش نرجّع خطة الطاقة", "Couldn't restore the power plan"));
            }

            foreach (var s in Settings.GetList("boost.services"))
            {
                if (Svc.Start(s)) log("✔ " + L.T("رجّعنا: ", "Resumed: ") + ServiceLabel(s));
                else log("✖ " + L.T($"مقدرناش نشغّل {ServiceLabel(s)} تاني. هتشتغل لوحدها مع أول ريستارت.",
                                    $"Couldn't restart {ServiceLabel(s)}. It will start again on the next reboot."));
            }

            foreach (var entry in Settings.GetList("boost.lowered"))
            {
                var parts = entry.Split('=');
                if (parts.Length != 2 || !Enum.TryParse(parts[1], out ProcessPriorityClass original)) continue;
                int restored = 0;
                foreach (var p in Process.GetProcessesByName(parts[0]))
                {
                    try { if (p.PriorityClass == ProcessPriorityClass.BelowNormal) { p.PriorityClass = original; restored++; } }
                    catch { }
                    finally { p.Dispose(); }
                }
                if (restored > 0) log("✔ " + L.T($"رجّعنا أولوية {parts[0]}", $"Restored {parts[0]}'s priority"));
            }

            if (Settings.GetBool("opt.reopen", true))
                foreach (var path in Settings.GetList("boost.closed"))
                {
                    if (IsStoreApp(path) || !File.Exists(path)) continue;
                    try
                    {
                        LaunchAsUser(path);
                        log("✔ " + L.T("فتحنا تاني: ", "Reopened: ") + System.IO.Path.GetFileNameWithoutExtension(path));
                    }
                    catch { }
                }

            Settings.SetBool("boost.active", false);
            Settings.Set("boost.prevPlan", null);
            Settings.Set("boost.services", null);
            Settings.Set("boost.closed", null);
            Settings.Set("boost.lowered", null);
            log("✔ " + L.T("رجع كل حاجة طبيعي", "Everything is back to normal"));
        }
    }
}
