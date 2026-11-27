using System.Numerics;

namespace StructureEditor;

public partial class StructureCanvas
{
    private Dictionary<Point, List<Rectangle>> roofOverlay;
    private Dictionary<Point, List<Rectangle>> vacuumOverlay;

    private void DrawSurfaceStrokePreview(Graphics graphics, SurfaceStroke stroke, RectangleF viewport)
    {
        Color accent = stroke.CellCount >= 0 ? Color.FromArgb(144, 229, 189) : Color.FromArgb(238, 143, 133);
        using var fill = new SolidBrush(Color.FromArgb(105, accent));
        using var guide = new Pen(accent) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot };
        if (stroke.Alternating)
        {
            Point low = Grid(new((int)Math.Floor(viewport.Left), (int)Math.Ceiling(viewport.Bottom)));
            Point high = Grid(new((int)Math.Ceiling(viewport.Right), (int)Math.Floor(viewport.Top)));
            FillSurfaceStrips(graphics, stroke.CheckedStrips(Between(low, high)), viewport, fill);
        }
        else FillSurfaceStrips(graphics, stroke.Strips, viewport, fill);
        RectangleF bounds = ScreenRect(stroke.Bounds);
        graphics.DrawRectangle(guide, bounds.X, bounds.Y, bounds.Width, bounds.Height);
        string label = stroke.CellCount < 0 ? "超出单次铺设范围" : $"{stroke.Bounds.Width} × {stroke.Bounds.Height}   {stroke.CellCount:N0} 格";
        TextRenderer.DrawText(graphics, label, Font, SurfaceLabelLocation(bounds), accent, MP_StudioTheme.Canvas,
            TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping);
    }

    private Point SurfaceLabelLocation(RectangleF bounds) =>
        new((int)Math.Clamp(bounds.Left + 4, 4, Math.Max(4, Width - 185)),
            (int)Math.Clamp(bounds.Top - Font.Height - 5, 3, Math.Max(3, Height - Font.Height)));

    private Rectangle SurfacePreviewUpdate(SurfaceStroke stroke)
    {
        RectangleF screen = ScreenRect(stroke.Bounds);
        var label = new Rectangle(SurfaceLabelLocation(screen), new Size(215, Font.Height + 8));
        screen.Inflate(3, 3);
        return Rectangle.Intersect(ClientRectangle, Rectangle.Union(Rectangle.Ceiling(screen), label));
    }

    private void FillSurfaceStrips(Graphics graphics, IEnumerable<Rectangle> strips, RectangleF viewport, Brush brush)
    {
        Span<RectangleF> batch = stackalloc RectangleF[128];
        int count = 0;
        foreach (Rectangle strip in strips)
        {
            RectangleF screen = ScreenRect(strip);
            if (!screen.IntersectsWith(viewport)) continue;
            batch[count++] = screen;
            if (count != batch.Length) continue;
            graphics.FillRectangles(brush, batch);
            count = 0;
        }
        if (count > 0) graphics.FillRectangles(brush, batch[..count]);
    }

    // A solid 16×16 patch becomes one draw rectangle even at fit-to-view.
    private static Dictionary<Point, List<Rectangle>> BuildSurfaceOverlay(IEnumerable<Point> cells)
    {
        var masks = new Dictionary<Point, uint[]>();
        int size = StructureIndex.ChunkSize;
        foreach (Point cell in cells)
        {
            Point chunk = StructureIndex.Chunk(cell);
            if (!masks.TryGetValue(chunk, out var rows))
                masks.Add(chunk, rows = new uint[size]);
            rows[cell.Y - chunk.Y * size] |= 1u << (cell.X - chunk.X * size);
        }
        var result = new Dictionary<Point, List<Rectangle>>(masks.Count);
        foreach (var (chunk, rows) in masks)
        {
            var strips = new List<Rectangle>();
            int x = chunk.X * size, y = chunk.Y * size;
            for (int row = 0; row < size;)
            {
                uint mask = rows[row];
                int end = row + 1;
                while (end < size && rows[end] == mask) end++;
                while (mask != 0)
                {
                    int left = BitOperations.TrailingZeroCount(mask);
                    int width = BitOperations.TrailingZeroCount(~(mask >> left));
                    strips.Add(new(x + left, y + row, width, end - row));
                    mask &= ~(((1u << width) - 1) << left);
                }
                row = end;
            }
            result.Add(chunk, strips);
        }
        return result;
    }

    private IEnumerable<List<Rectangle>> VisibleSurfaceStrips(Dictionary<Point, List<Rectangle>> overlay, RectangleF viewport)
    {
        Point low = Grid(new((int)Math.Floor(viewport.Left), (int)Math.Ceiling(viewport.Bottom)));
        Point high = Grid(new((int)Math.Ceiling(viewport.Right), (int)Math.Floor(viewport.Top)));
        Point min = StructureIndex.Chunk(new(low.X - 1, low.Y - 1));
        Point max = StructureIndex.Chunk(new(high.X + 1, high.Y + 1));
        for (int z = min.Y; z <= max.Y; z++)
            for (int x = min.X; x <= max.X; x++)
                if (overlay.TryGetValue(new(x, z), out var strips))
                    yield return strips;
    }

    private void DrawRoofOverlay(Graphics graphics, RectangleF viewport)
    {
        if (!VisibleLayers.Contains("Roof") || index.Roofs.Count == 0) return;
        roofOverlay ??= BuildSurfaceOverlay(index.Roofs.Keys);
        using var fill = new SolidBrush(Color.FromArgb(72, MP_StudioTheme.Text));
        using var edge = cellSize >= 7 ? new Pen(Color.FromArgb(100, MP_StudioTheme.Text)) : null;
        foreach (var strips in VisibleSurfaceStrips(roofOverlay, viewport))
        {
            FillSurfaceStrips(graphics, strips, viewport, fill);
            if (edge == null) continue;
            foreach (Rectangle strip in strips)
            {
                RectangleF box = ScreenRect(strip);
                if (!box.IntersectsWith(viewport)) continue;
                graphics.DrawRectangle(edge, box.X, box.Y, box.Width, box.Height);
                for (int x = 1; x < strip.Width; x++)
                {
                    float column = box.X + x * cellSize;
                    graphics.DrawLine(edge, column, box.Top, column, box.Bottom);
                }
                for (int y = 1; y < strip.Height; y++)
                {
                    float row = box.Y + y * cellSize;
                    graphics.DrawLine(edge, box.Left, row, box.Right, row);
                }
            }
        }
    }
}
