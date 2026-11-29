using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

namespace Wel3aTweaker.Core
{
    /// <summary>
    /// Starts a program as the normal (non-admin) user from our elevated process by asking the
    /// desktop's Explorer to run it (IShellDispatch2.ShellExecute). Unlike "explorer.exe file",
    /// this lets us set the working directory, which many games need.
    /// </summary>
    public static class ShellLauncher
    {
        public static void Launch(string file, string args, string workingDir)
        {
            Exception error = null;
            var t = new Thread(() =>
            {
                try { LaunchViaDesktop(file, args ?? "", workingDir); }
                catch (Exception ex) { error = ex; }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join(15000);

            if (error != null || t.IsAlive)
            {
                // Fallback: start it directly (it will run elevated, but at least it runs).
                Process.Start(new ProcessStartInfo(file, args ?? "") { UseShellExecute = true, WorkingDirectory = workingDir ?? "" });
            }
        }

        private static void LaunchViaDesktop(string file, string args, string workingDir)
        {
            var shellWindows = (IShellWindows)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39")));
            try
            {
                object loc = 0 /* CSIDL_DESKTOP */, root = null;
                const int SWC_DESKTOP = 8, SWFO_NEEDDISPATCH = 1;
                var disp = shellWindows.FindWindowSW(ref loc, ref root, SWC_DESKTOP, out _, SWFO_NEEDDISPATCH);

                var sidTopLevelBrowser = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837");
                var iidShellBrowser = typeof(IShellBrowser).GUID;
                var browser = (IShellBrowser)((IServiceProvider)disp).QueryService(ref sidTopLevelBrowser, ref iidShellBrowser);
                var view = browser.QueryActiveShellView();

                var iidDispatch = new Guid("00020400-0000-0000-C000-000000000046");
                var folderView = view.GetItemObject(0 /* SVGIO_BACKGROUND */, ref iidDispatch);
                var shell = folderView.GetType().InvokeMember("Application", BindingFlags.GetProperty, null, folderView, null);
                shell.GetType().InvokeMember("ShellExecute", BindingFlags.InvokeMethod, null, shell,
                    new object[] { file, args, workingDir ?? "", "open", 1 /* SW_SHOWNORMAL */ });
            }
            finally { Marshal.ReleaseComObject(shellWindows); }
        }

        // ---------------------------------------------------------------- COM interop

        [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
        private interface IShellWindows
        {
            void _getCount();
            void _Item();
            void _NewEnum();
            void _Register();
            void _RegisterPending();
            void _Revoke();
            void _OnNavigate();
            void _OnActivated();
            [return: MarshalAs(UnmanagedType.IDispatch)]
            object FindWindowSW([MarshalAs(UnmanagedType.Struct)] ref object pvarLoc,
                                [MarshalAs(UnmanagedType.Struct)] ref object pvarLocRoot,
                                int swClass, out int phwnd, int swfwOptions);
        }

        [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IServiceProvider
        {
            [return: MarshalAs(UnmanagedType.Interface)]
            object QueryService(ref Guid guidService, ref Guid riid);
        }

        [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellBrowser
        {
            void _GetWindow();
            void _ContextSensitiveHelp();
            void _InsertMenusSB();
            void _SetMenuSB();
            void _RemoveMenusSB();
            void _SetStatusTextSB();
            void _EnableModelessSB();
            void _TranslateAcceleratorSB();
            void _BrowseObject();
            void _GetViewStateStream();
            void _GetControlWindow();
            void _SendControlMsg();
            IShellView QueryActiveShellView();
        }

        [ComImport, Guid("000214E3-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellView
        {
            void _GetWindow();
            void _ContextSensitiveHelp();
            void _TranslateAccelerator();
            void _EnableModeless();
            void _UIActivate();
            void _Refresh();
            void _CreateViewWindow();
            void _DestroyViewWindow();
            void _GetCurrentInfo();
            void _AddPropertySheetPages();
            void _SaveViewState();
            void _SelectItem();
            [return: MarshalAs(UnmanagedType.Interface)]
            object GetItemObject(uint uItem, ref Guid riid);
        }
    }
}
