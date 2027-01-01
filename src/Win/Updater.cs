using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Radiofrog.Core;

namespace Radiofrog.Win
{
    /// <summary>Update aus den GitHub-Releases. Austausch: laufende Exe → *.old umbenennen, neue an ihren Platz, neu starten.</summary>
    public static class Updater
    {
        static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Radiolist", "update");
        public static string Arch => RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";
        public static string FileName => Arch == "arm64" ? "Radiofrog-ARM64.exe" : "Radiofrog.exe";

        /// <summary>Beim Start: Rest eines früheren Updates entfernen.</summary>
        public static void Cleanup()
        {
            try { var old = Process.GetCurrentProcess().MainModule.FileName + ".old"; if (File.Exists(old)) File.Delete(old); }
            catch { }
            UpdateInstalledVersion();
        }

        /// <summary>Mit dem Installer installiert? Dann die Versionsnummer unter „Installierte Apps“ nachziehen.</summary>
        static void UpdateInstalledVersion()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\Radiolist", true))
                {
                    if (k == null) return;
                    var loc = (k.GetValue("InstallLocation") as string ?? "").TrimEnd('\\');
                    var exeDir = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName).TrimEnd('\\');
                    if (!string.Equals(loc, exeDir, StringComparison.OrdinalIgnoreCase)) return;
                    var v = typeof(Updater).Assembly.GetName().Version.ToString(3);
                    if (!Equals(k.GetValue("DisplayVersion"), v)) k.SetValue("DisplayVersion", v);
                }
            }
            catch { }
        }

        /// <summary>Lädt, prüft und tauscht die Exe. null bei Erfolg (Neustart folgt), sonst der Fehler.</summary>
        public static async Task<string> InstallAsync(Action<long, long> progress)
        {
            var release = await GitHubUpdate.LatestAsync(FileName);
            if (release.File == null) return L.T("Für dieses Gerät gibt es keine passende Datei.");
            if (!GitHubUpdate.IsNewer(release.Version, typeof(Updater).Assembly.GetName().Version))
                return L.T("Das angebotene Update ist nicht neuer als die installierte Version.");
            var tmp = Path.Combine(Dir, release.File.Name);
            await GitHubUpdate.DownloadAsync(release.File, tmp, progress);
            var exe = Process.GetCurrentProcess().MainModule.FileName;
            var old = exe + ".old";
            try
            {
                if (File.Exists(old)) File.Delete(old);
                File.Move(exe, old);
                try { File.Copy(tmp, exe); }
                catch { try { if (File.Exists(exe)) File.Delete(exe); } catch { } throw; }
                File.Delete(tmp);
            }
            catch (Exception ex)
            {
                // z. B. ohne Schreibrechte: alte Datei zurücklegen, neue im Explorer zeigen
                try { if (!File.Exists(exe) && File.Exists(old)) File.Move(old, exe); } catch { }
                Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + tmp + "\"") { UseShellExecute = true });
                return L.T("Die Exe konnte nicht ersetzt werden (") + ex.Message + L.T("). Die neue Version liegt im geöffneten Ordner – einfach über die alte kopieren.");
            }
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            return null;
        }
    }
}
