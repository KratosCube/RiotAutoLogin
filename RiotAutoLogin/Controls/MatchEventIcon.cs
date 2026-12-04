using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace RiotAutoLogin.Controls;

// Small shared vector illustrations. Objectives have distinct silhouettes; unknown events
// keep a neutral symbol and their original text. No image downloads or per-row paths.
public sealed class MatchEventIcon : System.Windows.Controls.Image
{
    public static readonly DependencyProperty CodeProperty = DependencyProperty.Register(nameof(Code), typeof(string), typeof(MatchEventIcon), new PropertyMetadata("", Changed));
    public string Code { get => (string)GetValue(CodeProperty); set => SetValue(CodeProperty, value); }
    private static readonly Dictionary<string, DrawingImage> Images = new();
    private static void Changed(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((MatchEventIcon)d).Refresh();
    public MatchEventIcon() { Stretch = Stretch.Uniform; Refresh(); }
    internal string IconKind { get; private set; } = "Event";
    private void Refresh()
    {
        string code = Code ?? "";
        IconKind = code.Contains("DRAGON", StringComparison.Ordinal) ? "Dragon" : code.Contains("BARON", StringComparison.Ordinal) ? "Baron" :
            code.Contains("RIFTHERALD", StringComparison.Ordinal) ? "Herald" : code.Contains("HORDE", StringComparison.Ordinal) ? "Void grubs" :
            code.Contains("ATAKHAN", StringComparison.Ordinal) ? "Atakhan" : code.Contains("INHIBITOR", StringComparison.Ordinal) ? "Inhibitor" :
            code.Contains("BUILDING", StringComparison.Ordinal) || code.Contains("TURRET", StringComparison.Ordinal) ? "Turret" :
            code.Contains("WARD", StringComparison.Ordinal) ? "Vision" : code.Contains("SKILL", StringComparison.Ordinal) ? "Skill" :
            code.Contains("CHAMPION_KILL", StringComparison.Ordinal) ? "Combat" : "Event";
        if (!Images.TryGetValue(IconKind, out var image)) Images[IconKind] = image = Create(IconKind);
        Source = image; AutomationProperties.SetName(this, IconKind + " event");
    }
    private static DrawingImage Create(string kind)
    {
        var group = new DrawingGroup();
        Brush Color(byte r, byte g, byte b) { var brush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(r,g,b)); brush.Freeze(); return brush; }
        var ink = Color(191,211,230); var gold = Color(230,185,97); var purple = Color(171,137,221); var dark = Color(16,25,36);
        using (var dc = group.Open())
        {
            dc.DrawRoundedRectangle(Color(28,43,58), null, new Rect(0,0,32,32), 6,6);
            void Shape(string path, Brush fill) => dc.DrawGeometry(fill, null, Geometry.Parse(path));
            if (kind == "Dragon")
            {
                Shape("M5,5 L12,8 18,5 25,8 22,14 27,18 25,24 18,27 10,23 13,18 7,14Z M8,12 L3,15 7,19 12,17Z", gold);
                Shape("M16,12 L21,11 19,15Z M20,20 L25,19 23,22Z", dark);
            }
            else if (kind == "Void grubs")
            {
                foreach (var center in new[] { new Point(9,12), new Point(23,12), new Point(16,23) })
                {
                    dc.DrawEllipse(purple, null, center, 5,7);
                    dc.DrawEllipse(dark, null, new Point(center.X, center.Y - 1), 2,3);
                    dc.DrawEllipse(gold, null, new Point(center.X, center.Y - 2), 1,1);
                }
            }
            else if (kind is "Baron" or "Herald" or "Atakhan")
            {
                var tone = kind == "Atakhan" ? Color(220,121,112) : purple;
                Shape("M5,5 L12,10 16,7 20,10 27,5 25,18 22,25 16,28 10,25 7,18Z", tone);
                Shape(kind == "Herald" ? "M9,15 Q16,8 23,15 Q16,23 9,15Z" : "M9,14 L14,16 12,19 9,17Z M23,14 L18,16 20,19 23,17Z", dark);
                if (kind == "Herald") dc.DrawEllipse(gold, null, new Point(16,15), 2,4);
                Shape("M12,23 L16,21 20,23 16,25Z", dark);
            }
            else if (kind == "Turret")
            {
                Shape("M6,5 L11,5 11,9 14,9 14,5 18,5 18,9 21,9 21,5 26,5 24,14 21,14 21,23 25,26 25,28 7,28 7,26 11,23 11,14 8,14Z", gold);
                Shape("M14,15 L18,15 18,22 14,22Z", dark);
            }
            else if (kind == "Inhibitor") { Shape("M16,3 L24,12 21,23 16,29 11,23 8,12Z", purple); Shape("M16,7 L16,25 12,20 11,13Z", ink); }
            else if (kind == "Vision")
            { Shape("M4,15 Q16,2 28,15 Q16,28 4,15Z", Color(88,183,165)); dc.DrawEllipse(dark,null,new Point(16,15),5,6); dc.DrawEllipse(gold,null,new Point(16,15),2,3); Shape("M14,25 L18,25 18,30 14,30Z", ink); }
            else if (kind == "Skill") Shape("M18,3 L7,18 14,18 11,29 26,12 18,12Z", gold);
            else if (kind == "Combat")
            { Shape("M7,4 L12,5 26,23 23,26 6,10Z M25,4 L26,10 9,26 6,23 20,5Z", ink); Shape("M4,22 L10,28 12,26 6,20Z M20,26 L22,28 28,22 26,20Z", gold); }
            else { dc.DrawEllipse(ink,null,new Point(16,16),8,8); dc.DrawEllipse(dark,null,new Point(16,16),4,4); }
        }
        group.Freeze(); var result = new DrawingImage(group); result.Freeze(); return result;
    }
}
