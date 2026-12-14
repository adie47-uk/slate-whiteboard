using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Slate.Core;

namespace Slate.App;

public enum BoardTool { Pen, Highlighter, Eraser, Select, Line, Arrow, Rectangle, Ellipse, Text, Hand }

public sealed class BoardSurface : FrameworkElement
{
    public BoardPage? Page { get; private set; }
    public BoardTool Tool { get; set; } = BoardTool.Pen;
    public string InkColor { get; set; } = "#243247";
    public double Thickness { get; set; } = 3;
    public bool FillShapes { get; set; }
    public string FillColor { get; set; } = "#386F64";
    public double FillOpacity { get; set; } = 1;
    public double TextSize { get; set; } = 24;
    public bool Playback { get; set; }
    public int VisibleItems { get; set; }
    public int PartialPoints { get; set; }
    public IReadOnlyList<BoardItem> ReplayOrder { get; set; } = [];
    private CanvasView? replayView;
    private readonly CanvasView emptyView = new();
    private CanvasView Camera => replayView ?? Page?.View ?? emptyView;
    public double Zoom => Camera.Zoom;
    public List<BoardItem> Selected { get; } = [];
    public event Action? EditStarted;
    public event Action? Edited;
    public event Action? SelectionChanged;
    public event Action<Point>? TextRequested;
    public event Action? ViewChanged;
    private BoardItem? draft;
    private Point start, previous, previousScreen;
    private bool dragging, changed, editBegun, resizing, marquee;
    private int? activeStylusId;
    private bool StylusActive => activeStylusId.HasValue;
    private Rect marqueeRect;
    private List<BoardItem> originals = [];
    private bool eraseGesture;
    private MouseButton? mouseGestureButton;
    private bool styleEdit, styleUndoStarted;
    public CanvasPoint ViewCenter => new(Camera.CenterX, Camera.CenterY);

    public BoardSurface()
    {
        Focusable = true; ClipToBounds = true;
        IsManipulationEnabled = false;
        Stylus.SetIsPressAndHoldEnabled(this, false);
        Stylus.SetIsFlicksEnabled(this, false);
        Stylus.SetIsTapFeedbackEnabled(this, false);
        Stylus.SetIsTouchFeedbackEnabled(this, false);
        LostMouseCapture += (_, _) => { if (dragging && !StylusActive) End(); mouseGestureButton = null; };
        LostStylusCapture += (_, _) => { if (StylusActive && dragging) End(); activeStylusId = null; };
    }

    public void SetPage(BoardPage page)
    {
        FinishGesture(); Page = page; replayView = null; Selected.Clear();
        if (!page.View.IsSet && ActualWidth > 0 && ActualHeight > 0) FitDrawing(false);
        SelectionChanged?.Invoke(); InvalidateVisual();
    }

    public Point ToCanvas(Point screen)
    {
        var point = Camera.ToWorld(screen.X, screen.Y, ActualWidth, ActualHeight);
        return new Point(point.X, point.Y);
    }

    public void PanBy(double x, double y)
    {
        if (Page is null) return;
        Camera.Pan(x, y); ViewChanged?.Invoke(); InvalidateVisual();
    }

    public void SetViewCenter(double? x = null, double? y = null)
    {
        if (Page is null) return;
        FinishGesture();
        Camera.CenterX = x ?? Camera.CenterX; Camera.CenterY = y ?? Camera.CenterY; Camera.IsSet = true;
        ViewChanged?.Invoke(); InvalidateVisual();
    }

    public void SetZoom(double zoom, Point? anchor = null)
    {
        if (Page is null) return;
        FinishGesture();
        var point = anchor ?? new Point(ActualWidth / 2, ActualHeight / 2);
        Camera.ZoomAt(zoom, point.X, point.Y, ActualWidth, ActualHeight);
        ViewChanged?.Invoke(); InvalidateVisual();
    }

    public void FitDrawing(bool notify = true)
    {
        if (Page is null) return;
        Camera.Fit(BoardRenderer.ContentBounds(Page), ActualWidth, ActualHeight);
        if (notify) ViewChanged?.Invoke();
        InvalidateVisual();
    }

    public void FrameReplay()
    {
        if (Page is null) return;
        replayView = new CanvasView();
        replayView.Fit(BoardRenderer.ContentBounds(Page), ActualWidth, ActualHeight);
        InvalidateVisual();
    }
    public void RestoreEditingView() { replayView = null; InvalidateVisual(); }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        if (Page is not null && !Page.View.IsSet) FitDrawing(false);
        InvalidateVisual();
    }

    public void FinishGesture()
    {
        if (dragging) End();
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (IsStylusCaptured) ReleaseStylusCapture();
        activeStylusId = null; mouseGestureButton = null;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (Page is null) return;
        var viewport = Camera.VisibleBounds(ActualWidth, ActualHeight);
        BoardRenderer.DrawViewport(dc, Page, ActualWidth, ActualHeight, viewport.X, viewport.Y, Zoom, Playback ? VisibleItems : null, Playback ? PartialPoints : null, Playback ? ReplayOrder : null);
        if (Playback) return;
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight)));
        dc.PushTransform(new ScaleTransform(Zoom, Zoom));
        if (draft is not null) BoardRenderer.DrawItem(dc, draft, null, viewport.X, viewport.Y);
        var selectionPen = new Pen(BoardRenderer.Brush("#4A9B8B"), 1.5 / Zoom) { DashStyle = DashStyles.Dash };
        foreach (var item in Selected)
        {
            var r = BoardRenderer.Bounds(item); r.Offset(-viewport.X, -viewport.Y); r.Inflate(5 / Zoom, 5 / Zoom);
            dc.DrawRectangle(null, selectionPen, r);
            if (Selected.Count == 1 && item.Kind != ItemKind.Ink)
            {
                var handle = HandleRect(item); handle.Offset(-viewport.X, -viewport.Y);
                dc.DrawRoundedRectangle(Brushes.White, new Pen(BoardRenderer.Brush("#386F64"), 1.5 / Zoom), handle, 2 / Zoom, 2 / Zoom);
            }
        }
        if (marquee) { var r = marqueeRect; r.Offset(-viewport.X, -viewport.Y); dc.DrawRectangle(BoardRenderer.Brush("#4A9B8B", .08), selectionPen, r); }
        dc.Pop(); dc.Pop();
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.StylusDevice is not null || e.ChangedButton is not (MouseButton.Left or MouseButton.Middle or MouseButton.Right)) return;
        if (Playback && e.ChangedButton == MouseButton.Left && Tool != BoardTool.Hand) return;
        if (dragging) { e.Handled = true; return; }
        Focus(); CaptureMouse();
        mouseGestureButton = e.ChangedButton;
        Begin(e.GetPosition(this), .5f, false, e.ChangedButton is MouseButton.Middle or MouseButton.Right);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (e.StylusDevice is null && dragging && !StylusActive) Move(e.GetPosition(this), .5f);
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.StylusDevice is not null || StylusActive || mouseGestureButton != e.ChangedButton) return;
        if (dragging) { Move(e.GetPosition(this), .5f); End(); }
        mouseGestureButton = null;
        ReleaseMouseCapture(); e.Handled = true;
    }

    protected override void OnStylusDown(StylusDownEventArgs e)
    {
        base.OnStylusDown(e);
        if (Playback || e.StylusDevice.TabletDevice.Type == TabletDeviceType.Touch) return;
        if (StylusActive) { e.Handled = true; return; }
        Focus();
        BeginPen(e.StylusDevice.Id, PenSamples.Read(e.GetPosition(this), e.GetStylusPoints(this)), e.Inverted);
        if (StylusActive && dragging) CaptureStylus();
        e.Handled = true;
    }

    protected override void OnStylusMove(StylusEventArgs e)
    {
        base.OnStylusMove(e);
        if (activeStylusId != e.StylusDevice.Id) return;
        MovePen(e.StylusDevice.Id, PenSamples.Read(e.GetPosition(this), e.GetStylusPoints(this)), e.StylusDevice.InAir);
        e.Handled = true;
    }

    protected override void OnStylusUp(StylusEventArgs e)
    {
        base.OnStylusUp(e);
        if (activeStylusId != e.StylusDevice.Id) return;
        EndPen(e.StylusDevice.Id, PenSamples.Read(e.GetPosition(this), e.GetStylusPoints(this)));
        ReleaseStylusCapture(); e.Handled = true;
    }

    internal void BeginPen(int deviceId, IReadOnlyList<PenSample> samples, bool inverted = false)
    {
        if (Page is null || Playback || StylusActive || samples.Count == 0) return;
        FinishGesture();
        activeStylusId = deviceId;
        Begin(samples[0].Position, samples[0].Pressure, inverted, false);
        foreach (var sample in samples.Skip(1)) Move(sample.Position, sample.Pressure);
        if (!dragging) activeStylusId = null;
    }

    internal void MovePen(int deviceId, IReadOnlyList<PenSample> samples, bool inAir = false)
    {
        if (activeStylusId != deviceId || !dragging || inAir) return;
        foreach (var sample in samples) Move(sample.Position, sample.Pressure);
    }

    internal void EndPen(int deviceId, IReadOnlyList<PenSample> samples)
    {
        if (activeStylusId != deviceId) return;
        // Some tablets deliver the final position only with pen-up.
        MovePen(deviceId, samples);
        if (dragging) End();
        activeStylusId = null;
    }

    private bool panning;
    private Rect HandleRect(BoardItem item)
    {
        var size = 10 / Zoom;
        if (item.Kind is ItemKind.Line or ItemKind.Arrow) return new Rect(item.X + item.Width - size / 2, item.Y + item.Height - size / 2, size, size);
        var bounds = BoardRenderer.Bounds(item); return new Rect(bounds.Right, bounds.Bottom, size, size);
    }
    private void Begin(Point point, float pressure, bool inverted, bool middle)
    {
        if (Page is null || Playback && !middle && Tool != BoardTool.Hand) return;
        previousScreen = point;
        start = previous = ToCanvas(point); dragging = true; changed = editBegun = resizing = marquee = false;
        panning = Tool == BoardTool.Hand || middle;
        eraseGesture = inverted || Tool == BoardTool.Eraser;
        if (panning) { Cursor = Cursors.ScrollAll; return; }
        if (eraseGesture) { Erase(start); return; }
        if (Tool == BoardTool.Text) { dragging = false; ReleaseMouseCapture(); ReleaseStylusCapture(); TextRequested?.Invoke(start); return; }
        if (Tool == BoardTool.Select)
        {
            if (Selected.Count == 1 && Selected[0].Kind != ItemKind.Ink)
            {
                var handle = HandleRect(Selected[0]); handle.Inflate(5 / Zoom, 5 / Zoom);
                resizing = handle.Contains(start);
            }
            if (!resizing)
            {
                var hit = Page.Items.LastOrDefault(i => BoardRenderer.Hit(i, start, 6 / Zoom));
                if (hit is null)
                {
                    if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) Selected.Clear();
                    marquee = true; marqueeRect = new Rect(start, start);
                }
                else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
                { if (!Selected.Remove(hit)) Selected.Add(hit); }
                else if (!Selected.Contains(hit)) { Selected.Clear(); Selected.Add(hit); }
            }
            originals = Selected.Select(i => i.Copy()).ToList();
            SelectionChanged?.Invoke(); InvalidateVisual(); return;
        }
        Selected.Clear(); SelectionChanged?.Invoke();
        var kind = Tool switch { BoardTool.Line => ItemKind.Line, BoardTool.Arrow => ItemKind.Arrow, BoardTool.Rectangle => ItemKind.Rectangle, BoardTool.Ellipse => ItemKind.Ellipse, _ => ItemKind.Ink };
        draft = new BoardItem { Kind = kind, X = start.X, Y = start.Y, Color = InkColor, Thickness = Tool == BoardTool.Highlighter ? Thickness * 5 : Thickness, Highlighter = Tool == BoardTool.Highlighter, Filled = FillShapes, FillColor = FillColor, FillOpacity = FillOpacity };
        if (kind == ItemKind.Ink) draft.Points.Add(new InkPoint(start.X, start.Y, pressure));
        InvalidateVisual();
    }

    private void BeginEdit() { if (!editBegun) { EditStarted?.Invoke(); editBegun = true; } }
    private void Move(Point point, float pressure)
    {
        if (Page is null || !dragging) return;
        if (panning) { var delta = point - previousScreen; PanBy(delta.X, delta.Y); previousScreen = point; return; }
        point = ToCanvas(point);
        if (eraseGesture) { Erase(point); return; }
        if (Tool == BoardTool.Select)
        {
            if (marquee) { marqueeRect = new Rect(start, point); InvalidateVisual(); return; }
            if (Selected.Count == 0 || (point - previous).Length < .2 / Zoom) return;
            BeginEdit();
            var dx = point.X - start.X; var dy = point.Y - start.Y;
            for (var i = 0; i < Selected.Count; i++)
            {
                var item = Selected[i]; var original = originals[i];
                if (resizing)
                {
                    if (item.Kind is ItemKind.Line or ItemKind.Arrow)
                    {
                        item.Width = original.Width + dx; item.Height = original.Height + dy;
                        continue;
                    }
                    var r = BoardRenderer.Bounds(original);
                    item.X = r.Left; item.Y = r.Top;
                    item.Width = Math.Max(15, r.Width + dx);
                    item.Height = Math.Max(15, r.Height + dy);
                    if (item.Kind == ItemKind.Image && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) item.Height = item.Width * r.Height / Math.Max(1, r.Width);
                }
                else
                {
                    item.X = original.X + dx; item.Y = original.Y + dy;
                    if (item.Kind == ItemKind.Ink)
                    {
                        item.Points = original.Points.Select(p => p with { X = p.X + dx, Y = p.Y + dy }).ToList();
                        BoardRenderer.InvalidateInk(item);
                    }
                }
            }
            changed = true; previous = point; InvalidateVisual(); return;
        }
        if (draft is null) return;
        if (draft.Kind == ItemKind.Ink)
        {
            if ((point - previous).Length < .6 / Zoom) return;
            draft.Points.Add(new InkPoint(point.X, point.Y, pressure));
            BoardRenderer.InvalidateInk(draft);
        }
        else
        {
            var dx = point.X - start.X; var dy = point.Y - start.Y;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                if (draft.Kind is ItemKind.Line or ItemKind.Arrow)
                {
                    var length = Math.Sqrt(dx * dx + dy * dy); var angle = Math.Round(Math.Atan2(dy, dx) / (Math.PI / 4)) * (Math.PI / 4);
                    dx = length * Math.Cos(angle); dy = length * Math.Sin(angle);
                }
                else { var size = Math.Max(Math.Abs(dx), Math.Abs(dy)); dx = Math.CopySign(size, dx); dy = Math.CopySign(size, dy); }
            }
            draft.Width = dx; draft.Height = dy;
        }
        previous = point; InvalidateVisual();
    }

    private void Erase(Point point)
    {
        if (Page is null) return;
        var hits = Page.Items.Where(i => BoardRenderer.Hit(i, point, Math.Max(8 / Zoom, Thickness * 2))).ToList();
        if (hits.Count == 0) return;
        BeginEdit();
        foreach (var hit in hits) Page.Items.Remove(hit);
        Selected.Clear(); changed = true; InvalidateVisual();
    }

    private void End()
    {
        if (!dragging) return;
        dragging = false;
        if (draft is not null && Page is not null)
        {
            if (draft.Kind == ItemKind.Ink || Math.Abs(draft.Width) + Math.Abs(draft.Height) > 3 / Zoom)
            {
                BeginEdit(); Page.Items.Add(draft); changed = true;
            }
            draft = null;
        }
        if (marquee && Page is not null)
        {
            foreach (var item in Page.Items.Where(i => marqueeRect.IntersectsWith(BoardRenderer.Bounds(i))))
                if (!Selected.Contains(item)) Selected.Add(item);
            marquee = false;
        }
        Cursor = Tool == BoardTool.Hand ? Cursors.ScrollAll : Tool == BoardTool.Select ? Cursors.Arrow : Cursors.Cross;
        if (changed) Edited?.Invoke();
        SelectionChanged?.Invoke(); InvalidateVisual();
    }

    public void SelectAll()
    {
        if (Page is null || Playback) return;
        FinishGesture(); Selected.Clear(); Selected.AddRange(Page.Items); SelectionChanged?.Invoke(); InvalidateVisual();
    }
    public void BeginStyleEdit() { styleEdit = true; styleUndoStarted = false; }
    public void EndStyleEdit() { styleEdit = styleUndoStarted = false; }
    public void ApplyShapeFill(bool? filled = null, string? color = null, double? opacity = null)
    {
        if (Playback || Page is null) return;
        var targets = Selected.Where(i => i.Kind is ItemKind.Rectangle or ItemKind.Ellipse)
            .Where(i => filled.HasValue && i.Filled != filled || color is not null && i.FillColor != color || opacity.HasValue && i.FillOpacity != opacity).ToList();
        if (targets.Count == 0) return;
        if (!styleEdit || !styleUndoStarted) { EditStarted?.Invoke(); styleUndoStarted = true; }
        foreach (var item in targets)
        {
            if (filled.HasValue) item.Filled = filled.Value;
            if (color is not null) item.FillColor = color;
            if (opacity.HasValue) item.FillOpacity = opacity.Value;
        }
        Edited?.Invoke(); InvalidateVisual();
    }
    public void ApplyShapeOutline(string color)
    {
        if (Playback) return;
        var targets = Selected.Where(i => i.Kind is ItemKind.Rectangle or ItemKind.Ellipse && i.Color != color).ToList();
        if (targets.Count == 0) return;
        EditStarted?.Invoke(); foreach (var item in targets) { item.FillColor ??= item.Color; item.Color = color; }
        Edited?.Invoke(); InvalidateVisual();
    }
    public void ClearSelection() { Selected.Clear(); SelectionChanged?.Invoke(); InvalidateVisual(); }
    public void DeleteSelected()
    {
        if (Page is null || Selected.Count == 0 || Playback) return;
        EditStarted?.Invoke(); foreach (var item in Selected) Page.Items.Remove(item); Selected.Clear(); Edited?.Invoke(); SelectionChanged?.Invoke(); InvalidateVisual();
    }
    public void Nudge(double dx, double dy)
    {
        if (Selected.Count == 0 || Playback) return;
        EditStarted?.Invoke();
        foreach (var item in Selected)
        {
            item.X += dx; item.Y += dy;
            if (item.Kind == ItemKind.Ink) { item.Points = item.Points.Select(p => p with { X = p.X + dx, Y = p.Y + dy }).ToList(); BoardRenderer.InvalidateInk(item); }
        }
        Edited?.Invoke(); InvalidateVisual();
    }
    public void DuplicateSelected()
    {
        if (Selected.Count == 0 || Page is null || Playback) return;
        EditStarted?.Invoke(); var copies = Selected.Select(i => i.Copy()).ToList();
        foreach (var item in copies)
        {
            item.Id = Guid.NewGuid(); item.CreatedOrder = DateTime.UtcNow.Ticks; item.X += 20; item.Y += 20;
            if (item.Kind == ItemKind.Ink) item.Points = item.Points.Select(p => p with { X = p.X + 20, Y = p.Y + 20 }).ToList();
            Page.Items.Add(item);
        }
        Selected.Clear(); Selected.AddRange(copies); Edited?.Invoke(); SelectionChanged?.Invoke(); InvalidateVisual();
    }
}
