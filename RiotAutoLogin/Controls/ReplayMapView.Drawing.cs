using System;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using RiotAutoLogin.Models;

namespace RiotAutoLogin.Controls;

internal sealed partial class ReplayMapView
{
    internal sealed partial class MapSurface
    {
        internal readonly ReplayDrawing Drawing=new();
        internal bool DrawingMode;
        internal int InkColor;
        private static readonly Brush[] InkColors={Brushes.Gold,Brushes.DeepSkyBlue,Brushes.HotPink};
        private ReplayInkPoint? InkPoint(Point p)
        {
            var rect=MapRect;if(rect.Width<20||!new Rect(RenderSize).Contains(p)||!rect.Contains(p))return null;
            return new((p.X-rect.X)/rect.Width,(p.Y-rect.Y)/rect.Height);
        }
        private void HandlePointerDown(object sender,MouseButtonEventArgs e)
        {
            Focus();var p=e.GetPosition(this);
            if(DrawingMode)
            {
                if(BeginDrawing(p))CaptureMouse();
                InvalidateVisual();e.Handled=true;return;
            }
            if(Data!=null){BeginPan(MouseButton.Left,p);e.Handled=true;}
        }
        internal bool BeginDrawing(Point p)=>Data!=null&&InkPoint(p) is {} q&&Drawing.Begin(q,InkColor);
        internal void ContinueDrawing(Point p){if(InkPoint(p) is {} q)Drawing.Add(q);}
        private void HandlePointerMove(object sender,MouseEventArgs e)=>MovePointer(e);
        internal void FinishStroke()
        {
            Drawing.End();pointerStart=lastPointer=null;panButton=null;panning=dragged=false;
            Cursor=DrawingMode?Cursors.Pen:Zoom>1?Cursors.Hand:Cursors.Arrow;
            if(IsMouseCaptured)ReleaseMouseCapture();
        }
        private void DrawInk(DrawingContext dc,Rect rect)
        {
            Point XY(ReplayInkPoint p)=>new(rect.X+p.X*rect.Width,rect.Y+p.Y*rect.Height);
            foreach(var stroke in Drawing.Strokes)
            {
                var brush=InkColors[stroke.Color];double thickness=Math.Clamp(rect.Width/480*3,2,6);
                var pen=new Pen(brush,thickness){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};
                if(stroke.Points.Count==1){dc.DrawEllipse(brush,null,XY(stroke.Points[0]),thickness/2,thickness/2);continue;}
                var path=new StreamGeometry();using(var context=path.Open())
                {context.BeginFigure(XY(stroke.Points[0]),false,false);context.PolyLineTo(stroke.Points.Skip(1).Select(XY).ToArray(),true,false);}
                path.Freeze();dc.DrawGeometry(null,pen,path);
            }
        }
    }
}
