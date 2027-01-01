using System;
using System.IO;
using System.Linq;
using System.Threading;
using NAudio.Wave;
using Radiofrog.Core;

static partial class T
{
    sealed class CountingDecoders:IDecoderFactory
    {
        public int Active,Max;
        public WaveStream Open(string path){Active++;Max=Math.Max(Max,Active);return new Counted(this,new WaveFileReader(path));}
        sealed class Counted:WaveStream
        {
            readonly CountingDecoders _owner;readonly WaveStream _source;bool _disposed;
            public Counted(CountingDecoders owner,WaveStream source){_owner=owner;_source=source;}
            public override WaveFormat WaveFormat=>_source.WaveFormat;
            public override long Length=>_source.Length;
            public override long Position{get=>_source.Position;set=>_source.Position=value;}
            public override int Read(byte[] b,int o,int c)=>_source.Read(b,o,c);
            protected override void Dispose(bool disposing){if(!_disposed){_disposed=true;_owner.Active--;_source.Dispose();}base.Dispose(disposing);}
        }
    }
    static void ProductionTests()
    {
        Console.WriteLine("Vorproduktion: Timeline, Mehrspur-Mix, sichere Ausgabe und Abbruch");
        const int rate=48000;
        string Constant(string name,int sr=rate,int channels=2){var path=Path.Combine(Dir,name+".wav");using(var w=new WaveFileWriter(path,WaveFormat.CreateIeeeFloatWaveFormat(sr,channels))){var b=Enumerable.Repeat(.1f,sr*channels).ToArray();w.WriteSamples(b,0,b.Length);}return path;}
        var a=Constant("production-a");var b=Constant("production-b");
        TrackInfo Track(string path)=>new TrackInfo{Path=path,Title="Titel",Duration=1,CueIn=.1,CueOut=.9,StartNext=.7,FadeOut=.8};
        var p=ProductionProject.FromTracks(new[]{Track(a),Track(b)});p.MasterDb=0;
        Check(Math.Abs(p.Clips[1].Start-.6)<.0001&&Math.Abs(p.Duration-1.4)<.0001,"Import übernimmt Cue-In, Cue-Out und Start Next für Übergänge");
        Check(Math.Abs(p.Clips[0].FadeOut-.1)<.0001,"Import übernimmt bestehende Ausblendzeit");
        var clone=p.Snapshot();clone.Clips[0].Track.GainDb=-12;Check(p.Clips[0].Track.GainDb==0,"Projekt ist unabhängige Arbeitskopie");
        p.Arrange(.2);Check(Math.Abs(p.Clips[1].Start-.6)<.0001&&p.Clips[1].FadeIn==.2,"Automatische Übergänge setzen Überlappung und Einblendung");
        var output=Path.Combine(Dir,"production-mix.wav");
        var result=ProductionRenderer.Render(p,new WavDecoders(),output,CancellationToken.None);
        float[] Read(string path){using var reader=new WaveFileReader(path);var samples=reader.ToSampleProvider();var data=new float[reader.Length/2];int at=0,n;while((n=samples.Read(data,at,data.Length-at))>0)at+=n;return data.Take(at).ToArray();}
        var data=Read(output);float At(double time)=>data[(int)(time*rate)*2];
        Check(data.Length==Math.Round(1.4*rate)*2&&result.Bytes>=44+data.Length*2&&result.Bytes<=80+data.Length*2&&Math.Abs(result.Seconds-1.4)<.0001,"Mixdown hat exakte Dauer und PCM16-Stereo-Größe");
        Check(Math.Abs(At(.3)-.1)<.001&&Math.Abs(At(.7)-.1)<.001,"Lineare Überblendung mischt zwei Quellen mit konstantem Pegel");
        Check(p.Clips[0].Track.CueIn==.1,"Render verändert das Projekt nicht");
        var preview=Path.Combine(Dir,"production-preview.wav");ProductionRenderer.Render(p,new WavDecoders(),preview,CancellationToken.None,null,.65,.2);
        var excerpt=Read(preview);Check(excerpt.Length==rate*.2*2&&excerpt.Zip(data.Skip((int)(.65*rate)*2),(x,y)=>Math.Abs(x-y)).Max()<.001,"Vorhörbereich entspricht dem Übergang im vollständigen Mixdown");
        var choppy=Path.Combine(Dir,"production-choppy.wav");ProductionRenderer.Render(p,new ChoppyDecoders(),choppy,CancellationToken.None);
        Check(File.ReadAllBytes(choppy).SequenceEqual(File.ReadAllBytes(output)),"Kurze Decoder-Lesevorgänge verlieren keine Samples");
        var gap=p.Snapshot();gap.Clips[1].Start=1.2;gap.Clips.ForEach(c=>{c.FadeIn=0;c.FadeOut=0;});ProductionRenderer.Render(gap,new WavDecoders(),output,CancellationToken.None);data=Read(output);
        Check(Math.Abs(At(1))<.00001&&Math.Abs(At(1.3)-.1)<.001,"Geplante Pausen ergeben Stille; spätere Elemente starten korrekt");
        var mono=Constant("production-mono",44100,1);var mp=ProductionProject.FromTracks(new[]{new TrackInfo{Path=mono,Title="Mono",Duration=1,CueIn=0,CueOut=1}});mp.MasterDb=0;ProductionRenderer.Render(mp,new WavDecoders(),output,CancellationToken.None);data=Read(output);
        Check(data.Length==rate*2&&Math.Abs(At(.5)-.1)<.002&&data.Where((x,i)=>i%2==0).Zip(data.Where((x,i)=>i%2==1),(l,r)=>Math.Abs(l-r)).Max()<.0001,"Mono 44,1 kHz wird korrekt auf Stereo 48 kHz umgesetzt");
        var loud=p.Snapshot();loud.MasterDb=12;loud.Clips.ForEach(c=>{c.Start=0;c.Track.GainDb=12;c.FadeIn=0;c.FadeOut=0;});result=ProductionRenderer.Render(loud,new WavDecoders(),output,CancellationToken.None);data=Read(output);
        Check(data.Max(x=>Math.Abs(x))<=Gain.FromDb(-1)+.0001&&result.PeakReductionDb>0,"Spitzenbegrenzer verhindert übersteuerten Export bei Überlagerung");
        var duck=ProductionProject.FromTracks(new[]{new TrackInfo{Path=a,Type="music",Duration=1},new TrackInfo{Path=b,Type="voice",Duration=1,CueOut=.4}});duck.MasterDb=0;duck.Clips[1].Start=.3;
        ProductionRenderer.Render(duck,new WavDecoders(),output,CancellationToken.None);data=Read(output);Check(Math.Abs(At(.5)-(.1+.1*Gain.FromDb(-12)))<.001,"Musik wird unter Voicetrack um 12 dB abgesenkt");
        duck.DuckVoice=false;ProductionRenderer.Render(duck,new WavDecoders(),output,CancellationToken.None);data=Read(output);Check(Math.Abs(At(.5)-.2)<.001,"Automatische Musikabsenkung ist abschaltbar");
        var saved=File.ReadAllBytes(output);var cancel=new CancellationTokenSource();bool cancelled=false;try{ProductionRenderer.Render(p,new WavDecoders(),output,cancel.Token,_=>cancel.Cancel());}catch(OperationCanceledException){cancelled=true;}
        Check(cancelled&&saved.SequenceEqual(File.ReadAllBytes(output))&&!Directory.GetFiles(Dir,"*.partial").Any(),"Abbruch erhält bestehende Ausgabedatei und entfernt Zwischenstand");
        var missing=p.Snapshot();missing.Clips[0].Track.Path=Path.Combine(Dir,"missing.wav");bool failed=false;try{ProductionRenderer.Render(missing,new WavDecoders(),output,CancellationToken.None);}catch(IOException){failed=true;}
        Check(failed&&saved.SequenceEqual(File.ReadAllBytes(output)),"Fehlende Quelle überschreibt keine vorhandene Sendung");
        bool clobber=false;try{ProductionRenderer.Render(p,new WavDecoders(),a,CancellationToken.None);}catch(IOException){clobber=true;}Check(clobber,"Quelldateien können nicht als Mixdown überschrieben werden");
        bool Reject(ProductionProject project){try{project.Validate();return false;}catch(InvalidDataException){return true;}}
        var invalid=p.Snapshot();invalid.Clips[0].Start=double.NaN;Check(Reject(invalid),"Nicht endliche Startzeit abgewiesen");
        invalid=p.Snapshot();invalid.Clips[0].Track.CueIn=1;Check(Reject(invalid),"Cue-In nach Titelende abgewiesen");
        invalid=p.Snapshot();invalid.Clips[0].FadeIn=2;Check(Reject(invalid),"Blende länger als Element abgewiesen");
        invalid=p.Snapshot();invalid.Clips[0].Track.CueOut=2;Check(Reject(invalid),"Cue-Out hinter Dateiende abgewiesen");
        invalid=ProductionProject.FromTracks(Enumerable.Range(0,17).Select(_=>Track(a)));invalid.Clips.ForEach(c=>c.Start=0);Check(Reject(invalid),"Mehr als 16 gleichzeitige Elemente abgewiesen");
        invalid=p.Snapshot();invalid.Clips[1].Start=6*3600;Check(Reject(invalid),"Mehr als sechs Stunden abgewiesen");
        var many=ProductionProject.FromTracks(Enumerable.Range(0,100).Select(_=>new TrackInfo{Path=a,Duration=1,CueIn=0,CueOut=.0005,StartNext=-1}));var dec=new CountingDecoders();ProductionRenderer.Render(many,dec,output,CancellationToken.None);
        Check(dec.Max<=16&&dec.Active==0,"Viele kurze Jingles halten Decoderzahl begrenzt und geben alle Quellen frei");
        using(var engine=new Engine(rate,new Settings{AutoAnalyze=false,Agc=false,Announce=false},new WavDecoders(),new PcmEncoders(),false)){
            var first=engine.MakeItem(a,Track(a));var second=engine.MakeItem(b,Track(b));engine.Playlist.Add(first);engine.Playlist.Add(second);engine.Fill();
            var batch=ProductionProject.FromTracks(new[]{first.Track,second.Track});batch.Clips[0].PlaylistId=first.Id;batch.Clips[1].PlaylistId=second.Id;batch.Clips[0].Track.Title="Neu";batch.Clips[0].Track.CueIn=.2;batch.Clips[1].Track.Artist="Sprecher";
            Check(engine.ApplyProductionMetadata(batch)==2&&first.Track.Title=="Neu"&&second.Track.Artist=="Sprecher","Mehrfachbearbeitung übernimmt Titeldaten in zugeordnete Playlist-Einträge");
            Check(Math.Abs(engine.A.Position-.2)<.001,"Geladener Player übernimmt geänderten Cue-In");
            engine.Next();batch.Clips[1].Track.Title="Soll nicht übernommen werden";bool blocked=false;try{engine.ApplyProductionMetadata(batch);}catch(InvalidOperationException){blocked=true;}
            Check(blocked&&second.Track.Title!="Soll nicht übernommen werden","Laufender Titel verhindert gesamte Sammeländerung ohne teilweise Änderungen");
        }
        var edit=ProductionProject.FromTracks(new[]{Track(a),Track(b),Track(a)});double originalTail=edit.Clips[2].Start;
        ProductionEditing.SetTransition(edit,1,.2);Check(Math.Abs(edit.Clips[1].Start-.6)<.0001&&Math.Abs(edit.Clips[2].Start-originalTail)<.0001,"Übergang direkt auf weiche Überblendung setzen");
        ProductionEditing.Nudge(edit,1,.1);Check(Math.Abs(edit.Clips[1].Start-.7)<.0001&&Math.Abs(edit.Clips[2].Start-(originalTail+.1))<.0001,"Einsatz verschieben nimmt folgende Elemente mit und erhält deren Übergang");
        ProductionEditing.SetTransition(edit,1,0);Check(Math.Abs(edit.Clips[1].Start-edit.Clips[0].End)<.0001&&edit.Clips[0].FadeOut==0,"Direkter Anschluss ohne Überblendung");
        Check(ProductionEditing.Describe(edit,1).Contains("0.0")||ProductionEditing.Describe(edit,1).Contains("0,0"),"Übergang wird auch in Worten beschrieben");
        edit=ProductionProject.FromTracks(new[]{new TrackInfo{Path=a,Duration=1,Intro=.6},new TrackInfo{Path=b,Duration=1,CueOut=.3},new TrackInfo{Path=a,Duration=1}});
        ProductionEditing.PutVoiceOverMusic(edit,1);Check(Math.Abs(edit.Clips[1].End-.6)<.0001&&edit.Clips[1].Track.Type=="voice"&&edit.DuckVoice,"Sprache mit einem Befehl unter die Ramp und automatische Absenkung setzen");
        Check(Math.Abs(edit.Clips[2].Start-edit.Clips[0].End)<.0001,"Nach unterlegtem Beitrag folgt der nächste Song erst am Ende des Musikbetts");
        double following=edit.Clips[2].Start;ProductionEditing.Nudge(edit,1,.1);Check(Math.Abs(edit.Clips[2].Start-following)<.0001,"Sprache im Musikbett verschieben lässt folgende Songs unverändert");
        bool firstRejected=false;try{ProductionEditing.Nudge(edit,0,.1);}catch(ArgumentException){firstRejected=true;}Check(firstRejected,"Erstes Element hat keinen vorherigen Übergang");
        var peaks=ProductionWaveform.Read(new WavDecoders(),edit.Clips[0],0,1,100,CancellationToken.None);Check(peaks.Length==100&&peaks.All(x=>x>.08&&x<.12),"Wellenform bildet echte Audiosamples des sichtbaren Ausschnitts ab");
        var outside=ProductionWaveform.Read(new WavDecoders(),edit.Clips[0],2,1,100,CancellationToken.None);Check(outside.All(x=>x==0),"Wellenform außerhalb des Elements bleibt leer");
        using(var cts=new CancellationTokenSource()){cts.Cancel();bool stop=false;try{ProductionWaveform.Read(new WavDecoders(),edit.Clips[0],0,1,100,cts.Token);}catch(OperationCanceledException){stop=true;}Check(stop,"Überholte Wellenformanforderung lässt sich abbrechen");}
        using(var playerSource=new Source(new WavDecoders().Open(a),rate)){
            var previewPlayer=new Player("Vorschau",rate);previewPlayer.Load(new PlaylistItem{Track=new TrackInfo{Path=a,Duration=1}},playerSource);previewPlayer.SetPfl(true);var samples=new float[960];previewPlayer.Read(samples,960,out _,out _);double position=previewPlayer.Position;previewPlayer.SetPreviewPaused(true);int silence=previewPlayer.Read(samples,960,out _,out _);Check(silence==0&&previewPlayer.Position==position,"Vorschau pausiert ohne Positionsverlust");previewPlayer.SetPreviewPaused(false);int resumed=previewPlayer.Read(samples,960,out bool onAir,out bool onCue);Check(resumed>0&&previewPlayer.Position>position&&!onAir&&onCue,"Vorschau läuft ausschließlich am Vorhörbus weiter");previewPlayer.Unload()?.Dispose();
        }
        var projectFile=Path.Combine(Dir,"sendung.radiofrog-show");p.Save(projectFile);var loaded=ProductionProject.Load(projectFile);Check(loaded.Clips[1].Start==p.Clips[1].Start&&loaded.Clips[1].Id==p.Clips[1].Id,"Projektdatei erhält Übergänge und Elementzuordnung");
        loaded.FormatVersion=99;Check(Reject(loaded),"Unbekannte Projektversion abgewiesen");
        File.WriteAllText(projectFile,"{}");bool empty=false;try{ProductionProject.Load(projectFile);}catch(InvalidDataException){empty=true;}Check(empty,"Leeres Projekt kann nicht als gültige Produktion geladen werden");
    }
}
