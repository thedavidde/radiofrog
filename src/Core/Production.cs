using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using NAudio.Wave;
using Newtonsoft.Json;

namespace Radiofrog.Core
{
    public sealed class ProductionClip
    {
        public string Id = Guid.NewGuid().ToString("N");
        public string PlaylistId;
        public TrackInfo Track = new TrackInfo();
        public double Start, FadeIn, FadeOut;
        [JsonIgnore] public double Length => Track.PlayLength;
        [JsonIgnore] public double End => Start + Length;
        [JsonIgnore] public string Kind => Track.Type=="music"?global::Radiofrog.Core.L.T("Musik"):Track.Type=="voice"?"Voicetrack":Track.Type=="jingle"?"Jingle":Track.Type=="ad"?global::Radiofrog.Core.L.T("Werbung"):Track.Type=="news"?global::Radiofrog.Core.L.T("Nachrichten"):global::Radiofrog.Core.L.T("Sonstiges");
        [JsonIgnore] public string Label=>Track.Display;
        [JsonIgnore] public string Timing=>TimeSpan.FromSeconds(Math.Max(0,Start)).ToString(@"hh\:mm\:ss")+" · "+Kind+" · "+TimeSpan.FromSeconds(Math.Max(0,Length)).ToString(@"mm\:ss");
        [JsonIgnore] public string Description => TimeSpan.FromSeconds(Math.Max(0,Start)).ToString(@"hh\:mm\:ss\.fff")+" · "+Track.Display+" · "+Kind+global::Radiofrog.Core.L.T(" · Länge ")+TimeSpan.FromSeconds(Math.Max(0,Length)).ToString(@"hh\:mm\:ss\.fff")+" · Pegel "+Track.GainDb.ToString("0.0")+" dB";
        public override string ToString()=>Description;
    }
    public sealed class ProductionProject
    {
        public int FormatVersion=1;
        public string Title="Meine Sendung";
        public double MasterDb=-6;
        public bool DuckVoice=true;
        public List<ProductionClip> Clips=new List<ProductionClip>();
        [JsonIgnore] public double Duration=>Clips.Count==0?0:Clips.Max(c=>c.End);
        static bool Finite(double x)=>!double.IsNaN(x)&&!double.IsInfinity(x);
        public void Validate()
        {
            if(FormatVersion!=1)throw new InvalidDataException("Unbekannte Projektversion.");
            if(Clips==null||Clips.Count<1||Clips.Count>500)throw new InvalidDataException(global::Radiofrog.Core.L.T("Eine Produktion braucht 1 bis 500 Elemente."));
            if(!Finite(MasterDb)||MasterDb< -30||MasterDb>12)throw new InvalidDataException(global::Radiofrog.Core.L.T("Master-Pegel muss zwischen -30 und +12 dB liegen."));
            foreach(var c in Clips) {
                var t=c?.Track;
                if(t==null||string.IsNullOrWhiteSpace(t.Path)||!Path.IsPathRooted(t.Path))throw new InvalidDataException(global::Radiofrog.Core.L.T("Ein Element hat keinen vollständigen Dateipfad."));
                if(!Finite(c.Start)||c.Start<0||!Finite(t.Duration)||t.Duration<=0||!Finite(t.CueIn)||!Finite(t.CueOut)||t.CueIn<0||t.CueIn>=t.EffectiveCueOut||t.CueOut>t.Duration+0.01)throw new InvalidDataException(global::Radiofrog.Core.L.T("Ungültige Start-/Cue-Zeit: ")+t.Display);
                if(!Finite(t.Intro)||(t.Intro>=0&&(t.Intro<t.CueIn||t.Intro>t.EffectiveCueOut))||Array.IndexOf(new[]{"music","voice","jingle","ad","news","other"},t.Type)<0)throw new InvalidDataException(global::Radiofrog.Core.L.T("Ungültige Ramp oder Elementart: ")+t.Display);
                if(!Finite(c.FadeIn)||!Finite(c.FadeOut)||c.FadeIn<0||c.FadeOut<0||c.FadeIn>c.Length||c.FadeOut>c.Length||!Finite(t.GainDb)||t.GainDb< -60||t.GainDb>24)throw new InvalidDataException(global::Radiofrog.Core.L.T("Ungültige Blende oder Lautstärke: ")+t.Display);
            }
            if(Clips.Select(c=>c.Id).Distinct().Count()!=Clips.Count)throw new InvalidDataException(global::Radiofrog.Core.L.T("Doppelte Elementkennung im Projekt."));
            if(Duration>6*3600)throw new InvalidDataException(global::Radiofrog.Core.L.T("Eine Produktion darf höchstens sechs Stunden lang sein."));
            int active=0;
            foreach(var e in Clips.SelectMany(c=>new[]{new{At=c.Start,Delta=1},new{At=c.End,Delta=-1}}).OrderBy(x=>x.At).ThenBy(x=>x.Delta)) {
                active+=e.Delta;if(active>16)throw new InvalidDataException(global::Radiofrog.Core.L.T("Höchstens 16 Elemente dürfen gleichzeitig spielen."));
            }
        }
        public void Arrange(double overlap)
        {
            if(!Finite(overlap)||overlap<0||overlap>30)throw new ArgumentException(global::Radiofrog.Core.L.T("Übergang zwischen 0 und 30 Sekunden wählen."));
            double at=0;
            for(int i=0;i<Clips.Count;i++) {
                var c=Clips[i];c.Start=at;
                double cross=i+1<Clips.Count?Math.Min(overlap,Math.Min(c.Length/2,Clips[i+1].Length/2)):0;
                c.FadeOut=cross;c.FadeIn=i==0?0:Math.Min(overlap,Math.Min(Clips[i-1].Length/2,c.Length/2));
                at=c.End-cross;
            }
        }
        public static ProductionProject FromTracks(IEnumerable<TrackInfo> tracks)
        {
            var p=new ProductionProject();double at=0;
            foreach(var track in tracks) {
                var t=track.Clone();
                var c=new ProductionClip{Track=t,Start=at,FadeOut=t.FadeOut>=t.CueIn&&t.FadeOut<t.EffectiveCueOut?t.EffectiveCueOut-t.FadeOut:0};p.Clips.Add(c);at+=t.AirLength;
            }
            return p;
        }
        public ProductionProject Snapshot()=>JsonConvert.DeserializeObject<ProductionProject>(JsonConvert.SerializeObject(this));
        public static ProductionProject Load(string path)
        {
            if(new FileInfo(path).Length>4*1024*1024)throw new InvalidDataException(global::Radiofrog.Core.L.T("Projektdatei ist zu groß (maximal 4 MiB)."));
            var p=JsonConvert.DeserializeObject<ProductionProject>(File.ReadAllText(path),new JsonSerializerSettings{MaxDepth=20});
            if(p==null)throw new InvalidDataException("Leere Projektdatei.");p.Validate();return p;
        }
        public void Save(string path)
        {
            Validate();var text=JsonConvert.SerializeObject(this,Formatting.Indented);if(System.Text.Encoding.UTF8.GetByteCount(text)>4*1024*1024)throw new InvalidDataException(global::Radiofrog.Core.L.T("Projektdatei ist zu groß."));
            AtomicFile(path,temp=>File.WriteAllText(temp,text));
        }
        public static void AtomicFile(string path,Action<string> write)
        {
            var temp=path+"."+Guid.NewGuid().ToString("N")+".partial";
            try {write(temp);if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);}
            finally {if(File.Exists(temp))File.Delete(temp);}
        }
    }
    public sealed class ProductionRenderResult {public double Seconds,PeakReductionDb;public long Bytes;}
    /// <summary>Offline stereo mix: bounded blocks and at most 16 decoders; no live engine or output taps.</summary>
    public static class ProductionRenderer
    {
        sealed class Reader:IDisposable {public Source Source;public long NextFrame;public bool Eof;public void Dispose()=>Source.Dispose();}
        public static ProductionRenderResult Render(ProductionProject project,IDecoderFactory decoders,string path,CancellationToken cancel,Action<double> progress=null,double from=0,double length=-1,int rate=48000)
        {
            var p=project.Snapshot();p.Validate();
            if(rate!=44100&&rate!=48000)throw new ArgumentException(global::Radiofrog.Core.L.T("Samplerate muss 44100 oder 48000 sein."));
            if(double.IsNaN(from)||double.IsInfinity(from)||from<0||from>=p.Duration||double.IsNaN(length)||double.IsInfinity(length)||length==0||length< -1)throw new ArgumentException(global::Radiofrog.Core.L.T("Ungültiger Vorhörbereich."));
            var output=Path.GetFullPath(path);
            if(p.Clips.Any(c=>string.Equals(Path.GetFullPath(c.Track.Path),output,StringComparison.OrdinalIgnoreCase)))throw new IOException(global::Radiofrog.Core.L.T("Die Ausgabe darf keine Quelldatei überschreiben."));
            double duration=Math.Min(p.Duration-from,length<0?p.Duration:length);
            long first=(long)Math.Round(from*rate),frames=(long)Math.Round(duration*rate);
            long estimated=44+frames*4;
            if(estimated>uint.MaxValue-64)throw new IOException(global::Radiofrog.Core.L.T("Ausgabe überschreitet das WAV-Größenlimit."));
            var root=Path.GetPathRoot(output);var drive=new DriveInfo(root);
            if(drive.IsReady&&drive.AvailableFreeSpace<estimated+32*1024*1024)throw new IOException(global::Radiofrog.Core.L.T("Zu wenig Platz für den Frogmix; mindestens Dateigröße plus 32 MiB erforderlich."));
            var readers=new Dictionary<ProductionClip,Reader>();var mix=new float[8192];var input=new float[8192];var pcm=new byte[16384];
            var voices=p.Clips.Where(c=>c.Track.Type=="voice").ToList();
            var limiter=new Limiter();double reduction=0;float master=Gain.FromDb(p.MasterDb);
            try {
                ProductionProject.AtomicFile(output,temp=>{
                    using(var writer=new WaveFileWriter(temp,new WaveFormat(rate,16,2))) {
                        for(long done=0;done<frames;) {
                            cancel.ThrowIfCancellationRequested();int n=(int)Math.Min(4096,frames-done);Array.Clear(mix,0,n*2);long begin=first+done,end=begin+n;
                            foreach(var c in p.Clips) {
                                long start=(long)Math.Round(c.Start*rate),stop=start+(long)Math.Round(c.Length*rate);
                                if(stop<=begin||start>=end)continue;
                                long lo=Math.Max(begin,start),hi=Math.Min(end,stop);int count=(int)(hi-lo)*2;
                                if(!readers.TryGetValue(c,out var reader)) {
                                    var source=new Source(decoders.Open(c.Track.Path),rate);
                                    try {if(c.Track.EffectiveCueOut>source.Duration+0.1)throw new IOException(global::Radiofrog.Core.L.T("Quelldatei ist kürzer als geplant: ")+c.Track.Display);source.Seek(c.Track.CueIn+(lo-start)/(double)rate);}
                                    catch {source.Dispose();throw;}
                                    reader=new Reader{Source=source,NextFrame=lo};readers[c]=reader;
                                }
                                int got=0;
                                while(got<count&&!reader.Eof) {cancel.ThrowIfCancellationRequested();int take=reader.Source.Samples.Read(input,got,count-got);if(take==0)reader.Eof=true;else got+=take;}
                                if(got<count-128)throw new IOException("Audiodatei endet unerwartet: "+c.Track.Display);
                                if(got<count)Array.Clear(input,got,count-got);
                                float gain=Gain.FromDb(c.Track.GainDb)*master;
                                int offset=(int)(lo-begin)*2;
                                for(int j=0;j<count;j+=2) {
                                    double local=(lo-start+j/2)/(double)rate;
                                    double fade=1;if(c.FadeIn>0)fade=Math.Min(fade,local/c.FadeIn);if(c.FadeOut>0)fade=Math.Min(fade,(c.Length-local)/c.FadeOut);
                                    double duck=1;
                                    if(p.DuckVoice&&c.Track.Type=="music")foreach(var voice in voices){double at=(lo+j/2)/(double)rate;double amount=at<voice.Start?Math.Max(0,1-(voice.Start-at)/.2):at<=voice.End?1:Math.Max(0,1-(at-voice.End)/.5);duck=Math.Min(duck,1-amount*(1-Gain.FromDb(-12)));}
                                    float g=gain*(float)(Math.Max(0,fade)*duck);mix[offset+j]+=input[j]*g;mix[offset+j+1]+=input[j+1]*g;
                                }
                                if(stop<=end){reader.Dispose();readers.Remove(c);}
                            }
                            limiter.Process(mix,0,n*2,rate);reduction=Math.Max(reduction,-Gain.ToDb(limiter.Reduction));
                            for(int j=0;j<n*2;j++){if(float.IsNaN(mix[j])||float.IsInfinity(mix[j]))throw new IOException(global::Radiofrog.Core.L.T("Ungültige Audiodaten in der Quelle."));short sample=(short)Math.Round(Math.Max(-1,Math.Min(1,mix[j]))*32767);pcm[j*2]=(byte)sample;pcm[j*2+1]=(byte)(sample>>8);}
                            writer.Write(pcm,0,n*4);done+=n;
                            foreach(var c in readers.Keys.Where(c=>Math.Round(c.End*rate)<=first+done).ToList()){readers[c].Dispose();readers.Remove(c);}
                            progress?.Invoke(done/(double)Math.Max(1,frames));
                        }
                        cancel.ThrowIfCancellationRequested();
                    }
                });
            } finally {foreach(var reader in readers.Values)reader.Dispose();}
            return new ProductionRenderResult{Seconds=frames/(double)rate,Bytes=new FileInfo(output).Length,PeakReductionDb=reduction};
        }
    }
    public sealed partial class Engine
    {
        public int ApplyProductionMetadata(ProductionProject project)
        {
            project.Validate();var clips=project.Clips.Where(c=>!string.IsNullOrEmpty(c.PlaylistId)).ToList();
            if(clips.Count==0)throw new InvalidOperationException(global::Radiofrog.Core.L.T("Keine Playlist-Zuordnung vorhanden."));
            if(clips.Select(c=>c.PlaylistId).Distinct().Count()!=clips.Count)throw new InvalidOperationException(global::Radiofrog.Core.L.T("Mehrfache Playlist-Zuordnung im Projekt."));
            var updates=new List<Tuple<PlaylistItem,TrackInfo>>();
            foreach(var c in clips){var it=FindItem(c.PlaylistId);if(it==null||!string.Equals(it.Track.Path,c.Track.Path,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException(global::Radiofrog.Core.L.T("Ein zugeordneter Playlist-Eintrag fehlt oder verwendet eine andere Datei."));
                if(Players.Any(p=>p.Item==it&&p.IsOnAir)||it.State==ItemState.Playing)throw new InvalidOperationException(global::Radiofrog.Core.L.T("Ein ausgewählter Titel läuft gerade. Bitte erst nach dessen Ende übernehmen."));
                if(c.Track.GainDb< -30||c.Track.GainDb>12)throw new InvalidOperationException(global::Radiofrog.Core.L.T("Für die Live-Playlist muss der Pegel zwischen -30 und +12 dB liegen."));
                var t=c.Track.Clone();t.StartNext=it.Track.StartNext;if(t.StartNext<=t.CueIn||t.StartNext>t.EffectiveCueOut)t.StartNext=-1;t.FadeOut=c.FadeOut>0?t.EffectiveCueOut-c.FadeOut:-1;t.Analyzed=true;updates.Add(Tuple.Create(it,t));
            }
            foreach(var update in updates){var it=update.Item1;var t=update.Item2;it.Track.Title=t.Title;it.Track.Artist=t.Artist;it.Track.Type=t.Type;it.Track.CueIn=t.CueIn;it.Track.CueOut=t.CueOut;it.Track.Intro=t.Intro;it.Track.GainDb=t.GainDb;it.Track.StartNext=t.StartNext;it.Track.FadeOut=t.FadeOut;it.Track.Analyzed=true;}
            foreach(var update in updates)foreach(var player in Players.Where(p=>p.Item==update.Item1&&p.State==PlayerState.Loaded))player.Seek(update.Item1.Track.CueIn);
            Changed();return updates.Count;
        }
    }

}
