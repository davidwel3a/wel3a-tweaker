using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Wel3aTweaker.Core;

namespace Wel3aTweaker
{
    public class LogLine
    {
        public string Text { get; set; }
        public Brush Brush { get; set; }
        public Brush TextBrush { get; set; }
    }

    public partial class MainWindow : Window
    {
        private enum Tone { Ok, Info, Warn, Err }

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static string[] PageTitles => new[]
        {
            L.T("نظرة عامة", "Overview"), L.T("التويكات", "Tweaks"), L.T("بدء التشغيل", "Startup apps"),
            L.T("البوستر", "Booster"), L.T("التنظيف", "Cleaner"),
        };
        private const int PageStartup = 2, PageBoost = 3, PageClean = 4;

        private readonly List<Tweak> _tweaks = TweakCatalog.Create();
        private readonly ListCollectionView _tweakView;
        private int _filter;

        private readonly ObservableCollection<GameEntry> _games = new ObservableCollection<GameEntry>();
        private readonly ObservableCollection<ProcInfo> _apps = new ObservableCollection<ProcInfo>();
        private readonly ObservableCollection<LogLine> _log = new ObservableCollection<LogLine>();
        private readonly ObservableCollection<StartupItem> _startup = new ObservableCollection<StartupItem>();
        private readonly List<CleanItem> _clean = Cleaner.Create();
        private readonly Dictionary<CleanItem, long> _cleanSizes = new Dictionary<CleanItem, long>();
        private bool _cleanScanned, _startupLoaded;

        private readonly DispatcherTimer _metrics = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private readonly CpuMeter _cpu = new CpuMeter();
        private CancellationTokenSource _watch;
        private bool _closeConfirmed;
        private SessionReport _lastReport;

        private TaskCompletionSource<int> _dlg;
        private int _dlgCancel;

        private const int HotkeyId = 0xB005;
        private IntPtr _hwnd;
        private bool _hotkeyOk;
        private bool _boosting;

        public MainWindow()
        {
            InitializeComponent();
            FlowDirection = L.En ? FlowDirection.LeftToRight : FlowDirection.RightToLeft;
            TitlePage.Text = PageTitles[0];
            VersionLabel.Text = "v" + Installer.VersionText;
            StatBoost.Text = L.T("غير نشط", "Inactive");
            SelectedGameName.Text = L.T("اختار لعبة من القائمة", "Pick a game from the list");

            _tweakView = new ListCollectionView(_tweaks);
            _tweakView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(Tweak.Category)));
            _tweakView.Filter = o => FilterTweak((Tweak)o);
            TweakList.ItemsSource = _tweakView;

            foreach (var line in Settings.GetList("games"))
            {
                var g = GameEntry.Parse(line);
                if (g != null) _games.Add(g);
            }
            GameList.ItemsSource = _games;
            _games.CollectionChanged += (s, e) => UpdateGamesUi();
            UpdateGamesUi();
            if (_games.Count > 0) GameList.SelectedIndex = 0; else UpdateSelectedGame();

            AppList.ItemsSource = _apps;
            LogList.ItemsSource = _log;
            StartupList.ItemsSource = _startup;
            CleanList.ItemsSource = _clean;
            foreach (var c in _clean)
                c.PropertyChanged += (s, e) => { if (e.PropertyName == nameof(CleanItem.Selected)) UpdateCleanTotal(); };
            LoadOptions();
            ShowLastSessionSummary();

            _metrics.Tick += (s, e) => UpdateMetrics();
            _metrics.Start();
            UpdateMetrics();

            SourceInitialized += (s, e) => ApplyWindowStyle();
            StateChanged += (s, e) => OnStateChanged();
            Loaded += async (s, e) => await InitAsync();
            Closing += OnClosing;
            PreviewKeyDown += OnPreviewKeyDown;
        }

        private Brush Res(string key) => (Brush)FindResource(key);

        // ================================================================ startup

        private async Task InitAsync()
        {
            MachineText.Text = $"{Environment.MachineName}  ·  {Environment.UserName}";
            var info = await Task.Run(() => new
            {
                Cpu = SysInfo.Cpu(),
                Gpu = SysInfo.Gpu(),
                Os = SysInfo.Os(),
                Plan = Safe(PowerPlan.GetActiveName),
            });
            CpuText.Text = info.Cpu;
            GpuText.Text = info.Gpu;
            OsText.Text = info.Os;
            PlanText.Text = info.Plan;

            await RefreshTweaksAsync();
            await LoadIconsAsync();
            if (!Settings.Has("games")) await ScanGamesAsync();   // first run: find the games automatically
            await RefreshAppsAsync();
            await LoadStartupAsync();
            UpdateBoostUi();

            _ = CheckForUpdateAsync();
            if (await OfferInstallAsync()) return;

            if (Booster.IsActive)
            {
                Log("• " + L.T("البوست لسه نشط من آخر مرة. دوس \"إرجاع\" لو خلصت لعب.", "A boost is still active from last time. Press \"Restore\" if you're done playing."));
                SetStatus(L.T("البوست لسه نشط من آخر مرة", "A boost is still active from last time"), Tone.Warn);
            }
            else if (!_hotkeyOk)
            {
                SetStatus(L.T("الاختصار Ctrl+Alt+B مستخدم في برنامج تاني — استخدم زرار \"بوست أثناء اللعب\"",
                              "Ctrl+Alt+B is taken by another app — use the \"Boost while playing\" button"), Tone.Warn);
            }
        }

        private static string Safe(Func<string> f) { try { return f(); } catch { return "—"; } }

        // ================================================================ install / update

        /// <summary>First run from Downloads etc.: offer to install. Returns true if we switched to the installed copy.</summary>
        private async Task<bool> OfferInstallAsync()
        {
            if (Installer.RunningFromInstall || Settings.GetBool("install.asked", false)) return false;
            var r = await DialogAsync(L.T("تثبيت ولعة على الجهاز؟", "Install Wel3a Tweaker?"),
                L.T("هيتحط في Program Files، ويبقى ليه اختصار في قايمة Start وعلى سطح المكتب، ويتحدّث لوحده، وتقدر تشيله من \"إضافة أو إزالة البرامج\".",
                    "It goes into Program Files with Start menu and desktop shortcuts, updates itself, and can be removed from \"Add or remove programs\"."),
                L.T("تثبيت", "Install"), L.T("تشغيل بدون تثبيت", "Run without installing"));
            Settings.SetBool("install.asked", true);
            if (r != 0) return false;

            try
            {
                SetStatus(L.T("بنثبّت...", "Installing..."), Tone.Info);
                await Task.Run(() => Installer.Install());
                Process.Start(new ProcessStartInfo(Installer.InstalledExe) { UseShellExecute = true });
                _closeConfirmed = true;
                Application.Current.Shutdown();
                return true;
            }
            catch (Exception ex)
            {
                SetStatus(L.T("التثبيت ماكملش", "Installation failed"), Tone.Err);
                await Info(L.T("التثبيت ماكملش", "Installation failed"), ex.Message);
                return false;
            }
        }

        private Updater.Release _update;

        private async Task CheckForUpdateAsync()
        {
            _update = await Updater.CheckAsync();
            if (_update == null) return;
            UpdateText.Text = L.T("تحديث جديد v", "Update v") + _update.Version;
            UpdateBtn.Visibility = Visibility.Visible;
        }

        private async void Update_Click(object sender, RoutedEventArgs e)
        {
            if (_update == null) return;
            if (Booster.IsActive || _boosting)
            {
                await Info(L.T("البوست شغال", "A boost is active"),
                           L.T("رجّع الإعدادات الأول (زرار \"إرجاع\") وبعدين حدّث.", "Restore first (the \"Restore\" button), then update."));
                return;
            }
            var notes = string.IsNullOrWhiteSpace(_update.Notes) ? "" : "\n\n" + _update.Notes.Trim();
            if (!await Confirm(L.T("تحديث لـ v", "Update to v") + _update.Version,
                    L.T($"النسخة الحالية v{Updater.Current}. البرنامج هيقفل ويفتح تاني بعد التحديث.", $"You have v{Updater.Current}. The app will close and reopen after updating.") + notes,
                    L.T("حدّث دلوقتي", "Update now"))) return;

            UpdateBtn.IsEnabled = false;
            SetStatus(L.T("بننزّل التحديث...", "Downloading the update..."), Tone.Info);
            try
            {
                await Updater.InstallAsync(_update);
                _closeConfirmed = true;
                Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                UpdateBtn.IsEnabled = true;
                SetStatus(L.T("التحديث ماكملش", "Update failed"), Tone.Err);
                await Info(L.T("التحديث ماكملش", "Update failed"), ex.Message);
            }
        }

        // ================================================================ window chrome

        private void ApplyWindowStyle()
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            int on = 1;
            if (Native.DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int)) != 0)
                Native.DwmSetWindowAttribute(hwnd, 19, ref on, sizeof(int));
            int round = 2; // DWMWCP_ROUND (Windows 11)
            Native.DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));

            // Global hotkey Ctrl+Alt+B: boost from inside the game without alt-tabbing.
            _hwnd = hwnd;
            HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
            RegisterHotkeyWithRetry(10);
            Closed += (s, e) => Native.UnregisterHotKey(_hwnd, HotkeyId);
        }

        /// <summary>After a language switch the old instance may still hold the hotkey for a moment, so retry.</summary>
        private void RegisterHotkeyWithRetry(int attempts)
        {
            const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_NOREPEAT = 0x4000, VK_B = 0x42;
            _hotkeyOk = Native.RegisterHotKey(_hwnd, HotkeyId, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_B);
            if (_hotkeyOk || attempts <= 0) return;
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            t.Tick += (s, e) => { t.Stop(); RegisterHotkeyWithRetry(attempts - 1); };
            t.Start();
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_HOTKEY = 0x0312;
            if (msg == WM_HOTKEY && wParam.ToInt32() == HotkeyId)
            {
                _ = RunInGameBoost(fromHotkey: true);
                handled = true;
            }
            return IntPtr.Zero;
        }

        private void OnStateChanged()
        {
            bool max = WindowState == WindowState.Maximized;
            Frame.BorderThickness = new Thickness(max ? 0 : 1);
            Frame.Margin = new Thickness(max ? 7 : 0);
            MaxBtn.Content = max ? "" : "";
        }

        private void Min_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
        private void Max_Click(object sender, RoutedEventArgs e) =>
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        private async void Lang_Click(object sender, RoutedEventArgs e)
        {
            if (Booster.IsActive || _boosting)
            {
                await Info(L.T("البوست شغال", "A boost is active"),
                           L.T("رجّع الإعدادات الأول (زرار \"إرجاع\") وبعدين غيّر اللغة.", "Restore first (the \"Restore\" button), then change the language."));
                return;
            }
            L.SetEnglish(!L.En);
            // restart in the new language (we're already elevated, so no UAC prompt)
            try
            {
                Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName) { UseShellExecute = true });
                _closeConfirmed = true;
                Application.Current.Shutdown();
            }
            catch
            {
                await Info("Wel3a Tweaker", L.T("افتح البرنامج تاني عشان اللغة تتغيّر.", "Reopen the app to switch the language."));
            }
        }

        // ================================================================ navigation / status

        private void Nav_Checked(object sender, RoutedEventArgs e)
        {
            if (Pages == null) return;
            int i = sender == NavTweaks ? 1 : sender == NavStartup ? PageStartup : sender == NavBoost ? PageBoost : sender == NavClean ? PageClean : 0;
            Pages.SelectedIndex = i;
            TitlePage.Text = PageTitles[i];
            if (i == PageBoost) _ = RefreshAppsAsync();
            if (i == PageClean && !_cleanScanned) _ = ScanAsync();
            if (i == PageStartup && !_startupLoaded) _ = LoadStartupAsync();
        }

        private void GoTweaks_Click(object sender, RoutedEventArgs e) => NavTweaks.IsChecked = true;
        private void GoStartup_Click(object sender, RoutedEventArgs e) => NavStartup.IsChecked = true;
        private void QuickBoost_Click(object sender, RoutedEventArgs e) => NavBoost.IsChecked = true;

        private void QuickTweaks_Click(object sender, RoutedEventArgs e)
        {
            NavTweaks.IsChecked = true;
            ApplyRecommended_Click(sender, e);
        }

        private void SetStatus(string text, Tone tone = Tone.Ok)
        {
            StatusText.Text = text;
            switch (tone)
            {
                case Tone.Ok: StatusDot.Fill = Res("OkBrush"); break;
                case Tone.Warn: StatusDot.Fill = Res("WarnBrush"); break;
                case Tone.Err: StatusDot.Fill = Res("ErrBrush"); break;
                default: StatusDot.Fill = Res("Text3Brush"); break;
            }
        }

        private void UpdateMetrics()
        {
            double cpu = _cpu.Next();
            var (total, avail) = Memory.Status();
            if (total <= 0) return;
            long used = total - avail;
            double ram = used * 100.0 / total;

            CpuBig.Text = cpu.ToString("0", Inv) + "%";
            CpuDetail.Text = Environment.ProcessorCount + " threads";
            CpuSpark.Push(cpu);
            RamBig.Text = ram.ToString("0", Inv) + "%";
            RamDetail.Text = (used / (double)(1L << 30)).ToString("0.0", Inv) + " / " + (total / (double)(1L << 30)).ToString("0.0", Inv) + " GB";
            RamSpark.Push(ram);

            SideCpuBar.Value = cpu;
            SideCpuText.Text = cpu.ToString("0", Inv) + "%";
            SideRamBar.Value = ram;
            SideRamText.Text = ram.ToString("0", Inv) + "%";
            RamTotalText.Text = $"{Fmt.Bytes(total)}  ·  {L.T("فاضي", "free")} {Fmt.Bytes(avail)}";
        }

        // ================================================================ in-app dialog

        private Task<int> DialogAsync(string title, string text, string primary, string secondary = null, string third = null)
        {
            _dlg?.TrySetResult(-1);
            DlgTitle.Text = title;
            DlgText.Text = text;
            DlgPrimary.Content = primary;
            DlgSecondary.Content = secondary;
            DlgSecondary.Visibility = secondary == null ? Visibility.Collapsed : Visibility.Visible;
            DlgThird.Content = third;
            DlgThird.Visibility = third == null ? Visibility.Collapsed : Visibility.Visible;
            _dlgCancel = third != null ? 2 : secondary != null ? 1 : 0;
            DialogLayer.Visibility = Visibility.Visible;
            DlgPrimary.Focus();
            _dlg = new TaskCompletionSource<int>();
            return _dlg.Task;
        }

        private void Dlg_Click(object sender, RoutedEventArgs e) =>
            CloseDialog(sender == DlgPrimary ? 0 : sender == DlgSecondary ? 1 : 2);

        private void CloseDialog(int result)
        {
            DialogLayer.Visibility = Visibility.Collapsed;
            var t = _dlg;
            _dlg = null;
            t?.TrySetResult(result);
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape) return;
            if (DialogLayer.Visibility == Visibility.Visible) { CloseDialog(_dlgCancel); e.Handled = true; }
            else if (ReportLayer.Visibility == Visibility.Visible) { ReportLayer.Visibility = Visibility.Collapsed; e.Handled = true; }
        }

        private Task Info(string title, string text) => DialogAsync(title, text, L.T("حسناً", "OK"));

        private async Task<bool> Confirm(string title, string text, string yes, string no = null) =>
            await DialogAsync(title, text, yes, no ?? L.T("إلغاء", "Cancel")) == 0;

        // ================================================================ tweaks

        private bool FilterTweak(Tweak t) => _filter == 0 || (_filter == 1 && t.Recommended) || (_filter == 2 && t.IsOn);

        private void Filter_Checked(object sender, RoutedEventArgs e)
        {
            if (_tweakView == null) return;
            _filter = sender == FilterRec ? 1 : sender == FilterOn ? 2 : 0;
            _tweakView.Refresh();
        }

        private async Task RefreshTweaksAsync()
        {
            var states = await Task.Run(() => _tweaks.Select(t => t.SafeCheck()).ToList());
            for (int i = 0; i < _tweaks.Count; i++) _tweaks[i].SetState(states[i]);
            UpdateTweakStatus();
        }

        private void UpdateTweakStatus()
        {
            int on = _tweaks.Count(t => t.IsOn);
            TweakCount.Text = L.T($"{_tweaks.Count} تويكة  ·  {on} مفعّلة", $"{_tweaks.Count} tweaks  ·  {on} on");
            StatTweaks.Text = L.T($"{on} من {_tweaks.Count}", $"{on} of {_tweaks.Count}");
            if (_filter == 2) _tweakView.Refresh();
        }

        private async Task<string> RunTweak(Tweak t, bool apply)
        {
            t.IsBusy = true;
            var err = await Task.Run(() =>
            {
                try { if (apply) t.Apply(); else t.Revert(); return null; }
                catch (Exception ex) { return ex.Message; }
            });
            t.SetState(await Task.Run(() => t.SafeCheck()));
            t.IsBusy = false;
            return err;
        }

        private async void TweakToggle_Click(object sender, RoutedEventArgs e)
        {
            var cb = (CheckBox)sender;
            if (!(cb.DataContext is Tweak t)) return;
            bool apply = cb.IsChecked == true;
            var err = await RunTweak(t, apply);
            UpdateTweakStatus();
            if (err != null)
            {
                SetStatus(L.T("حصلت مشكلة في: ", "Problem with: ") + t.Title, Tone.Err);
                await Info(apply ? L.T("مقدرناش نفعّل التويكة", "Couldn't turn the tweak on") : L.T("مقدرناش نرجّع التويكة", "Couldn't revert the tweak"),
                           t.Title + "\n\n" + err);
                return;
            }
            SetStatus((apply ? L.T("اتفعّلت: ", "Turned on: ") : L.T("رجعت زي ما كانت: ", "Reverted: ")) + t.Title);
            if (apply && t.NeedsRestart) RestartBanner.Visibility = Visibility.Visible;
        }

        private void SetTweaksBusy(bool busy) =>
            ApplyRecBtn.IsEnabled = RevertAllBtn.IsEnabled = RestorePointBtn.IsEnabled = !busy;

        private async void ApplyRecommended_Click(object sender, RoutedEventArgs e)
        {
            var todo = _tweaks.Where(t => t.Recommended && !t.IsOn).ToList();
            if (todo.Count == 0)
            {
                await Info(L.T("كل حاجة متظبطة", "All set"), L.T("كل التويكات المقترحة مفعّلة بالفعل.", "All recommended tweaks are already on."));
                return;
            }
            if (!await Confirm(L.T("تطبيق الإعدادات المقترحة", "Apply recommended settings"),
                    L.T($"هنعمل نقطة استعادة للويندوز الأول، وبعدين نفعّل {todo.Count} تويكات مقترحة. كل واحدة تقدر ترجّعها بعدين.",
                        $"We'll create a Windows restore point first, then turn on {todo.Count} recommended tweaks. You can undo each one later."),
                    L.T("تطبيق", "Apply"))) return;

            SetTweaksBusy(true);
            try
            {
                SetStatus(L.T("بنعمل نقطة استعادة... (ممكن تاخد دقيقة)", "Creating a restore point... (may take a minute)"), Tone.Info);
                var rp = await Task.Run(() => RestorePoint.Create("Wel3a Tweaker"));
                if (rp != null && !await Confirm(L.T("مقدرناش نعمل نقطة استعادة", "Couldn't create a restore point"),
                        rp + L.T("\n\nتكمّل من غيرها؟ كل تويكة تقدر ترجّعها من البرنامج نفسه.", "\n\nContinue without it? Every tweak can still be undone from the app."),
                        L.T("كمّل", "Continue")))
                {
                    SetStatus(L.T("اتلغى التطبيق", "Cancelled"), Tone.Warn);
                    return;
                }

                var failed = new List<string>();
                bool restart = false;
                foreach (var t in todo)
                {
                    SetStatus(L.T("بنطبّق: ", "Applying: ") + t.Title, Tone.Info);
                    var err = await RunTweak(t, true);
                    if (err != null) failed.Add($"• {t.Title}: {err}");
                    else if (t.NeedsRestart) restart = true;
                }
                if (restart) RestartBanner.Visibility = Visibility.Visible;
                UpdateTweakStatus();

                if (failed.Count == 0)
                    SetStatus(L.T($"اتطبّقت {todo.Count} تويكات", $"Applied {todo.Count} tweaks") + (restart ? L.T(" — محتاج إعادة تشغيل", " — restart needed") : ""));
                else
                {
                    SetStatus(L.T($"اتطبّق {todo.Count - failed.Count} من {todo.Count}", $"Applied {todo.Count - failed.Count} of {todo.Count}"), Tone.Warn);
                    await Info(L.T("في تويكات ماتطبّقتش", "Some tweaks weren't applied"), string.Join("\n", failed));
                }
            }
            finally { SetTweaksBusy(false); }
        }

        private async void RevertAll_Click(object sender, RoutedEventArgs e)
        {
            var todo = _tweaks.Where(t => t.IsOn).ToList();
            if (todo.Count == 0) { await Info(L.T("مفيش حاجة نرجّعها", "Nothing to revert"), L.T("مفيش تويكات مفعّلة دلوقتي.", "No tweaks are on right now.")); return; }
            if (!await Confirm(L.T("إرجاع كل التويكات", "Revert all tweaks"),
                    L.T($"هنرجّع {todo.Count} تويكات للإعدادات اللي كانت قبل البرنامج.", $"We'll put {todo.Count} tweaks back to how they were before the app."),
                    L.T("إرجاع الكل", "Revert all"))) return;

            SetTweaksBusy(true);
            try
            {
                var failed = new List<string>();
                foreach (var t in todo)
                {
                    SetStatus(L.T("بنرجّع: ", "Reverting: ") + t.Title, Tone.Info);
                    var err = await RunTweak(t, false);
                    if (err != null) failed.Add($"• {t.Title}: {err}");
                }
                UpdateTweakStatus();
                RestartBanner.Visibility = Visibility.Visible;
                SetStatus(failed.Count == 0 ? L.T("رجعت كل التويكات", "All tweaks reverted") : L.T("في تويكات مارجعتش", "Some tweaks weren't reverted"),
                          failed.Count == 0 ? Tone.Ok : Tone.Warn);
                if (failed.Count > 0) await Info(L.T("في تويكات مارجعتش", "Some tweaks weren't reverted"), string.Join("\n", failed));
            }
            finally { SetTweaksBusy(false); }
        }

        private async void RestorePoint_Click(object sender, RoutedEventArgs e)
        {
            SetTweaksBusy(true);
            SetStatus(L.T("بنعمل نقطة استعادة... (ممكن تاخد دقيقة)", "Creating a restore point... (may take a minute)"), Tone.Info);
            var err = await Task.Run(() => RestorePoint.Create("Wel3a Tweaker"));
            SetTweaksBusy(false);
            if (err == null) SetStatus(L.T("اتعملت نقطة استعادة", "Restore point created"));
            else
            {
                SetStatus(L.T("مقدرناش نعمل نقطة استعادة", "Couldn't create a restore point"), Tone.Err);
                await Info(L.T("مقدرناش نعمل نقطة استعادة", "Couldn't create a restore point"), err);
            }
        }

        private async void Restart_Click(object sender, RoutedEventArgs e)
        {
            if (!await Confirm(L.T("إعادة تشغيل الجهاز", "Restart the PC"),
                    L.T("الجهاز هيعمل ريستارت بعد 5 ثواني. احفظ أي شغل مفتوح الأول.", "Your PC will restart in 5 seconds. Save any open work first."),
                    L.T("إعادة التشغيل", "Restart"))) return;
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/r /t 5") { CreateNoWindow = true, UseShellExecute = false });
        }

        // ================================================================ startup apps

        private async Task LoadStartupAsync()
        {
            StartupEmpty.Text = L.T("بنحمّل...", "Loading...");
            StartupEmpty.Visibility = Visibility.Visible;
            var items = await Task.Run(() => StartupManager.Load());
            _startup.Clear();
            foreach (var i in items) _startup.Add(i);
            _startupLoaded = true;
            StartupEmpty.Visibility = _startup.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            StartupEmpty.Text = L.T("مفيش برامج بتفتح مع الويندوز.", "No apps start with Windows.");
            UpdateStartupCount();
            foreach (var i in _startup.ToList())
                if (i.ExePath != null && File.Exists(i.ExePath)) i.Icon = LoadIcon(i.ExePath);
        }

        private void UpdateStartupCount()
        {
            int on = _startup.Count(s => s.Enabled);
            StartupCount.Text = L.T($"{on} مفعّل من {_startup.Count}", $"{on} of {_startup.Count} on");
            StatStartup.Text = _startupLoaded ? L.T($"{on} مفعّل من {_startup.Count}", $"{on} of {_startup.Count} on") : "—";
        }

        private async void RefreshStartup_Click(object sender, RoutedEventArgs e) => await LoadStartupAsync();

        private async void StartupToggle_Click(object sender, RoutedEventArgs e)
        {
            var cb = (CheckBox)sender;
            if (!(cb.DataContext is StartupItem item)) return;
            bool enable = cb.IsChecked == true;
            item.IsBusy = true;
            string err = await Task.Run(() =>
            {
                try { StartupManager.SetEnabled(item, enable); return null; }
                catch (Exception ex) { return ex.Message; }
            });
            item.IsBusy = false;
            item.Enabled = item.Enabled; // re-sync the switch with what Windows actually has
            UpdateStartupCount();
            if (err != null)
            {
                SetStatus(L.T("مقدرناش نغيّر: ", "Couldn't change: ") + item.Name, Tone.Err);
                await Info(item.Name, err);
            }
            else SetStatus((enable ? L.T("هيفتح مع الويندوز: ", "Will start with Windows: ") : L.T("مش هيفتح مع الويندوز: ", "Won't start with Windows: ")) + item.Name);
        }

        // ================================================================ games

        private void UpdateGamesUi()
        {
            NoGamesHint.Visibility = _games.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            GameCount.Text = _games.Count == 0 ? "" : _games.Count.ToString(Inv);
            StatGames.Text = _games.Count == 0 ? L.T("لا يوجد", "None") : L.T($"{_games.Count} لعبة", $"{_games.Count} games");
        }

        private void SaveGames() => Settings.SetList("games", _games.Select(g => g.Serialize()));

        private async Task LoadIconsAsync()
        {
            foreach (var g in _games.ToList())
            {
                if (g.Icon != null) continue;
                var exe = await Task.Run(() => g.ResolveExe());
                if (exe != null) g.Icon = LoadIcon(exe);
            }
        }

        private static ImageSource LoadIcon(string exe)
        {
            try
            {
                using (var icon = System.Drawing.Icon.ExtractAssociatedIcon(exe))
                {
                    if (icon == null) return null;
                    var src = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze();
                    return src;
                }
            }
            catch { return null; }
        }

        private async void ScanGames_Click(object sender, RoutedEventArgs e) => await ScanGamesAsync();

        private async Task ScanGamesAsync()
        {
            ScanBtn.IsEnabled = false;
            SetStatus(L.T("بندوّر على الألعاب المتسطّبة...", "Looking for installed games..."), Tone.Info);
            List<GameEntry> found;
            try { found = await Task.Run(() => GameScanner.Scan()); }
            finally { ScanBtn.IsEnabled = true; }

            int added = 0;
            foreach (var f in found)
            {
                bool exists = _games.Any(g =>
                    string.Equals(g.Name, f.Name, StringComparison.OrdinalIgnoreCase) ||
                    (string.Equals(g.Path, f.Path, StringComparison.OrdinalIgnoreCase) && string.Equals(g.Args ?? "", f.Args ?? "", StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrEmpty(g.ExePath) && string.Equals(g.ExePath, f.ExePath, StringComparison.OrdinalIgnoreCase)));
                if (exists) continue;
                _games.Add(f);
                added++;
            }

            var selected = GameList.SelectedItem;
            var sorted = _games.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
            _games.Clear();
            foreach (var g in sorted) _games.Add(g);
            GameList.SelectedItem = selected ?? _games.FirstOrDefault();
            SaveGames();

            var bySource = string.Join(", ", found.GroupBy(f => f.Source).Select(g => $"{g.Key} {g.Count()}"));
            if (added > 0) SetStatus(L.T($"اتضافت {added} لعبة", $"Added {added} games") + "  ·  " + bySource);
            else if (found.Count > 0) SetStatus(L.T("كل الألعاب المتسطّبة موجودة في القائمة بالفعل", "All installed games are already in the list"));
            else SetStatus(L.T("ملقيناش ألعاب متسطّبة من اللانشرز المدعومة. تقدر تضيف لعبة بنفسك.",
                               "No games found from the supported launchers. You can add one yourself."), Tone.Warn);

            await LoadIconsAsync();
            _ = RefreshAppsAsync();
        }

        private async void AddGame_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = L.T("اختار ملف اللعبة (exe أو shortcut)", "Choose the game file (exe or shortcut)"),
                Filter = L.T("ألعاب", "Games") + " (*.exe;*.lnk;*.url)|*.exe;*.lnk;*.url|" + L.T("كل الملفات", "All files") + "|*.*",
                DereferenceLinks = false,
            };
            if (dlg.ShowDialog(this) != true) return;

            var g = GameEntry.FromFile(dlg.FileName);
            _games.Add(g);
            GameList.SelectedItem = g;
            SaveGames();
            await LoadIconsAsync();
            SetStatus(L.T("اتضافت: ", "Added: ") + g.Name);
            if (string.IsNullOrEmpty(g.ProcessName))
                await Info(L.T("محتاجين اسم العملية", "Process name needed"),
                    L.T("الشورتكت ده مش بيقولنا اسم العملية بتاعة اللعبة. افتح اللعبة مرة وشوف اسمها في Task Manager واكتبه في خانة \"العملية\"، عشان البوستر يعرف إمتى تقفلها ويرجّع كل حاجة.",
                        "This shortcut doesn't tell us the game's process name. Open the game once, find its name in Task Manager and type it in the \"Process\" box, so the booster knows when you close it."));
        }

        private void RemoveGame_Click(object sender, RoutedEventArgs e)
        {
            if (!(GameList.SelectedItem is GameEntry g)) return;
            int i = GameList.SelectedIndex;
            _games.Remove(g);
            SaveGames();
            if (_games.Count > 0) GameList.SelectedIndex = Math.Min(i, _games.Count - 1);
            SetStatus(L.T("اتشالت من القائمة: ", "Removed from the list: ") + g.Name);
        }

        private void GameList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateSelectedGame();

        private void UpdateSelectedGame()
        {
            var g = GameList.SelectedItem as GameEntry;
            SelectedGameName.Text = g != null ? L.Ltr(g.Name) : L.T("اختار لعبة من القائمة", "Pick a game from the list");
            ProcBox.IsEnabled = g != null;
        }

        private void ProcBox_LostFocus(object sender, RoutedEventArgs e)
        {
            if (!(GameList.SelectedItem is GameEntry g)) return;
            var name = (g.ProcessName ?? "").Trim();
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
            g.ProcessName = name;
            SaveGames();
        }

        // ================================================================ booster options & apps

        private void LoadOptions()
        {
            OptCloseApps.IsChecked = Settings.GetBool("opt.close", true);
            OptServices.IsChecked = Settings.GetBool("opt.services", true);
            OptPower.IsChecked = Settings.GetBool("opt.power", true);
            OptRam.IsChecked = Settings.GetBool("opt.ram", true);
            OptDns.IsChecked = Settings.GetBool("opt.dns", true);
            OptPriority.IsChecked = Settings.GetBool("opt.priority", true);
            OptGpu.IsChecked = Settings.GetBool("opt.gpu", true);
            OptAutoRestore.IsChecked = Settings.GetBool("opt.autorestore", true);
            OptReopen.IsChecked = Settings.GetBool("opt.reopen", true);
        }

        private BoostOptions ReadAndSaveOptions()
        {
            SaveAppSelection();
            var o = new BoostOptions
            {
                CloseApps = OptCloseApps.IsChecked == true,
                StopServices = OptServices.IsChecked == true,
                PowerPlan = OptPower.IsChecked == true,
                FreeRam = OptRam.IsChecked == true,
                FlushDns = OptDns.IsChecked == true,
                HighPriority = OptPriority.IsChecked == true,
                GpuPreference = OptGpu.IsChecked == true,
                AutoRestore = OptAutoRestore.IsChecked == true,
                ReopenApps = OptReopen.IsChecked == true,
                AppsToClose = SavedApps("boost.apps").ToList(),
                AppsToLower = SavedApps("boost.lower").ToList(),
            };
            Settings.SetBool("opt.close", o.CloseApps);
            Settings.SetBool("opt.services", o.StopServices);
            Settings.SetBool("opt.power", o.PowerPlan);
            Settings.SetBool("opt.ram", o.FreeRam);
            Settings.SetBool("opt.dns", o.FlushDns);
            Settings.SetBool("opt.priority", o.HighPriority);
            Settings.SetBool("opt.gpu", o.GpuPreference);
            Settings.SetBool("opt.autorestore", o.AutoRestore);
            Settings.SetBool("opt.reopen", o.ReopenApps);
            return o;
        }

        private static HashSet<string> SavedApps(string key)
        {
            var list = Settings.Has(key) ? Settings.GetList(key)
                     : key == "boost.apps" ? Booster.SuggestedApps.ToList() : new List<string>();
            return new HashSet<string>(list, StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>Remembers each app's choice, including apps that aren't running right now.</summary>
        private void SaveAppSelection()
        {
            if (_apps.Count == 0) return;
            var close = SavedApps("boost.apps");
            var lower = SavedApps("boost.lower");
            foreach (var a in _apps)
            {
                close.Remove(a.Name);
                lower.Remove(a.Name);
                if (a.Mode == 2) close.Add(a.Name);
                else if (a.Mode == 1) lower.Add(a.Name);
            }
            Settings.SetList("boost.apps", close);
            Settings.SetList("boost.lower", lower);
        }

        private async Task RefreshAppsAsync()
        {
            SaveAppSelection();
            var gameProcs = _games.Select(g => g.ProcessName).ToList();
            var list = await Task.Run(() => Booster.ListApps(gameProcs));
            var close = SavedApps("boost.apps");
            var lower = SavedApps("boost.lower");
            _apps.Clear();
            foreach (var a in list)
            {
                a.Mode = close.Contains(a.Name) ? 2 : lower.Contains(a.Name) ? 1 : 0;
                _apps.Add(a);
            }
        }

        private async void RefreshApps_Click(object sender, RoutedEventArgs e) => await RefreshAppsAsync();

        // ================================================================ booster run / restore

        private void Log(string line)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                Brush dot, fg = Res("TextBrush");
                var text = line;
                if (line.StartsWith("✔")) { dot = Res("OkBrush"); text = line.Substring(1).Trim(); }
                else if (line.StartsWith("✖")) { dot = Res("ErrBrush"); text = line.Substring(1).Trim(); }
                else if (line.StartsWith("•")) { dot = Res("Text3Brush"); fg = Res("Text2Brush"); text = line.Substring(1).Trim(); }
                else dot = Res("AccentBrush");
                _log.Add(new LogLine { Text = text, Brush = dot, TextBrush = fg });
                LogScroll.ScrollToEnd();
            }));
        }

        private void ClearLog_Click(object sender, RoutedEventArgs e) => _log.Clear();

        private void SetBoostBusy(bool busy)
        {
            _boosting = busy;
            BoostLaunchBtn.IsEnabled = BoostOnlyBtn.IsEnabled = InGameBtn.IsEnabled = !busy;
            RestoreBtn.IsEnabled = !busy && Booster.IsActive;
        }

        private void UpdateBoostUi()
        {
            bool active = Booster.IsActive;
            var v = active ? Visibility.Visible : Visibility.Collapsed;
            BoostChip.Visibility = v;
            BoostIndicator.Visibility = v;
            StatBoost.Text = active ? L.T("نشط", "Active") : L.T("غير نشط", "Inactive");
            StatBoostDot.Fill = active ? Res("AccentBrush") : Res("Text3Brush");
            RestoreBtn.IsEnabled = active;
        }

        private async void BoostLaunch_Click(object sender, RoutedEventArgs e)
        {
            if (!(GameList.SelectedItem is GameEntry g))
            {
                await Info(L.T("اختار لعبة", "Pick a game"), L.T("اختار لعبة من القائمة الأول، أو دوس \"بحث تلقائي\".", "Pick a game from the list first, or press \"Find games\"."));
                return;
            }
            if (!g.IsUri && !File.Exists(g.Path))
            {
                await Info(L.T("الملف مش موجود", "File not found"),
                           L.T("مش لاقيين ملف اللعبة:\n", "Can't find the game file:\n") + g.Path + L.T("\n\nممكن تكون اتشالت أو اتنقلت.", "\n\nIt may have been removed or moved."));
                return;
            }
            await RunBoost(g);
        }

        private async void BoostOnly_Click(object sender, RoutedEventArgs e) => await RunBoost(null);

        private async Task RunBoost(GameEntry game)
        {
            var o = ReadAndSaveOptions();
            _watch?.Cancel();
            SetBoostBusy(true);
            _log.Clear();
            SetStatus(L.T("بنجهّز الجهاز...", "Getting your PC ready..."), Tone.Info);
            try
            {
                await Task.Run(() => Booster.Boost(o, Log));
                if (game == null)
                {
                    Log(L.T("افتح لعبتك دلوقتي، ولما تخلص دوس \"إرجاع\".", "Open your game now, and press \"Restore\" when you're done."));
                    SetStatus(L.T("البوست نشط — افتح لعبتك", "Boost active — open your game"));
                }
                else
                {
                    await Task.Run(() => Booster.LaunchGame(game, o, Log));
                    var proc = (game.ProcessName ?? "").Trim();
                    if (proc.Length > 0) StartWatch(proc, game.Name, o);
                    else Log("• " + L.T("مفيش اسم عملية للعبة دي، فمش هنعرف إمتى تتقفل. دوس \"إرجاع\" لما تخلص.",
                                        "This game has no process name, so we can't tell when it closes. Press \"Restore\" when you're done."));
                    if (game.Source == "Riot")
                    {
                        StartRiotAutoPlay(game, proc);
                        SetStatus(L.T("البوست نشط — بندوس Play في Riot Client", "Boost active — pressing Play in Riot Client"), Tone.Info);
                    }
                    else SetStatus(L.T("البوست نشط — ", "Boost active — ") + game.Name);
                }
            }
            catch (Exception ex)
            {
                Log("✖ " + L.T("حصل خطأ: ", "Error: ") + ex.Message);
                SetStatus(L.T("حصل خطأ في البوست", "The boost hit an error"), Tone.Err);
            }
            finally
            {
                SetBoostBusy(false);
                UpdateBoostUi();
                _ = RefreshAppsAsync();
            }
        }

        private void StartWatch(string processName, string gameName, BoostOptions o)
        {
            _watch = new CancellationTokenSource();
            var ct = _watch.Token;
            Task.Run(async () =>
            {
                try
                {
                    await Booster.WatchGame(processName, gameName, o, Log,
                        report => Dispatcher.BeginInvoke(new Action(() => ShowReport(report))), ct);
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { Log("✖ " + ex.Message); }
                _ = Dispatcher.BeginInvoke(new Action(() =>
                {
                    UpdateBoostUi();
                    if (!Booster.IsActive) SetStatus(L.T("اللعبة اتقفلت ورجعت كل حاجة", "Game closed and everything was restored"));
                }));
            });
        }

        private async void InGameBoost_Click(object sender, RoutedEventArgs e) => await RunInGameBoost(fromHotkey: false);

        /// <summary>The selected game if it's running, otherwise the first game from the list that's running.</summary>
        private static GameEntry FindRunningGame(GameEntry preferred, List<GameEntry> games)
        {
            var running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Process.GetProcesses())
            {
                try { running.Add(p.ProcessName); } catch { }
                finally { p.Dispose(); }
            }
            bool IsRunning(GameEntry g) => g != null && !string.IsNullOrWhiteSpace(g.ProcessName) && running.Contains(g.ProcessName.Trim());
            return IsRunning(preferred) ? preferred : games.FirstOrDefault(IsRunning);
        }

        /// <summary>
        /// Boost while the game is already open: nothing is launched, the game itself is never closed or trimmed,
        /// then the watcher gives it High priority and restores everything when it exits.
        /// </summary>
        private async Task RunInGameBoost(bool fromHotkey)
        {
            if (_boosting) return;
            var preferred = GameList.SelectedItem as GameEntry;
            var games = _games.ToList();
            var game = await Task.Run(() => FindRunningGame(preferred, games));
            if (game == null)
            {
                SetStatus(L.T("مفيش لعبة من قايمتك شغّالة دلوقتي", "None of your games is running right now"), Tone.Warn);
                if (fromHotkey) System.Media.SystemSounds.Hand.Play();
                else await Info(L.T("مفيش لعبة شغّالة", "No game running"),
                                L.T("افتح لعبة من قايمة ألعابك الأول. لو هي مفتوحة فعلاً، اتأكد إن اسم العملية بتاعها صح.",
                                    "Open one of your games first. If it's already open, check that its process name is right."));
                return;
            }

            GameList.SelectedItem = game;
            var o = ReadAndSaveOptions();
            o.GameProcess = game.ProcessName.Trim();
            _watch?.Cancel();
            SetBoostBusy(true);
            _log.Clear();
            Log(L.T("بوست أثناء اللعب: ", "Boost while playing: ") + game.Name);
            SetStatus(L.T("بنعمل بوست وانت بتلعب...", "Boosting while you play..."), Tone.Info);
            try
            {
                await Task.Run(() => Booster.Boost(o, Log));
                StartWatch(o.GameProcess, game.Name, o);
                SetStatus(L.T("البوست نشط — ", "Boost active — ") + game.Name);
                if (fromHotkey) System.Media.SystemSounds.Asterisk.Play();
            }
            catch (Exception ex)
            {
                Log("✖ " + L.T("حصل خطأ: ", "Error: ") + ex.Message);
                SetStatus(L.T("حصل خطأ في البوست", "The boost hit an error"), Tone.Err);
                if (fromHotkey) System.Media.SystemSounds.Hand.Play();
            }
            finally
            {
                SetBoostBusy(false);
                UpdateBoostUi();
                _ = RefreshAppsAsync();
            }
        }

        /// <summary>Presses Play in Riot Client via its local API; stops with the game watcher.</summary>
        private void StartRiotAutoPlay(GameEntry game, string gameProcess)
        {
            var product = Regex.Match(game.Args ?? "", @"--launch-product=(\S+)");
            if (!product.Success) return;
            var patch = Regex.Match(game.Args ?? "", @"--launch-patchline=(\S+)");
            var ct = gameProcess.Length > 0 && _watch != null ? _watch.Token : CancellationToken.None;
            Task.Run(async () =>
            {
                try { await RiotClient.AutoPlay(product.Groups[1].Value, patch.Success ? patch.Groups[1].Value : "live", gameProcess, Log, ct); }
                catch (OperationCanceledException) { }
                catch (Exception ex) { Log("✖ " + ex.Message); }
            });
        }

        private async void BoostRestore_Click(object sender, RoutedEventArgs e)
        {
            _watch?.Cancel();
            SetBoostBusy(true);
            SetStatus(L.T("بنرجّع الإعدادات...", "Restoring..."), Tone.Info);
            await Task.Run(() => Booster.Restore(Log));
            SetBoostBusy(false);
            UpdateBoostUi();
            SetStatus(L.T("رجعت كل حاجة طبيعي", "Everything is back to normal"));
        }

        private void OnClosing(object sender, CancelEventArgs e)
        {
            if (_closeConfirmed || !Booster.IsActive) { _watch?.Cancel(); return; }
            e.Cancel = true;
            _ = AskCloseAsync();
        }

        private async Task AskCloseAsync()
        {
            if (_dlg != null) return;
            var r = await DialogAsync(L.T("البوست لسه نشط", "The boost is still active"),
                L.T("تحب نرجّع خطة الطاقة والخدمات والبرامج زي ما كانت قبل ما نقفل؟ لو قفلت من غير إرجاع، تقدر ترجّعها لما تفتح البرنامج تاني.",
                    "Put the power plan, services and apps back before closing? If you close without restoring, you can restore when you open the app again."),
                L.T("إرجاع وإغلاق", "Restore and close"), L.T("إغلاق بس", "Just close"), L.T("إلغاء", "Cancel"));
            if (r == 2 || r < 0) return;
            _watch?.Cancel();
            if (r == 0)
            {
                IsEnabled = false;
                SetStatus(L.T("بنرجّع الإعدادات...", "Restoring..."), Tone.Info);
                await Task.Run(() => Booster.Restore(_ => { }));
            }
            _closeConfirmed = true;
            Close();
        }

        // ================================================================ session report

        private static string FormatDuration(TimeSpan d) =>
            d.TotalHours >= 1
                ? L.T($"{(int)d.TotalHours} س {d.Minutes} د", $"{(int)d.TotalHours}h {d.Minutes}m")
                : L.T($"{Math.Max(1, (int)Math.Round(d.TotalMinutes))} دقيقة", $"{Math.Max(1, (int)Math.Round(d.TotalMinutes))} min");

        private void ShowReport(SessionReport r)
        {
            _lastReport = r;
            RepGame.Text = L.Ltr(r.Game);
            RepWhen.Text = r.Start.ToString("g", L.En ? CultureInfo.GetCultureInfo("en-US") : CultureInfo.GetCultureInfo("ar-EG"));
            RepDuration.Text = FormatDuration(r.Duration);
            RepCpu.Text = r.AvgCpu.ToString("0", Inv) + "%";
            RepRam.Text = r.PeakRam.ToString("0", Inv) + "%";
            RepFreed.Text = r.RamFreed > 0 ? Fmt.Bytes(r.RamFreed) : "—";
            RepGameCpu.Text = L.T($"اللعبة نفسها استخدمت حوالي {r.GameCpuPercent.ToString("0", Inv)}% من المعالج، وأعلى استهلاك للجهاز كله كان {r.PeakCpu.ToString("0", Inv)}%.",
                                  $"The game itself used about {r.GameCpuPercent.ToString("0", Inv)}% of the CPU; the whole PC peaked at {r.PeakCpu.ToString("0", Inv)}%.");
            RepTop.ItemsSource = r.TopBackground;

            // a practical tip based on what actually ran
            var heavy = r.TopBackground.FirstOrDefault();
            RepTip.Text = heavy != null
                ? L.T($"لو {heavy.Name} مش محتاجه وانت بتلعب، خلّيه \"اقفل\" أو \"خفّض\" في قايمة البرامج.",
                      $"If you don't need {heavy.Name} while playing, set it to \"Close\" or \"Lower\" in the apps list.")
                : L.T("مفيش برامج في الخلفية استهلكت المعالج بشكل ملحوظ.", "No background app used a noticeable amount of CPU.");

            Settings.Set("lastSession", string.Join("|", r.Game, ((int)r.Duration.TotalMinutes).ToString(Inv), r.AvgCpu.ToString("0", Inv)));
            ShowLastSessionSummary();
            LastReportBtn.Visibility = Visibility.Visible;
            ReportLayer.Visibility = Visibility.Visible;
        }

        private void ShowLastSessionSummary()
        {
            var p = (Settings.Get("lastSession") ?? "").Split('|');
            if (p.Length < 3 || !int.TryParse(p[1], out var min)) { StatLastSession.Text = "—"; return; }
            StatLastSession.Text = L.Ltr(p[0]) + "  ·  " + FormatDuration(TimeSpan.FromMinutes(min));
        }

        private void LastReport_Click(object sender, RoutedEventArgs e)
        {
            if (_lastReport != null) ReportLayer.Visibility = Visibility.Visible;
        }

        private void CloseReport_Click(object sender, RoutedEventArgs e) => ReportLayer.Visibility = Visibility.Collapsed;

        // ================================================================ cleaner

        private void UpdateCleanTotal()
        {
            long total = _clean.Where(c => c.Selected && _cleanSizes.ContainsKey(c)).Sum(c => _cleanSizes[c]);
            CleanTotal.Text = _cleanScanned ? Fmt.Bytes(total) : "—";
        }

        private async void Scan_Click(object sender, RoutedEventArgs e) => await ScanAsync();

        private async Task ScanAsync()
        {
            CleanScanBtn.IsEnabled = CleanBtn.IsEnabled = false;
            SetStatus(L.T("بنفحص...", "Scanning..."), Tone.Info);
            foreach (var c in _clean)
            {
                c.SizeText = "…";
                long size = await Task.Run(() => { try { return c.Measure(); } catch { return 0L; } });
                _cleanSizes[c] = size;
                c.SizeText = Fmt.Bytes(size);
            }
            _cleanScanned = true;
            UpdateCleanTotal();
            CleanScanBtn.IsEnabled = CleanBtn.IsEnabled = true;
            SetStatus(L.T("خلص الفحص — تقدر توفّر ", "Scan done — you can free ") + CleanTotal.Text);
        }

        private async void Clean_Click(object sender, RoutedEventArgs e)
        {
            var selected = _clean.Where(c => c.Selected).ToList();
            if (selected.Count == 0)
            {
                await Info(L.T("مفيش حاجة محددة", "Nothing selected"), L.T("علّم على العناصر اللي عايز تنضّفها الأول.", "Tick the items you want to clean first."));
                return;
            }
            if (selected.Any(c => c.NeedsConfirm) &&
                !await Confirm(L.T("تفريغ سلة المهملات", "Empty the Recycle Bin"),
                               L.T("اللي في سلة المهملات هيتمسح نهائي ومش هتعرف ترجّعه.", "Everything in the Recycle Bin will be deleted for good."),
                               L.T("امسح نهائي", "Delete for good"))) return;

            CleanScanBtn.IsEnabled = CleanBtn.IsEnabled = false;
            long freed = 0;
            foreach (var c in selected)
            {
                SetStatus(L.T("بننضّف: ", "Cleaning: ") + c.Title, Tone.Info);
                freed += await Task.Run(() => { try { return c.Clean(); } catch { return 0L; } });
            }
            await ScanAsync();
            SetStatus(L.T($"اتوفّر {Fmt.Bytes(freed)}. الملفات المفتوحة اتسابت زي ما هي.", $"Freed {Fmt.Bytes(freed)}. Files in use were left alone."));
        }
    }
}
