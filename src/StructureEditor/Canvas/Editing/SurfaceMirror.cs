namespace StructureEditor;

[Flags]
internal enum SurfaceMirrorMode
{
    Off = 0, LeftRight = 1, UpDown = 2, FourWay = LeftRight | UpDown,
    SwapAxes = 4, EightWay = FourWay | SwapAxes
}

// Twice the axis coordinate keeps reflections exact through cells and between cells.
internal readonly record struct SurfaceMirror(SurfaceMirrorMode Mode, Point Axis)
{
    private readonly record struct Row(int Y, int Phase, int Left, int Right);
    private static readonly SurfaceMirrorMode[] Horizontal = [SurfaceMirrorMode.LeftRight];
    private static readonly SurfaceMirrorMode[] Vertical = [SurfaceMirrorMode.UpDown];
    private static readonly SurfaceMirrorMode[] Orthogonal =
        [SurfaceMirrorMode.LeftRight, SurfaceMirrorMode.UpDown, SurfaceMirrorMode.FourWay];
    private static readonly SurfaceMirrorMode[] Octants =
    [
        .. Orthogonal, SurfaceMirrorMode.SwapAxes, SurfaceMirrorMode.SwapAxes | SurfaceMirrorMode.LeftRight,
        SurfaceMirrorMode.SwapAxes | SurfaceMirrorMode.UpDown, SurfaceMirrorMode.EightWay
    ];

    internal IReadOnlyList<SurfaceMirrorMode> Reflections() => Mode switch
    {
        SurfaceMirrorMode.LeftRight => Horizontal,
        SurfaceMirrorMode.UpDown => Vertical,
        SurfaceMirrorMode.FourWay => Orthogonal,
        SurfaceMirrorMode.EightWay => Octants,
        _ => []
    };

    internal Point Reflect(Point cell, SurfaceMirrorMode mode)
    {
        if ((mode & SurfaceMirrorMode.SwapAxes) != 0)
        {
            // Diagonal symmetry requires a center on a tile or on a tile intersection.
            int delta = (int)(((long)Axis.X - Axis.Y) / 2);
            cell = new(cell.Y + delta, cell.X - delta);
        }
        if ((mode & SurfaceMirrorMode.LeftRight) != 0) cell.X = Axis.X - cell.X;
        if ((mode & SurfaceMirrorMode.UpDown) != 0) cell.Y = Axis.Y - cell.Y;
        return cell;
    }

    internal Rectangle Reflect(Rectangle bounds, SurfaceMirrorMode mode)
    {
        var first = Reflect(bounds.Location, mode);
        var last = Reflect(new Point(bounds.Right - 1, bounds.Bottom - 1), mode);
        return Rectangle.FromLTRB(Math.Min(first.X, last.X), Math.Min(first.Y, last.Y),
            Math.Max(first.X, last.X) + 1, Math.Max(first.Y, last.Y) + 1);
    }

    internal static int ReflectRotation(int rotation, SurfaceMirrorMode mode)
    {
        if ((mode & SurfaceMirrorMode.SwapAxes) != 0) rotation = 1 - rotation;
        if ((mode & SurfaceMirrorMode.LeftRight) != 0) rotation = -rotation;
        if ((mode & SurfaceMirrorMode.UpDown) != 0) rotation = 2 - rotation;
        return rotation & 3;
    }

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
            MirrorFrames = frames,
            OctantSource = Mode == SurfaceMirrorMode.EightWay ? stroke : null
        };
    }

    internal Rectangle PaintBounds(SurfaceStroke stroke)
    {
        Rectangle bounds = stroke.Bounds;
        foreach (Rectangle frame in stroke.MirrorFrames) bounds = Rectangle.Union(bounds, frame);
        return bounds;
    }
}
