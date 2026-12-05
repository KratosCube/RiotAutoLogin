using RiotAutoLogin.Models;

internal static class ReplayViewportChecks
{
    private static void Check(bool ok,string text){if(!ok)throw new Exception(text);}
    private static bool Near(double a,double b)=>Math.Abs(a-b)<.000001;
    internal static void Run()
    {
        var view=new ReplayMapViewport();view.Resize(1000,400);
        Check(view.Bounds is {X:300,Y:0,Size:400},"Fit preserves the entire square map and centers unused axes.");
        view.Fill();var bounds=view.Bounds;
        Check(Near(view.Zoom,2.5)&&Near(bounds.X,0)&&bounds.Y<0&&bounds.Right>=1000&&bounds.Bottom>=400,"Fill uses letterboxed space through cropping, never aspect distortion.");
        view.Pan(100000,100000);bounds=view.Bounds;Check(bounds.X<=0&&bounds.Y<=0&&bounds.Right>=1000&&bounds.Bottom>=400,"Panning cannot expose space beyond the terrain edges.");
        view.Pan(-100000,-100000);bounds=view.Bounds;Check(bounds.X<=0&&bounds.Y<=0&&bounds.Right>=1000&&bounds.Bottom>=400,"The opposite pan edge is clamped too.");
        view.Fit();view.Resize(400,400);var under=view.ToMap(220,180);view.ZoomAt(2,220,180);var anchored=view.ToScreen(under);
        Check(Near(anchored.X,220)&&Near(anchored.Y,180),"Pointer zoom retains the same world location under the cursor when bounds allow.");
        var mark=new ReplayInkPoint(.4,.6);var pixel=view.ToScreen(mark);var inverse=view.ToMap(pixel.X,pixel.Y);
        Check(Near(inverse.X,mark.X)&&Near(inverse.Y,mark.Y),"Ink and markers share an invertible camera transform.");
        view.Pan(25,-15);pixel=view.ToScreen(mark);inverse=view.ToMap(pixel.X,pixel.Y);Check(Near(inverse.X,mark.X)&&Near(inverse.Y,mark.Y),"Panning cannot move ink relative to its world point.");
        view.Resize(1200,600);pixel=view.ToScreen(mark);inverse=view.ToMap(pixel.X,pixel.Y);Check(Near(inverse.X,mark.X)&&Near(inverse.Y,mark.Y)&&view.Zoom==2,"Resize preserves the zoom and normalized terrain registration.");
        view.ZoomAt(999,600,300);Check(view.Zoom==ReplayMapViewport.MaxZoom,"Zoom is bounded to avoid unbounded render work.");
        view.ZoomAt(double.NaN,600,300);Check(view.Zoom==ReplayMapViewport.MaxZoom,"Non-finite camera input is ignored.");
        view.ZoomAt(.1,600,300);Check(view.Zoom==1&&view.CenterX==.5&&view.CenterY==.5,"Zoom out stops at the full-map view.");
        view.Resize(0,0);view.Fill();Check(double.IsFinite(view.Bounds.Size),"Unmeasured viewports remain finite.");
        Console.WriteLine("Replay viewport: square fit/fill, pointer anchoring, edge clamps, inverse ink projection, resize and finite zoom bounds passed.");
    }
}
