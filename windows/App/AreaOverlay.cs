using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Navi.Core;
using Forms = System.Windows.Forms;

namespace Navi.App;

public sealed class AreaOverlay : Forms.Form
{
    public const int DimKeep = 145;

    private const int WmDpiChanged = 0x02E0;
    private static readonly TimeSpan GraceAfterOpen = TimeSpan.FromMilliseconds(400);
    private const int LabelGap = 6;
    private const int LabelPadX = 6;
    private const int LabelPadY = 3;
    private const double GlideMs = 140;
    private const double RingRadius = 8;

    private static readonly Color Guide = Color.FromArgb(255, 150, 150, 150);
    private static readonly Color LabelBack = Color.FromArgb(255, 30, 30, 30);
    private static readonly Color Purple = Color.FromArgb(255, 139, 92, 246);
    private static readonly Color PillBack = Color.FromArgb(217, 22, 20, 30);

    private readonly Pen guidePen = new(Guide);
    private readonly Pen framePen = new(Color.White);
    private readonly SolidBrush labelBrush = new(LabelBack);
    private readonly Font labelFont = new("Segoe UI Variable Text", 9f, FontStyle.Regular, GraphicsUnit.Point);
    private readonly Font nameFont = new("Segoe UI Variable Text", 9f, FontStyle.Bold, GraphicsUnit.Point);
    private readonly Font monoFont = new("Cascadia Mono, Consolas", 7.5f, FontStyle.Regular, GraphicsUnit.Point);
    private readonly Forms.Timer glideTimer = new() { Interval = 8 };
    private Frame? frozen;
    private Frame? dim;
    private PixelRect screen;
    private IReadOnlyList<OnScreenWindow> windows = [];
    private OnScreenWindow? hovered;
    private RectangleF? highlight;
    private RectangleF glideFrom;
    private RectangleF glideTo;
    private long glideStart;
    private bool windowMode;
    private Point? start;
    private Point mouse;
    private long started;
    private Side? magnifierSide;
    private Rectangle magnifierDrawn;
    private Rectangle labelDrawn;
    private Rectangle pillDrawn;
    private Region dirty = new();
    private long shownAt;

    public AreaOverlay()
    {
        AutoScaleMode = Forms.AutoScaleMode.None;
        FormBorderStyle = Forms.FormBorderStyle.None;
        StartPosition = Forms.FormStartPosition.Manual;
        ShowInTaskbar = false;
        KeyPreview = true;
        Cursor = Forms.Cursors.Cross;
        Text = "Navi Capture";
        SetStyle(Forms.ControlStyles.AllPaintingInWmPaint | Forms.ControlStyles.UserPaint | Forms.ControlStyles.Opaque, true);
        SetStyle(Forms.ControlStyles.OptimizedDoubleBuffer, false);
        glideTimer.Tick += (_, _) => GlideStep();
        _ = Handle;
    }

    public event EventHandler<PixelRect>? Selected;

    public event EventHandler? Cancelled;

    public event EventHandler<Color>? ColorPicked;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool ColorMode { get; private set; }

    public bool Active => frozen is not null;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public OnScreenWindow? PickedWindow { get; private set; }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool PickWindows { get; set; } = true;

    public void SetWindowMode(bool on)
    {
        if (start is not null) return;
        windowMode = on;
        Cursor = windowMode ? Forms.Cursors.Hand : Forms.Cursors.Cross;
        Invalidate();
    }

    public void SetPickWindows(bool on)
    {
        PickWindows = on;
        if (!on)
        {
            SetWindowMode(false);
            HideHighlight();
        }
        Invalidate();
    }

    public void Begin(Frame frozen, Frame dim, PixelRect screen, IReadOnlyList<OnScreenWindow> windows, long started, bool colorMode = false)
    {
        ColorMode = colorMode;
        PickedWindow = null;
        this.frozen = frozen ?? throw new ArgumentNullException(nameof(frozen));
        this.dim = dim ?? throw new ArgumentNullException(nameof(dim));
        this.screen = screen;
        this.windows = (windows ?? []).Select(w => w with { Bounds = new PixelRect(w.Bounds.X - screen.X, w.Bounds.Y - screen.Y, w.Bounds.Width, w.Bounds.Height) }).ToList();
        this.started = started;
        start = null;
        windowMode = false;
        PickWindows = true;
        Cursor = Forms.Cursors.Cross;
        magnifierSide = null;
        labelDrawn = Rectangle.Empty;
        magnifierDrawn = Rectangle.Empty;
        pillDrawn = Rectangle.Empty;
        mouse = new Point(Forms.Cursor.Position.X - screen.X, Forms.Cursor.Position.Y - screen.Y);
        hovered = colorMode ? null : WindowPick.At(this.windows, mouse.X, mouse.Y);
        highlight = hovered is null ? null : ToRect(hovered.Bounds);
        glideTimer.Stop();
        shownAt = System.Diagnostics.Stopwatch.GetTimestamp();
        Native.Place(Handle, screen.X, screen.Y, screen.Width, screen.Height);
        Show();
        Native.Place(Handle, screen.X, screen.Y, screen.Width, screen.Height);
        Invalidate();
        Activate();
        Native.BringToFront(Handle);
    }

    public void Cancel()
    {
        if (!Active) return;
        End();
        Cancelled?.Invoke(this, EventArgs.Empty);
    }

    protected override Forms.CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= 0x00000008 | 0x00000080;
            return parameters;
        }
    }

    protected override void WndProc(ref Forms.Message m)
    {
        if (m.Msg == WmDpiChanged)
        {
            m.Result = IntPtr.Zero;
            return;
        }
        base.WndProc(ref m);
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (Active && System.Diagnostics.Stopwatch.GetElapsedTime(shownAt) < GraceAfterOpen)
        {
            BeginInvoke(() =>
            {
                if (!Active) return;
                Activate();
                Native.BringToFront(Handle);
            });
        }
    }

    protected override void OnFormClosing(Forms.FormClosingEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.CloseReason == Forms.CloseReason.UserClosing)
        {
            e.Cancel = true;
            Cancel();
            return;
        }
        base.OnFormClosing(e);
    }

    protected override void OnKeyDown(Forms.KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.KeyCode == Forms.Keys.Escape) Cancel();
        if (ColorMode)
        {
            var step = e.Shift ? 10 : 1;
            var dx = e.KeyCode == Forms.Keys.Left ? -step : e.KeyCode == Forms.Keys.Right ? step : 0;
            var dy = e.KeyCode == Forms.Keys.Up ? -step : e.KeyCode == Forms.Keys.Down ? step : 0;
            if (dx != 0 || dy != 0) Native.SetCursor(mouse.X + screen.X + dx, mouse.Y + screen.Y + dy);
            if (e.KeyCode == Forms.Keys.Enter) PickColor(mouse);
            base.OnKeyDown(e);
            return;
        }
        if (e.KeyCode == Forms.Keys.Space && start is null && PickWindows)
        {
            windowMode = !windowMode;
            Cursor = windowMode ? Forms.Cursors.Hand : Forms.Cursors.Cross;
            InvalidateGuides(mouse);
        }
        base.OnKeyDown(e);
    }

    protected override void OnMouseDown(Forms.MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.Button == Forms.MouseButtons.Right)
        {
            Cancel();
            return;
        }
        if (e.Button == Forms.MouseButtons.Left && !ColorMode)
        {
            InvalidateGuides(mouse);
            start = e.Location;
        }
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(Forms.MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var before = mouse;
        mouse = e.Location;
        if (start is { } from && !windowMode && Selection.IsDrag(from.X, from.Y, mouse.X, mouse.Y))
        {
            if (highlight is not null) HideHighlight();
            InvalidateSelectionChange(Box(from, before), Box(from, mouse));
        }
        else if (start is null && !ColorMode)
        {
            if (!windowMode)
            {
                InvalidateGuides(before);
                InvalidateGuides(mouse);
            }
            Hover(PickWindows ? WindowPick.At(windows, mouse.X, mouse.Y) : null);
        }
        InvalidateMagnifier();
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(Forms.MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseUp(e);
        if (ColorMode && e.Button == Forms.MouseButtons.Left)
        {
            PickColor(e.Location);
            return;
        }
        if (e.Button != Forms.MouseButtons.Left || start is not { } from || frozen is null) return;
        start = null;
        var bounds = new PixelRect(0, 0, frozen.Width, frozen.Height);
        PixelRect rect;
        if (windowMode || !Selection.IsDrag(from.X, from.Y, e.X, e.Y))
        {
            var picked = PickWindows ? WindowPick.At(windows, e.X, e.Y) : null;
            if (picked is null)
            {
                Invalidate();
                return;
            }
            PickedWindow = picked;
            rect = Selection.Clamp(picked.Bounds, bounds);
        }
        else
        {
            rect = Selection.Clamp(Selection.FromDrag(from.X, from.Y, e.X, e.Y), bounds);
        }
        End();
        if (rect.IsEmpty) Cancelled?.Invoke(this, EventArgs.Empty);
        else Selected?.Invoke(this, rect);
    }

    protected override void OnInvalidated(Forms.InvalidateEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        dirty.Union(e.InvalidRect);
        base.OnInvalidated(e);
    }

    protected override void OnPaintBackground(Forms.PaintEventArgs e)
    {
    }

    protected override void OnPaint(Forms.PaintEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (frozen is null || dim is null) return;
        var paintStart = Timing.Now;
        var g = e.Graphics;
        var clip = e.ClipRectangle;
        using var changed = dirty;
        dirty = new Region();
        dirty.MakeEmpty();
        var dragging = Dragging(out var box);
        var lit = dragging ? box : highlight is { } h ? Rectangle.Round(h) : Rectangle.Empty;
        var hdc = g.GetHdc();
        try
        {
            Native.BitBlt(hdc, clip.X, clip.Y, clip.Width, clip.Height, dim.Dc, clip.X, clip.Y, Native.SrcCopy);
            var bright = Rectangle.Intersect(lit, clip);
            if (!bright.IsEmpty) Native.BitBlt(hdc, bright.X, bright.Y, bright.Width, bright.Height, frozen.Dc, bright.X, bright.Y, Native.SrcCopy);
        }
        finally
        {
            g.ReleaseHdc(hdc);
        }
        if (dragging)
        {
            g.DrawRectangle(framePen, box.X - 1, box.Y - 1, box.Width + 1, box.Height + 1);
            var label = LabelRect(box);
            if (changed.IsVisible(label)) DrawLabel(g, label, box);
            labelDrawn = label;
        }
        else
        {
            if (!windowMode && !ColorMode)
            {
                g.DrawLine(guidePen, clip.Left, mouse.Y, clip.Right, mouse.Y);
                g.DrawLine(guidePen, mouse.X, clip.Top, mouse.X, clip.Bottom);
            }
            if (highlight is { } ring && RingTouched(changed, ring)) DrawRing(g, ring);
        }
        DrawMagnifier(g, changed);
        if (started != 0)
        {
            Timing.Log("select → overlay painted", started);
            started = 0;
        }
        Timing.Log("overlay paint", paintStart);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            guidePen.Dispose();
            dirty.Dispose();
            framePen.Dispose();
            labelBrush.Dispose();
            labelFont.Dispose();
            nameFont.Dispose();
            monoFont.Dispose();
            glideTimer.Dispose();
        }
        base.Dispose(disposing);
    }

    private static Rectangle Box(Point from, Point to)
    {
        var box = Selection.FromDrag(from.X, from.Y, to.X, to.Y);
        return new Rectangle(box.X, box.Y, box.Width, box.Height);
    }

    private static RectangleF ToRect(PixelRect r) => new(r.X, r.Y, r.Width, r.Height);

    private static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        var d = radius * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private bool Dragging(out Rectangle box)
    {
        box = Rectangle.Empty;
        if (start is not { } from || windowMode || !Selection.IsDrag(from.X, from.Y, mouse.X, mouse.Y)) return false;
        box = Box(from, mouse);
        return true;
    }

    private float Scale() => Native.DpiAt(mouse.X + screen.X, mouse.Y + screen.Y) / 96f;

    private void End()
    {
        start = null;
        frozen = null;
        dim = null;
        hovered = null;
        highlight = null;
        glideTimer.Stop();
        windows = [];
        Hide();
    }

    private void Hover(OnScreenWindow? next)
    {
        if (next?.Handle == hovered?.Handle) return;
        hovered = next;
        if (next is null)
        {
            HideHighlight();
            return;
        }
        var target = ToRect(next.Bounds);
        if (highlight is not { } current)
        {
            highlight = target;
            InvalidateHighlight(target);
            return;
        }
        glideFrom = current;
        glideTo = target;
        glideStart = Timing.Now;
        glideTimer.Start();
    }

    private void HideHighlight()
    {
        glideTimer.Stop();
        if (highlight is { } old) InvalidateHighlight(old);
        highlight = null;
        hovered = null;
    }

    private void GlideStep()
    {
        var t = Math.Min(1, System.Diagnostics.Stopwatch.GetElapsedTime(glideStart).TotalMilliseconds / GlideMs);
        var eased = (float)(1 - Math.Pow(1 - t, 3));
        var old = highlight;
        var next = new RectangleF(
            glideFrom.X + ((glideTo.X - glideFrom.X) * eased),
            glideFrom.Y + ((glideTo.Y - glideFrom.Y) * eased),
            glideFrom.Width + ((glideTo.Width - glideFrom.Width) * eased),
            glideFrom.Height + ((glideTo.Height - glideFrom.Height) * eased));
        highlight = next;
        if (old is { } before) InvalidateHighlightChange(before, next);
        else InvalidateHighlight(next);
        if (t >= 1) glideTimer.Stop();
    }

    private void InvalidateHighlightChange(RectangleF before, RectangleF after)
    {
        var pad = RingPad();
        var a = Rectangle.Inflate(Rectangle.Round(before), pad, pad);
        var b = Rectangle.Inflate(Rectangle.Round(after), pad, pad);
        using (var changed = new Region(a))
        {
            changed.Xor(b);
            Invalidate(changed);
        }
        InvalidateFrame(a, pad * 2);
        InvalidateFrame(b, pad * 2);
        if (!pillDrawn.IsEmpty) Invalidate(pillDrawn);
        Invalidate(PillRect(after));
    }

    private void InvalidateHighlight(RectangleF r)
    {
        var pad = RingPad();
        Invalidate(Rectangle.Inflate(Rectangle.Round(r), pad, pad));
        if (!pillDrawn.IsEmpty) Invalidate(pillDrawn);
    }

    private int RingPad() => (int)Math.Ceiling(6 * Scale());

    private void InvalidateFrame(Rectangle r, int thickness)
    {
        Invalidate(new Rectangle(r.X, r.Y, r.Width, thickness));
        Invalidate(new Rectangle(r.X, r.Bottom - thickness, r.Width, thickness));
        Invalidate(new Rectangle(r.X, r.Y, thickness, r.Height));
        Invalidate(new Rectangle(r.Right - thickness, r.Y, thickness, r.Height));
    }

    private bool RingTouched(Region changed, RectangleF r)
    {
        var pad = RingPad();
        var outer = Rectangle.Inflate(Rectangle.Round(r), pad, pad);
        var band = pad * 2;
        return changed.IsVisible(new Rectangle(outer.X, outer.Y, outer.Width, band))
            || changed.IsVisible(new Rectangle(outer.X, outer.Bottom - band, outer.Width, band))
            || changed.IsVisible(new Rectangle(outer.X, outer.Y, band, outer.Height))
            || changed.IsVisible(new Rectangle(outer.Right - band, outer.Y, band, outer.Height))
            || changed.IsVisible(PillRect(r));
    }

    private void DrawRing(Graphics g, RectangleF r)
    {
        var scale = Scale();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Rounded(RectangleF.Inflate(r, 2 * scale, 2 * scale), (float)(RingRadius * scale)))
        {
            using var glow = new Pen(Color.FromArgb(70, Purple), 6 * scale);
            g.DrawPath(glow, path);
            using var ring = new Pen(Purple, 2.5f * scale);
            g.DrawPath(ring, path);
        }
        g.SmoothingMode = SmoothingMode.None;
        var pill = PillRect(r);
        pillDrawn = pill;
        if (pill.IsEmpty) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Rounded(pill, 9 * scale))
        {
            using var back = new SolidBrush(PillBack);
            g.FillPath(back, path);
            using var edge = new Pen(Color.FromArgb(31, 255, 255, 255));
            g.DrawPath(edge, path);
        }
        g.SmoothingMode = SmoothingMode.None;
        var (name, size, nameSize, _) = PillText(r);
        var x = pill.X + (int)(8 * scale);
        var y = pill.Y + ((pill.Height - nameSize.Height) / 2);
        Forms.TextRenderer.DrawText(g, name, nameFont, new Point(x, y), Color.White, Forms.TextFormatFlags.NoPadding);
        Forms.TextRenderer.DrawText(g, size, labelFont, new Point(x + nameSize.Width + (int)(7 * scale), y), Color.FromArgb(255, 160, 160, 165), Forms.TextFormatFlags.NoPadding);
    }

    private (string Name, string Size, Size NameSize, Size SizeSize) PillText(RectangleF r)
    {
        var name = hovered is null ? "Window" : WindowList.CachedAppName(hovered.ProcessId) ?? (hovered.Title.Length > 0 ? hovered.Title : "Window");
        var size = $"{(int)r.Width} × {(int)r.Height}";
        var nameSize = Forms.TextRenderer.MeasureText(name, nameFont, Size.Empty, Forms.TextFormatFlags.NoPadding);
        var sizeSize = Forms.TextRenderer.MeasureText(size, labelFont, Size.Empty, Forms.TextFormatFlags.NoPadding);
        return (name, size, nameSize, sizeSize);
    }

    private Rectangle PillRect(RectangleF r)
    {
        if (hovered is null) return Rectangle.Empty;
        var scale = Scale();
        var (_, _, nameSize, sizeSize) = PillText(r);
        var width = (int)((8 * scale) + nameSize.Width + (7 * scale) + sizeSize.Width + (8 * scale));
        var height = (int)(30 * scale);
        var visible = Rectangle.Intersect(Rectangle.Round(r), ClientRectangle);
        if (visible.Height < height + (8 * scale) || visible.Width < width + (8 * scale)) return Rectangle.Empty;
        return new Rectangle(visible.X + ((visible.Width - width) / 2), visible.Y + (int)(14 * scale), width, height);
    }

    private void InvalidateGuides(Point at)
    {
        Invalidate(new Rectangle(0, at.Y, Width, 1));
        Invalidate(new Rectangle(at.X, 0, 1, Height));
    }

    private void InvalidateSelectionChange(Rectangle before, Rectangle after)
    {
        var outerBefore = Rectangle.Inflate(before, 1, 1);
        var outerAfter = Rectangle.Inflate(after, 1, 1);
        using (var changed = new Region(outerBefore))
        {
            changed.Xor(outerAfter);
            Invalidate(changed);
        }
        InvalidateFrame(outerBefore, 2);
        InvalidateFrame(outerAfter, 2);
        if (!labelDrawn.IsEmpty) Invalidate(labelDrawn);
        Invalidate(LabelRect(after));
    }

    private Rectangle LabelRect(Rectangle box)
    {
        var text = SizeText(box);
        var size = Forms.TextRenderer.MeasureText(text, labelFont, Size.Empty, Forms.TextFormatFlags.NoPadding);
        var width = size.Width + (LabelPadX * 2);
        var height = size.Height + (LabelPadY * 2);
        var x = Math.Clamp(box.Right - width, 0, Math.Max(0, Width - width));
        var top = box.Bottom + LabelGap;
        var y = top + height > Height ? box.Bottom - height - LabelGap : top;
        return new Rectangle(x, y, width, height);
    }

    private void DrawLabel(Graphics g, Rectangle label, Rectangle box)
    {
        g.FillRectangle(labelBrush, label);
        Forms.TextRenderer.DrawText(g, SizeText(box), labelFont, new Point(label.X + LabelPadX, label.Y + LabelPadY), Color.White, LabelBack, Forms.TextFormatFlags.NoPadding);
    }

    private static string SizeText(Rectangle box) => Selection.SizeLabel(new PixelRect(box.X, box.Y, box.Width, box.Height));

    private Rectangle MagnifierRect()
    {
        var scale = Scale();
        var width = MagnifierPlacement.Size * scale;
        var height = (MagnifierPlacement.Size + MagnifierPlacement.FooterHeight) * scale;
        var display = ScreenCapture.DisplayOf(new PixelRect(mouse.X + screen.X, mouse.Y + screen.Y, 1, 1));
        var local = new PixelRect(display.X - screen.X, display.Y - screen.Y, display.Width, display.Height);
        var preferred = Dragging(out var box)
            ? MagnifierPlacement.Away(mouse.X, mouse.Y, new PixelRect(box.X, box.Y, box.Width, box.Height), magnifierSide ?? Side.Standard)
            : Side.Standard;
        var side = MagnifierPlacement.Fit(mouse.X, mouse.Y, width, height, local, scale, magnifierSide, preferred);
        magnifierSide = side;
        var (x, y) = MagnifierPlacement.TopLeft(mouse.X, mouse.Y, width, height, scale, side.X, side.Y);
        return new Rectangle((int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(width), (int)Math.Round(height));
    }

    private void InvalidateMagnifier()
    {
        if (!magnifierDrawn.IsEmpty) Invalidate(Rectangle.Inflate(magnifierDrawn, 2, 2));
        Invalidate(Rectangle.Inflate(MagnifierRect(), 2, 2));
    }

    private void DrawMagnifier(Graphics g, Region changed)
    {
        if (frozen is null) return;
        var frame = MagnifierRect();
        magnifierDrawn = frame;
        if (!changed.IsVisible(Rectangle.Inflate(frame, 2, 2))) return;
        using var picture = MagnifierPicture(frame.Width, frame.Height);
        g.DrawImageUnscaled(picture, frame.X - 2, frame.Y - 2);
    }

    private Bitmap MagnifierPicture(int width, int height)
    {
        var scale = Scale();
        var picture = new Bitmap(width + 4, height + 4, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(picture);
        var frame = new Rectangle(2, 2, width, height);
        var footer = (int)Math.Round(MagnifierPlacement.FooterHeight * scale);
        var body = new Rectangle(frame.X, frame.Y, frame.Width, frame.Height - footer);
        var count = MagnifierPlacement.PixelCount;
        var half = count / 2;
        var cell = body.Width / (float)count;
        using var shape = Rounded(frame, 10.5f * scale);
        g.SetClip(shape);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        using (var patch = Patch(mouse.X - half, mouse.Y - half, count))
        {
            g.DrawImage(patch, new RectangleF(body.X, body.Y, cell * count, cell * count), new RectangleF(0, 0, count, count), GraphicsUnit.Pixel);
        }
        g.PixelOffsetMode = PixelOffsetMode.Default;
        using (var grid = new Pen(Color.FromArgb(26, 255, 255, 255), 1))
        {
            for (var i = 1; i < count; i++)
            {
                var offset = body.X + (i * cell);
                g.DrawLine(grid, offset, body.Y, offset, body.Bottom);
                g.DrawLine(grid, body.X, body.Y + (i * cell), body.Right, body.Y + (i * cell));
            }
        }
        var center = new RectangleF(body.X + (half * cell), body.Y + (half * cell), cell, cell);
        using (var outer = new Pen(Color.FromArgb(204, 0, 0, 0)))
        {
            g.DrawRectangle(outer, center.X - 1, center.Y - 1, center.Width + 2, center.Height + 2);
        }
        g.DrawRectangle(Pens.White, center.X, center.Y, center.Width, center.Height);
        var strip = new Rectangle(frame.X, body.Bottom, frame.Width, footer);
        using (var stripBrush = new SolidBrush(Color.FromArgb(255, 20, 20, 20)))
        {
            g.FillRectangle(stripBrush, strip);
        }
        var color = PixelAt(mouse.X, mouse.Y);
        var swatch = (int)(10 * scale);
        var inset = (int)(6 * scale);
        using (var swatchBrush = new SolidBrush(color))
        {
            g.FillRectangle(swatchBrush, strip.X + inset, strip.Y + ((footer - swatch) / 2), swatch, swatch);
        }
        g.DrawRectangle(Pens.Gray, strip.X + inset, strip.Y + ((footer - swatch) / 2), swatch, swatch);
        g.ResetClip();
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        var hex = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        var textSize = g.MeasureString(hex, monoFont);
        g.DrawString(hex, monoFont, Brushes.White, strip.X + inset + swatch + (5 * scale), strip.Y + ((footer - textSize.Height) / 2));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var border = new Pen(Color.FromArgb(230, 255, 255, 255), 1.5f * scale))
        {
            g.DrawPath(border, shape);
        }
        return picture;
    }

    private unsafe Bitmap Patch(int left, int top, int count)
    {
        var patch = new Bitmap(count, count, PixelFormat.Format32bppRgb);
        var data = patch.LockBits(new Rectangle(0, 0, count, count), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
        try
        {
            for (var y = 0; y < count; y++)
            {
                var row = (uint*)((byte*)data.Scan0 + (y * data.Stride));
                for (var x = 0; x < count; x++)
                {
                    var sx = left + x;
                    var sy = top + y;
                    row[x] = frozen is null || sx < 0 || sy < 0 || sx >= frozen.Width || sy >= frozen.Height
                        ? 0xFF000000
                        : *(uint*)((byte*)frozen.Bits + ((long)sy * frozen.Stride) + (sx * 4)) | 0xFF000000;
                }
            }
        }
        finally
        {
            patch.UnlockBits(data);
        }
        return patch;
    }

    private void PickColor(Point at)
    {
        var color = PixelAt(at.X, at.Y);
        End();
        ColorPicked?.Invoke(this, color);
    }

    private unsafe Color PixelAt(int x, int y)
    {
        if (frozen is null || x < 0 || y < 0 || x >= frozen.Width || y >= frozen.Height) return Color.Black;
        var p = (byte*)frozen.Bits + ((long)y * frozen.Stride) + (x * 4);
        return Color.FromArgb(p[2], p[1], p[0]);
    }
}
