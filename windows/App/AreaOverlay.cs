using System.Drawing;
using Navi.Core;
using Forms = System.Windows.Forms;

namespace Navi.App;

public sealed class AreaOverlay : Forms.Form
{
    private static readonly Color Dim = Color.FromArgb(110, 0, 0, 0);
    private static readonly Color Guide = Color.FromArgb(140, 255, 255, 255);

    private readonly Bitmap frozen;
    private readonly PixelRect screen;
    private readonly SolidBrush dimBrush = new(Dim);
    private readonly Pen guidePen = new(Guide);
    private readonly Pen framePen = new(Color.White);
    private readonly SolidBrush labelBrush = new(Color.FromArgb(200, 30, 30, 30));
    private readonly Font labelFont = new("Segoe UI Variable Text", 9f, FontStyle.Regular, GraphicsUnit.Point);
    private Point? start;
    private Point mouse;

    public AreaOverlay(Bitmap frozen, PixelRect screen)
    {
        this.frozen = frozen ?? throw new ArgumentNullException(nameof(frozen));
        this.screen = screen;
        AutoScaleMode = Forms.AutoScaleMode.None;
        FormBorderStyle = Forms.FormBorderStyle.None;
        StartPosition = Forms.FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        DoubleBuffered = true;
        Cursor = Forms.Cursors.Cross;
        Text = "Navi Capture";
        Bounds = new Rectangle(screen.X, screen.Y, screen.Width, screen.Height);
        mouse = PointToClientFromScreen(Forms.Cursor.Position);
    }

    public event EventHandler<PixelRect>? Selected;

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Bounds = new Rectangle(screen.X, screen.Y, screen.Width, screen.Height);
        Activate();
        Native.BringToFront(Handle);
    }

    protected override void OnKeyDown(Forms.KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.KeyCode == Forms.Keys.Escape) Close();
        base.OnKeyDown(e);
    }

    protected override void OnMouseDown(Forms.MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.Button == Forms.MouseButtons.Right)
        {
            Close();
            return;
        }
        if (e.Button == Forms.MouseButtons.Left) start = e.Location;
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(Forms.MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        mouse = e.Location;
        Invalidate();
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(Forms.MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseUp(e);
        if (e.Button != Forms.MouseButtons.Left || start is not { } from) return;
        start = null;
        if (!Selection.IsDrag(from.X, from.Y, e.X, e.Y))
        {
            Invalidate();
            return;
        }
        var rect = Selection.Clamp(Selection.FromDrag(from.X, from.Y, e.X, e.Y), new PixelRect(0, 0, frozen.Width, frozen.Height));
        Hide();
        if (!rect.IsEmpty) Selected?.Invoke(this, rect);
        Close();
    }

    protected override void OnPaintBackground(Forms.PaintEventArgs e)
    {
    }

    protected override void OnPaint(Forms.PaintEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var g = e.Graphics;
        g.DrawImageUnscaled(frozen, 0, 0);
        if (start is { } from)
        {
            var box = Selection.FromDrag(from.X, from.Y, mouse.X, mouse.Y);
            var rect = new Rectangle(box.X, box.Y, box.Width, box.Height);
            using (var outside = new Region(new Rectangle(0, 0, frozen.Width, frozen.Height)))
            {
                outside.Exclude(rect);
                g.FillRegion(dimBrush, outside);
            }
            g.DrawRectangle(framePen, rect.X - 1, rect.Y - 1, rect.Width + 1, rect.Height + 1);
            DrawLabel(g, Selection.SizeLabel(box), rect.Right, rect.Bottom + 6);
        }
        else
        {
            g.FillRectangle(dimBrush, 0, 0, frozen.Width, frozen.Height);
            g.DrawLine(guidePen, 0, mouse.Y, frozen.Width, mouse.Y);
            g.DrawLine(guidePen, mouse.X, 0, mouse.X, frozen.Height);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            dimBrush.Dispose();
            guidePen.Dispose();
            framePen.Dispose();
            labelBrush.Dispose();
            labelFont.Dispose();
        }
        base.Dispose(disposing);
    }

    private void DrawLabel(Graphics g, string text, int right, int top)
    {
        var size = g.MeasureString(text, labelFont);
        var width = (int)Math.Ceiling(size.Width) + 12;
        var height = (int)Math.Ceiling(size.Height) + 6;
        var x = Math.Clamp(right - width, 0, Math.Max(0, frozen.Width - width));
        var y = top + height > frozen.Height ? top - height - 12 : top;
        g.FillRectangle(labelBrush, x, y, width, height);
        g.DrawString(text, labelFont, Brushes.White, x + 6, y + 3);
    }

    private Point PointToClientFromScreen(Point point) => new(point.X - screen.X, point.Y - screen.Y);
}
