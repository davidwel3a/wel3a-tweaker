using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Wel3aTweaker.Core
{
    /// <summary>
    /// Presses "Play" in Riot Client through its local API (the same call its own Play button makes).
    /// Riot disabled auto-launch server-side, so --launch-product alone only opens the game's page.
    /// The API listens on 127.0.0.1 only; port and password come from Riot Client's lockfile.
    /// </summary>
    public static class RiotClient
    {
        private static readonly string LockfilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Riot Games\Riot Client\Config\lockfile");

        static RiotClient()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        }

        private static bool TryReadLockfile(out int port, out string password)
        {
            port = 0; password = null;
            try
            {
                if (!File.Exists(LockfilePath)) return false;
                string raw;
                // Riot Client keeps the file open, so share it.
                using (var fs = new FileStream(LockfilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var sr = new StreamReader(fs))
                    raw = sr.ReadToEnd();
                var p = raw.Split(':');   // name:pid:port:password:protocol
                if (p.Length < 5 || !int.TryParse(p[2], out port)) return false;
                password = p[3];
                return true;
            }
            catch { return false; }
        }

        private static (int status, string body) Call(string method, string path, int port, string password, string body = null)
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create("https://127.0.0.1:" + port + path);
                req.Method = method;
                req.Timeout = 8000;
                // Riot Client uses a self-signed certificate; we only ever talk to 127.0.0.1.
                req.ServerCertificateValidationCallback = (s, cert, chain, errors) => true;
                req.Headers[HttpRequestHeader.Authorization] =
                    "Basic " + Convert.ToBase64String(Encoding.ASCII.GetBytes("riot:" + password));
                if (method != "GET")
                {
                    var bytes = Encoding.UTF8.GetBytes(body ?? "");
                    if (body != null) req.ContentType = "application/json";
                    req.ContentLength = bytes.Length;
                    if (bytes.Length > 0) using (var rs = req.GetRequestStream()) rs.Write(bytes, 0, bytes.Length);
                }
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream()))
                    return ((int)resp.StatusCode, sr.ReadToEnd());
            }
            catch (WebException ex) when (ex.Response is HttpWebResponse r)
            {
                using (r)
                using (var sr = new StreamReader(r.GetResponseStream()))
                    return ((int)r.StatusCode, sr.ReadToEnd());
            }
            catch { return (0, ""); }
        }

        /// <summary>
        /// Waits until Riot Client is up, the player is logged in and the game is up to date,
        /// then launches it. Skips the launch if the game is already running (the player pressed Play).
        /// </summary>
        public static async Task<bool> AutoPlay(string productId, string patchline, string gameProcess,
                                                Action<string> log, CancellationToken ct, int timeoutMinutes = 10)
        {
            bool GameRunning() => !string.IsNullOrEmpty(gameProcess) && Process.GetProcessesByName(gameProcess).Length > 0;

            log("• " + L.T("بنستنى Riot Client يجهز عشان ندوس Play...", "Waiting for Riot Client to be ready to press Play..."));
            var started = DateTime.Now;
            bool hinted = false;
            string eligibility = $"/product-launcher/v1/products/{productId}/patchlines/{patchline}/eligibility";
            string launch = $"/product-launcher/v1/products/{productId}/patchlines/{patchline}";

            while ((DateTime.Now - started).TotalMinutes < timeoutMinutes)
            {
                ct.ThrowIfCancellationRequested();
                if (GameRunning()) { log("✔ " + L.T("اللعبة فتحت", "The game started")); return true; }

                if (TryReadLockfile(out var port, out var pass))
                {
                    var e = Call("GET", eligibility, port, pass);
                    if (e.status == 200 && e.body.Trim() == "true")
                    {
                        // Small grace period in case the client launches it by itself.
                        await Task.Delay(3000, ct);
                        if (GameRunning()) { log("✔ " + L.T("اللعبة فتحت", "The game started")); return true; }

                        var r = Call("POST", launch, port, pass);
                        if (r.status == 400 || r.status == 415) r = Call("POST", launch, port, pass, "{}");
                        if (r.status >= 200 && r.status < 300)
                        {
                            log("✔ " + L.T("دوسنا Play في Riot Client", "Pressed Play in Riot Client"));
                            return true;
                        }
                        log("• " + L.T($"Riot Client رفض التشغيل دلوقتي (كود {r.status})، هنحاول تاني...",
                                       $"Riot Client refused to launch right now (code {r.status}), retrying..."));
                        await Task.Delay(5000, ct);
                        continue;
                    }
                }

                if (!hinted && (DateTime.Now - started).TotalSeconds > 20)
                {
                    log("• " + L.T("لو Riot Client طالب تسجيل دخول أو بيعمل تحديث، كمّل عادي — أول ما يخلص البوستر هيدوس Play لوحده.",
                                   "If Riot Client asks you to sign in or is updating, go ahead — the booster presses Play as soon as it's done."));
                    hinted = true;
                }
                await Task.Delay(2000, ct);
            }

            log("✖ " + L.T("معرفناش ندوس Play أوتوماتيك. اضغط Play في Riot Client بنفسك.",
                           "Couldn't press Play automatically. Press Play in Riot Client yourself."));
            return false;
        }
    }
}
