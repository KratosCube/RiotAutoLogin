using System;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using RiotAutoLogin.Models;

namespace RiotAutoLogin.Controls;

internal sealed partial class ReplayMapView
{
    internal sealed partial class MapSurface
    {
        private readonly ReplayMapViewport camera=new();
        private Point? pointerStart,lastPointer;
        private bool panning,dragged;
        private MouseButton? panButton;
        internal event Action? ViewportChanged;
        internal double Zoom=>camera.Zoom;
        internal Rect MapRect
        {
            get{camera.Resize(ActualWidth,ActualHeight);var r=camera.Bounds;return new(r.X,r.Y,r.Size,r.Size);}
        }
        internal Point MapToScreen(ReplayInkPoint p){_ = MapRect;var q=camera.ToScreen(p);return new(q.X,q.Y);}
        internal ReplayInkPoint ScreenToMap(Point p){_ = MapRect;return camera.ToMap(p.X,p.Y);}
        private void ViewChanged(){Cursor=panning?Cursors.SizeAll:DrawingMode?Cursors.Pen:Zoom>1?Cursors.Hand:Cursors.Arrow;hits.Clear();InvalidateVisual();ViewportChanged?.Invoke();}
        internal void FitViewport(){FinishStroke();camera.Fit();ViewChanged();}
        internal void FillViewport(){if(Data==null)return;FinishStroke();_ = MapRect;camera.Fill();ViewChanged();}
        internal void ZoomAt(double zoom,Point point){if(Data==null)return;FinishStroke();_ = MapRect;camera.ZoomAt(zoom,point.X,point.Y);ViewChanged();}
        internal void ZoomBy(double factor)=>ZoomAt(Zoom*factor,new(ActualWidth/2,ActualHeight/2));
        internal void PanViewport(double x,double y){_ = MapRect;camera.Pan(x,y);ViewChanged();}
        private void BeginPan(MouseButton button,Point point)
        {
            FinishStroke();panButton=button;pointerStart=lastPointer=point;panning=button!=MouseButton.Left;dragged=false;CaptureMouse();
        }
        private void EndPointer(MouseButton button,Point point)
        {
            if(panButton==button)
            {
                bool click=button==MouseButton.Left&&!dragged&&!panning&&pointerStart is {} start&&(point-start).Length<=4;
                FinishStroke();if(click)SelectMarkerAt(point);
            }
            else if(button==MouseButton.Left&&DrawingMode)FinishStroke();
        }
        internal bool SelectMarkerAt(Point point)
        {
            if(!new Rect(RenderSize).Contains(point))return false;
            var hit=hits.LastOrDefault(h=>(h.Center-point).Length<=h.Radius*markerScale+4);
            if(hit.Text==null)return false;
            SelectedPlayer=hit.Player;selectedKey=hit.Key;Selected?.Invoke(hit.Text);InvalidateVisual();return true;
        }
        private void MovePointer(MouseEventArgs e)
        {
            Cursor=panning?Cursors.SizeAll:DrawingMode?Cursors.Pen:Zoom>1?Cursors.Hand:Cursors.Arrow;
            if(panButton.HasValue&&IsMouseCaptured)
            {
                bool pressed=panButton==MouseButton.Left?e.LeftButton==MouseButtonState.Pressed:e.RightButton==MouseButtonState.Pressed;
                if(!pressed){FinishStroke();return;}
                var p=e.GetPosition(this);
                if(pointerStart is {} start&&(p-start).Length>4){panning=true;dragged=true;}
                if(panning&&lastPointer is {} prev)PanViewport(p.X-prev.X,p.Y-prev.Y);
                lastPointer=p;e.Handled=true;return;
            }
            if(!DrawingMode||!IsMouseCaptured)return;
            if(e.LeftButton!=MouseButtonState.Pressed){FinishStroke();return;}
            ContinueDrawing(e.GetPosition(this));InvalidateVisual();e.Handled=true;
        }
        private void ViewportKey(KeyEventArgs e)
        {
            if(Data==null)return;
            if(e.Key is Key.Add or Key.OemPlus){ZoomBy(1.25);e.Handled=true;}
            else if(e.Key is Key.Subtract or Key.OemMinus){ZoomBy(.8);e.Handled=true;}
            else if(e.Key is Key.D0 or Key.NumPad0){FitViewport();e.Handled=true;}
            else if(Zoom>1&&e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
            {PanViewport(e.Key==Key.Left?40:e.Key==Key.Right?-40:0,e.Key==Key.Up?40:e.Key==Key.Down?-40:0);e.Handled=true;}
        }
    }
}
