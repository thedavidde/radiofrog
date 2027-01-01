using System;
using System.Collections.Generic;
using Radiofrog.Core;
static partial class T {
 static void LayoutRegressions() {
  foreach(var mixer in new[]{true,false}){
   var d=PaneLayout.Default(mixer);
   Check(PaneLayout.Valid(d,mixer),"Default layout valid (mixer "+mixer+")");
   var back=PaneLayout.Parse(PaneLayout.ToJson(d),mixer);
   Check(back!=null&&back["playlist"].ToString()==d["playlist"].ToString(),"Layout JSON round trip");
  }
  var l=PaneLayout.Default(true);
  var narrow=PaneLayout.TryResize(l,"playlist",-2,0,true);
  Check(narrow!=null&&PaneLayout.TryMove(narrow,"playlist",1,0,true)!=null,"Move into free space allowed");
  Check(PaneLayout.TryMove(l,"playlist",1,0,true)!=null,"Overlap allowed so big panes can be moved");
  Check(PaneLayout.Covered(PaneLayout.TryMove(l,"playlist",0,-1,true),"playlist",true).Contains("players"),"Covered panes reported");
  Check(PaneLayout.TryMove(l,"carts",1,0,true)==null,"Move out of grid refused");
  Check(PaneLayout.TryResize(l,"playlist",-8,0,true)==null,"Resize below minimum refused");
  Check(PaneLayout.TryResize(l,"playlist",1,0,true)!=null,"Grow over neighbour allowed");
  Check(PaneLayout.TryResize(l,"playlist",-1,0,true)!=null,"Shrink allowed");
  var shrunk=PaneLayout.TryResize(l,"playlist",-4,0,true);
  Check(shrunk!=null&&PaneLayout.TryMove(shrunk,"playlist",0,0,true)!=null,"Layout stays valid after resize");
  Check(PaneLayout.Parse("",true)==null&&PaneLayout.Parse("{broken",true)==null&&PaneLayout.Parse("{\"players\":[0,0,3,3]}",true)==null,"Invalid layout text ignored");
  Check(PaneLayout.Resolve("garbage",true)["mixer"].H==5,"Fallback to default");
  var e=new LibraryEntry{Title="Last Christmas",Artist="Wham!"};
  Check(ChristmasFilter.Is(e)&&ChristmasFilter.Is(new LibraryEntry{Title="Stille Nacht"})&&ChristmasFilter.Is(new LibraryEntry{Title="Snowman",Artist="Sia"})&&ChristmasFilter.Is(new LibraryEntry{Title="Wonderful Dream (Holidays Are Coming)"}),"Christmas songs recognised");
  Check(!ChristmasFilter.Is(new LibraryEntry{Title="Africa",Artist="Toto"})&&!ChristmasFilter.Is(new LibraryEntry{Title="Adventure of a Lifetime",Artist="Coldplay"})&&!ChristmasFilter.Is(new LibraryEntry{Title="Santana Medley"}),"Normal songs not flagged");
  Check(ChristmasFilter.Is(new LibraryEntry{Title="Song",Genre="Weihnachten"}),"Christmas genre recognised");
  var pa=new Player("A",48000);var pb=new Player("B",48000);var pc=new Player("C",48000);
  var plist=new PlayerList(pa,pb);
  var snap=0;foreach(var x in plist){ if(snap==0)plist.Add(pc); snap++; }
  Check(snap==2&&plist.Count==3&&plist[2]==pc,"Player list grows safely while being enumerated");
  Check(plist.Remove(pc)&&plist.Count==2&&!plist.Remove(pc),"Player list removal");
 }
}
