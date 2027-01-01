using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Radiofrog.Core;
using Radiofrog.Win;
namespace Radiofrog.Linux;

/// <summary>
/// Radiofrog-Engine für Linux: dieselbe Engine und dieselbe Bridge wie unter Windows. Die GTK-Oberfläche startet dieses
/// Programm und spricht über stdin/stdout (eine JSON-Nachricht je Zeile) – kein offener Netzwerkport.
/// </summary>
public static class Program
{
    static readonly object OutputLock = new();
    static readonly JsonSerializerSettings Js = new() { NullValueHandling = NullValueHandling.Ignore, Formatting = Formatting.None };
    public static void Emit(object message) => EmitRaw(message is JObject j ? j.ToString(Formatting.None) : JsonConvert.SerializeObject(message, Js));
    public static void EmitRaw(string json) { lock (OutputLock) { Console.Out.WriteLine(json); Console.Out.Flush(); } }

    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--version") { Console.WriteLine(typeof(Program).Assembly.GetName().Version.ToString(3)); return 0; }
        // .NET liefert für ~/.config und ~/.local/share einen LEEREN Pfad, solange es die Ordner nicht gibt –
        // dann würden Einstellungen relativ zum aktuellen Verzeichnis gespeichert. Daher zuerst anlegen.
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var (env, rel) in new[] { ("XDG_CONFIG_HOME", ".config"), ("XDG_DATA_HOME", ".local/share") })
        {
            var dir = Environment.GetEnvironmentVariable(env);
            if (string.IsNullOrEmpty(dir) || !Path.IsPathRooted(dir)) dir = Path.Combine(home, rel);
            Directory.CreateDirectory(dir);
        }
        if (string.IsNullOrEmpty(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData))) { Console.Error.WriteLine("Kein Konfigurationsordner."); return 2; }
        L.Bootstrap();
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        FileStream instance;
        try { instance = new FileStream(Path.Combine(Path.GetTempPath(), "radiofrog-" + Environment.UserName + ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException)
        {
            // zweiter Start: freundlich melden statt abstürzen
            Emit(new { type = "fatal", text = L.T("Radiofrog läuft bereits. Bitte das geöffnete Fenster verwenden.") });
            return 3;
        }
        using var _instance = instance;

        Emit(new { type = "started" });

        using var app = new LinuxApp();
        var cancel = new CancellationTokenSource();
        var ticker = Task.Run(async () =>
        {
            int n = 0;
            while (!cancel.IsCancellationRequested)
            {
                try { app.Tick(++n); } catch (Exception ex) { Emit(new { type = "notice", kind = "error", text = ex.Message }); }
                try { await Task.Delay(50, cancel.Token); } catch (OperationCanceledException) { break; }
            }
        });
        try
        {
            while (await Console.In.ReadLineAsync() is string line)
            {
                try
                {
                    if (line.Length > 4 * 1024 * 1024) throw new IOException(L.T("Nachricht zu groß."));
                    var j = JObject.Parse(line);
                    if ((string)j["type"] == "quit") break;
                    app.Handle(j);
                }
                catch (Exception ex) { Emit(new { type = "notice", kind = "error", text = ex.Message }); }
            }
        }
        finally { cancel.Cancel(); try { await ticker; } catch { } }
        return 0;
    }
}

public sealed class LinuxApp : IDisposable
{
    public readonly Engine Engine;
    readonly LinuxAudio _audio;
    readonly LinuxMidiInfo _midi = new();
    readonly Library _lib = new();
    readonly Bridge _bridge;
    readonly LautfmHistory _history;
    readonly FfmpegDecoders _dec = new();
    bool _ready;
    string _leds = "";
    readonly FrogmixSession _frogmix;

    public LinuxApp()
    {
        Directory.CreateDirectory(Settings.Dir);
        File.SetUnixFileMode(Settings.Dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        JsonFile.Problem += text => _bridge?.Post(new { type = "notice", kind = "error", text });
        Secrets.Install();
        var settings = Settings.Load();
        if (string.IsNullOrWhiteSpace(settings.Recorder.Folder) || !Path.IsPathRooted(settings.Recorder.Folder))
            settings.Recorder.Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic) is { Length: > 0 } m ? m : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Radiofrog Aufnahmen");
        if (settings.Midi.Map.Count == 0) settings.Midi.Map = ApcMini.DefaultMap(false);
        Engine = new Engine(48000, settings, _dec, new FfmpegEncoders());
        // Sendungs-Studio: MP3 direkt mit ffmpeg schreiben (vollständige Datei, kein Encoder-Nachlauf nötig)
        StudioExport.FileEncoder = (wav, mp3, kbps, ct) =>
        {
            using var proc = Processes.Start("ffmpeg", new[] { "-v", "error", "-y", "-i", wav, "-vn", "-codec:a", "libmp3lame", "-b:a", kbps + "k", "-f", "mp3", mp3 });
            while (!proc.WaitForExit(200)) if (ct.IsCancellationRequested) { Processes.Stop(proc); ct.ThrowIfCancellationRequested(); }
            if (proc.ExitCode != 0) throw new IOException(L.T("ffmpeg konnte die MP3 nicht schreiben."));
        };
        Engine.Invoke(() => { Engine.LoadState(); return 0; });
        _audio = new LinuxAudio(Engine);
        _audio.Start();
        _bridge = new Bridge(new LinuxHost(Program.Emit, () => Engine), Engine, new LinuxAudioInfo(_audio), _midi, _lib, new LinuxUpdater());
        _midi.ReconnectRequested = () => Program.Emit(new { type = "midi.reconnect" });
        var webRoot = System.IO.Path.Combine(AppContext.BaseDirectory, "web");
        _bridge.StartRemote(path => { var f = System.IO.Path.GetFullPath(System.IO.Path.Combine(webRoot, path)); return f.StartsWith(System.IO.Path.GetFullPath(webRoot).TrimEnd(System.IO.Path.DirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar, StringComparison.Ordinal) && File.Exists(f) ? File.ReadAllBytes(f) : null; });
        Engine.Notice += (kind, text) => _bridge.Post(new { type = "notice", kind, text });
        _lib.Updated += () => _bridge.Post(new { type = "library.updated", count = _lib.Count, status = _lib.Status });
        Task.Run(() => { _lib.LoadIndex(); _bridge.Post(new { type = "library.updated", count = _lib.Count, status = _lib.Status }); if (Engine.Settings.LibraryFolders.Count > 0) _lib.Rescan(Engine.Settings.LibraryFolders); });
        _frogmix = new FrogmixSession(Engine, _dec, Program.Emit, j => _bridge.Handle(j, null));
        _history = new LautfmHistory(Engine, Settings.Dir);
        _ = _history.Refresh();
    }

    public void Tick(int n)
    {
        if (_ready) _bridge.Tick();
        if (n % 2 == 0 && _midi.Connected && _midi.IsApc && Engine.Settings.Midi.Leds)
        {
            // APC-LEDs etwa 10× pro Sekunde; die Oberfläche schickt nur Änderungen an das Gerät
            Dictionary<int, int> leds;
            lock (Engine.Sync) leds = ApcFeedback.Compute(Engine, _midi.Mk2);
            var key = string.Join(",", leds.Select(kv => kv.Key + ":" + kv.Value));
            if (key != _leds) { _leds = key; Program.Emit(new { type = "midi.leds", leds = leds.Select(kv => new[] { kv.Key, kv.Value }) }); }
        }
        if (n % 20 == 0) { _ = _history.Refresh(); Engine.Post(() => Engine.UpdateRotationWarnings()); }
        if (n % 600 == 0) { Engine.Post(Engine.SaveState); _bridge.Post(new { type = "noop" }); SaveSettingsQuiet(); }
    }

    /// <summary>
    /// Virtuelles Kabel für Gäste (Discord, Teams, Zoom): ein eigenes Ausgabegerät „Radiofrog-Discord“. Was eine Anwendung dorthin spielt,
    /// kommt im Eingang „Aux / Gäste“ an – ohne Zusatzprogramm, nur PipeWire/PulseAudio.
    /// </summary>
    void DiscordCable()
    {
        const string sink = "radiofrog_discord";
        try
        {
            var sinks = Processes.Capture("pactl", "list", "short", "sinks");
            if (!sinks.Split('\n').Any(l => l.Split('\t').Skip(1).FirstOrDefault() == sink))
                Processes.Capture("pactl", "load-module", "module-null-sink", "sink_name=" + sink, "sink_properties=device.description=Radiofrog-Discord");
            lock (Engine.Sync)
            {
                var aux = Engine.Settings.Inputs[Engine.Settings.Inputs.Count - 1];
                aux.Enabled = true; aux.Loopback = true; aux.Device = sink + ".monitor"; aux.DeviceName = "Radiofrog-Discord"; aux.Name = "Discord / Gäste"; aux.Ducks = false; aux.Denoise = 2;
            }
            SaveSettingsQuiet();
            Engine.Post(() => { Engine.ApplySettings(); Engine.Changed(); });
            _audio.Start();
            Engine.Say("info", L.T("Discord-Kabel bereit. In Discord unter Sprache und Video als Ausgabegerät „Radiofrog-Discord“ wählen. Die Stimmen kommen dann im Eingang Aux / Gäste an."));
        }
        catch (Exception ex) { Engine.Say("warn", L.T("Discord-Kabel nicht möglich: ") + ex.Message); }
    }

    void SaveSettingsQuiet() { try { lock (Engine.Sync) Engine.Settings.Save(); } catch { } }

    public void Handle(JObject m)
    {
        var type = (string)m["type"];
        switch (type)
        {
            case "ready": _ready = true; break;
            // MIDI kommt aus der GTK-Oberfläche (mido)
            case "midi.status":
                _midi.Connected = m.Value<bool>("connected"); _midi.Status = (string)m["status"] ?? "";
                _midi.IsApc = m.Value<bool?>("apc") ?? false; _midi.Mk2 = m.Value<bool?>("mk2") ?? false;
                _midi.Inputs = m["inputs"]?.ToObject<List<string>>() ?? new(); _midi.Outputs = m["outputs"]?.ToObject<List<string>>() ?? new();
                _leds = "";
                return;
            case "midi.raw":
            {
                int st = (int)m["status"], d1 = (int)m["data1"], d2 = (int)m["data2"];
                if (st >= 0xF0) return; // Clock/Active Sensing
                _bridge.Post(new { type = "midi.activity", desc = MidiRouter.Describe(st, d1, d2) });
                var learn = _midi.Learn;
                if (learn != null)
                {
                    if ((st & 0xF0) == 0x80 || ((st & 0xF0) == 0x90 && d2 == 0)) return; // Loslassen nicht lernen
                    _midi.Learn = null; learn(st, d1, d2); return;
                }
                if (_midi.IsApc && Engine.MidiIntercept(st, d1, d2, _midi.Mk2)) return; // APC-Farbmodus
                foreach (var c in MidiRouter.Resolve(Engine.Settings.Midi.Map, st, d1, d2).ToList()) Engine.Execute(c);
                return;
            }
        }
        if (type == "audio.cable") { Task.Run(DiscordCable); return; }
        if (type != null && type.StartsWith("production.")) { _frogmix.Handle(m); return; }
        _bridge.Handle(m, null);
    }

    public void Dispose()
    {
        _frogmix.Dispose();
        _history.Dispose();
        try { Engine.Invoke(() => { Engine.SaveState(); return 0; }); } catch { }
        SaveSettingsQuiet();
        _audio.Dispose(); Engine.Dispose();
    }
}

/// <summary>Stream- und laut.fm-Passwörter in settings.json verschlüsseln (an Gerät und Benutzer gebunden, wie unter Windows mit DPAPI).</summary>
static class Secrets
{
    static byte[] Key => System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Support.Device + "|" + Environment.UserName + "|radiofrog-settings"));
    public static void Install()
    {
        Settings.ProtectSecret = s =>
        {
            var plain = System.Text.Encoding.UTF8.GetBytes(s); var b = new byte[plain.Length + 28];
            System.Security.Cryptography.RandomNumberGenerator.Fill(b.AsSpan(0, 12));
            using (var aes = new System.Security.Cryptography.AesGcm(Key, 16)) aes.Encrypt(b.AsSpan(0, 12), plain, b.AsSpan(28), b.AsSpan(12, 16));
            return Convert.ToBase64String(b);
        };
        Settings.UnprotectSecret = s =>
        {
            var b = Convert.FromBase64String(s); var plain = new byte[b.Length - 28];
            using (var aes = new System.Security.Cryptography.AesGcm(Key, 16)) aes.Decrypt(b.AsSpan(0, 12), b.AsSpan(28), b.AsSpan(12, 16), plain);
            return System.Text.Encoding.UTF8.GetString(plain);
        };
    }
}
