using System;
using System.Linq;
using System.Windows;
using Wel3aTweaker.Core;

namespace Wel3aTweaker
{
    public partial class App : Application
    {
        private static MessageBoxOptions MsgOptions =>
            L.En ? MessageBoxOptions.None : MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign;

        protected override void OnStartup(StartupEventArgs e)
        {
            DispatcherUnhandledException += (s, a) =>
            {
                MessageBox.Show(L.T("حصل خطأ غير متوقع:\n", "Unexpected error:\n") + a.Exception.Message, Installer.AppName,
                    MessageBoxButton.OK, MessageBoxImage.Error, MessageBoxResult.OK, MsgOptions);
                a.Handled = true;
            };
            base.OnStartup(e);

            // "Add or remove programs" runs:  Wel3aTweaker.exe --uninstall
            if (e.Args.Any(a => a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase)))
            {
                RunUninstall();
                Shutdown();
                return;
            }

            Updater.CleanupOld();
            if (Installer.RunningFromInstall) { try { Installer.WriteUninstallEntry(); } catch { } }

            new MainWindow().Show();
        }

        private static void RunUninstall()
        {
            var r = MessageBox.Show(
                L.T("هتشيل Wel3a Tweaker من الجهاز.\n\nنرجّع كل التويكات والإعدادات زي ما كانت قبل البرنامج؟\n\nنعم = رجّع كل حاجة وشيل البرنامج\nلا = شيل البرنامج بس\nإلغاء = متشيلش حاجة",
                    "Wel3a Tweaker will be removed from this PC.\n\nPut all tweaks and settings back to how they were before the app?\n\nYes = revert everything and remove\nNo = just remove the app\nCancel = do nothing"),
                Installer.AppName, MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Yes, MsgOptions);
            if (r == MessageBoxResult.Cancel) return;

            if (r == MessageBoxResult.Yes)
            {
                try { if (Booster.IsActive) Booster.Restore(_ => { }); } catch { }
                foreach (var t in TweakCatalog.Create())
                {
                    try { if (t.SafeCheck()) t.Revert(); } catch { }
                }
            }

            Installer.Uninstall();
            MessageBox.Show(L.T("اتشال Wel3a Tweaker من الجهاز.", "Wel3a Tweaker has been removed."), Installer.AppName,
                MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK, MsgOptions);
        }
    }
}
