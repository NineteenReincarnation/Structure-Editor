namespace StructureEditor;

// Shared rasterization for the cursor preview and the committed edit.
internal sealed record SurfaceStroke(Rectangle Bounds, IReadOnlyList<Rectangle> Strips, int CellCount)
{
    internal bool Alternating { get; init; }
    internal IReadOnlyList<Rectangle> MirrorFrames { get; init; } = [];
    internal IReadOnlyList<Rectangle> AlternatingRuns { get; init; }
    internal SurfaceStroke OctantSource { get; init; }
    internal const int MaxCells = 262144;
    private const int MaxDimension = 2048;

    internal static bool IsDragTool(CanvasTool tool) => tool is
        CanvasTool.Line or CanvasTool.Rectangle or CanvasTool.RectangleOutline or
        CanvasTool.Circle or CanvasTool.CircleOutline or CanvasTool.Ellipse or CanvasTool.EllipseOutline or
        CanvasTool.Diamond or CanvasTool.DiamondOutline or CanvasTool.Triangle or CanvasTool.TriangleOutline or
        CanvasTool.Checkerboard;

    internal static SurfaceStroke Build(CanvasTool tool, Point start, Point end, int size = 1, bool round = false,
        bool fromCenter = false)
    {
        int radius = size / 2;
        if (tool is CanvasTool.Circle or CanvasTool.CircleOutline)
        {
            double dx = (double)end.X - start.X, dy = (double)end.Y - start.Y;
            int side = fromCenter ? (int)Math.Round(Math.Sqrt(dx * dx + dy * dy)) :
                (int)Math.Max(Math.Abs(dx), Math.Abs(dy));
            end = new(start.X + (end.X < start.X ? -side : side), start.Y + (end.Y < start.Y ? -side : side));
        }
        if (fromCenter) start = new(2 * start.X - end.X, 2 * start.Y - end.Y);
        Rectangle bounds = Rectangle.FromLTRB(Math.Min(start.X, end.X), Math.Min(start.Y, end.Y),
            Math.Max(start.X, end.X) + 1, Math.Max(start.Y, end.Y) + 1);
        if (tool == CanvasTool.Line || tool == CanvasTool.Place) bounds.Inflate(radius, radius);
        if (bounds.Width > MaxDimension || bounds.Height > MaxDimension)
            return new(bounds, [], -1);

        var strips = new List<Rectangle>(bounds.Height);
        if (tool is CanvasTool.Place or CanvasTool.Line)
        {
            var rows = new (int Left, int Right)[bounds.Height];
            foreach (Point center in WalkLine(start, end))
                foreach (Rectangle row in TipRows(center, size, round))
                {
                    ref var range = ref rows[row.Y - bounds.Y];
                    range = range.Left == range.Right ? (row.Left, row.Right) :
                        (Math.Min(range.Left, row.Left), Math.Max(range.Right, row.Right));
                }
            for (int i = 0; i < rows.Length; i++)
                Append(strips, bounds.Y + i, rows[i].Left, rows[i].Right);
        }
        else if (tool == CanvasTool.Rectangle) strips.Add(bounds);
        else if (tool == CanvasTool.Checkerboard)
        {
            int checkedCells = (bounds.Width * bounds.Height + 1) / 2;
            return checkedCells <= MaxCells ? new(bounds, [], checkedCells) { Alternating = true } : new(bounds, [], -1);
        }
        else
        {
            bool outline = tool is CanvasTool.RectangleOutline or CanvasTool.CircleOutline or CanvasTool.EllipseOutline
                or CanvasTool.DiamondOutline or CanvasTool.TriangleOutline;
            if (!outline && (long)bounds.Width * bounds.Height > MaxCells * 4L) return new(bounds, [], -1);
            var previous = (Left: 0, Right: 0);
            var current = ShapeRow(tool, bounds, bounds.Top, start, end);
            for (int y = bounds.Top; y < bounds.Bottom; y++)
            {
                var next = ShapeRow(tool, bounds, y + 1, start, end);
                if (!outline) Append(strips, y, current.Left, current.Right);
                else
                {
                    // A cell is interior only when all four orthogonal neighbors also belong to the shape.
                    int innerLeft = Math.Max(current.Left + 1, Math.Max(previous.Left, next.Left));
                    int innerRight = Math.Min(current.Right - 1, Math.Min(previous.Right, next.Right));
                    if (innerLeft >= innerRight) Append(strips, y, current.Left, current.Right);
                    else
                    {
                        Append(strips, y, current.Left, innerLeft);
                        Append(strips, y, innerRight, current.Right);
                    }
                }
                previous = current;
                current = next;
            }
        }
        int cells = strips.Sum(strip => strip.Width * strip.Height);
        return cells <= MaxCells ? new(bounds, strips, cells) : new(bounds, [], -1);
    }

    internal IEnumerable<Rectangle> CheckedStrips(Rectangle clip)
    {
        if (AlternatingRuns != null)
        {
            foreach (Rectangle run in AlternatingRuns)
            {
                Rectangle area = Rectangle.Intersect(run, clip);
                for (int y = area.Top; y < area.Bottom; y++)
                    for (int x = area.Left + ((area.Left - run.Left) & 1); x < area.Right; x += 2)
                        yield return new(x, y, 1, 1);
            }
            yield break;
        }
        Rectangle visible = Rectangle.Intersect(Bounds, clip);
        for (int y = visible.Top; y < visible.Bottom; y++)
        {
            int first = visible.Left + ((visible.Left - Bounds.Left + y - Bounds.Top) & 1);
            for (int x = first; x < visible.Right; x += 2)
                yield return new(x, y, 1, 1);
        }
    }

    private static (int Left, int Right) ShapeRow(CanvasTool tool, Rectangle bounds, int y, Point start, Point end)
    {
        if (y >= bounds.Bottom) return default;
        if (tool is CanvasTool.Triangle or CanvasTool.TriangleOutline)
        {
            int length = bounds.Height == 1 ? bounds.Width :
                1 + (int)((long)(bounds.Width - 1) * (bounds.Height - 1 - Math.Abs(y - start.Y)) / (bounds.Height - 1));
            return end.X >= start.X ? (bounds.Left, bounds.Left + length) : (bounds.Right - length, bounds.Right);
        }
        if (tool == CanvasTool.RectangleOutline) return (bounds.Left, bounds.Right);
        double distance = Math.Abs((2d * (y - bounds.Top) + 1) / bounds.Height - 1);
        double fraction = tool is CanvasTool.Diamond or CanvasTool.DiamondOutline
            ? 1 - distance : Math.Sqrt(1 - distance * distance);
        int inset = Math.Min((bounds.Width - 1) / 2, (int)Math.Ceiling((bounds.Width * (1 - fraction) - 1) / 2 - 1e-10));
        return (bounds.Left + Math.Max(0, inset), bounds.Right - Math.Max(0, inset));
    }

    internal static void Append(List<Rectangle> strips, int y, int left, int right)
    {
        if (right <= left) return;
        if (strips.Count > 0 && strips[^1] is var previous && previous.Left == left &&
            previous.Right == right && previous.Bottom == y)
        {
            previous.Height++;
            strips[^1] = previous;
        }
        else strips.Add(new(left, y, right - left, 1));
    }

    internal static IEnumerable<Rectangle> TipRows(Point center, int size, bool round)
    {
        int radius = size / 2;
        for (int z = -radius; z <= radius; z++)
        {
            int half = round ? (int)Math.Sqrt(radius * radius - z * z) : radius;
            yield return new(center.X - half, center.Y + z, 2 * half + 1, 1);
        }
    }

    internal static IEnumerable<Point> WalkLine(Point from, Point to)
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
}
