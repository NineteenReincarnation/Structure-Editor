using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace StructureEditor;

public partial class StructureCanvas
{
    private const float ZoomInOverscan = 1.3f;
    private const float ZoomOutOverscan = 1.9f;
    private const float MaxZoomUpscale = 1.65f;
    private const long ZoomPreviewPixelBudget = 12_000_000;
    private const long ZoomPreviewImagePixels = 5_000_000;
    private const int ZoomSettleMilliseconds = 125;
    private readonly record struct CanvasSnapshotStyle(int Layers, bool Grid, bool Edges, bool Vacuum,
        bool Firing, bool Explosion, bool Proximity, bool Shield, bool Dormant, Color Background, Font Font);
    private sealed record ZoomRaster(Bitmap Image, RectangleF World, float MaxScale, bool Grid);
    private readonly HashSet<(string Path, int Rotation)> snapshotTextureRequests = new();
    private System.Windows.Forms.Timer zoomSettleTimer;
    private readonly List<ZoomRaster> zoomRasters = new();
    private CanvasSnapshotStyle zoomStyle;
    private Point zoomAnchor;
    private bool zoomingView, zoomingOut, capturingCanvasSnapshot;
    internal int ZoomPreviewBuildCount { get; private set; }

    private void BeginZoomPreview(Point anchor, bool outward)
    {
        if (Width <= 0 || Height <= 0) return;
        if (zoomSettleTimer == null)
        {
            zoomSettleTimer = new() { Interval = ZoomSettleMilliseconds };
            zoomSettleTimer.Tick += (_, _) => FinishZoomPreview();
        }
        zoomAnchor = anchor;
        zoomingOut = outward;
        zoomingView = true;
        zoomSettleTimer.Stop();
        zoomSettleTimer.Start();
    }

    internal void FinishZoomPreview()
    {
        if (!zoomingView) return;
        zoomSettleTimer?.Stop();
        zoomingView = false;
        Invalidate();
    }

    private void ClearZoomPreview()
    {
        foreach (var raster in zoomRasters) raster.Image.Dispose();
        zoomRasters.Clear();
    }

    private void ClearCameraPreviews()
    {
        ClearZoomPreview();
        ClearPanPreview();
        snapshotTextureRequests.Clear();
    }

    private CanvasSnapshotStyle GetCanvasSnapshotStyle()
    {
        int layers = (VisibleLayers.Contains("Terrain") ? 1 : 0) | (VisibleLayers.Contains("Building") ? 2 : 0) |
            (VisibleLayers.Contains("Pawn") ? 4 : 0) | (VisibleLayers.Contains("Roof") ? 8 : 0) |
            (VisibleLayers.Contains("Marker") ? 16 : 0);
        return new CanvasSnapshotStyle(layers, ShowGrid, ShowPlatformEdges, ShowVacuumPreview,
            ShowTurretFiringRanges, ShowTurretExplosionRanges, ShowProximityRanges, ShowShieldRanges,
            Document.StartDormant, BackColor, Font);
    }

    private bool DrawZoomPreview(Graphics graphics, Rectangle viewport)
    {
        if (!zoomingView || Width <= 0 || Height <= 0) return false;
        var style = GetCanvasSnapshotStyle();
        if (zoomStyle != style) { ClearZoomPreview(); zoomStyle = style; }
        bool grid = ShowGrid && cellSize >= 12;
        var visible = new RectangleF(-origin.X / cellSize, -origin.Y / cellSize, Width / cellSize, Height / cellSize);
        int match = -1;
        for (int i = 0; i < zoomRasters.Count; i++)
        {
            var cached = zoomRasters[i];
            if (cached.Grid == grid && cached.World.Contains(visible) && cached.MaxScale >= cellSize)
            { match = i; break; }
        }
        // The exact frame already painted before the gesture can serve the first zoom-in steps.
        if (match < 0 && panRaster != null && panStyle == style &&
            grid == (ShowGrid && panRasterScale >= 12) && cellSize <= panRasterScale * MaxZoomUpscale)
        {
            var world = new RectangleF(-panRasterOrigin.X / panRasterScale, -panRasterOrigin.Y / panRasterScale,
                panRaster.Width / panRasterScale, panRaster.Height / panRasterScale);
            if (world.Contains(visible))
            {
                DrawScaledZoomRaster(graphics, viewport, panRaster, world);
                return true;
            }
        }
        ZoomRaster raster;
        if (match >= 0)
        {
            raster = zoomRasters[match];
            zoomRasters.RemoveAt(match);
        }
        else raster = CaptureZoomPreview(visible, grid);
        zoomRasters.Insert(0, raster);
        long pixels = 0;
        for (int i = 0; i < zoomRasters.Count; i++)
        {
            var image = zoomRasters[i].Image;
            pixels += (long)image.Width * image.Height;
            if (i < 4 && pixels <= ZoomPreviewPixelBudget) continue;
            image.Dispose();
            zoomRasters.RemoveAt(i--);
        }

        DrawScaledZoomRaster(graphics, viewport, raster.Image, raster.World);
        return true;
    }

    private void DrawScaledZoomRaster(Graphics graphics, Rectangle viewport, Bitmap image, RectangleF zoomWorld)
    {
        var bounds = new RectangleF(origin.X + zoomWorld.X * cellSize, origin.Y + zoomWorld.Y * cellSize,
            zoomWorld.Width * cellSize, zoomWorld.Height * cellSize);
        var destination = RectangleF.Intersect(bounds, viewport);
        if (destination.Width <= 0 || destination.Height <= 0) return;
        var oldInterpolation = graphics.InterpolationMode;
        var oldOffset = graphics.PixelOffsetMode;
        var oldCompositing = graphics.CompositingMode;
        try
        {
            graphics.InterpolationMode = InterpolationMode.Bilinear;
            graphics.PixelOffsetMode = PixelOffsetMode.Half;
            if (BackColor.A == 255) graphics.CompositingMode = CompositingMode.SourceCopy;
            float x = image.Width / bounds.Width, y = image.Height / bounds.Height;
            RectangleF source = new((destination.X - bounds.X) * x, (destination.Y - bounds.Y) * y,
                destination.Width * x, destination.Height * y);
            graphics.DrawImage(image, destination, source, GraphicsUnit.Pixel);
        }
        finally
        {
            graphics.InterpolationMode = oldInterpolation;
            graphics.PixelOffsetMode = oldOffset;
            graphics.CompositingMode = oldCompositing;
        }
    }

    private ZoomRaster CaptureZoomPreview(RectangleF visible, bool grid)
    {
        // Zooming out exposes more of the side farther from the cursor.
        float overscan = zoomingOut ? ZoomOutOverscan : ZoomInOverscan;
        float padX = visible.Width * (overscan - 1);
        float padY = visible.Height * (overscan - 1);
        RectangleF zoomWorld = new(
            visible.X - padX * Math.Clamp(zoomAnchor.X / (float)Width, .08f, .92f),
            visible.Y - padY * Math.Clamp(zoomAnchor.Y / (float)Height, .08f, .92f),
            visible.Width + padX, visible.Height + padY);
        float density = Math.Min(cellSize * (zoomingOut ? .90f : 1.10f),
            MathF.Sqrt(ZoomPreviewImagePixels / (zoomWorld.Width * zoomWorld.Height)));
        int width = Math.Max(1, (int)Math.Ceiling(zoomWorld.Width * density));
        int height = Math.Max(1, (int)Math.Ceiling(zoomWorld.Height * density));
        zoomWorld.Width = width / density;
        zoomWorld.Height = height / density;
        Bitmap captured = new(width, height, PixelFormat.Format32bppPArgb);
        PointF previousOrigin = origin;
        float previousScale = cellSize;
        try
        {
            origin = new(-zoomWorld.X * density, -zoomWorld.Y * density);
            cellSize = density;
            capturingCanvasSnapshot = true;
            using var graphics = Graphics.FromImage(captured);
            graphics.Clear(BackColor);
            graphics.SmoothingMode = SmoothingMode.None;
            graphics.InterpolationMode = InterpolationMode.Bilinear;
            DrawCanvasBase(graphics, new Rectangle(0, 0, width, height), grid);
        }
        catch { captured.Dispose(); throw; }
        finally
        {
            capturingCanvasSnapshot = false;
            origin = previousOrigin;
            cellSize = previousScale;
        }
        ZoomPreviewBuildCount++;
        // Use the same relative quality threshold on viewports that exceed the raster budget.
        float viewportLimit = MathF.Max(1, MathF.Sqrt((float)Width * Height / ZoomPreviewImagePixels));
        return new ZoomRaster(captured, zoomWorld, Math.Max(density * MaxZoomUpscale * viewportLimit, cellSize), grid);
    }
}
