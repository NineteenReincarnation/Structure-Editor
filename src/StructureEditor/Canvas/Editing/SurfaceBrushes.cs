namespace StructureEditor;

public partial class StructureCanvas
{
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal int SurfaceBrushSize { get; set; } = 1;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool RoundSurfaceBrush { get; set; }
    private Dictionary<Point, PlacedItem> SurfaceCells => Brush?.Kind == "Roof" ? index.Roofs : index.Terrain;
    private bool CanPaintSurface => !HasStamp && StructureDocument.IsSurface(Brush?.Kind) && VisibleLayers.Contains(Brush.Kind);
    private SurfaceStroke dragStroke;
    private Point dragStrokeEnd;

    private SurfaceStroke GetDragStroke(Point end)
    {
        if (dragStroke == null || end != dragStrokeEnd)
        {
            dragStrokeEnd = end;
            dragStroke = SurfaceStroke.Build(Tool, gestureStart, end, SurfaceBrushSize, RoundSurfaceBrush);
        }
        return dragStroke;
    }

    private void PaintStrokePoint(Point point)
    {
        if (!erasing && Tool == CanvasTool.Place && CanPaintSurface && SurfaceBrushSize > 1)
            foreach (Rectangle row in SurfaceStroke.TipRows(point, SurfaceBrushSize, RoundSurfaceBrush))
                for (int x = row.Left; x < row.Right; x++) PaintAt(new(x, row.Y));
        else PaintAt(point);
    }

    // A surface's position and layer determine its index entries. Repainting can
    // keep the existing item in both the document and the spatial index.
    private bool SetSurface(Point cell, Dictionary<Point, PlacedItem> cells, CatalogItem brush)
    {
        if (cells.TryGetValue(cell, out var existing))
        {
            if (existing.DefName == brush.DefName) return false;
            BeforeEdit();
            selection.Remove(existing);
            if (Selected == existing) Selected = null;
            existing.DefName = brush.DefName;
            existing.Stuff = null;
            existing.Rotation = 0;
            existing.StartDormant = null;
            existing.FrameworkModifiers = null;
        }
        else
        {
            BeforeEdit();
            var item = new PlacedItem { Kind = brush.Kind, DefName = brush.DefName, X = cell.X, Z = cell.Y };
            Document.Items.Add(item);
            index.Add(item);
        }
        return true;
    }

    private void ApplySurfaceStroke(SurfaceStroke stroke)
    {
        if (!CanPaintSurface) return;
        if (stroke.CellCount < 0) { Hint?.Invoke("笔刷范围过大，请分区域绘制。"); return; }
        var cells = SurfaceCells;
        if (stroke.Alternating)
        {
            bool changed = false;
            foreach (Rectangle cell in stroke.CheckedStrips(stroke.Bounds))
                changed |= SetSurface(cell.Location, cells, Brush);
            if (changed) MarkSurfaceChanged(Brush.Kind, stroke.Bounds);
            return;
        }
        foreach (Rectangle strip in stroke.Strips)
        {
            bool changed = false;
            for (int y = strip.Top; y < strip.Bottom; y++)
                for (int x = strip.Left; x < strip.Right; x++)
                    changed |= SetSurface(new(x, y), cells, Brush);
            if (changed) MarkSurfaceChanged(Brush.Kind, strip);
        }
    }

    internal void FillSurface(Point start)
    {
        if (!CanPaintSurface) { Hint?.Invoke("先选择地板或屋顶素材，再使用填充。"); return; }
        var cells = SurfaceCells;
        string previous = cells.GetValueOrDefault(start)?.DefName;
        if (previous == Brush.DefName) return;
        Rectangle bounds = previous == null ? BoundsFor(Document.Items) : Rectangle.Empty;
        if (previous == null && !bounds.Contains(start)) return;

        var region = new HashSet<Point> { start };
        var pending = new List<Point> { start };
        for (int i = 0; i < pending.Count; i++)
        {
            var cell = pending[i];
            foreach (Point step in Neighbors)
            {
                Point next = new(cell.X + step.X, cell.Y + step.Y);
                if (previous == null && !bounds.Contains(next))
                { Hint?.Invoke("空白区域未封闭，请先画出边界。"); return; }
                if (cells.GetValueOrDefault(next)?.DefName != previous || !region.Add(next)) continue;
                if (region.Count > SurfaceStroke.MaxCells) { Hint?.Invoke("填充区域过大，请分区域绘制。"); return; }
                pending.Add(next);
            }
        }
        int left = start.X, right = start.X, top = start.Y, bottom = start.Y;
        foreach (Point cell in pending)
        {
            SetSurface(cell, cells, Brush);
            left = Math.Min(left, cell.X); right = Math.Max(right, cell.X);
            top = Math.Min(top, cell.Y); bottom = Math.Max(bottom, cell.Y);
        }
        MarkSurfaceChanged(Brush.Kind, Rectangle.FromLTRB(left, top, right + 1, bottom + 1));
        EndGesture();
    }
}
