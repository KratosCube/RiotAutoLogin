using RiotAutoLogin.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;

namespace RiotAutoLogin.Controls;

internal sealed class PurchaseTimeline : FrameworkElement
{
    private readonly DrawingViewport _viewport;
    internal ItemChange[] Entries { get; set; } = Array.Empty<ItemChange>();
    internal int PlayerId { get; set; }
    internal int? OpponentId { get; set; }
    internal string PlayerName { get; set; } = "Player";
    internal string OpponentName { get; set; } = "Opponent";
    internal ImageSource? PlayerPortrait { get; set; }
    internal ImageSource? OpponentPortrait { get; set; }
    internal IReadOnlyDictionary<int, string> Names { get; set; } = new Dictionary<int, string>();
    internal int Duration { get; set; } = 1;
    internal int FocusStart { get; set; }
    internal int FocusEnd { get; set; } = 120;
    internal string CountLabel { get; set; } = "purchases";
    internal double CursorSeconds { get; set; }
    internal ItemChange? SelectedEntry { get; private set; }
    internal event Action<ItemChange>? EntrySelected;
    internal Rect PlotBounds { get; private set; }
    internal int SceneBuildCount { get; private set; }
    internal int ClusterCount => _hits.Count;
    internal Rect[] HitBounds => _hits.Select(h => h.Bounds).ToArray();
    private sealed record Hit(Rect Bounds, ItemChange[] Entries);
    private readonly List<Hit> _hits = new();
    private readonly Dictionary<int, ImageSource> _images = new();
    private int _imageRevision;
    private readonly record struct SceneKey(Size Size, double Dpi, string Culture, Brush Text, Brush Muted, ItemChange[] Entries,
        int Player, int? Opponent, int Duration, string PlayerName, string OpponentName, ImageSource? PlayerImage, ImageSource? OpponentImage, int Revision, ItemChange? Selected, int FocusStart, int FocusEnd, string CountLabel);
    private SceneKey? _key;
    private DrawingGroup? _scene;
    private Point? _hover;
    private int _hoverIndex = -1;
    internal void ClearImages() { _images.Clear(); _imageRevision++; SelectedEntry = null; InvalidateVisual(); }
    internal void SetImage(int id, ImageSource source) { if (!_images.TryGetValue(id, out var old) || !ReferenceEquals(old, source)) { _images[id] = source; _imageRevision++; InvalidateVisual(); } }
    internal PurchaseTimeline()
    {
        _viewport = new DrawingViewport(this);
        Height = 194; MinWidth = 280; Focusable = true; ClipToBounds = true;
        AutomationProperties.SetName(this, "Player and opponent item changes on a shared game timeline");
        AutomationProperties.SetHelpText(this, "Click an icon stack to cycle every transaction. Left/Right moves between item changes; Home/End jumps to the first/last; Enter selects. Details stay below the axis.");
        MouseMove += (_, e) => { var point = e.GetPosition(this); _hover = point; int next = _hits.FindIndex(h => h.Bounds.Contains(point)); if (next != _hoverIndex) { _hoverIndex = next; InvalidateVisual(); } };
        MouseLeave += (_, _) => { _hover = null; if (_hoverIndex >= 0) { _hoverIndex = -1; InvalidateVisual(); } };
        MouseLeftButtonDown += (_, e) => { if (ChooseAt(e.GetPosition(this))) { Focus(); e.Handled = true; } };
        KeyDown += (_, e) =>
        {
            if (Entries.Length == 0) return;
            int at = SelectedEntry == null ? -1 : Array.IndexOf(Entries, SelectedEntry);
            if (e.Key is Key.Left or Key.Right or Key.Home or Key.End)
            {
                int next = e.Key == Key.Home ? 0 : e.Key == Key.End ? Entries.Length - 1 : Math.Clamp(at + (e.Key == Key.Left ? -1 : 1), 0, Entries.Length - 1);
                Select(Entries[next]); e.Handled = true;
            }
            else if (e.Key == Key.Enter && at >= 0) { EntrySelected?.Invoke(Entries[at]); e.Handled = true; }
        };
    }
    internal void SelectEntry(ItemChange entry) { if (Entries.Contains(entry)) Select(entry); }
    internal void ResetSelection() { SelectedEntry = null; InvalidateVisual(); }
    private void Select(ItemChange entry) { SelectedEntry = entry; EntrySelected?.Invoke(entry); InvalidateVisual(); }
    internal bool ChooseAt(Point point)
    {
        var hit = _hits.FirstOrDefault(h => h.Bounds.Contains(point)); if (hit == null) return false;
        int at = Array.IndexOf(hit.Entries, SelectedEntry); Select(hit.Entries[(at + 1) % hit.Entries.Length]); return true;
    }
    private string Name(int id) => id == 0 ? "none" : Names.TryGetValue(id, out string? name) && !string.IsNullOrEmpty(name) ? name : "Item " + id;
    private static string Clock(int seconds) => $"{seconds / 60:00}:{seconds % 60:00}";
    protected override void OnRender(DrawingContext dc) { base.OnRender(dc); if (_scene == null || _viewport.CanDraw()) DrawTo(dc); }
    internal void DrawTo(DrawingContext dc)
    {
        if (ActualWidth < 220) return;
        var text = (Brush)FindResource("TextColorBrush"); var muted = (Brush)FindResource("MutedTextBrush");
        FormattedText Text(string value, Brush brush, int size = 10) => new(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var key = new SceneKey(RenderSize, VisualTreeHelper.GetDpi(this).PixelsPerDip, CultureInfo.CurrentCulture.Name, text, muted, Entries, PlayerId, OpponentId, Duration, PlayerName, OpponentName, PlayerPortrait, OpponentPortrait, _imageRevision, SelectedEntry, FocusStart, FocusEnd, CountLabel);
        if (_scene == null || key != _key) { _key = key; _scene = new(); _hits.Clear(); using (var scene = _scene.Open()) DrawScene(scene); SceneBuildCount++; }
        dc.DrawDrawing(_scene);
        double cursor = PlotBounds.Left + Math.Clamp(CursorSeconds / Math.Max(1, Duration), 0, 1) * PlotBounds.Width;
        dc.DrawLine(new Pen(text, 1) { DashStyle = DashStyles.Dash }, new Point(cursor, PlotBounds.Top), new Point(cursor, PlotBounds.Bottom));
        var hovered = _hover is { } p ? _hits.FirstOrDefault(h => h.Bounds.Contains(p)) : null;
        var active = hovered ?? (SelectedEntry == null ? null : _hits.FirstOrDefault(h => h.Entries.Contains(SelectedEntry)));
        var entry = active?.Entries.FirstOrDefault(e => e == SelectedEntry) ?? active?.Entries.FirstOrDefault() ?? SelectedEntry;
        string detail = entry == null ? "+ bought   − sold   ↶ undo   × used/replaced" :
            $"{Clock(entry.Seconds)} · {(entry.PlayerId == PlayerId ? PlayerName : OpponentName)} · {entry.Action}: " +
            (entry.Kind == "ITEM_UNDO" ? $"{Name(entry.BeforeItem)} → {Name(entry.Item)}" : entry.Item > 0 ? Name(entry.Item) : "unknown item");
        var label = Text(detail, text, 11); label.MaxTextWidth = Math.Max(50, ActualWidth - 4); label.MaxTextHeight = 16; label.Trimming = TextTrimming.CharacterEllipsis;
        dc.DrawText(label, new Point(2, 150));
        int position = active == null ? 0 : Math.Max(0, Array.IndexOf(active.Entries, entry));
        string guide = active?.Entries.Length > 1 ? $"{position + 1}/{active.Entries.Length} {CountLabel} · select to cycle" : "Select a marker to inspect its items below";
        var help = Text(guide, muted, 11); help.MaxTextWidth = Math.Max(50, ActualWidth - 4); help.MaxTextHeight = 16; help.Trimming = TextTrimming.CharacterEllipsis; dc.DrawText(help, new Point(2, 173));
        AutomationProperties.SetItemStatus(this, detail + ". " + guide);
    }
    private void DrawScene(DrawingContext dc)
    {
        var text = (Brush)FindResource("TextColorBrush"); var muted = (Brush)FindResource("MutedTextBrush"); var border = (Brush)FindResource("BorderBrush");
        var blue = new SolidColorBrush(Color.FromRgb(90, 193, 244)); var red = new SolidColorBrush(Color.FromRgb(242, 165, 133));
        FormattedText Text(string value, Brush brush, int size = 10) => new(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        void Write(string value, double x, double y, Brush brush, int size = 10, double? width = null)
        { var t = Text(value, brush, size); if (width.HasValue) { t.MaxTextWidth = Math.Max(10, width.Value); t.Trimming = TextTrimming.CharacterEllipsis; } dc.DrawText(t, new Point(x, y)); }
        PlotBounds = new Rect(128, 10, Math.Max(10, ActualWidth - 146), 104);
        double X(double seconds) => PlotBounds.Left + Math.Clamp(seconds / Math.Max(1, Duration), 0, 1) * PlotBounds.Width;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(12, 20, 29)), null, PlotBounds, 5, 5);
        int raw = Math.Max(1, (int)Math.Ceiling(Duration / 60.0 / Math.Max(2, PlotBounds.Width / 90)));
        int step = new[] { 1, 2, 5, 10, 15, 20, 30, 60 }.FirstOrDefault(n => n >= raw, raw);
        for (int minute = 0; minute <= Duration / 60; minute += step)
        { double x = X(minute * 60); dc.DrawLine(new Pen(border, 1), new Point(x, PlotBounds.Top), new Point(x, PlotBounds.Bottom)); var t = Text(minute + "m", muted); dc.DrawText(t, new Point(Math.Clamp(x - t.Width / 2, PlotBounds.Left, PlotBounds.Right - t.Width), PlotBounds.Bottom + 8)); }
        for (int row = 0; row < 2; row++)
        {
            double y = PlotBounds.Top + 26 + row * 52; int? id = row == 0 ? PlayerId : OpponentId;
            var color = row == 0 ? blue : red; var portrait = row == 0 ? PlayerPortrait : OpponentPortrait;
            if (portrait != null) dc.DrawImage(portrait, new Rect(0, y - 16, 28, 28));
            Write(row == 0 ? PlayerName : OpponentId.HasValue ? OpponentName : "No opponent", 36, y - 18, color, 11, 82);
            Write(Entries.Count(e => e.PlayerId == id) + " " + CountLabel, 36, y + 1, muted, 11, 82);
            dc.DrawLine(new Pen(border, .7), new Point(PlotBounds.Left, y + 26), new Point(PlotBounds.Right, y + 26));
        }
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(25, 90, 193, 244)), null, new Rect(X(FocusStart), PlotBounds.Top, Math.Max(1, X(FocusEnd) - X(FocusStart)), PlotBounds.Height));
        int bins = Math.Max(1, (int)(PlotBounds.Width / 44));
        foreach (var group in Entries.GroupBy(e => (Row: e.PlayerId == PlayerId ? 0 : 1, Bin: Math.Min(bins - 1, (int)((X(e.Seconds) - PlotBounds.Left) / PlotBounds.Width * bins)))))
        {
            var entries = group.ToArray(); var entry = entries.FirstOrDefault(e => e == SelectedEntry) ?? entries[0];
            double x = PlotBounds.Left + (group.Key.Bin + .5) / bins * PlotBounds.Width, y = PlotBounds.Top + 26 + group.Key.Row * 52;
            var rect = new Rect(x - 15, y - 15, 30, 30);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(28, 43, 58)), new Pen(entry == SelectedEntry ? text : border, entry == SelectedEntry ? 2 : 1), rect, 4, 4);
            if (entries.Length == 1)
            {
                if (_images.TryGetValue(entry.IconId, out var image)) dc.DrawImage(image, new Rect(x - 14, y - 14, 28, 28));
                else Write(entry.IconId > 0 ? entry.IconId.ToString() : "?", x - 12, y - 6, muted, 9);
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(12, 20, 29)), null, new Rect(x - 17, y + 6, 14, 14), 3, 3); Write(entry.Symbol, x - 15, y + 4, text, 11);
            }
            else
            {
                // A count represents the whole group; showing one arbitrary item hid its contents.
                var count = Text(entries.Length.ToString(), text, 14); dc.DrawText(count, new Point(x - count.Width / 2, y - 12));
                var caption = Text(CountLabel == "purchases" ? "buys" : "events", muted, 8); dc.DrawText(caption, new Point(x - caption.Width / 2, y + 4));
            }
            double first = X(entries.Min(e => e.Seconds)), last = X(entries.Max(e => e.Seconds));
            dc.DrawLine(new Pen(group.Key.Row == 0 ? blue : red, 1), new Point(first, y + 24), new Point(Math.Max(first + 1, last), y + 24));
            dc.DrawLine(new Pen(border, .8), new Point(x, y + 16), new Point((first + last) / 2, y + 24));
            _hits.Add(new(new Rect(x - 18, y - 22, 42, 44), entries));
        }
    }
}
