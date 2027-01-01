using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Radiofrog.Core
{
    /// <summary>
    /// Updates aus den öffentlichen GitHub-Releases, ohne Anmeldung. Installiert wird nur eine Datei aus diesem
    /// Repository, deren SHA-256 zu der Prüfsumme passt, die GitHub für die Datei nennt.
    /// </summary>
    public static class GitHubUpdate
    {
        public const string Repository = "thedavidde/radiofrog";
        public const string Website = "https://github.com/" + Repository;
        const string Api = "https://api.github.com/repos/" + Repository + "/releases/latest";
        const string DownloadPrefix = Website + "/releases/download/";
        static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };

        public sealed class Asset { public string Name, Url, Sha256; }
        public sealed class Release { public string Version, Date, Notes; public Asset File; }

        /// <summary>Antwort von GitHub lesen. File ist null, wenn es keine passende, prüfbare Datei gibt.</summary>
        public static Release Parse(string json, string fileName)
        {
            var j = JObject.Parse(json);
            var release = new Release
            {
                Version = ((string)j["tag_name"] ?? "").TrimStart('v'),
                Date = j["published_at"]?.Type == JTokenType.Date ? ((DateTime)j["published_at"]).ToString("yyyy-MM-dd") : "",
                Notes = (string)j["name"] ?? "",
            };
            var a = (j["assets"] as JArray)?.OfType<JObject>().FirstOrDefault(x => (string)x["name"] == fileName);
            var url = (string)a?["browser_download_url"] ?? "";
            var digest = (string)a?["digest"] ?? "";
            if (url.StartsWith(DownloadPrefix, StringComparison.Ordinal) && digest.StartsWith("sha256:", StringComparison.Ordinal) && digest.Length == 71)
                release.File = new Asset { Name = fileName, Url = url, Sha256 = digest.Substring(7).ToLowerInvariant() };
            return release;
        }

        public static bool IsNewer(string offered, Version current) =>
            System.Version.TryParse(offered, out var v) && v > new Version(current.Major, current.Minor, Math.Max(current.Build, 0));

        static HttpRequestMessage Request(string url)
        {
            var r = new HttpRequestMessage(HttpMethod.Get, url);
            r.Headers.UserAgent.ParseAdd("Radiofrog-Updater"); // GitHub verlangt eine Kennung
            return r;
        }

        public static async Task<Release> LatestAsync(string fileName)
        {
            using (var res = await Http.SendAsync(Request(Api)).ConfigureAwait(false))
            {
                if (!res.IsSuccessStatusCode) throw new InvalidOperationException("HTTP " + (int)res.StatusCode);
                return Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false), fileName);
            }
        }

        /// <summary>Für die Oberfläche: { type = "update.info", ok, latest, file, error }.</summary>
        public static async Task<object> CheckAsync(string fileName)
        {
            try
            {
                var r = await LatestAsync(fileName).ConfigureAwait(false);
                return new { type = "update.info", ok = true, latest = new { version = r.Version, date = r.Date, title = r.Notes }, file = r.File == null ? null : r.File.Name };
            }
            catch (Exception ex) { return new { type = "update.info", ok = false, error = ex.Message }; }
        }

        /// <summary>Lädt die Datei und prüft die Prüfsumme. Wirft bei Fehlern; eine falsche Datei wird gelöscht.</summary>
        public static async Task DownloadAsync(Asset asset, string target, Action<long, long> progress)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            using (var res = await Http.SendAsync(Request(asset.Url), HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
            {
                if (!res.IsSuccessStatusCode) throw new InvalidOperationException("HTTP " + (int)res.StatusCode);
                var total = res.Content.Headers.ContentLength ?? 0;
                using (var src = await res.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (var dst = File.Create(target))
                {
                    var buf = new byte[81920]; long done = 0; int n; var last = DateTime.MinValue;
                    while ((n = await src.ReadAsync(buf, 0, buf.Length).ConfigureAwait(false)) > 0)
                    {
                        await dst.WriteAsync(buf, 0, n).ConfigureAwait(false); done += n;
                        if ((DateTime.UtcNow - last).TotalMilliseconds > 150) { progress(done, total); last = DateTime.UtcNow; }
                    }
                    progress(done, total);
                }
            }
            if (!Matches(target, asset.Sha256)) { File.Delete(target); throw new InvalidDataException(L.T("Prüfsumme stimmt nicht – Download beschädigt, bitte erneut versuchen.")); }
        }

        public static bool Matches(string path, string sha256)
        {
            using (var s = File.OpenRead(path))
            using (var h = SHA256.Create())
                return BitConverter.ToString(h.ComputeHash(s)).Replace("-", "").ToLowerInvariant() == sha256;
        }
    }
}
