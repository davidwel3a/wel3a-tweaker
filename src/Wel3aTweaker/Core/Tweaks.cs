using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Microsoft.Win32;

namespace Wel3aTweaker.Core
{
    public abstract class Tweak : INotifyPropertyChanged
    {
        public string Id { get; set; }
        public string Category { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public bool NeedsRestart { get; set; }
        public bool Recommended { get; set; }

        private bool _isOn, _busy;
        public bool IsOn => _isOn;
        public bool IsIdle => !_busy;
        public bool IsBusy { get => _busy; set { _busy = value; Raise(nameof(IsIdle)); } }

        /// <summary>Always raises, so the switch snaps back if an apply failed.</summary>
        public void SetState(bool on) { _isOn = on; Raise(nameof(IsOn)); }

        public bool SafeCheck() { try { return CheckApplied(); } catch { return false; } }

        public abstract bool CheckApplied();
        public abstract void Apply();
        public abstract void Revert();

        public event PropertyChangedEventHandler PropertyChanged;
        protected void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>One registry value a tweak sets.</summary>
    public class RegSet
    {
        public RegistryHive Hive;
        public string Path;
        public string Name;
        public object Value;
        public RegistryValueKind Kind;
        /// <summary>Windows default, used on revert only if we have no backup. null = delete the value.</summary>
        public object Default;
        /// <summary>Skip this value when the key is missing (e.g. a service that isn't installed).</summary>
        public bool OnlyIfKeyExists;

        private bool Skip => OnlyIfKeyExists && !Reg.KeyExists(Hive, Path);

        public bool IsApplied()
        {
            if (Skip) return true;
            var cur = Reg.Get(Hive, Path, Name, out _, out var exists);
            return exists && Reg.Norm(cur) == Reg.Norm(Value);
        }

        public void Apply()
        {
            if (Skip) return;
            RegistryBackup.BackupIfNeeded(Hive, Path, Name);
            Reg.Set(Hive, Path, Name, Value, Kind);
        }

        public void Revert()
        {
            if (Skip) return;
            if (RegistryBackup.Restore(Hive, Path, Name)) return;
            if (Default == null) Reg.Delete(Hive, Path, Name);
            else Reg.Set(Hive, Path, Name, Default, Kind);
        }

        public static RegSet Dw(RegistryHive h, string path, string name, int value, int? def, bool onlyIfKeyExists = false) =>
            new RegSet { Hive = h, Path = path, Name = name, Value = value, Kind = RegistryValueKind.DWord, Default = def, OnlyIfKeyExists = onlyIfKeyExists };

        public static RegSet Sz(RegistryHive h, string path, string name, string value, string def) =>
            new RegSet { Hive = h, Path = path, Name = name, Value = value, Kind = RegistryValueKind.String, Default = def };
    }

    public class RegistryTweak : Tweak
    {
        public List<RegSet> Sets { get; } = new List<RegSet>();
        public Action AfterApply;
        public Action AfterRevert;

        public override bool CheckApplied() => Sets.All(s => s.IsApplied());

        public override void Apply()
        {
            foreach (var s in Sets) s.Apply();
            AfterApply?.Invoke();
        }

        public override void Revert()
        {
            foreach (var s in Sets) s.Revert();
            AfterRevert?.Invoke();
        }
    }

    public class PowerPlanTweak : Tweak
    {
        public override bool CheckApplied() => PowerPlan.IsPerformanceActive();

        public override void Apply()
        {
            var prev = PowerPlan.GetActive();
            var perf = PowerPlan.EnsurePerformancePlan();
            if (perf == null) throw new InvalidOperationException(L.T(
                "الجهاز ده مش بيسمح بخطة أداء عالي (غالباً لابتوب Modern Standby).",
                "This PC doesn't allow a high-performance plan (usually a Modern Standby laptop)."));
            if (!PowerPlan.IsPerformanceActive()) Settings.Set("power.prevPlan", prev);
            if (!PowerPlan.SetActive(perf)) throw new InvalidOperationException(L.T("ويندوز رفض يغيّر خطة الطاقة.", "Windows refused to change the power plan."));
        }

        public override void Revert()
        {
            var prev = Settings.Get("power.prevPlan") ?? PowerPlan.Balanced;
            if (!PowerPlan.List().Contains(prev)) prev = PowerPlan.Balanced;
            PowerPlan.SetActive(prev);
            Settings.Set("power.prevPlan", null);
        }
    }

    public static class TweakCatalog
    {
        private const RegistryHive LM = RegistryHive.LocalMachine;
        private const RegistryHive CU = RegistryHive.CurrentUser;

        private const string SysProfile = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
        private const string GamesTask = SysProfile + @"\Tasks\Games";
        private const string Cdm = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
        private const string ExplorerAdv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

        public static List<Tweak> Create()
        {
            string catPerf = L.T("الأداء والألعاب", "Performance & gaming");
            string catInput = L.T("الماوس والكيبورد", "Mouse & keyboard");
            string catLight = L.T("ويندوز أخف", "Lighter Windows");
            string catPrivacy = L.T("الخصوصية والخلفية", "Privacy & background");

            return new List<Tweak>
            {
                // ---------------------------------------------------------------- performance
                new PowerPlanTweak
                {
                    Id = "power", Category = catPerf, Recommended = true,
                    Title = L.T("خطة طاقة Ultimate Performance", "Ultimate Performance power plan"),
                    Description = L.T("البروسيسور يفضل على أعلى سرعة ومايدخلش في وضع توفير. مش مستحسنة على اللابتوب وهو شغال على البطارية.",
                                      "Keeps the CPU at full speed instead of power-saving states. Not recommended on a laptop running on battery."),
                },
                new RegistryTweak
                {
                    Id = "gamemode", Category = catPerf, Recommended = true,
                    Title = L.T("تشغيل Game Mode", "Turn on Game Mode"),
                    Description = L.T("ويندوز يدّي اللعبة أولوية ويأجّل التحديثات والإشعارات وانت بتلعب.",
                                      "Windows prioritises the game and holds back updates and notifications while you play."),
                    Sets =
                    {
                        RegSet.Dw(CU, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1, null),
                        RegSet.Dw(CU, @"Software\Microsoft\GameBar", "AllowAutoGameMode", 1, null),
                    },
                },
                new RegistryTweak
                {
                    Id = "gamedvr", Category = catPerf, Recommended = true,
                    Title = L.T("إيقاف التسجيل في الخلفية (Game DVR)", "Turn off background recording (Game DVR)"),
                    Description = L.T("الـ Game Bar بيسجّل آخر دقايق من اللعب في الخلفية وده بياكل من الـ FPS، بس الـ Game Bar نفسه هيفضل شغال عادي.",
                                      "Game Bar keeps recording the last minutes of gameplay in the background, which costs FPS. Game Bar itself keeps working."),
                    Sets =
                    {
                        RegSet.Dw(CU, @"System\GameConfigStore", "GameDVR_Enabled", 0, 1),
                        RegSet.Dw(CU, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0, null),
                    },
                },
                new RegistryTweak
                {
                    Id = "mmcss", Category = catPerf, Recommended = true, NeedsRestart = true,
                    Title = L.T("أولوية أعلى للألعاب (MMCSS)", "Higher priority for games (MMCSS)"),
                    Description = L.T("يدّي الألعاب أولوية أكبر على البروسيسور والكارت، ويقلل الوقت اللي بيتحجز لبرامج الخلفية من 20% لـ 10%.",
                                      "Gives games more CPU and GPU priority and cuts the time reserved for background work from 20% to 10%."),
                    Sets =
                    {
                        RegSet.Dw(LM, SysProfile, "SystemResponsiveness", 10, 20),
                        RegSet.Dw(LM, GamesTask, "GPU Priority", 8, 8),
                        RegSet.Dw(LM, GamesTask, "Priority", 6, 2),
                        RegSet.Sz(LM, GamesTask, "Scheduling Category", "High", "Medium"),
                        RegSet.Sz(LM, GamesTask, "SFIO Priority", "High", "Normal"),
                    },
                },
                new RegistryTweak
                {
                    Id = "netthrottle", Category = catPerf, Recommended = true, NeedsRestart = true,
                    Title = L.T("إلغاء Network Throttling", "Disable network throttling"),
                    Description = L.T("ويندوز بيحدد سرعة معالجة باكتات النت وقت تشغيل الميديا. ده بيشيل الحد ده عشان البينج يبقى أثبت.",
                                      "Windows limits network packet processing while media is playing. This removes the limit for a steadier ping."),
                    Sets = { RegSet.Dw(LM, SysProfile, "NetworkThrottlingIndex", unchecked((int)0xFFFFFFFF), 10) },
                },
                new RegistryTweak
                {
                    Id = "hags", Category = catPerf, NeedsRestart = true,
                    Title = "Hardware-Accelerated GPU Scheduling",
                    Description = L.T("الكارت يدير الميموري بتاعته بنفسه، وده بيقلل الـ latency. محتاج كارت حديث (GTX 1000 / RX 5000 وأحدث) ودرايفر جديد.",
                                      "The GPU manages its own memory, which lowers latency. Needs a recent GPU (GTX 1000 / RX 5000 or newer) and an up-to-date driver."),
                    Sets = { RegSet.Dw(LM, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2, null) },
                },

                // ---------------------------------------------------------------- input
                new RegistryTweak
                {
                    Id = "mouseaccel", Category = catInput, Recommended = true,
                    Title = L.T("إلغاء تسريع الماوس (Enhance pointer precision)", "Turn off mouse acceleration (Enhance pointer precision)"),
                    Description = L.T("الماوس يتحرك نفس المسافة مهما كانت سرعة إيدك. مهم جداً للتنشين في ألعاب الـ FPS.",
                                      "The cursor moves the same distance no matter how fast you move. Important for aiming in shooters."),
                    Sets =
                    {
                        RegSet.Sz(CU, @"Control Panel\Mouse", "MouseSpeed", "0", "1"),
                        RegSet.Sz(CU, @"Control Panel\Mouse", "MouseThreshold1", "0", "6"),
                        RegSet.Sz(CU, @"Control Panel\Mouse", "MouseThreshold2", "0", "10"),
                    },
                    AfterApply = ApplyMouseNow,
                    AfterRevert = ApplyMouseNow,
                },
                new RegistryTweak
                {
                    Id = "stickykeys", Category = catInput, Recommended = true, NeedsRestart = true,
                    Title = L.T("إيقاف رسالة Sticky Keys", "Turn off the Sticky Keys prompt"),
                    Description = L.T("مش هتطلعلك رسالة Sticky Keys لما تدوس Shift كذا مرة ورا بعض في نص اللعبة.",
                                      "No more Sticky Keys pop-up when you press Shift several times in the middle of a game."),
                    Sets =
                    {
                        RegSet.Sz(CU, @"Control Panel\Accessibility\StickyKeys", "Flags", "506", "510"),
                        RegSet.Sz(CU, @"Control Panel\Accessibility\ToggleKeys", "Flags", "58", "62"),
                        RegSet.Sz(CU, @"Control Panel\Accessibility\Keyboard Response", "Flags", "122", "126"),
                    },
                },

                // ---------------------------------------------------------------- lighter windows
                new RegistryTweak
                {
                    Id = "visualfx", Category = catLight, NeedsRestart = true,
                    Title = L.T("تقليل الأنيميشن والشفافية", "Fewer animations and transparency"),
                    Description = L.T("يقفل شفافية التاسك بار والقوائم وأنيميشن فتح وقفل الشبابيك. الويندوز هيبان أبسط بس أسرع، خصوصاً على الأجهزة الضعيفة.",
                                      "Turns off taskbar and menu transparency and window open/close animations. Windows looks plainer but feels faster, especially on weaker PCs."),
                    Sets =
                    {
                        RegSet.Dw(CU, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0, 1),
                        RegSet.Dw(CU, ExplorerAdv, "TaskbarAnimations", 0, 1),
                        RegSet.Sz(CU, @"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0", "1"),
                        RegSet.Dw(CU, @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", 3, null),
                    },
                },
                new RegistryTweak
                {
                    Id = "menudelay", Category = catLight, Recommended = true, NeedsRestart = true,
                    Title = L.T("قوائم أسرع", "Faster menus"),
                    Description = L.T("القوائم الفرعية تفتح بعد 100ms بدل 400ms.", "Submenus open after 100 ms instead of 400 ms."),
                    Sets = { RegSet.Sz(CU, @"Control Panel\Desktop", "MenuShowDelay", "100", "400") },
                },
                new RegistryTweak
                {
                    Id = "startupdelay", Category = catLight, Recommended = true,
                    Title = L.T("إلغاء تأخير برامج الـ Startup", "Remove the startup apps delay"),
                    Description = L.T("ويندوز بيستنى شوية قبل ما يفتح البرامج اللي بتشتغل مع الجهاز. ده بيلغي الانتظار ده.",
                                      "Windows waits a while before starting your startup apps. This removes that wait."),
                    Sets = { RegSet.Dw(CU, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec", 0, null) },
                },
                new RegistryTweak
                {
                    Id = "websearch", Category = catLight, Recommended = true, NeedsRestart = true,
                    Title = L.T("إيقاف بحث الإنترنت في Start", "Turn off web search in Start"),
                    Description = L.T("البحث في قايمة Start يدوّر في جهازك بس من غير Bing، فيبقى أسرع وأنضف.",
                                      "Start menu search looks only on your PC, without Bing — faster and cleaner."),
                    Sets = { RegSet.Dw(CU, @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1, null) },
                },

                // ---------------------------------------------------------------- privacy / background
                new RegistryTweak
                {
                    Id = "ads", Category = catPrivacy, Recommended = true,
                    Title = L.T("إيقاف الإعلانات والاقتراحات", "Turn off ads and suggestions"),
                    Description = L.T("يقفل اقتراحات Start والنصايح وتسطيب الأبلكيشنز المقترحة لوحدها، ورقم الإعلانات (Advertising ID).",
                                      "Turns off Start suggestions, tips, silently installed suggested apps and the advertising ID."),
                    Sets =
                    {
                        RegSet.Dw(CU, Cdm, "SystemPaneSuggestionsEnabled", 0, null),
                        RegSet.Dw(CU, Cdm, "SoftLandingEnabled", 0, null),
                        RegSet.Dw(CU, Cdm, "SilentInstalledAppsEnabled", 0, null),
                        RegSet.Dw(CU, Cdm, "SubscribedContent-338388Enabled", 0, null),
                        RegSet.Dw(CU, Cdm, "SubscribedContent-338389Enabled", 0, null),
                        RegSet.Dw(CU, Cdm, "SubscribedContent-310093Enabled", 0, null),
                        RegSet.Dw(CU, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0, null),
                    },
                },
                new RegistryTweak
                {
                    Id = "telemetry", Category = catPrivacy, Recommended = true,
                    Title = L.T("تقليل التليميتري (DiagTrack)", "Reduce telemetry (DiagTrack)"),
                    Description = L.T("يوقف الخدمة اللي بتبعت بيانات استخدام لمايكروسوفت في الخلفية وبتاكل من الديسك والنت.",
                                      "Stops the service that sends usage data to Microsoft in the background, using disk and network."),
                    Sets =
                    {
                        RegSet.Dw(LM, @"SYSTEM\CurrentControlSet\Services\DiagTrack", "Start", 4, 2, onlyIfKeyExists: true),
                        RegSet.Dw(LM, @"SYSTEM\CurrentControlSet\Services\dmwappushservice", "Start", 4, 3, onlyIfKeyExists: true),
                        RegSet.Dw(LM, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0, null),
                    },
                    AfterApply = () => { Svc.Stop("DiagTrack"); Svc.Stop("dmwappushservice"); },
                    AfterRevert = () => StartIfAutomatic("DiagTrack"),
                },
                new RegistryTweak
                {
                    Id = "bgapps", Category = catPrivacy,
                    Title = L.T("منع أبلكيشنز الـ Store من الشغل في الخلفية", "Stop Store apps running in the background"),
                    Description = L.T("أبلكيشنز زي Mail والصور مش هتشتغل في الخلفية. خلي بالك: إشعارات الأبلكيشنز دي ممكن تتأخر.",
                                      "Apps like Mail and Photos won't run in the background. Note: their notifications may arrive late."),
                    Sets =
                    {
                        RegSet.Dw(CU, @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1, null),
                        RegSet.Dw(CU, @"Software\Microsoft\Windows\CurrentVersion\Search", "BackgroundAppGlobalToggle", 0, null),
                    },
                },
            };
        }

        private static void ApplyMouseNow()
        {
            int Read(string name, int def)
            {
                var v = Reg.Get(CU, @"Control Panel\Mouse", name) as string;
                return int.TryParse(v, out var r) ? r : def;
            }
            // SPI_SETMOUSE so it takes effect right away without signing out
            Native.SystemParametersInfo(0x0004, 0, new[] { Read("MouseThreshold1", 6), Read("MouseThreshold2", 10), Read("MouseSpeed", 1) }, 0x3);
        }

        private static void StartIfAutomatic(string service)
        {
            var start = Reg.Get(LM, @"SYSTEM\CurrentControlSet\Services\" + service, "Start");
            if (start is int s && s == 2) Svc.Start(service);
        }
    }
}
