namespace StructureEditor;

public partial class StructureCanvas
{
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal int SurfaceBrushSize { get; set; } = 1;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool RoundSurfaceBrush { get; set; }
    private Dictionary<Point, PlacedItem> SurfaceCells => Brush?.Kind == "Roof" ? index.Roofs : index.Terrain;
    private bool CanUseGridBrush => !HasStamp && Brush?.SupportsGridBrush == true && VisibleLayers.Contains(Brush.Kind);
    private bool IsWallBrush => Brush?.Kind == "Building" && Brush.SupportsGridBrush;
    private SurfaceStroke dragStroke;
    private Point dragStrokeEnd;
    private bool dragFromCenter;
    private SurfaceMirror surfaceMirror;
    private bool mirrorAxisSet;
    private bool pickingMirrorAxis;

    internal SurfaceMirrorMode MirrorMode => surfaceMirror.Mode;
    internal Point? MirrorAxis => mirrorAxisSet ? surfaceMirror.Axis : null;
    internal event Action SurfaceMirrorChanged;

    internal void SetMirrorMode(SurfaceMirrorMode mode)
    {
        surfaceMirror = surfaceMirror with { Mode = mode };
        if (mode != SurfaceMirrorMode.Off && !mirrorAxisSet) CenterMirrorOnLayout();
        else if (mirrorAxisSet) SetMirrorAxis(surfaceMirror.Axis);
        else RefreshSurfaceMirror();
    }

    internal void CenterMirrorOnLayout()
    {
        Rectangle bounds = BoundsFor(Document?.Items ?? []);
        Point axis = bounds.IsEmpty ? Point.Empty : new(bounds.Left + bounds.Right - 1, bounds.Top + bounds.Bottom - 1);
        SetMirrorAxis(axis);
    }

    internal void RestoreMirrorAxis(Point? axis)
    {
        if (axis is Point saved) SetMirrorAxis(saved);
        else
        {
            mirrorAxisSet = false;
            if (MirrorMode != SurfaceMirrorMode.Off) CenterMirrorOnLayout();
        }
    }

    internal void StartMirrorAxisPick()
    {
        EndGesture();
        pickingMirrorAxis = true;
        Cursor = Cursors.Cross;
        Hint?.Invoke(MirrorMode == SurfaceMirrorMode.EightWay
            ? "点击格中心或四格交点设置八象轴心 · Esc 取消"
            : "点击格中心或格线设置镜像轴心 · Esc 取消");
        Invalidate();
    }

    private Point MirrorAxisAt(Point client) =>
        SnapMirrorAxis(2 * (client.X - origin.X) / cellSize, 2 * (origin.Y - client.Y) / cellSize);

    private Point SnapMirrorAxis(double x, double z)
    {
        Point nearest = new((int)Math.Round(x), (int)Math.Round(z));
        if (MirrorMode == SurfaceMirrorMode.EightWay && ((nearest.X ^ nearest.Y) & 1) != 0)
        {
            if (Math.Abs(x - nearest.X) > Math.Abs(z - nearest.Y))
                nearest.X += x > nearest.X ? 1 : -1;
            else nearest.Y += z > nearest.Y ? 1 : -1;
        }
        return nearest;
    }

    private void SetMirrorAxis(Point axis)
    {
        mirrorAxisSet = true;
        surfaceMirror = surfaceMirror with { Axis = SnapMirrorAxis(axis.X, axis.Y) };
        RefreshSurfaceMirror();
    }

    private void RefreshSurfaceMirror()
    {
        dragStroke = null;
        SurfaceMirrorChanged?.Invoke();
        Invalidate();
    }

    private SurfaceStroke GetDragStroke(Point end)
    {
        bool centered = (InputModifiers & Keys.Control) != 0;
        if (dragStroke == null || end != dragStrokeEnd || centered != dragFromCenter)
        {
            dragStrokeEnd = end;
            dragFromCenter = centered;
            dragStroke = surfaceMirror.Expand(SurfaceStroke.Build(Tool, gestureStart, end,
                SurfaceBrushSize, RoundSurfaceBrush, centered));
        }
        return dragStroke;
    }

    private void PaintStrokePoint(Point point)
    {
        if (erasing || Tool != CanvasTool.Place || !CanUseGridBrush)
        { PaintAt(point); return; }
        PaintGridTip(point);
        if (IsWallBrush && MirrorMode == SurfaceMirrorMode.EightWay) return;
        if (MirrorMode != SurfaceMirrorMode.Off)
            foreach (SurfaceMirrorMode reflection in surfaceMirror.Reflections())
                PaintGridTip(surfaceMirror.Reflect(point, reflection));
    }

    private void PaintGridTip(Point center)
    {
        if (SurfaceBrushSize == 1) { PaintAt(center); return; }
        foreach (Rectangle row in SurfaceStroke.TipRows(center, SurfaceBrushSize, RoundSurfaceBrush))
            for (int x = row.Left; x < row.Right; x++) PaintAt(new(x, row.Y));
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

    private bool CanPaintWallCell(Point cell, out PlacedItem existing)
    {
        if (!index.Solid.TryGetValue(cell, out existing)) return true;
        return existing.Kind == "Building" && existing.DefName == Brush.DefName;
    }

    private bool PaintWallAt(Point cell, int? rotation = null)
    {
        if (!CanPaintWallCell(cell, out var existing)) return false;
        var item = CreateBrushPlacement(cell);
        if (rotation.HasValue) item.Rotation = rotation.Value;
        if (existing != null)
        {
            if (SamePlacement(existing, item)) return true;
            RemoveItem(existing);
        }
        AddItem(item);
        return true;
    }

    private bool PaintWallOctants(Point cell)
    {
        Span<Point> targets = stackalloc Point[8];
        Span<int> rotations = stackalloc int[8];
        targets[0] = cell;
        rotations[0] = BrushRotation;
        int count = 1;
        foreach (var reflection in surfaceMirror.Reflections())
        {
            Point target = surfaceMirror.Reflect(cell, reflection);
            if (targets[..count].Contains(target)) continue;
            targets[count] = target;
            rotations[count++] = Brush.Rotatable ? SurfaceMirror.ReflectRotation(BrushRotation, reflection) : BrushRotation;
        }
        bool valid = true;
        foreach (Point target in targets[..count])
        {
            visited.Add(target);
            valid &= CanPaintWallCell(target, out _);
        }
        if (!valid) return false;
        for (int i = 0; i < count; i++) PaintWallAt(targets[i], rotations[i]);
        return true;
    }

    private void ApplyGridStroke(SurfaceStroke stroke)
    {
        if (!CanUseGridBrush) return;
        if (stroke.CellCount < 0) { Hint?.Invoke("笔刷范围过大，请分区域绘制。"); return; }
        if (IsWallBrush)
        {
            int blocked = 0;
            var source = stroke.OctantSource ?? stroke;
            foreach (Rectangle strip in source.Alternating ? source.CheckedStrips(surfaceMirror.PaintBounds(source)) : source.Strips)
                for (int y = strip.Top; y < strip.Bottom; y++)
                    for (int x = strip.Left; x < strip.Right; x++)
                    {
                        Point cell = new(x, y);
                        if (stroke.OctantSource == null ? !PaintWallAt(cell) : visited.Add(cell) && !PaintWallOctants(cell))
                            blocked++;
                    }
            if (blocked != 0) Hint?.Invoke(stroke.OctantSource == null ? $"已跳过 {blocked:N0} 个占用格。"
                : $"已跳过 {blocked:N0} 组有冲突的镜像位置。");
            return;
        }
        var cells = SurfaceCells;
        if (stroke.Alternating)
        {
            bool changed = false;
            foreach (Rectangle cell in stroke.CheckedStrips(surfaceMirror.PaintBounds(stroke)))
                changed |= SetSurface(cell.Location, cells, Brush);
            if (changed)
            {
                MarkSurfaceChanged(Brush.Kind, stroke.Bounds);
                foreach (Rectangle bounds in stroke.MirrorFrames) MarkSurfaceChanged(Brush.Kind, bounds);
            }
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
        if (!CanUseGridBrush) { Hint?.Invoke("先选择可见的单格墙、地板或屋顶，再使用填充。"); return; }
        bool wall = IsWallBrush;
        var cells = wall ? index.Solid : SurfaceCells;
        string previous = cells.GetValueOrDefault(start)?.DefName;
        if (wall && previous != null) { Hint?.Invoke("画墙填充时，请点选封闭区域内的空格。"); return; }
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
            left = Math.Min(left, cell.X); right = Math.Max(right, cell.X);
            top = Math.Min(top, cell.Y); bottom = Math.Max(bottom, cell.Y);
        }
        Rectangle original = Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
        int originalCount = pending.Count;
        foreach (SurfaceMirrorMode reflection in surfaceMirror.Reflections())
        {
            for (int i = 0; i < originalCount; i++)
            {
                Point reflected = surfaceMirror.Reflect(pending[i], reflection);
                if (!region.Add(reflected)) continue;
                if (region.Count > SurfaceStroke.MaxCells) { Hint?.Invoke("镜像填充范围过大，请分区域绘制。"); return; }
                pending.Add(reflected);
            }
        }
        if (wall)
        {
            if (MirrorMode == SurfaceMirrorMode.EightWay)
            {
                int blocked = 0;
                for (int i = 0; i < originalCount; i++)
                    if (visited.Add(pending[i]) && !PaintWallOctants(pending[i])) blocked++;
                if (blocked != 0) Hint?.Invoke($"已跳过 {blocked:N0} 组有冲突的镜像位置。");
            }
            else foreach (Point cell in pending) PaintWallAt(cell);
        }
        else
        {
            foreach (Point cell in pending) SetSurface(cell, cells, Brush);
            MarkSurfaceChanged(Brush.Kind, original);
            foreach (SurfaceMirrorMode reflection in surfaceMirror.Reflections())
                MarkSurfaceChanged(Brush.Kind, surfaceMirror.Reflect(original, reflection));
        }
        EndGesture();
    }
}
