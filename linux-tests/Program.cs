using System;
using System.IO;
using System.Linq;
using System.Threading;
using NAudio.Wave;
using Radiofrog.Core;
using Radiofrog.Linux;
using Newtonsoft.Json.Linq;
class Test
{
    static int _count;
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("OK: "+label);_count++;}
    static int Main(){var temp=Path.Combine(Path.GetTempPath(),"radiofrog-linux-audio-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
        try{
            string wav=Path.Combine(temp,"tone.wav"),mp3=Path.Combine(temp,"tone.mp3");
            using(var w=new WaveFileWriter(wav,new WaveFormat(48000,16,2))){var b=new byte[48000*4*3];for(int i=0;i<48000*3;i++){short value=(short)(8000*Math.Sin(i*2*Math.PI*440/48000));for(int ch=0;ch<2;ch++){b[i*4+ch*2]=(byte)value;b[i*4+ch*2+1]=(byte)(value>>8);}}w.Write(b,0,b.Length);}
            Processes.Capture("ffmpeg","-v","error","-i",wav,"-c:a","libmp3lame",mp3);
            var dec=new FfmpegDecoders();using(var source=new Source(dec.Open(mp3),48000)){var b=new float[960];int read=source.Samples.Read(b,0,b.Length);Check(read==960&&b.Max()>0.15,"MP3 wird tatsächlich als Float-Audio dekodiert");Check(Math.Abs(source.Duration-3)<.15,"FFprobe liefert korrekte Dauer");source.Seek(1.5);Array.Clear(b);read=source.Samples.Read(b,0,b.Length);Check(read==960&&b.Max()>0.15,"MP3-Seek startet Dekoder ohne stummen Codec-Vorlauf");}
            var track=new TrackInfo{Path=mp3,Title="Ton",Artist="QA",Album="QA",Duration=3,CueIn=.1,CueOut=2.9};var project=ProductionProject.FromTracks(new[]{track,track.Clone()});project.Arrange(.5);string rendered=Path.Combine(temp,"frogmix.wav");var result=ProductionRenderer.Render(project,dec,rendered,CancellationToken.None);Check(Math.Abs(result.Seconds-5.1)<.01,"Frogmix rendert zwei MP3 mit Überblendung");using(var input=new WaveFileReader(rendered))Check(input.Length>100000,"Frogmix-WAV enthält Audiodaten");
            foreach(string format in new[]{"mp3","aac"}){using var encoder=new FfmpegEncoder(format,48000,128);using var bytes=new MemoryStream();using var source=new Source(dec.Open(wav),48000);var block=new float[960];int n;while((n=source.Samples.Read(block,0,block.Length))>0){var encoded=encoder.Encode(block,n);bytes.Write(encoded);Thread.Sleep(1);}for(int i=0;i<30;i++){Thread.Sleep(10);var encoded=encoder.Encode(new float[960],960);bytes.Write(encoded);}Check(bytes.Length>1000,format.ToUpper()+"-Encoder erzeugt einen Datenstrom");string encodedPath=Path.Combine(temp,"encoded."+format);File.WriteAllBytes(encodedPath,bytes.ToArray());var info=Processes.Capture("ffprobe","-v","error","-show_entries","format=duration","-of","default=nw=1:nk=1",encodedPath);Check(double.TryParse(info.Trim(),System.Globalization.CultureInfo.InvariantCulture,out var seconds)&&seconds>1,"Erzeugter "+format+"-Datenstrom ist abspielbar");}
            // Live official API, same client as both application versions, no custom query strings.
            var cfg=new Settings{AutoAnalyze=false};cfg.Streams.Add(new StreamConfig{Host="live2.laut.fm",Mount="/antennefranken"});using(var e=new Engine(48000,cfg,dec,new FfmpegEncoders(),false))using(var history=new LautfmHistory(e,temp)){history.Refresh(true).GetAwaiter().GetResult();var rows=e.Rotation.Snapshot();Check(rows.Count>0,"Echte laut.fm-HTTPS-API liefert auswertbare Historie");var played=rows.Last();var item=new PlaylistItem{Track=new TrackInfo{Path=wav,Artist=played.Artist,Title=played.Title,Album=played.Album,Duration=3}};e.Insert(-1,new[]{item});e.UpdateRotationWarnings(true);Console.WriteLine("Live-Abgleich: "+played.At.ToString("o")+" / "+DateTimeOffset.UtcNow.ToString("o")+" · "+item.State+" · "+item.RotationWarning+" · Station "+e.Rotation.Station);Check(item.RotationWarning.Contains("Dieser Titel"),"Echter API-Song wird nach Einfügen automatisch rot markiert");}
            Console.WriteLine(_count+" Linux-Audio- und API-Tests bestanden.");return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}finally{Directory.Delete(temp,true);}
    }
}
