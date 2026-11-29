using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Wel3aTweaker.Core
{
    /// <summary>
    /// Finds installed games by reading each launcher's own install records
    /// (Steam, Epic, Riot, GOG, Ubisoft). Nothing is launched or changed while scanning.
    /// </summary>
    public static class GameScanner
    {
        private static readonly string ProgramData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

        public static List<GameEntry> Scan()
        {
            var list = new List<GameEntry>();
            Try(() => Steam(list));
            Try(() => Epic(list));
            Try(() => Riot(list));
            Try(() => Gog(list));
            Try(() => Ubisoft(list));
            return list
                .GroupBy(g => g.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
                .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static void Try(Action a) { try { a(); } catch { /* one broken launcher must not stop the scan */ } }

        // ------------------------------------------------------------------ Steam
        private static readonly string[] SteamNotGames =
        {
            "Redistributable", "Steamworks", "Proton", "Steam Linux Runtime", "SteamVR",
            "Dedicated Server", "Wallpaper Engine", "Soundtrack",
        };

        private static void Steam(List<GameEntry> list)
        {
            var steam = Reg.Get(RegistryHive.CurrentUser, @"Software\Valve\Steam", "SteamPath") as string
                        ?? Reg.Get(RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath") as string;
            if (string.IsNullOrEmpty(steam)) return;
            steam = Path.GetFullPath(steam.Replace('/', '\\'));

            var libraries = new List<string> { steam };
            var vdf = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
            if (File.Exists(vdf))
                foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                    libraries.Add(m.Groups[1].Value.Replace("\\\\", "\\"));

            foreach (var lib in libraries.Select(l => l.TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var apps = Path.Combine(lib, "steamapps");
                if (!Directory.Exists(apps)) continue;
                foreach (var acf in Directory.GetFiles(apps, "appmanifest_*.acf"))
                {
                    var t = File.ReadAllText(acf);
                    var appId = VdfField(t, "appid");
                    var name = VdfField(t, "name");
                    var installDir = VdfField(t, "installdir");
                    if (appId == null || name == null || installDir == null || appId == "228980") continue;
                    if (SteamNotGames.Any(x => name.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                    if (int.TryParse(VdfField(t, "StateFlags"), out var flags) && (flags & 4) == 0) continue; // not fully installed

                    var dir = Path.Combine(apps, "common", installDir);
                    if (!Directory.Exists(dir)) continue;
                    list.Add(Make(name, "steam://rungameid/" + appId, null, GuessExe(dir), "Steam"));
                }
            }
        }

        private static string VdfField(string text, string key)
        {
            var m = Regex.Match(text, "\"" + key + "\"\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : null;
        }

        // ------------------------------------------------------------------ Epic
        private static void Epic(List<GameEntry> list)
        {
            var dir = Path.Combine(ProgramData, @"Epic\EpicGamesLauncher\Data\Manifests");
            if (!Directory.Exists(dir)) return;
            foreach (var file in Directory.GetFiles(dir, "*.item"))
            {
                var t = File.ReadAllText(file);
                if (Regex.IsMatch(t, "\"bIsIncompleteInstall\"\\s*:\\s*true")) continue;
                if (t.IndexOf("\"engines\"", StringComparison.OrdinalIgnoreCase) >= 0) continue; // Unreal Engine itself

                var name = JsonField(t, "DisplayName");
                var location = JsonField(t, "InstallLocation");
                var launchExe = JsonField(t, "LaunchExecutable");
                var app = JsonField(t, "AppName");
                var ns = JsonField(t, "CatalogNamespace");
                var item = JsonField(t, "CatalogItemId");
                if (name == null || location == null || app == null) continue;
                location = location.Replace('/', '\\');
                if (!Directory.Exists(location)) continue;

                var hint = launchExe != null ? Path.Combine(location, launchExe.Replace('/', '\\')) : null;
                var uri = $"com.epicgames.launcher://apps/{ns}%3A{item}%3A{app}?action=launch&silent=true";
                list.Add(Make(name, uri, null, GuessExe(location, hint), "Epic"));
            }
        }

        private static string JsonField(string text, string key)
        {
            var m = Regex.Match(text, "\"" + key + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            return m.Success ? Regex.Unescape(m.Groups[1].Value) : null;
        }

        // ------------------------------------------------------------------ Riot
        private static readonly (string id, string name, string exe)[] RiotProducts =
        {
            ("valorant", "VALORANT", @"ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe"),
            ("league_of_legends", "League of Legends", @"Game\League of Legends.exe"),
        };

        private static void Riot(List<GameEntry> list)
        {
            var root = Path.Combine(ProgramData, "Riot Games");
            var installs = Path.Combine(root, "RiotClientInstalls.json");
            if (!File.Exists(installs)) return;
            var t = File.ReadAllText(installs);
            var client = (JsonField(t, "rc_default") ?? JsonField(t, "rc_live"))?.Replace('/', '\\');
            if (client == null || !File.Exists(client)) return;

            foreach (var p in RiotProducts)
            {
                var settings = Path.Combine(root, $@"Metadata\{p.id}.live\{p.id}.live.product_settings.yaml");
                if (!File.Exists(settings)) continue;
                var m = Regex.Match(File.ReadAllText(settings), "product_install_full_path:\\s*\"?([^\"\\r\\n]+)\"?");
                if (!m.Success) continue;
                var dir = m.Groups[1].Value.Trim().Replace('/', '\\');
                if (!Directory.Exists(dir)) continue;

                var exe = Path.Combine(dir, p.exe);
                if (!File.Exists(exe)) exe = GuessExe(dir);
                list.Add(Make(p.name, client, $"--launch-product={p.id} --launch-patchline=live", exe, "Riot"));
            }
        }

        // ------------------------------------------------------------------ GOG
        private static void Gog(List<GameEntry> list)
        {
            const string key = @"SOFTWARE\WOW6432Node\GOG.com\Games";
            foreach (var id in Reg.SubKeys(RegistryHive.LocalMachine, key))
            {
                var k = key + "\\" + id;
                var name = Reg.Get(RegistryHive.LocalMachine, k, "gameName") as string;
                var exe = Reg.Get(RegistryHive.LocalMachine, k, "exe") as string;
                if (name == null || exe == null || !File.Exists(exe)) continue;
                var args = Reg.Get(RegistryHive.LocalMachine, k, "launchParam") as string ?? "";
                list.Add(Make(name, exe, args, exe, "GOG"));
            }
        }

        // ------------------------------------------------------------------ Ubisoft
        private static void Ubisoft(List<GameEntry> list)
        {
            const string key = @"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs";
            foreach (var id in Reg.SubKeys(RegistryHive.LocalMachine, key))
            {
                var dir = (Reg.Get(RegistryHive.LocalMachine, key + "\\" + id, "InstallDir") as string)?.Replace('/', '\\').TrimEnd('\\');
                if (dir == null || !Directory.Exists(dir)) continue;
                list.Add(Make(Path.GetFileName(dir), $"uplay://launch/{id}/0", null, GuessExe(dir), "Ubisoft"));
            }
        }

        // ------------------------------------------------------------------ helpers
        private static GameEntry Make(string name, string path, string args, string exe, string source) => new GameEntry
        {
            Name = name.Trim(),
            Path = path,
            Args = args ?? "",
            ExePath = exe ?? "",
            Source = source,
            ProcessName = exe != null ? Path.GetFileNameWithoutExtension(exe) : "",
        };

        private static readonly string[] JunkExe =
        {
            "unins", "setup", "install", "redist", "dxsetup", "crash", "report", "_eac", "eac_", "battleye", "beservice",
            "anticheat", "prereq", "updater", "cefprocess", "webhelper", "helper", "uploader", "dotnet",
            "touchup", "cleanup", "sendlog", "notification", "overlay", "start_protected_game", "bootstrapper",
            "crashpad", "ffmpeg", "ffprobe", "7z", "python", "dowser", "launcher", "uplaywebcore", "vrmonitor",
            "_trial", "_demo_",
        };

        private static readonly HashSet<string> SkipDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "_CommonRedist", "CommonRedist", "Redist", "Redistributables", "DirectX", "dotNetFx", "Prerequisites",
            "Installers", "__Installer", "EasyAntiCheat", "BattlEye", "Support", "vcredist", "MonoBleedingEdge",
            // big data folders that never hold the game exe (keeps the scan fast)
            "Content", "Paks", "Movies", "Localization", "Engine", "Data", "Assets", "Mods", "Saved", "Logs",
            "update", "x86", "common", "shaders", "ShaderCache", "Plugins", "Managed", "Resources",
        };

        private static bool IsJunk(string exe)
        {
            var n = Path.GetFileNameWithoutExtension(exe).ToLowerInvariant();
            return JunkExe.Any(j => n.Contains(j)) && !n.EndsWith("-shipping");
        }

        /// <summary>
        /// Picks the exe that is actually running while you play: an Unreal "*-Shipping.exe" if there is one,
        /// otherwise the launcher's hint, otherwise the biggest exe in the folder.
        /// </summary>
        public static string GuessExe(string dir, string hint = null)
        {
            // Easy Anti-Cheat games name their real exe in EasyAntiCheat\Settings.json
            try
            {
                var eac = Path.Combine(dir, @"EasyAntiCheat\Settings.json");
                if (File.Exists(eac))
                {
                    var exeName = JsonField(File.ReadAllText(eac), "executable");
                    if (!string.IsNullOrEmpty(exeName))
                    {
                        var full = Path.Combine(dir, exeName.Replace('/', '\\'));
                        if (File.Exists(full)) return full;
                    }
                }
            }
            catch { }

            var exes = new List<string>();
            CollectExes(dir, 0, exes);

            var shipping = exes
                .Where(e => Path.GetFileNameWithoutExtension(e).EndsWith("-Shipping", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(e => Path.GetFileName(e).IndexOf("Client", StringComparison.OrdinalIgnoreCase) >= 0)
                .ThenByDescending(Size)
                .FirstOrDefault();
            if (shipping != null) return shipping;

            if (hint != null && File.Exists(hint) && !IsJunk(hint) &&
                Path.GetFileName(hint).IndexOf("launcher", StringComparison.OrdinalIgnoreCase) < 0)
                return hint;

            var best = exes.Where(e => !IsJunk(e)).OrderByDescending(Size).FirstOrDefault();
            return best ?? (hint != null && File.Exists(hint) ? hint : null);
        }

        private static long Size(string f) { try { return new FileInfo(f).Length; } catch { return 0; } }

        private static void CollectExes(string dir, int depth, List<string> into)
        {
            if (depth > 4 || into.Count > 400) return;
            try { into.AddRange(Directory.GetFiles(dir, "*.exe")); } catch { return; }
            string[] subs;
            try { subs = Directory.GetDirectories(dir); } catch { return; }
            foreach (var d in subs)
            {
                var n = Path.GetFileName(d);
                if (SkipDirs.Contains(n) || n.EndsWith("_Data", StringComparison.OrdinalIgnoreCase)) continue; // Unity data folder
                try { if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) continue; } catch { continue; }
                CollectExes(d, depth + 1, into);
            }
        }
    }
}
