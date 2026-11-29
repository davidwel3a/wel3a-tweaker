using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Wel3aTweaker.Core
{
    /// <summary>
    /// Checks GitHub Releases for a newer version, downloads Wel3aTweaker.exe, verifies it against the
    /// Wel3aTweaker.exe.sha256 asset, swaps it in and restarts.
    /// Releases are published with release.ps1 (tag "v1.2.0", assets: the exe + its .sha256).
    /// </summary>
    public static class Updater
    {
        /// <summary>"owner/repo" on GitHub. Empty = update checks are off.</summary>
        public const string Repo = "davidwel3a/wel3a-tweaker";

        private const string ExeAsset = "Wel3aTweaker.exe";
        private const string ShaAsset = "Wel3aTweaker.exe.sha256";

        public class Release
        {
            public Version Version;
            public string Tag;
            public string Notes;
            public string ExeUrl;
            public string ShaUrl;
            public string Page;
        }

        static Updater()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        }

        private static Version Normalize(Version v) => new Version(v.Major, v.Minor, Math.Max(0, v.Build));

        public static Version Current => Normalize(Assembly.GetExecutingAssembly().GetName().Version);

        private static WebClient Client()
        {
            var wc = new WebClient();
            wc.Headers[HttpRequestHeader.UserAgent] = "Wel3aTweaker-Updater";   // GitHub requires a User-Agent
            wc.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
            return wc;
        }

        private static string JsonField(string json, string key)
        {
            var m = Regex.Match(json, "\"" + key + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            return m.Success ? Regex.Unescape(m.Groups[1].Value) : null;
        }

        /// <returns>The newer release, or null if up to date / offline / not configured.</returns>
        public static async Task<Release> CheckAsync()
        {
            if (string.IsNullOrEmpty(Repo)) return null;
            try
            {
                string json;
                using (var wc = Client())
                    json = await wc.DownloadStringTaskAsync($"https://api.github.com/repos/{Repo}/releases/latest");

                var tag = JsonField(json, "tag_name");
                if (tag == null || !Version.TryParse(tag.TrimStart('v', 'V'), out var v)) return null;
                v = Normalize(v);
                if (v <= Current) return null;

                var urls = Regex.Matches(json, "\"browser_download_url\"\\s*:\\s*\"([^\"]+)\"").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
                var exe = urls.FirstOrDefault(u => u.EndsWith("/" + ExeAsset, StringComparison.OrdinalIgnoreCase));
                var sha = urls.FirstOrDefault(u => u.EndsWith("/" + ShaAsset, StringComparison.OrdinalIgnoreCase));
                if (exe == null || sha == null) return null;   // never install something we can't verify

                return new Release { Version = v, Tag = tag, Notes = JsonField(json, "body") ?? "", ExeUrl = exe, ShaUrl = sha, Page = JsonField(json, "html_url") };
            }
            catch { return null; }
        }

        /// <summary>Downloads, verifies and swaps the exe, then starts the new version. The caller should exit right after.</summary>
        public static async Task InstallAsync(Release r)
        {
            var tmp = Path.Combine(Path.GetTempPath(), "Wel3aTweaker-" + r.Version + ".exe");
            string expected;
            using (var wc = Client())
            {
                expected = (await wc.DownloadStringTaskAsync(r.ShaUrl)).Trim().Split(' ', '\t', '\r', '\n')[0].ToLowerInvariant();
                await wc.DownloadFileTaskAsync(r.ExeUrl, tmp);
            }

            string actual;
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(tmp))
                actual = BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
            if (actual != expected)
            {
                try { File.Delete(tmp); } catch { }
                throw new InvalidOperationException(L.T("الملف اللي اتنزّل مش مطابق (SHA256). التحديث اتلغى.",
                                                        "The downloaded file failed the SHA256 check. Update cancelled."));
            }

            // A running exe can be renamed but not overwritten: move it aside, put the new one in its place.
            var current = Installer.CurrentExe;
            var old = current + ".old";
            if (File.Exists(old)) File.Delete(old);
            File.Move(current, old);
            try { File.Copy(tmp, current, true); }
            catch { File.Move(old, current); throw; }
            try { File.Delete(tmp); } catch { }

            if (Installer.RunningFromInstall) { try { Installer.WriteUninstallEntry(); } catch { } }
            Process.Start(new ProcessStartInfo(current) { UseShellExecute = true });
        }

        /// <summary>Removes the previous version left behind by an update.</summary>
        public static void CleanupOld()
        {
            try
            {
                var old = Installer.CurrentExe + ".old";
                if (File.Exists(old)) File.Delete(old);
            }
            catch { }
        }
    }
}
