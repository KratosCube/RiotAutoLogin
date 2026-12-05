using System;

namespace RiotAutoLogin.Models;

internal readonly record struct ReplayViewportBounds(double X,double Y,double Size)
{
    internal double Right=>X+Size;
    internal double Bottom=>Y+Size;
}
// One square world transform for terrain, markers, trails, hit tests and ink.
// Pan clamps each axis independently; letterboxed axes stay centered.
internal sealed class ReplayMapViewport
{
    internal const double MaxZoom=6;
    internal double Zoom {get;private set;}=1;
    internal double Width {get;private set;}
    internal double Height {get;private set;}
    internal double CenterX {get;private set;}=.5;
    internal double CenterY {get;private set;}=.5;
    internal ReplayViewportBounds Bounds
    {
        get{double size=Math.Min(Width,Height)*Zoom;return new(Width/2-CenterX*size,Height/2-CenterY*size,size);}
    }
    internal void Resize(double width,double height)
    {
        Width=double.IsFinite(width)?Math.Max(0,width):0;Height=double.IsFinite(height)?Math.Max(0,height):0;ClampCenter();
    }
    internal ReplayInkPoint ToMap(double x,double y)
    {
        var r=Bounds;return r.Size>0?new((x-r.X)/r.Size,(y-r.Y)/r.Size):new(.5,.5);
    }
    internal (double X,double Y) ToScreen(ReplayInkPoint p){var r=Bounds;return(r.X+p.X*r.Size,r.Y+p.Y*r.Size);}
    internal void ZoomAt(double zoom,double x,double y)
    {
        if(!double.IsFinite(zoom)||Bounds.Size<=0)return;
        var at=ToMap(x,y);
        if(!double.IsFinite(x)||!double.IsFinite(y)||x<0||y<0||x>Width||y>Height||!at.Valid){x=Width/2;y=Height/2;at=ToMap(x,y);}
        Zoom=Math.Clamp(zoom,1,MaxZoom);double size=Bounds.Size;
        CenterX=at.X-(x-Width/2)/size;CenterY=at.Y-(y-Height/2)/size;ClampCenter();
    }
    internal void Pan(double x,double y)
    {
        if(!double.IsFinite(x)||!double.IsFinite(y)||Bounds.Size<=0)return;
        double size=Bounds.Size;CenterX-=x/size;CenterY-=y/size;ClampCenter();
    }
    internal void Fit(){Zoom=1;CenterX=CenterY=.5;}
    internal void Fill()
    {
        Fit();double size=Math.Min(Width,Height);if(size>0)ZoomAt(Math.Max(Width,Height)/size,Width/2,Height/2);
    }
    private void ClampCenter()
    {
        double size=Bounds.Size;
        CenterX = size<=Width || size<=0 ? .5 : Math.Clamp(CenterX,Width/(2*size),1-Width/(2*size));
        CenterY = size<=Height || size<=0 ? .5 : Math.Clamp(CenterY,Height/(2*size),1-Height/(2*size));
    }
}
