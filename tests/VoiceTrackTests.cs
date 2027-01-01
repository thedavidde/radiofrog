using System;
using System.IO;
using System.Linq;
using Radiofrog.Core;
static partial class T
{
    sealed class BusyVoiceTap : IAudioTap { public void Write(float[] samples, int count) { } }
    static void VoiceTrackRegressions()
    {
        Console.WriteLine("Moderation direkt in die Playlist aufnehmen");
        using var e = new Engine(48000, new Settings { AutoAnalyze = false, Normalize = false, Agc = false }, new WavDecoders(), new PcmEncoders(), false);
        e.Log.WriteFiles = false;
        e.ExecuteNow("VOICETRACK RECORD");
        Check(!e.VoiceRecording && e.Playlist.Count == 0, "Ohne Mikrofon keine Aufnahme oder Playliständerung");
        var input = e.Inputs[0]; input.Attach(48000, 2);
        var busy = new BusyVoiceTap(); input.RecordTap = busy;
        e.VoiceRecordToggle();
        Check(!e.VoiceRecording && ReferenceEquals(input.RecordTap, busy), "Bestehende Studioaufnahme bleibt geschützt");
        input.RecordTap = null;
        string previous = null;
        for (int run = 0; run < 2; run++)
        {
            e.ExecuteNow("VOICETRACK RECORD");
            Check(e.VoiceRecording && input.RecordTap != null && !input.On, "Aufnahme startet ohne das Mikrofon auf Sendung zu schalten");
            var samples = Enumerable.Repeat(.15f, 48000).ToArray(); input.RecordTap.Write(samples, samples.Length);
            e.ExecuteNow("VOICETRACK RECORD");
            var item = e.Playlist[0];
            Check(!e.VoiceRecording && input.RecordTap == null, "Beenden entfernt den Mikrofontap");
            Check(item.Track.Type == "voice" && item.Track.Duration >= .49 && File.Exists(item.Track.Path), "WAV wird als Moderation mit Dauer in die Playlist eingefügt");
            Check(previous == null || previous != item.Track.Path, "Mehrere Aufnahmen überschreiben keine Datei");
            using (var reader = new NAudio.Wave.WaveFileReader(item.Track.Path)) Check(reader.Length > 0, "Gespeicherte Aufnahme hat einen gültigen WAV-Header");
            previous = item.Track.Path; e.Playlist.Clear(); File.Delete(previous);
        }
        var a = new PlaylistItem { Track = new TrackInfo { Path = Tone("voice-plan", 48000, 2, 0, 2, 0, 0), Duration = 2 }, State = ItemState.Playing };
        var b = new PlaylistItem { Track = a.Track.Clone(), State = ItemState.Loaded };
        var c = new PlaylistItem { Track = a.Track.Clone(), State = ItemState.Pending };
        e.Playlist.AddRange(new[] { a, b, c });
        e.VoiceRecordToggle();
        var tap = input.RecordTap;
        var studio = new StudioSession(e, new WavDecoders(), _ => { });
        studio.Handle(new Newtonsoft.Json.Linq.JObject { ["op"] = "record" });
        Check(ReferenceEquals(input.RecordTap, tap) && e.VoiceRecording, "Studio übernimmt keine laufende Direktaufnahme");
        tap.Write(Enumerable.Repeat(.1f, 48000).ToArray(), 48000);
        e.VoiceRecordToggle();
        var recorded = e.Playlist.Single(i => i.Track.Type == "voice");
        Check(e.Playlist.IndexOf(recorded) == 2 && e.Playlist.IndexOf(c) == 3, "Moderation steht hinter laufendem und geladenem Titel vor der offenen Planung");
        File.Delete(recorded.Track.Path); e.Playlist.Clear();
        e.VoiceRecordToggle(); e.VoiceRecordToggle();
        Check(e.Playlist.Count == 0 && input.RecordTap == null, "Zu kurze Aufnahme fügt keinen leeren Titel ein");
    }
}
