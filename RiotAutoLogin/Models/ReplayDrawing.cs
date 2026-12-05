using System;
using System.Collections.Generic;

namespace RiotAutoLogin.Models;

// Session-only, normalized map coordinates. Resizing/DPI cannot move strokes
// relative to the terrain; drawings are never written into the replay.
internal readonly record struct ReplayInkPoint(double X,double Y)
{
    internal bool Valid=>double.IsFinite(X)&&double.IsFinite(Y)&&X>=0&&X<=1&&Y>=0&&Y<=1;
}
internal sealed record ReplayStroke(int Color,List<ReplayInkPoint> Points);
internal sealed class ReplayDrawing
{
    private readonly List<ReplayStroke> strokes=new();
    internal IReadOnlyList<ReplayStroke> Strokes=>strokes;
    private ReplayStroke? current;
    private int points;
    internal bool Begin(ReplayInkPoint p,int color)
    {
        End();if(!p.Valid||strokes.Count>=128||points>=8192)return false;
        current=new(Math.Clamp(color,0,2),new(){p});strokes.Add(current);points++;return true;
    }
    internal void Add(ReplayInkPoint p)
    {
        if(current==null||!p.Valid||points>=8192||current.Points.Count>=1024)return;
        var prev=current.Points[^1];if(Math.Abs(p.X-prev.X)+Math.Abs(p.Y-prev.Y)<.001)return;
        current.Points.Add(p);points++;
    }
    internal void End()=>current=null;
    internal void Undo(){End();if(strokes.Count>0){points-=strokes[^1].Points.Count;strokes.RemoveAt(strokes.Count-1);}}
    internal void Clear(){current=null;strokes.Clear();points=0;}
}
