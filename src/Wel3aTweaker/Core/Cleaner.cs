using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Wel3aTweaker.Core
{
    public class CleanItem : INotifyPropertyChanged
    {
        public string Title { get; set; }
        public string Description { get; set; }
        public bool NeedsConfirm { get; set; }
        public Func<long> Measure;
        public Func<long> Clean;

        private bool _selected = true;
        public bool Selected { get => _selected; set { _selected = value; Raise(nameof(Selected)); } }

        private string _size = "—";
        public string SizeText { get => _size; set { _size = value; Raise(nameof(SizeText)); } }

        public event PropertyChangedEventHandler PropertyChanged;
        private void Raise(string n) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
    }

    public static class Cleaner
    {
        public static List<CleanItem> Create()
        {
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            string updates = Path.Combine(win, @"SoftwareDistribution\Download");
            var recent = TimeSpan.FromHours(2); // skip files an installer may still be using

            return new List<CleanItem>
            {
                Dirs(L.T("ملفات مؤقتة (بتاعتك)", "Temporary files (yours)"),
                     L.T("ملفات البرامج المؤقتة بتاعتك. الملفات اللي اتعملت من أقل من ساعتين بنسيبها.",
                         "Your apps' temporary files. Anything created in the last two hours is left alone."),
                     recent, Path.GetTempPath()),
                Dirs(L.T("ملفات مؤقتة (الويندوز)", "Temporary files (Windows)"),
                     L.T("الملفات المؤقتة بتاعة الويندوز نفسه.", "Windows' own temporary files."),
                     recent, Path.Combine(win, "Temp")),
                new CleanItem
                {
                    Title = L.T("كاش تحديثات ويندوز", "Windows Update cache"),
                    Description = L.T("تحديثات اتنزلت واتسطبت خلاص. ويندوز بينزّلها تاني لو احتاجها.",
                                      "Updates that were already downloaded and installed. Windows downloads them again if needed."),
                    Measure = () => DirSize(updates),
                    Clean = () =>
                    {
                        bool wasRunning = Svc.IsRunning("wuauserv");
                        Svc.Stop("wuauserv");
                        try { return CleanDir(updates, TimeSpan.Zero); }
                        finally { if (wasRunning) Svc.Start("wuauserv"); }
                    },
                },
                Dirs(L.T("تقارير الأخطاء والكراش", "Error and crash reports"),
                     L.T("ملفات الكراش وتقارير الأخطاء القديمة اللي ويندوز بيحتفظ بيها.", "Old crash dumps and error reports Windows keeps around."),
                     TimeSpan.Zero,
                     Path.Combine(local, "CrashDumps"),
                     Path.Combine(pd, @"Microsoft\Windows\WER\ReportArchive"),
                     Path.Combine(pd, @"Microsoft\Windows\WER\ReportQueue")),
                new CleanItem
                {
                    Title = L.T("سلة المهملات", "Recycle Bin"),
                    Description = L.T("اللي فيها هيتمسح نهائي ومش هتعرف ترجّعه.", "Everything in it is deleted for good and can't be recovered."),
                    NeedsConfirm = true,
                    Selected = false,
                    Measure = RecycleBinSize,
                    Clean = () =>
                    {
                        var size = RecycleBinSize();
                        Native.SHEmptyRecycleBin(IntPtr.Zero, null, 0x7); // no confirm, no progress, no sound
                        return size;
                    },
                },
            };
        }

        private static CleanItem Dirs(string title, string desc, TimeSpan minAge, params string[] dirs) => new CleanItem
        {
            Title = title,
            Description = desc,
            Measure = () => dirs.Sum(DirSize),
            Clean = () => dirs.Sum(d => CleanDir(d, minAge)),
        };

        private static long RecycleBinSize()
        {
            var info = new Native.SHQUERYRBINFO { cbSize = Marshal.SizeOf(typeof(Native.SHQUERYRBINFO)) };
            return Native.SHQueryRecycleBin(null, ref info) == 0 ? info.i64Size : 0;
        }

        /// <summary>Walks a folder without following junctions/symlinks (so we can never escape into other folders).</summary>
        private static void Walk(string root, List<string> files, List<string> dirs)
        {
            if (!Directory.Exists(root)) return;
            var stack = new Stack<string>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var dir = stack.Pop();
                try { files.AddRange(Directory.GetFiles(dir)); } catch { }
                string[] subs;
                try { subs = Directory.GetDirectories(dir); } catch { continue; }
                foreach (var d in subs)
                {
                    try { if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) continue; }
                    catch { continue; }
                    dirs.Add(d);
                    stack.Push(d);
                }
            }
        }

        public static long DirSize(string root)
        {
            var files = new List<string>();
            Walk(root, files, new List<string>());
            long total = 0;
            foreach (var f in files) { try { total += new FileInfo(f).Length; } catch { } }
            return total;
        }

        public static long CleanDir(string root, TimeSpan minAge)
        {
            var files = new List<string>();
            var dirs = new List<string>();
            Walk(root, files, dirs);
            var cutoff = DateTime.Now - minAge;
            long freed = 0;
            foreach (var f in files)
            {
                try
                {
                    var fi = new FileInfo(f);
                    if (minAge > TimeSpan.Zero && fi.LastWriteTime > cutoff) continue;
                    long len = fi.Length;
                    if (fi.IsReadOnly) fi.IsReadOnly = false;
                    fi.Delete();
                    freed += len;
                }
                catch { /* in use: leave it */ }
            }
            foreach (var d in dirs.OrderByDescending(x => x.Length))
            {
                try { if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { }
            }
            return freed;
        }
    }
}
