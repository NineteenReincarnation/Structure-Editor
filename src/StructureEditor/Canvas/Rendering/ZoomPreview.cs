using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace StructureEditor;

public partial class StructureCanvas
{
    private const float ZoomPreviewOverscan = 1.85f;
    private const int ZoomPreviewMaxSide = 1440;
    private const int ZoomSettleMilliseconds = 125;
    private readonly record struct ZoomStyle(int Layers, bool Edges, bool Vacuum,
        bool Firing, bool Explosion, bool Proximity, bool Shield, bool Dormant, Color Background, Font Font);
    private sealed record ZoomRaster(Bitmap Image, RectangleF World);
    private readonly HashSet<(string Path, int Rotation)> zoomTextureRequests = new();
    private System.Windows.Forms.Timer zoomSettleTimer;
    private ZoomRaster zoomWithoutGrid, zoomWithGrid;
    private ZoomStyle zoomStyle;
    private Point zoomAnchor;
    private bool zoomingView, capturingZoomPreview;
    internal int ZoomPreviewBuildCount { get; private set; }

    private void BeginZoomPreview(Point anchor)
    {
        if (Width <= 0 || Height <= 0) return;
        if (zoomSettleTimer == null)
        {
            zoomSettleTimer = new() { Interval = ZoomSettleMilliseconds };
            zoomSettleTimer.Tick += (_, _) => FinishZoomPreview();
        }
        zoomAnchor = anchor;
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
        zoomWithoutGrid?.Image.Dispose();
        zoomWithGrid?.Image.Dispose();
        zoomWithoutGrid = zoomWithGrid = null;
        zoomTextureRequests.Clear();
    }

    private bool DrawZoomPreview(Graphics graphics, Rectangle viewport)
    {
        if (!zoomingView || Width <= 0 || Height <= 0) return false;
        int layers = (VisibleLayers.Contains("Terrain") ? 1 : 0) | (VisibleLayers.Contains("Building") ? 2 : 0) |
            (VisibleLayers.Contains("Pawn") ? 4 : 0) | (VisibleLayers.Contains("Roof") ? 8 : 0) |
            (VisibleLayers.Contains("Marker") ? 16 : 0);
        var style = new ZoomStyle(layers, ShowPlatformEdges, ShowVacuumPreview,
            ShowTurretFiringRanges, ShowTurretExplosionRanges, ShowProximityRanges, ShowShieldRanges,
            Document.StartDormant, BackColor, Font);
        if (zoomStyle != style) { ClearZoomPreview(); zoomStyle = style; }
        bool grid = ShowGrid && cellSize >= 12;
        ref ZoomRaster raster = ref (grid ? ref zoomWithGrid : ref zoomWithoutGrid);
        var visible = new RectangleF(-origin.X / cellSize, -origin.Y / cellSize, Width / cellSize, Height / cellSize);
        if (raster == null || !raster.World.Contains(visible))
        {
            var captured = CaptureZoomPreview(visible, grid);
            raster?.Image.Dispose();
            raster = captured;
        }

        var zoomWorld = raster.World;
        var bounds = new RectangleF(origin.X + zoomWorld.X * cellSize, origin.Y + zoomWorld.Y * cellSize,
            zoomWorld.Width * cellSize, zoomWorld.Height * cellSize);
        var oldInterpolation = graphics.InterpolationMode;
        var oldOffset = graphics.PixelOffsetMode;
        try
        {
            graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
            graphics.PixelOffsetMode = PixelOffsetMode.Half;
            DrawTerrainRaster(graphics, raster.Image, bounds, viewport);
        }
        finally
        {
            graphics.InterpolationMode = oldInterpolation;
            graphics.PixelOffsetMode = oldOffset;
        }
        return true;
    }

    private ZoomRaster CaptureZoomPreview(RectangleF visible, bool grid)
    {
        // Zooming out exposes more of the side farther from the cursor.
        float padX = visible.Width * (ZoomPreviewOverscan - 1);
        float padY = visible.Height * (ZoomPreviewOverscan - 1);
        RectangleF zoomWorld = new(
            visible.X - padX * Math.Clamp(zoomAnchor.X / (float)Width, .08f, .92f),
            visible.Y - padY * Math.Clamp(zoomAnchor.Y / (float)Height, .08f, .92f),
            visible.Width + padX, visible.Height + padY);
        float density = Math.Min(cellSize * .72f, ZoomPreviewMaxSide / Math.Max(zoomWorld.Width, zoomWorld.Height));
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
            capturingZoomPreview = true;
            using var graphics = Graphics.FromImage(captured);
            graphics.Clear(BackColor);
            graphics.SmoothingMode = SmoothingMode.None;
            graphics.InterpolationMode = InterpolationMode.Bilinear;
            DrawCanvasBase(graphics, new Rectangle(0, 0, width, height), grid);
        }
        catch { captured.Dispose(); throw; }
        finally
        {
            capturingZoomPreview = false;
            origin = previousOrigin;
            cellSize = previousScale;
        }
        ZoomPreviewBuildCount++;
        return new ZoomRaster(captured, zoomWorld);
    }
}
