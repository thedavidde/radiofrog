using System;
using Radiofrog.Core;

partial class T
{
    static void UpdateRegressions()
    {
        var sha = new string('a', 64);
        string Json(string url, string digest) => "{\"tag_name\":\"v1.9.10\",\"name\":\"Radiofrog 1.9.10\",\"published_at\":\"2027-01-02T10:00:00Z\",\"assets\":[{\"name\":\"Radiofrog.exe\",\"browser_download_url\":\"" + url + "\",\"digest\":\"" + digest + "\"}]}";
        var good = "https://github.com/thedavidde/radiofrog/releases/download/v1.9.10/Radiofrog.exe";
        var r = GitHubUpdate.Parse(Json(good, "sha256:" + sha), "Radiofrog.exe");
        Check(r.Version == "1.9.10" && r.Date == "2027-01-02" && r.File != null && r.File.Sha256 == sha, "Update: Release von GitHub wird gelesen");
        Check(GitHubUpdate.Parse(Json("https://example.org/Radiofrog.exe", "sha256:" + sha), "Radiofrog.exe").File == null, "Update: fremde Adresse wird abgelehnt");
        Check(GitHubUpdate.Parse(Json(good, ""), "Radiofrog.exe").File == null, "Update: ohne Prüfsumme keine Installation");
        Check(GitHubUpdate.IsNewer("1.9.10", new Version(1, 9, 9, 0)) && !GitHubUpdate.IsNewer("1.9.9", new Version(1, 9, 9, 0)) && !GitHubUpdate.IsNewer("debug", new Version(1, 9, 9, 0)), "Update: nur neuere Versionen");
    }
}
