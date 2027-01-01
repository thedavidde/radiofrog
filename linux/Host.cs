using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Radiofrog.Core;
using Radiofrog.Win;

namespace Radiofrog.Linux;

/// <summary>Linux-Seite der gemeinsamen Bridge. Dialoge, Sprache und Fenster erledigt die GTK-Oberfläche (über Nachrichten).</summary>
public sealed class LinuxHost : IBridgeHost
{
    readonly Action<object> _emit;
    readonly Func<Engine> _engine;
    public LinuxHost(Action<object> emit, Func<Engine> engine) { _emit = emit; _engine = engine; }
    public void PostJson(string json) => Program.EmitRaw(json);
    public void SaveSettings()
    {
        var e = _engine();
        try { lock (e.Sync) e.Settings.Save(); if (File.Exists(Settings.FilePath)) File.SetUnixFileMode(Settings.FilePath, UnixFileMode.UserRead | UnixFileMode.UserWrite); }
        catch (Exception ex) { _emit(new { type = "notice", kind = "error", text = L.T("Einstellungen konnten nicht gespeichert werden: ") + ex.Message }); }
    }
    public void ApplyThemePref(string mode) => _emit(new { type = "theme", mode });
    public void Close() => _emit(new { type = "app.quit" });
    public void ForceClose() => _emit(new { type = "app.restart" });
    // Die GTK-Oberfläche wählt Dateien selbst und schickt den Pfad mit – hier gibt es keinen eigenen Dialog.
    public string[] OpenFiles(string title, string[] filters, bool multi) => null;
    public string SaveFile(string title, string filter, string name) => null;
    public string PickFolder(string title) => null;
    public void OpenFolder(string path) => Open(path);
    public void OpenUrl(string url) { if (url != null && (url.StartsWith("https://") || url.StartsWith("http://"))) Open(url); }
    static void Open(string what) { try { Processes.Start("xdg-open", new[] { what }); } catch { } }
    public void SayStatus(string text, bool urgent) => _emit(new { type = "say", text, urgent });
    public List<string> ExpandFiles(IEnumerable<string> paths)
    {
        var res = new List<string>();
        foreach (var p in paths ?? Enumerable.Empty<string>())
        {
            if (Directory.Exists(p))
            {
                try { res.AddRange(Directory.EnumerateFiles(p, "*.*", SearchOption.AllDirectories).Where(TrackInfo.IsAudioFile).OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase)); } catch { }
            }
            else if (TrackInfo.IsAudioFile(p) || p.EndsWith(".m3u", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase)) res.Add(p);
        }
        return res;
    }
    public IDecoderFactory Decoders { get; } = new FfmpegDecoders();
}

/// <summary>PulseAudio/PipeWire-Geräte für die Systemsteuerung (gleiches Format wie Windows: Id, Name, IsDefault).</summary>
public sealed class LinuxAudioInfo : IAudioHostInfo
{
    readonly LinuxAudio _a;
    public LinuxAudioInfo(LinuxAudio a) { _a = a; }
    public string OutputStatus => _a.Status;
    public string CueStatus => "";
    public string MonitorStatus => "";
    public bool UsingClock => false;
    public void Start() => _a.Start();
    public object Outputs() => List("sinks", "get-default-sink");
    public object Captures() => List("sources", "get-default-source");
    static object List(string kind, string defCmd)
    {
        string def = "";
        try { def = Processes.Capture("pactl", defCmd).Trim(); } catch { }
        try
        {
            // Klartext-Namen (Description) aus pactl -f json, sonst die technischen Namen
            var json = JArray.Parse(Processes.Capture("pactl", "-f", "json", "list", kind));
            return json.Select(x => new { Id = (string)x["name"], Name = (string)x["description"] ?? (string)x["name"], IsDefault = (string)x["name"] == def }).ToList();
        }
        catch
        {
            try
            {
                return Processes.Capture("pactl", "list", "short", kind).Split('\n', StringSplitOptions.RemoveEmptyEntries)
                    .Select(l => l.Split('\t')).Where(x => x.Length > 1).Select(x => new { Id = x[1], Name = x[1], IsDefault = x[1] == def }).ToList();
            }
            catch { return new object[0]; }
        }
    }
}

/// <summary>MIDI läuft in der GTK-Oberfläche (mido); sie meldet Status und Nachrichten hierher.</summary>
public sealed class LinuxMidiInfo : IMidiHostInfo
{
    public bool Connected { get; set; }
    public bool IsApc, Mk2;
    public string Status { get; set; } = L.T("kein Gerät");
    public List<string> Inputs = new(), Outputs = new();
    public Action ReconnectRequested;
    public void Connect() => ReconnectRequested?.Invoke();
    public Action<int, int, int> Learn { get; set; }
    public List<string> InputDevices() => Inputs.ToList();
    public List<string> OutputDevices() => Outputs.ToList();
}

/// <summary>Updates für Linux: neues .deb aus den GitHub-Releases laden, prüfen und mit pkexec/apt installieren.</summary>
public sealed class LinuxUpdater : IUpdaterHost
{
    const string FileName = "Radiofrog-Linux-amd64.deb";
    public Task<object> CheckAsync() => GitHubUpdate.CheckAsync(FileName);
    public async Task<string> InstallAsync(Action<long, long> progress)
    {
        var release = await GitHubUpdate.LatestAsync(FileName);
        if (release.File == null) return L.T("Für Linux gibt es noch kein Update.");
        if (!GitHubUpdate.IsNewer(release.Version, typeof(LinuxUpdater).Assembly.GetName().Version))
            return L.T("Das angebotene Update ist nicht neuer als die installierte Version.");
        var tmp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "radiofrog", "update", release.File.Name);
        await GitHubUpdate.DownloadAsync(release.File, tmp, progress);
        // Installation mit Administratorrechten: pkexec fragt grafisch nach dem Passwort
        try
        {
            using var p = Processes.Start("pkexec", new[] { "apt-get", "install", "-y", "--reinstall", tmp });
            await p.WaitForExitAsync();
            if (p.ExitCode != 0) return L.T("Installation abgebrochen oder fehlgeschlagen. Die Datei liegt hier: ") + tmp;
        }
        catch (Exception ex) { return L.T("Installation nicht möglich (") + ex.Message + L.T("). Die Datei liegt hier: ") + tmp; }
        try { System.IO.File.Delete(tmp); } catch { }
        return null;
    }
}
