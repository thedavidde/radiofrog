using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;
using Radiofrog.Core;
namespace Radiofrog.Linux;
public static class Processes
{
    public static Process Start(string name,IEnumerable<string> args,bool input=false) {
        var si=new ProcessStartInfo(name){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,RedirectStandardInput=input,CreateNoWindow=true};
        foreach(var arg in args)si.ArgumentList.Add(arg);
        var p=Process.Start(si);p.ErrorDataReceived+=(_,__)=>{};p.BeginErrorReadLine();return p;
    }
    public static string Capture(string name,params string[] args) {
        using var p=Start(name,args);var task=p.StandardOutput.ReadToEndAsync();
        if(!p.WaitForExit(5000)){Stop(p);throw new IOException(name+global::Radiofrog.Core.L.T(" antwortet nicht."));}return task.GetAwaiter().GetResult();
    }
    public static void Stop(Process p){if(p==null)return;try{if(!p.HasExited)p.Kill(true);}catch{}try{p.Dispose();}catch{}}
}
public sealed class FfmpegDecoders:IDecoderFactory
{
    public WaveStream Open(string path) {
        if(!File.Exists(path))throw new FileNotFoundException("Audiodatei fehlt.",path);
        if(Path.GetExtension(path).Equals(".wav",StringComparison.OrdinalIgnoreCase)){
            try{var wav=new WaveFileReader(path);if(wav.WaveFormat.Encoding==WaveFormatEncoding.Pcm||wav.WaveFormat.Encoding==WaveFormatEncoding.IeeeFloat)return wav;wav.Dispose();}catch{}
        }
        return new FfmpegWave(path);
    }
}
public sealed class FfmpegWave:WaveStream
{
    readonly string _path;readonly long _length;Process _process;long _position;
    public override WaveFormat WaveFormat {get;}=WaveFormat.CreateIeeeFloatWaveFormat(48000,2);
    public override long Length=>_length;
    public FfmpegWave(string path){_path=path;var duration=Processes.Capture("ffprobe","-v","error","-show_entries","format=duration","-of","default=noprint_wrappers=1:nokey=1",path).Trim();if(!double.TryParse(duration,NumberStyles.Float,CultureInfo.InvariantCulture,out var seconds)||seconds<=0)throw new IOException(global::Radiofrog.Core.L.T("Audiodauer konnte nicht ermittelt werden."));_length=(long)(seconds*48000)*8;Start(0);}
    void Start(long offset){Processes.Stop(_process);_position=offset;_process=Processes.Start("ffmpeg",new[]{"-nostdin","-v","error","-threads","1","-ss",Math.Max(0,offset/384000.0-1).ToString("0.######",CultureInfo.InvariantCulture),"-i",_path,"-ss",Math.Min(1,offset/384000.0).ToString("0.######",CultureInfo.InvariantCulture),"-vn","-f","f32le","-ac","2","-ar","48000","pipe:1"});}
    public override long Position {get=>_position;set{long next=Math.Clamp(value,0,Length)/8*8;if(next!=_position)Start(next);}}
    public override int Read(byte[] buffer,int offset,int count){int total=0;while(total<count){int n=_process.StandardOutput.BaseStream.Read(buffer,offset+total,count-total);if(n==0)break;total+=n;}_position+=total;return total;}
    protected override void Dispose(bool disposing){if(disposing){Processes.Stop(_process);_process=null;}base.Dispose(disposing);}
}
public sealed class FfmpegEncoders:IEncoderFactory
{
    public IEncoder Create(string format,int rate,int bitrate)=>new FfmpegEncoder(format,rate,bitrate);
}
public sealed class FfmpegEncoder:IEncoder
{
    readonly Process _process;readonly object _sync=new();readonly List<byte> _pending=new();Exception _failure;bool _disposed;
    public string ContentType{get;}
    public FfmpegEncoder(string format,int rate,int bitrate){bool aac=format=="aac";ContentType=aac?"audio/aac":"audio/mpeg";
        _process=Processes.Start("ffmpeg",new[]{"-v","error","-threads","1","-probesize","32","-analyzeduration","1","-f","f32le","-ar",rate.ToString(),"-ac","2","-i","pipe:0","-vn","-c:a",aac?"aac":"libmp3lame","-b:a",bitrate+"k","-flush_packets","1","-f",aac?"adts":"mp3","pipe:1"},true);
        Task.Run(()=>{try{var b=new byte[8192];int n;while((n=_process.StandardOutput.BaseStream.Read(b,0,b.Length))>0)lock(_sync){if(_pending.Count+n>2*1024*1024)throw new IOException("Encoder-Ausgabepuffer voll.");_pending.AddRange(b.Take(n));}}catch(Exception ex){if(!_disposed)_failure=ex;}});
    }
    public byte[] Encode(float[] samples,int count){if(_failure!=null)throw new IOException("Audio-Encoder ausgefallen.",_failure);var bytes=new byte[count*4];Buffer.BlockCopy(samples,0,bytes,0,bytes.Length);_process.StandardInput.BaseStream.Write(bytes);lock(_sync){var result=_pending.ToArray();_pending.Clear();return result;}}
    public void Dispose(){_disposed=true;Processes.Stop(_process);}
}
// PipeWire's PulseAudio compatibility server and PulseAudio use the same pactl/pacat interface.
public sealed class LinuxAudio:IDisposable
{
    readonly Engine _e;readonly List<Action> _stop=new();readonly List<RingTap> _monitorTaps=new();volatile bool _running;Thread _clock;
    public string Status=global::Radiofrog.Core.L.T("Nicht gestartet");
    public LinuxAudio(Engine e){_e=e;}
    public static object[] Devices(string kind){try{return Processes.Capture("pactl","list","short",kind).Split('\n',StringSplitOptions.RemoveEmptyEntries).Select(line=>line.Split('\t')).Where(x=>x.Length>1).Select(x=>(object)new{id=x[1],name=x[1]}).ToArray();}catch{return Array.Empty<object>();}}
    public void Start(){Stop();_running=true;var s=_e.Settings;
        Process output=null;
        if(s.OutputDevice!="none")try{output=Playback(s.OutputDevice);Status="PulseAudio / PipeWire: "+(string.IsNullOrEmpty(s.OutputDevice)?"Standardausgang":s.OutputDevice);}catch(Exception ex){Status=global::Radiofrog.Core.L.T("Kein Sendeausgang: ")+ex.Message;}
        else Status=global::Radiofrog.Core.L.T("Ohne Soundkarte – Stream und Aufnahme möglich");
        if(output!=null)_stop.Add(()=>Processes.Stop(output));
        var ownedOutput=output;
        _clock=new Thread(()=>{
            var watch=Stopwatch.StartNew();long frames=0;var buf=new float[960];var bytes=new byte[3840];
            while(_running){if(watch.Elapsed.TotalSeconds<frames/(double)_e.Rate){Thread.Sleep(1);continue;}
                _e.Mixer.Read(buf,0,buf.Length);frames+=480;
                if(ownedOutput!=null)try{Buffer.BlockCopy(buf,0,bytes,0,bytes.Length);ownedOutput.StandardInput.BaseStream.Write(bytes);}catch{Processes.Stop(ownedOutput);ownedOutput=null;Status=global::Radiofrog.Core.L.T("Audioausgang ausgefallen; Stream und Aufnahme laufen weiter.");_e.Say("error",Status);}
                if(watch.Elapsed.TotalSeconds-frames/(double)_e.Rate>0.5)frames=(long)(watch.Elapsed.TotalSeconds*_e.Rate);
            }
            Processes.Stop(ownedOutput);
        }){IsBackground=true,Name="Radiofrog-Linux-Audio"};_clock.Start();
        if(!string.IsNullOrEmpty(s.CueDevice))StartSecondary(s.CueDevice,true);
        if(!string.IsNullOrEmpty(s.MonitorDevice)&&s.MonitorDevice!=s.OutputDevice)StartSecondary(s.MonitorDevice,false);
        for(int i=0;i<s.Inputs.Count;i++)if(s.Inputs[i].Enabled)StartInput(i);
    }
    Process Playback(string device){var args=new List<string>{"--playback","--raw","--format=float32le","--rate=48000","--channels=2","--latency-msec=60","--client-name=Radiofrog"};if(!string.IsNullOrEmpty(device)&&device!="default")args.Add("--device="+device);return Processes.Start("pacat",args,true);}
    void StartSecondary(string device,bool cue){try{var p=Playback(device);var tap=new RingTap(_e.Rate,0.06);if(cue)_e.Mixer.SetCueTap(tap);else{_e.Mixer.AddTap(tap);_e.Mixer.SetGuestTap(tap);_monitorTaps.Add(tap);}
        Task.Run(()=>{var f=new float[960];var b=new byte[3840];while(_running){tap.Read(f,0,f.Length);Buffer.BlockCopy(f,0,b,0,b.Length);try{p.StandardInput.BaseStream.Write(b);}catch{_e.Say("warn",global::Radiofrog.Core.L.T("Abhörgerät ausgefallen: ")+device);break;}Thread.Sleep(10);}});_stop.Add(()=>Processes.Stop(p));
        }catch(Exception ex){_e.Say("error",global::Radiofrog.Core.L.T("Vorhören/Abhören nicht verfügbar: ")+ex.Message);}}
    void StartInput(int index){var cfg=_e.Settings.Inputs[index];try{var args=new List<string>{"--record","--raw","--format=float32le","--rate=48000","--channels=2","--latency-msec=30","--client-name=Radiofrog"};
        if(!string.IsNullOrEmpty(cfg.Device)&&cfg.Device!="default")args.Add("--device="+cfg.Device);
        var p=Processes.Start("pacat",args);var input=_e.Inputs[index];input.Attach(48000,2);input.Status=string.IsNullOrEmpty(cfg.Device)?global::Radiofrog.Core.L.T("Standard-Mikrofon"):cfg.Device;if(cfg.StartOn)input.On=true;
        Task.Run(()=>{try{var b=new byte[3840];var f=new float[960];while(_running){int got=0;while(got<b.Length){int n=p.StandardOutput.BaseStream.Read(b,got,b.Length-got);if(n==0)throw new IOException("Eingang getrennt");got+=n;}Buffer.BlockCopy(b,0,f,0,b.Length);input.Feed(f,480);}}catch(Exception ex){input.Detach(ex.Message);}});
        _stop.Add(()=>Processes.Stop(p));
        }catch(Exception ex){_e.Inputs[index].Detach(ex.Message);}}
    public void Stop(){_running=false;foreach(var stop in _stop)stop();_stop.Clear();if(_clock!=null&&!_clock.Join(1000)){/* pipe is killed below by disposal */} _clock=null;_e.Mixer.SetCueTap(null);_e.Mixer.SetGuestTap(null);foreach(var tap in _monitorTaps)_e.Mixer.RemoveTap(tap);_monitorTaps.Clear();foreach(var input in _e.Inputs)input.Detach(global::Radiofrog.Core.L.T("aus"));}
    public void Dispose()=>Stop();
}
