using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Wel3aTweaker.Core
{
    /// <summary>Where the tool keeps its settings and registry backups (%LocalAppData%\Wel3aTweaker).</summary>
    public static class AppPaths
    {
        public static readonly string Dir;

        static AppPaths()
        {
            Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Wel3aTweaker");
            try { Directory.CreateDirectory(Dir); } catch { }
        }

        public static string Combine(string name) => Path.Combine(Dir, name);

        /// <summary>Write to a temp file then swap it in, so a crash never leaves a half-written backup.</summary>
        public static void AtomicWrite(string path, string content)
        {
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, content, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }
    }

    /// <summary>Tiny key=value store for options, the game list and booster state.</summary>
    public static class Settings
    {
        private static readonly string FilePath = AppPaths.Combine("settings.ini");
        private static readonly object Lock = new object();
        private static Dictionary<string, string> _data;

        private static Dictionary<string, string> Data => _data ?? (_data = Load());

        private static Dictionary<string, string> Load()
        {
            var d = new Dictionary<string, string>();
            try
            {
                if (File.Exists(FilePath))
                    foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                    {
                        int i = line.IndexOf('=');
                        if (i > 0) d[line.Substring(0, i)] = line.Substring(i + 1);
                    }
            }
            catch { }
            return d;
        }

        private static void Save()
        {
            try { AppPaths.AtomicWrite(FilePath, string.Join("\r\n", Data.Select(kv => kv.Key + "=" + kv.Value))); }
            catch { }
        }

        public static bool Has(string key) { lock (Lock) return Data.ContainsKey(key); }

        public static string Get(string key, string def = null)
        {
            lock (Lock) return Data.TryGetValue(key, out var v) ? v : def;
        }

        public static void Set(string key, string value)
        {
            lock (Lock)
            {
                if (value == null) Data.Remove(key); else Data[key] = value;
                Save();
            }
        }

        public static bool GetBool(string key, bool def)
        {
            var v = Get(key);
            return v == null ? def : v == "1";
        }

        public static void SetBool(string key, bool value) => Set(key, value ? "1" : "0");

        public static List<string> GetList(string key)
        {
            var v = Get(key);
            return string.IsNullOrEmpty(v) ? new List<string>() : v.Split('|').Where(x => x.Length > 0).ToList();
        }

        public static void SetList(string key, IEnumerable<string> items) => Set(key, string.Join("|", items));
    }
}
