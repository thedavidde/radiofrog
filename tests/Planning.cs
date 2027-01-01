using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using NAudio.Wave;
using Radiofrog.Core;
static partial class T {
 static void PlanningRegressions() {
  var path=Tone("planning",48000,2,0,10,0,0);
  var e=new Engine(48000,new Settings{AutoAnalyze=false,Normalize=false},new WavDecoders(),new PcmEncoders(),false);
  e.Log.WriteFiles=false;
  try {
   foreach(var state in new[]{ItemState.Played,ItemState.Skipped,ItemState.Error})e.Playlist.Add(new PlaylistItem{Track=new TrackInfo{Path=path,Duration=10},State=state,PlayedAt=DateTime.Now,Error="old"});
   Check(e.ReplanAll()==3,"All completed/skipped/error entries scheduled again");
   Check(e.Playlist.All(x=>x.State==ItemState.Pending||x.State==ItemState.Loaded)&&e.Playlist.All(x=>x.PlayedAt==null&&x.Error==null),"Replan clears old state and playback time");
   e.Next();var on=e.Playlist.First(x=>x.State==ItemState.Playing);e.ReplanAll();Check(on.State==ItemState.Playing,"Replan preserves on-air track");
   e.EditorPreview.Load(new PlaylistItem{Track=new TrackInfo{Path=path,Duration=10}},new Source(new WaveFileReader(path),48000))?.Dispose();
   e.EditorPreview.SetPfl(true);e.EditorPreview.Seek(2.25);
   Check(Math.Abs(e.CapturePreviewPosition(path).Value-2.25)<0.01,"Intro captures precise decoder position");
   Check(e.CapturePreviewPosition("other.wav")==null,"Intro rejects a different preview track");
   e.EditorPreview.SetPfl(false);Check(e.CapturePreviewPosition(path)==null,"Stopped preview cannot set intro");
   e.Automation=true;e.Clear(false);Check(e.Playlist.Count==0&&e.Players.All(p=>!p.IsOnAir)&&!e.Automation,"Full clear stops playlist players and removes all entries");
   if(!Settings.Dir.StartsWith(Path.GetTempPath(),StringComparison.Ordinal))throw new Exception("Planning test needs isolated XDG_CONFIG_HOME");
   Directory.CreateDirectory(Settings.Dir);
   JsonFile.Save(Engine.PlaylistFile,new List<PlaylistItem>{new PlaylistItem{Track=new TrackInfo{Path=path,Duration=10}}});
   e.LoadState();Check(e.Playlist.Count==1,"Previous session playlist is restored at startup");
   e.Playlist.Add(new PlaylistItem{Track=new TrackInfo{Path=path,Duration=10},State=ItemState.Playing,Player="A"});e.SaveState();
   var saved=JsonFile.Load<List<PlaylistItem>>(Engine.PlaylistFile);
   Check(saved.Count==2&&saved[1].State==ItemState.Pending&&saved[1].Player==null,"Session playlist is saved and on-air item becomes pending");
  } finally {e.Dispose();}
 }
}
