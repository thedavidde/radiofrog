using System;
using System.Linq;
using System.Threading;

namespace Radiofrog.Core
{
    public static class ProductionEditing
    {
        public static void SetTransition(ProductionProject p,int incoming,double overlap)
        {
            Pair(p,incoming);if(!Finite(overlap)||overlap<0||overlap>30)throw new ArgumentException(global::Radiofrog.Core.L.T("Ungültige Übergangsdauer."));
            var a=p.Clips[incoming-1];var b=p.Clips[incoming];
            overlap=Math.Min(overlap,Math.Min(a.Length/2,b.Length/2));
            ShiftTail(p,incoming,a.End-overlap-b.Start);
            a.FadeOut=overlap;b.FadeIn=overlap;p.Validate();
        }
        public static void Nudge(ProductionProject p,int incoming,double seconds)
        {
            Pair(p,incoming);if(!Finite(seconds)||Math.Abs(seconds)>30)throw new ArgumentException(global::Radiofrog.Core.L.T("Ungültige Verschiebung."));
            var a=p.Clips[incoming-1];var b=p.Clips[incoming];
            if(b.Track.Type=="voice"&&b.Start<a.End){b.Start=Math.Max(a.Start,Math.Min(a.End-b.Length,b.Start+seconds));}
            else {
                double delta=Math.Max(a.Start-b.Start,seconds);ShiftTail(p,incoming,delta);
                double overlap=Math.Max(0,a.End-b.Start);a.FadeOut=Math.Min(a.Length,overlap);b.FadeIn=Math.Min(b.Length,Math.Min(2,overlap));
            }
            p.Validate();
        }
        public static void PutVoiceOverMusic(ProductionProject p,int incoming)
        {
            Pair(p,incoming);var music=p.Clips[incoming-1];var voice=p.Clips[incoming];
            if(music.Track.Type!="music")throw new ArgumentException(global::Radiofrog.Core.L.T("Vor dem Beitrag bitte einen Musiktitel wählen."));
            if(voice.Length>music.Length)throw new ArgumentException(global::Radiofrog.Core.L.T("Der Beitrag ist länger als die Musik. Bitte in Details kürzen oder längere Musik wählen."));
            double ramp=music.Track.Intro-music.Track.CueIn;
            voice.Start=ramp>=voice.Length?music.Start+ramp-voice.Length:music.Start+Math.Min(2,Math.Max(0,music.Length-voice.Length));
            voice.Track.Type="voice";voice.FadeIn=Math.Min(.05,voice.Length/4);voice.FadeOut=Math.Min(.1,voice.Length/4);p.DuckVoice=true;
            if(incoming+1<p.Clips.Count)ShiftTail(p,incoming+1,music.End-p.Clips[incoming+1].Start);
            music.FadeOut=Math.Min(music.FadeOut,Math.Max(0,music.End-voice.End));p.Validate();
        }
        static void Pair(ProductionProject p,int i){if(i<1||i>=p.Clips.Count)throw new ArgumentException(global::Radiofrog.Core.L.T("Bitte einen Titel ab Position 2 wählen; der Übergang gehört zum vorherigen Titel."));}
        static void ShiftTail(ProductionProject p,int i,double delta){if(delta<0)delta=Math.Max(delta,-p.Clips.Skip(i).Min(c=>c.Start));for(;i<p.Clips.Count;i++)p.Clips[i].Start+=delta;}
        static bool Finite(double d)=>!double.IsNaN(d)&&!double.IsInfinity(d);
        public static string Describe(ProductionProject p,int i)
        {
            if(i<0||i>=p.Clips.Count)return global::Radiofrog.Core.L.T("Dateien hinzufügen oder eine Playlist-Auswahl öffnen.");
            var b=p.Clips[i];if(i==0)return "Sendungsbeginn: "+b.Track.Display+".";
            var a=p.Clips[i-1];double overlap=a.End-b.Start;
            if(b.Track.Type=="voice"&&overlap>0)return global::Radiofrog.Core.L.T("Sprache über Musik: ")+b.Track.Display+" beginnt "+(b.Start-a.Start).ToString("0.0")+global::Radiofrog.Core.L.T(" Sekunden nach Musikbeginn. Beitragsdauer ")+b.Length.ToString("0.0")+global::Radiofrog.Core.L.T(" Sekunden. Automatische Absenkung ")+(p.DuckVoice?"an.":global::Radiofrog.Core.L.T("aus."));
            if(overlap>0)overlap=Math.Min(overlap,b.Length);
            return global::Radiofrog.Core.L.T("Von ")+a.Track.Display+" zu "+b.Track.Display+". "+(overlap>=0?overlap.ToString("0.0")+global::Radiofrog.Core.L.T(" Sekunden überlappen."):(-overlap).ToString("0.0")+global::Radiofrog.Core.L.T(" Sekunden Pause."))+(b.Track.Type=="voice"&&overlap>0?global::Radiofrog.Core.L.T(" Sprache über Musik; automatische Absenkung ")+(p.DuckVoice?"an.":global::Radiofrog.Core.L.T("aus.")):"");
        }
    }
    public static class ProductionWaveform
    {
        // Only the visible section is decoded; the caller serializes requests and cancels obsolete selections.
        public static float[] Read(IDecoderFactory decoders,ProductionClip clip,double from,double seconds,int bins,CancellationToken token)
        {
            if(bins<1||bins>1600||seconds<=0||seconds>120)throw new ArgumentException(global::Radiofrog.Core.L.T("Ungültiger Wellenformbereich."));
            var result=new float[bins];double start=Math.Max(from,clip.Start),end=Math.Min(from+seconds,clip.End);
            if(end<=start)return result;
            using(var source=new Source(decoders.Open(clip.Track.Path),24000)){
                source.Seek(clip.Track.CueIn+start-clip.Start);long total=(long)Math.Ceiling((end-start)*24000),done=0;var buffer=new float[4096];
                while(done<total){token.ThrowIfCancellationRequested();int n=source.Samples.Read(buffer,0,(int)Math.Min(buffer.Length,(total-done)*2));if(n<=0)break;
                    for(int j=0;j+1<n;j+=2){double at=start+(done+j/2)/24000.0;int bin=Math.Max(0,Math.Min(bins-1,(int)((at-from)/seconds*bins)));result[bin]=Math.Max(result[bin],Math.Min(1,Math.Max(Math.Abs(buffer[j]),Math.Abs(buffer[j+1]))));}done+=n/2;
                }
            }
            return result;
        }
    }
}
