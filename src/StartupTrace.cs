using System;
using System.Diagnostics;
using System.IO;

namespace Radiofrog
{
    public static class StartupTrace
    {
        static readonly Stopwatch Clock=Stopwatch.StartNew();
        static readonly object Gate=new object();
        public static void Mark(string stage)
        {
            try { lock(Gate) {
                var dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Radiolist");Directory.CreateDirectory(dir);
                var file=Path.Combine(dir,"startzeiten.log");
                if(File.Exists(file)&&new FileInfo(file).Length>131072) {var previous=file+".previous";if(File.Exists(previous))File.Delete(previous);File.Move(file,previous);}
                File.AppendAllText(file,DateTime.Now.ToString("s")+" · "+Clock.ElapsedMilliseconds+" ms · "+stage+Environment.NewLine);
            }} catch { }
        }
    }
}
