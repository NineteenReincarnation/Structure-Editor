using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace StructureEditor;

public partial class StructureCanvas
{
    private Bitmap panRaster, panScratch;
    private PointF panRasterOrigin;
    private float panRasterScale;
    private CanvasSnapshotStyle panStyle;
    internal int PanPreviewBuildCount { get; private set; }
    internal int PanPreviewScrollCount { get; private set; }

    private void ClearPanPreview()
    {
        panRaster?.Dispose();
        panRaster = null;
        ReleasePanScratch();
    }

    private void ReleasePanScratch()
    {
        panScratch?.Dispose();
        panScratch = null;
    }

    private bool DrawPanPreview(Graphics graphics, Rectangle viewport)
    {
        if (Width <= 0 || Height <= 0 || (long)Width * Height > 8_000_000) return false;
        var style = GetCanvasSnapshotStyle();
        if (panRaster != null && (panRasterScale != cellSize || panStyle != style))
            ClearPanPreview();

        PointF translation = new(origin.X - panRasterOrigin.X, origin.Y - panRasterOrigin.Y);
        var offset = Point.Round(translation);
        if (panRaster != null && (Math.Abs(translation.X - offset.X) > .01f ||
            Math.Abs(translation.Y - offset.Y) > .01f)) ClearPanPreview();
        Rectangle cached = panRaster == null ? Rectangle.Empty : new Rectangle(offset, panRaster.Size);
        if (!cached.Contains(ClientRectangle))
        {
            if (!panning && (!viewport.Contains(ClientRectangle) || transaction || rectangle ||
                painting || erasing || dragging || boxing)) return false;

            int marginX = Math.Clamp(Width / 10, 32, 168), marginY = Math.Clamp(Height / 10, 32, 168);
            var area = ClientRectangle;
            if (panning)
            {
                int Pad(int remainder, int margin) => remainder < 0 ? margin : Math.Min(remainder, margin);
                // Reuse the last full-detail paint and reserve room where the drag exposed the map.
                area = cached.IsEmpty ? Rectangle.Inflate(area, marginX, marginY)
                    : Rectangle.FromLTRB(-Pad(-cached.Left, marginX), -Pad(-cached.Top, marginY),
                        Width + Pad(cached.Right - Width, marginX), Height + Pad(cached.Bottom - Height, marginY));
                if ((long)area.Width * area.Height > 8_000_000) area = ClientRectangle;
            }
            var shift = new Point(offset.X - area.X, offset.Y - area.Y);
            RenderPanPreview(area.Size, area.Location, shift);
            offset = area.Location;
            panRasterOrigin = new(origin.X - area.X, origin.Y - area.Y);
            panRasterScale = cellSize;
            panStyle = style;
        }

        graphics.DrawImageUnscaled(panRaster, offset);
        return true;
    }

    private void RenderPanPreview(Size size, Point topLeft, Point offset)
    {
        Rectangle bounds = new(Point.Empty, size);
        Rectangle overlap = panRaster == null ? Rectangle.Empty : Rectangle.Intersect(bounds, new Rectangle(offset, panRaster.Size));
        if (panScratch != null && panScratch.Size != size) ReleasePanScratch();
        panScratch ??= new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        PointF originalOrigin = origin;
        try
        {
            origin = new(origin.X - topLeft.X, origin.Y - topLeft.Y);
            capturingCanvasSnapshot = true;
            using var graphics = Graphics.FromImage(panScratch);
            using var background = new SolidBrush(BackColor);
            graphics.SmoothingMode = SmoothingMode.None;
            graphics.InterpolationMode = InterpolationMode.Bilinear;
            bool grid = ShowGrid && cellSize >= 12;
            void Paint(Rectangle dirty)
            {
                if (dirty.Width <= 0 || dirty.Height <= 0) return;
                graphics.SetClip(dirty, CombineMode.Replace);
                graphics.FillRectangle(background, dirty);
                // Labels may start just outside the newly exposed strip.
                var evaluation = dirty;
                evaluation.Inflate(144, 72);
                DrawCanvasBase(graphics, Rectangle.Intersect(bounds, evaluation), grid);
            }

            if (overlap.Width <= 0 || overlap.Height <= 0)
            {
                Paint(bounds);
                PanPreviewBuildCount++;
            }
            else
            {
                graphics.CompositingMode = CompositingMode.SourceCopy;
                graphics.DrawImageUnscaled(panRaster, offset);
                graphics.CompositingMode = CompositingMode.SourceOver;
                Paint(Rectangle.FromLTRB(0, 0, overlap.Left, size.Height));
                Paint(Rectangle.FromLTRB(overlap.Right, 0, size.Width, size.Height));
                Paint(Rectangle.FromLTRB(overlap.Left, 0, overlap.Right, overlap.Top));
                Paint(Rectangle.FromLTRB(overlap.Left, overlap.Bottom, overlap.Right, size.Height));
                PanPreviewScrollCount++;
            }
        }
        catch { ClearPanPreview(); throw; }
        finally
        {
            capturingCanvasSnapshot = false;
            origin = originalOrigin;
        }

        (panRaster, panScratch) = (panScratch, panRaster);
    }
}
