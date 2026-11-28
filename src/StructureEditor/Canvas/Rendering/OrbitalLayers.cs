using System.ComponentModel;

namespace StructureEditor;

public partial class StructureCanvas
{
    private static readonly Point[] Neighbors = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];
    private HashSet<Point> exposedDeck;
    private bool showVacuumPreview;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowVacuumPreview
    {
        get => showVacuumPreview;
        set { showVacuumPreview = value; Invalidate(); }
    }

    // Evaluate exposure on authored cells only, with airtight structures closed.
    internal HashSet<Point> FindExposedDeck()
    {
        var surfaces = new HashSet<Point>(index.Terrain.Keys);
        surfaces.UnionWith(index.Roofs.Keys);
        var airtight = index.Solid.Where(pair => pair.Value.Kind == "Building"
            && Catalog.Find("Building", pair.Value.DefName)?.IsAirtight == true)
            .Select(pair => pair.Key).ToHashSet();
        surfaces.ExceptWith(airtight);
        var exposed = new HashSet<Point>();
        var queue = new Queue<Point>();
        void Visit(Point cell)
        {
            if (surfaces.Contains(cell) && exposed.Add(cell)) queue.Enqueue(cell);
        }

        foreach (Point cell in surfaces)
        {
            if (!index.Roofs.ContainsKey(cell)) { Visit(cell); continue; }
            foreach (Point offset in Neighbors)
            {
                Point neighbor = new(cell.X + offset.X, cell.Y + offset.Y);
                if (surfaces.Contains(neighbor) || airtight.Contains(neighbor)) continue;
                Visit(cell);
                break;
            }
        }
        while (queue.TryDequeue(out Point cell))
            foreach (Point offset in Neighbors)
                Visit(new(cell.X + offset.X, cell.Y + offset.Y));
        return exposed;
    }

    private void DrawVacuumPreview(Graphics graphics, RectangleF viewport)
    {
        vacuumOverlay ??= BuildSurfaceOverlay(exposedDeck ??= FindExposedDeck());
        using var fill = new SolidBrush(Color.FromArgb(96, Color.OrangeRed));
        foreach (var strips in VisibleSurfaceStrips(vacuumOverlay, viewport))
            FillSurfaceStrips(graphics, strips, viewport, fill);
    }

    private void DrawRoof(Graphics graphics, RectangleF bounds, float alpha)
    {
        using var fill = new SolidBrush(Color.FromArgb((int)(72 * alpha), MP_StudioTheme.Text));
        graphics.FillRectangle(fill, bounds);
        if (cellSize < 7) return;
        using var edge = new Pen(Color.FromArgb((int)(100 * alpha), MP_StudioTheme.Text));
        graphics.DrawRectangle(edge, bounds.X, bounds.Y, bounds.Width, bounds.Height);
    }

    private void DrawMarker(Graphics graphics, PlacedItem item, PointF center, float alpha, StructureIndex source)
    {
        Color color = Color.FromArgb((int)(255 * alpha), MP_StudioTheme.Text);
        using var line = new Pen(color, 1.5f);
        float radius = Math.Clamp(cellSize * .27f, 2, 9);
        graphics.DrawPolygon(line, [new PointF(center.X, center.Y - radius), new(center.X + radius, center.Y),
            new(center.X, center.Y + radius), new(center.X - radius, center.Y)]);

        if (item.DefName != null && source.Markers.TryGetValue(item.DefName + ".Facing", out var facing))
        {
            PointF tip = Screen(facing.X, facing.Z);
            float dx = tip.X - center.X, dy = tip.Y - center.Y;
            float distance = MathF.Sqrt(dx * dx + dy * dy);
            if (distance > radius * 2)
            {
                float x = dx / distance, y = dy / distance;
                tip = new(tip.X - x * radius, tip.Y - y * radius);
                graphics.DrawLine(line, new PointF(center.X + x * radius, center.Y + y * radius), tip);
                graphics.DrawLine(line, tip, new PointF(tip.X - 6 * x + 3 * y, tip.Y - 6 * y - 3 * x));
                graphics.DrawLine(line, tip, new PointF(tip.X - 6 * x - 3 * y, tip.Y - 6 * y + 3 * x));
            }
        }

        if (item.DefName != null && !item.DefName.EndsWith(".Facing", StringComparison.OrdinalIgnoreCase)
            && (cellSize >= 24 || selection.Contains(item)))
            TextRenderer.DrawText(graphics, item.DefName, Font,
                Point.Round(new(center.X + radius + 2, center.Y - Font.Height)), color, MP_StudioTheme.Canvas,
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping);
    }
}
