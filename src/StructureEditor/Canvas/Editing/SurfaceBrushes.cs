namespace StructureEditor;

public partial class StructureCanvas
{
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal int SurfaceBrushSize { get; set; } = 1;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool RoundSurfaceBrush { get; set; }
    private Dictionary<Point, PlacedItem> SurfaceCells => Brush?.Kind == "Roof" ? index.Roofs : index.Terrain;

    private void PaintStrokePoint(Point point)
    {
        if (!erasing && !HasStamp && StructureDocument.IsSurface(Brush?.Kind) && Tool is CanvasTool.Place or CanvasTool.Line)
            foreach (Point cell in SurfaceFootprint(point)) PaintAt(cell);
        else PaintAt(point);
    }

    private IEnumerable<Point> SurfaceFootprint(Point center)
    {
        int radius = SurfaceBrushSize / 2;
        for (int z = -radius; z <= radius; z++)
            for (int x = -radius; x <= radius; x++)
                if (!RoundSurfaceBrush || x * x + z * z <= radius * radius)
                    yield return new Point(center.X + x, center.Y + z);
    }

    private static IEnumerable<Point> LineCells(Point from, Point to)
    {
        int x = from.X, z = from.Y;
        int dx = Math.Abs(to.X - x), dz = Math.Abs(to.Y - z);
        int sx = x < to.X ? 1 : -1, sz = z < to.Y ? 1 : -1;
        int error = dx - dz;
        while (true)
        {
            yield return new Point(x, z);
            if (x == to.X && z == to.Y) yield break;
            int twice = 2 * error;
            if (twice > -dz) { error -= dz; x += sx; }
            if (twice < dx) { error += dx; z += sz; }
        }
    }

    internal void FillSurface(Point start)
    {
        if (!StructureDocument.IsSurface(Brush?.Kind) || !VisibleLayers.Contains(Brush.Kind))
        { Hint?.Invoke("先选择地板或屋顶素材，再使用填充。"); return; }
        string previous = SurfaceCells.GetValueOrDefault(start)?.DefName;
        if (previous == Brush.DefName) return;
        Rectangle bounds = BoundsFor(Document.Items);
        if (!bounds.Contains(start)) return;

        var region = new HashSet<Point> { start };
        var pending = new Queue<Point>();
        pending.Enqueue(start);
        while (pending.TryDequeue(out Point cell))
        {
            foreach (Point step in Neighbors)
            {
                Point next = new(cell.X + step.X, cell.Y + step.Y);
                if (!bounds.Contains(next))
                {
                    if (previous == null) { Hint?.Invoke("空白区域未封闭，请先画出边界。"); return; }
                    continue;
                }
                if (SurfaceCells.GetValueOrDefault(next)?.DefName != previous || !region.Add(next)) continue;
                if (region.Count > 65536) { Hint?.Invoke("一次最多填充 65536 格。"); return; }
                pending.Enqueue(next);
            }
        }
        visited.Clear();
        foreach (Point cell in region) PaintAt(cell);
        EndGesture();
    }
}
