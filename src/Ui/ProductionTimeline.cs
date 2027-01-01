using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using Radiofrog.Core;

namespace Radiofrog.Ui
{
    public sealed class ProductionTimeline:FrameworkElement
    {
        public ProductionProject Project;
        public int Incoming;
        public double From,Seconds=30,CursorTime;
        public readonly Dictionary<string,float[]> Peaks=new Dictionary<string,float[]>();
        public Action<double> Seek,MoveIncoming,ChangeFade;
        int _drag;double _origin,_delta;
        const double Left=16,Top=34,Row=112;
        public ProductionTimeline(){Height=254;ClipToBounds=true;AutomationProperties.SetName(this,global::Radiofrog.Core.L.T("Wellenformen des Übergangs; Einsatz und Blende auch über die beschrifteten Tastaturknöpfe ändern."));}
        public IEnumerable<ProductionClip> Visible {
            get {
                if(Project==null)return Enumerable.Empty<ProductionClip>();
                var pair=Project.Clips.Skip(Math.Max(0,Incoming-1)).Take(Incoming>0?2:1);
                var next=Project.Clips.ElementAtOrDefault(Incoming+1);
                return next!=null&&next.Start<From+Seconds&&next.End>From?pair.Concat(new[]{next}):pair;
            }
        }
        double X(double at)=>Left+(at-From)/Seconds*Math.Max(1,ActualWidth-Left*2);
        double TimeAt(double x)=>From+(x-Left)/Math.Max(1,ActualWidth-Left*2)*Seconds;
        void Text(DrawingContext d,string text,double x,double y,Brush brush,double size=12){var f=new FormattedText(text??"",CultureInfo.CurrentCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),size,brush,1);f.MaxTextWidth=Math.Max(1,ActualWidth-x-8);f.MaxTextHeight=19;f.Trimming=TextTrimming.CharacterEllipsis;d.DrawText(f,new Point(x,y));}
        protected override void OnRender(DrawingContext d)
        {
            base.OnRender(d);bool hc=SystemParameters.HighContrast;Brush bg=hc?SystemColors.WindowBrush:new SolidColorBrush(Color.FromRgb(14,25,38)),ink=hc?SystemColors.WindowTextBrush:Brushes.WhiteSmoke,grid=hc?SystemColors.WindowTextBrush:new SolidColorBrush(Color.FromRgb(48,66,86));
            d.DrawRoundedRectangle(bg,new Pen(grid,1),new Rect(0,0,ActualWidth,ActualHeight),8,8);
            int rows=Visible.Count();Height=Top+Math.Max(2,rows)*Row+25;
            double step=Seconds<=15?1:Seconds<=40?5:10;
            for(double at=Math.Ceiling(From/step)*step;at<From+Seconds;at+=step){double x=X(at);d.DrawLine(new Pen(grid,1),new Point(x,28),new Point(x,ActualHeight-20));Text(d,TimeSpan.FromSeconds(Math.Max(0,at)).ToString(at>=3600?@"hh\:mm\:ss":@"mm\:ss"),x+3,5,ink,11);}
            int row=0;
            foreach(var clip in Visible){double y=Top+row++*Row;bool incoming=clip==Project.Clips.ElementAtOrDefault(Incoming);double shift=incoming&&_drag==1?_delta:0,visualStart=clip.Start+shift,visualEnd=clip.End+shift;double x=Math.Max(Left,X(visualStart)),end=Math.Min(ActualWidth-Left,X(visualEnd));
                Text(d,clip.Track.Display+" · "+clip.Kind,Left,y,ink);
                if(end<=x)continue;
                Brush color=hc?SystemColors.HighlightBrush:new SolidColorBrush(clip.Track.Type=="voice"?Color.FromRgb(102,193,237):clip.Track.Type=="jingle"?Color.FromRgb(240,187,79):Color.FromRgb(114,207,139));
                d.DrawRectangle(new SolidColorBrush(Color.FromArgb(34,140,192,200)),new Pen(color,1),new Rect(x,y+23,end-x,48));
                if(Peaks.TryGetValue(clip.Id,out var peaks)){
                    var pen=new Pen(color,1);int begin=0,stop=peaks.Length;
                    for(int j=begin;j<stop;j++){double px=Left+j/(double)peaks.Length*(ActualWidth-Left*2)+shift/Seconds*(ActualWidth-Left*2),amp=peaks[j]*21;if(px<x||px>end)continue;d.DrawLine(pen,new Point(px,y+47-amp),new Point(px,y+47+amp));}
                }else Text(d,global::Radiofrog.Core.L.T("Wellenform wird geladen …"),x+8,y+37,ink,11);
                var fade=new Pen(ink,1.5);double startX=X(visualStart),endX=X(visualEnd);double outDuration=_drag==2&&clip==Project.Clips.ElementAtOrDefault(Incoming-1)?Math.Max(0,Math.Min(clip.Length,clip.FadeOut-_delta)):clip.FadeOut;double fadeIn=X(visualStart+clip.FadeIn),fadeOut=X(visualEnd-outDuration);
                d.PushClip(new RectangleGeometry(new Rect(x,y+23,end-x,48)));
                d.DrawLine(fade,new Point(startX,y+70),new Point(fadeIn,y+25));d.DrawLine(fade,new Point(fadeIn,y+25),new Point(fadeOut,y+25));d.DrawLine(fade,new Point(fadeOut,y+25),new Point(endX,y+70));d.Pop();
                if(clip==Project.Clips.ElementAtOrDefault(Incoming)&&startX>=Left&&startX<ActualWidth-Left){d.DrawLine(new Pen(ink,3),new Point(startX,y+23),new Point(startX,y+74));Text(d,global::Radiofrog.Core.L.T("Einsatz"),startX+5,y+74,ink,10);}
                if(clip==Project.Clips.ElementAtOrDefault(Incoming-1)&&fadeOut>=Left&&fadeOut<ActualWidth-Left){d.DrawEllipse(ink,null,new Point(fadeOut,y+25),4,4);}
            }
            double cursor=X(CursorTime);if(cursor>=Left&&cursor<=ActualWidth-Left)d.DrawLine(new Pen(Brushes.Orange,2),new Point(cursor,28),new Point(cursor,ActualHeight-20));
        }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);var p=e.GetPosition(this);_origin=p.X;_delta=0;_drag=0;
            var b=Project?.Clips.ElementAtOrDefault(Incoming);var a=Project?.Clips.ElementAtOrDefault(Incoming-1);
            double incomingY=Incoming>0?Top+Row:Top;
            if(Incoming>0&&b!=null&&(Math.Abs(p.X-X(b.Start))<12||(p.X>=X(b.Start)&&p.X<=X(b.End)))&&p.Y>incomingY+20&&p.Y<incomingY+76)_drag=1;
            else if(a!=null&&Math.Abs(p.X-X(a.End-a.FadeOut))<12&&p.Y>Top+18&&p.Y<Top+74)_drag=2;
            if(_drag>0){CaptureMouse();Mouse.OverrideCursor=Cursors.SizeWE;}else{CursorTime=Math.Max(0,TimeAt(p.X));Seek?.Invoke(CursorTime);InvalidateVisual();}e.Handled=true;
        }
        protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);if(_drag>0){_delta=Math.Max(-30,Math.Min(30,TimeAt(e.GetPosition(this).X)-TimeAt(_origin)));InvalidateVisual();ToolTip=(_drag==1?global::Radiofrog.Core.L.T("Einsatz: "):global::Radiofrog.Core.L.T("Blende: "))+_delta.ToString("+0.00;-0.00;0")+global::Radiofrog.Core.L.T(" Sekunden");}}
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e){base.OnMouseLeftButtonUp(e);int mode=_drag;_drag=0;ReleaseMouseCapture();Mouse.OverrideCursor=null;ToolTip=null;InvalidateVisual();if(mode==1)MoveIncoming?.Invoke(_delta);else if(mode==2)ChangeFade?.Invoke(-_delta);e.Handled=true;}
        protected override void OnLostMouseCapture(MouseEventArgs e){base.OnLostMouseCapture(e);_drag=0;Mouse.OverrideCursor=null;}
    }
}
