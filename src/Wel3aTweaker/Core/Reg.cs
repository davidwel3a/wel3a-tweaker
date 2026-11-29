using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Win32;

namespace Wel3aTweaker.Core
{
    /// <summary>Thin registry helper (always the 64-bit view).</summary>
    public static class Reg
    {
        private static RegistryKey Base(RegistryHive h) => RegistryKey.OpenBaseKey(h, RegistryView.Registry64);

        public static bool KeyExists(RegistryHive h, string path)
        {
            using (var b = Base(h))
            using (var k = b.OpenSubKey(path))
                return k != null;
        }

        public static object Get(RegistryHive h, string path, string name) => Get(h, path, name, out _, out _);

        public static string[] ValueNames(RegistryHive h, string path)
        {
            using (var b = Base(h))
            using (var k = b.OpenSubKey(path))
                return k?.GetValueNames() ?? new string[0];
        }

        public static string[] SubKeys(RegistryHive h, string path)
        {
            using (var b = Base(h))
            using (var k = b.OpenSubKey(path))
                return k?.GetSubKeyNames() ?? new string[0];
        }

        public static object Get(RegistryHive h, string path, string name, out RegistryValueKind kind, out bool exists)
        {
            kind = RegistryValueKind.Unknown;
            exists = false;
            using (var b = Base(h))
            using (var k = b.OpenSubKey(path))
            {
                if (k == null) return null;
                var v = k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (v == null) return null;
                exists = true;
                kind = k.GetValueKind(name);
                return v;
            }
        }

        public static void Set(RegistryHive h, string path, string name, object value, RegistryValueKind kind)
        {
            using (var b = Base(h))
            using (var k = b.CreateSubKey(path, RegistryKeyPermissionCheck.ReadWriteSubTree))
            {
                if (k == null) throw new InvalidOperationException("مش قادرين نفتح " + path);
                k.SetValue(name, value, kind);
            }
        }

        public static void Delete(RegistryHive h, string path, string name)
        {
            using (var b = Base(h))
            using (var k = b.OpenSubKey(path, true))
                k?.DeleteValue(name, false);
        }

        /// <summary>Normalise a value so "0" (string) and 0 (dword) compare equal.</summary>
        public static string Norm(object v)
        {
            switch (v)
            {
                case null: return null;
                case string[] arr: return string.Join("\0", arr);
                case byte[] bytes: return Convert.ToBase64String(bytes);
                default: return Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        public static string Serialize(object v, RegistryValueKind kind)
        {
            switch (kind)
            {
                case RegistryValueKind.MultiString: return string.Join("\0", (string[])v);
                case RegistryValueKind.Binary: return Convert.ToBase64String((byte[])v);
                default: return Norm(v) ?? "";
            }
        }

        public static object Deserialize(string data, RegistryValueKind kind)
        {
            switch (kind)
            {
                case RegistryValueKind.DWord: return unchecked((int)long.Parse(data));
                case RegistryValueKind.QWord: return long.Parse(data);
                case RegistryValueKind.MultiString: return data.Split('\0');
                case RegistryValueKind.Binary: return Convert.FromBase64String(data);
                default: return data;
            }
        }
    }

    /// <summary>
    /// Remembers the ORIGINAL value of every registry value we touch (only the first time),
    /// so reverting puts things back exactly as the user had them.
    /// </summary>
    public static class RegistryBackup
    {
        private class Entry { public bool Existed; public RegistryValueKind Kind; public string Data; }

        private static readonly string FilePath = AppPaths.Combine("registry-backup.dat");
        private static readonly object Lock = new object();
        private static Dictionary<string, Entry> _entries;

        private static Dictionary<string, Entry> Entries => _entries ?? (_entries = Load());

        private static string Id(RegistryHive h, string path, string name) => (h + "\\" + path + "\\" + name).ToLowerInvariant();

        public static void BackupIfNeeded(RegistryHive h, string path, string name)
        {
            lock (Lock)
            {
                var id = Id(h, path, name);
                if (Entries.ContainsKey(id)) return;
                var v = Reg.Get(h, path, name, out var kind, out var existed);
                Entries[id] = new Entry { Existed = existed, Kind = kind, Data = existed ? Reg.Serialize(v, kind) : "" };
                Save();
            }
        }

        /// <returns>false if there was no backup for this value.</returns>
        public static bool Restore(RegistryHive h, string path, string name)
        {
            lock (Lock)
            {
                var id = Id(h, path, name);
                if (!Entries.TryGetValue(id, out var e)) return false;
                if (e.Existed) Reg.Set(h, path, name, Reg.Deserialize(e.Data, e.Kind), e.Kind);
                else Reg.Delete(h, path, name);
                Entries.Remove(id);
                Save();
                return true;
            }
        }

        private static string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s));
        private static string UnB64(string s) => Encoding.UTF8.GetString(Convert.FromBase64String(s));

        private static Dictionary<string, Entry> Load()
        {
            var d = new Dictionary<string, Entry>();
            try
            {
                if (!File.Exists(FilePath)) return d;
                foreach (var line in File.ReadAllLines(FilePath))
                {
                    var p = line.Split('\t');
                    if (p.Length != 4) continue;
                    d[UnB64(p[0])] = new Entry { Existed = p[1] == "1", Kind = (RegistryValueKind)int.Parse(p[2]), Data = UnB64(p[3]) };
                }
            }
            catch { }
            return d;
        }

        private static void Save()
        {
            var lines = Entries.Select(kv => string.Join("\t", B64(kv.Key), kv.Value.Existed ? "1" : "0", ((int)kv.Value.Kind).ToString(), B64(kv.Value.Data)));
            AppPaths.AtomicWrite(FilePath, string.Join("\r\n", lines));
        }
    }
}
