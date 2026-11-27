namespace StructureEditor;

[Flags]
internal enum SurfaceMirrorMode { Off = 0, LeftRight = 1, UpDown = 2, FourWay = LeftRight | UpDown }

// Twice the axis coordinate keeps reflections exact through cells and between cells.
internal readonly record struct SurfaceMirror(SurfaceMirrorMode Mode, Point Axis)
{
    private readonly record struct Row(int Y, int Phase, int Left, int Right);

    internal IEnumerable<SurfaceMirrorMode> Reflections()
    {
        if (Mode.HasFlag(SurfaceMirrorMode.LeftRight)) yield return SurfaceMirrorMode.LeftRight;
        if (Mode.HasFlag(SurfaceMirrorMode.UpDown)) yield return SurfaceMirrorMode.UpDown;
        if (Mode == SurfaceMirrorMode.FourWay) yield return SurfaceMirrorMode.FourWay;
    }

    internal Point Reflect(Point cell, SurfaceMirrorMode mode) =>
        new(mode.HasFlag(SurfaceMirrorMode.LeftRight) ? Axis.X - cell.X : cell.X,
            mode.HasFlag(SurfaceMirrorMode.UpDown) ? Axis.Y - cell.Y : cell.Y);

    internal Rectangle Reflect(Rectangle bounds, SurfaceMirrorMode mode) =>
        new(mode.HasFlag(SurfaceMirrorMode.LeftRight) ? Axis.X - (bounds.Right - 1) : bounds.Left,
            mode.HasFlag(SurfaceMirrorMode.UpDown) ? Axis.Y - (bounds.Bottom - 1) : bounds.Top,
            bounds.Width, bounds.Height);

    internal SurfaceStroke Expand(SurfaceStroke stroke)
    {
        if (Mode == SurfaceMirrorMode.Off) return stroke;
        SurfaceMirror mirror = this;
        var copies = Reflections().Prepend(SurfaceMirrorMode.Off).ToArray();
        var frames = copies.Skip(1).Select(mode => mirror.Reflect(stroke.Bounds, mode))
            .Where(frame => frame != stroke.Bounds).Distinct().ToArray();
        if (stroke.CellCount < 0) return stroke with { MirrorFrames = frames };

        var rows = new List<Row>();
        foreach (var mode in copies)
        {
            if (stroke.Alternating)
            {
                Rectangle bounds = Reflect(stroke.Bounds, mode);
                Point parity = Reflect(stroke.Bounds.Location, mode);
                for (int y = bounds.Top; y < bounds.Bottom; y++)
                {
                    int phase = (parity.X + parity.Y - y) & 1;
                    int left = bounds.Left + ((phase - bounds.Left) & 1);
                    if (left >= bounds.Right) continue;
                    int last = bounds.Right - 1 - ((bounds.Right - 1 - left) & 1);
                    rows.Add(new(y, phase, left, last + 2));
                }
            }
            else
                foreach (Rectangle strip in stroke.Strips)
                {
                    Rectangle bounds = Reflect(strip, mode);
                    for (int y = bounds.Top; y < bounds.Bottom; y++)
                        rows.Add(new(y, 0, bounds.Left, bounds.Right));
                }
        }
        rows.Sort(static (a, b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) :
            a.Phase != b.Phase ? a.Phase.CompareTo(b.Phase) : a.Left.CompareTo(b.Left));
        var strips = new List<Rectangle>();
        int count = 0;
        for (int i = 0; i < rows.Count;)
        {
            Row first = rows[i++];
            int right = first.Right;
            while (i < rows.Count && rows[i].Y == first.Y && rows[i].Phase == first.Phase && rows[i].Left <= right)
                right = Math.Max(right, rows[i++].Right);
            int width = right - first.Left;
            count += stroke.Alternating ? width / 2 : width;
            if (count > SurfaceStroke.MaxCells) return new(stroke.Bounds, [], -1) { MirrorFrames = frames };
            SurfaceStroke.Append(strips, first.Y, first.Left, right);
        }
        return new(stroke.Bounds, stroke.Alternating ? [] : strips, count)
        {
            Alternating = stroke.Alternating,
            AlternatingRuns = stroke.Alternating ? strips : null,
            MirrorFrames = frames
        };
    }

    internal Rectangle PaintBounds(SurfaceStroke stroke)
    {
        Rectangle bounds = stroke.Bounds;
        foreach (Rectangle frame in stroke.MirrorFrames) bounds = Rectangle.Union(bounds, frame);
        return bounds;
    }
}
