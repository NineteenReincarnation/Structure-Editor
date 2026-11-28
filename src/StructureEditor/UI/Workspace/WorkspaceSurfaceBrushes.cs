namespace StructureEditor;

public partial class MainForm
{
    private static readonly (CanvasTool Tool, string Label)[] SurfaceBrushTools =
    [
        (CanvasTool.Place, "铅笔"), (CanvasTool.Line, "直线"), (CanvasTool.Fill, "区域填充"),
        (CanvasTool.Rectangle, "实心矩形"), (CanvasTool.RectangleOutline, "空心矩形"),
        (CanvasTool.Circle, "实心圆"), (CanvasTool.CircleOutline, "空心圆"),
        (CanvasTool.Ellipse, "实心椭圆"), (CanvasTool.EllipseOutline, "空心椭圆"),
        (CanvasTool.Diamond, "实心菱形"), (CanvasTool.DiamondOutline, "空心菱形"),
        (CanvasTool.Triangle, "实心直角三角"), (CanvasTool.TriangleOutline, "空心直角三角"),
        (CanvasTool.Checkerboard, "棋盘格")
    ];

    private static string SurfaceBrushLabel(CanvasTool tool) =>
        Array.Find(SurfaceBrushTools, choice => choice.Tool == tool).Label;

    private static readonly (SurfaceMirrorMode Mode, string Label)[] SurfaceMirrorChoices =
    [
        (SurfaceMirrorMode.Off, "关闭"), (SurfaceMirrorMode.LeftRight, "左右对称"),
        (SurfaceMirrorMode.UpDown, "上下对称"), (SurfaceMirrorMode.FourWay, "四向对称"),
        (SurfaceMirrorMode.EightWay, "八象对称")
    ];

    private static string SurfaceMirrorLabel(SurfaceMirrorMode mode) =>
        Array.Find(SurfaceMirrorChoices, choice => choice.Mode == mode).Label;

    private static Bitmap SurfaceBrushIcon(CanvasTool tool, int tipSize = 3, bool round = false)
    {
        const int size = 16;
        var icon = new Bitmap(size, size);
        using Graphics g = Graphics.FromImage(icon);
        using var ink = new SolidBrush(MP_StudioTheme.Text);
        if (tool == CanvasTool.Fill)
        {
            using var pen = new Pen(MP_StudioTheme.Text);
            g.DrawPolygon(pen, [new Point(2, 8), new(7, 3), new(12, 8), new(7, 13)]);
            g.FillRectangle(ink, 3, 8, 9, 1);
            g.FillRectangle(ink, 13, 10, 2, 4);
            return icon;
        }
        Point start = tool == CanvasTool.Place ? new(7, 7) : new(2, 2);
        Point end = tool == CanvasTool.Place ? start : new(13, tool is CanvasTool.Ellipse or CanvasTool.EllipseOutline ? 10 : 13);
        SurfaceStroke stroke = SurfaceStroke.Build(tool, start, end, tool == CanvasTool.Line ? 1 : tipSize, round);
        foreach (Rectangle strip in stroke.Alternating ? stroke.CheckedStrips(stroke.Bounds) : stroke.Strips)
            g.FillRectangle(ink, strip);
        return icon;
    }

    private void PopulateSurfaceBrushes(ToolStripDropDownItem parent)
    {
        var checks = new List<(ToolStripMenuItem Item, Func<bool> Selected)>();
        void Add(ToolStripDropDownItem owner, string label, Action apply, Func<bool> selected, Bitmap icon = null)
        {
            var item = AddMenuAction(owner, label, apply);
            if (icon != null)
            {
                item.Image = icon;
                item.Disposed += (_, _) => icon.Dispose();
            }
            checks.Add((item, selected));
        }
        foreach (var (tool, label) in SurfaceBrushTools)
        {
            if (tool is CanvasTool.Rectangle or CanvasTool.Checkerboard)
                parent.DropDownItems.Add(new ToolStripSeparator());
            Add(parent, label, () => { canvas.Tool = tool; canvas.Focus(); }, () => canvas.Tool == tool, SurfaceBrushIcon(tool, 7));
        }

        parent.DropDownItems.Add(new ToolStripSeparator());
        var tip = new ToolStripMenuItem("铅笔／直线笔尖");
        parent.DropDownItems.Add(tip);
        foreach (int size in new[] { 1, 3, 5, 9, 13, 15 })
            Add(tip, size + " 格", () => { canvas.SurfaceBrushSize = size; canvas.Invalidate(); },
                () => canvas.SurfaceBrushSize == size);
        tip.DropDownItems.Add(new ToolStripSeparator());
        Add(tip, "方形", () => { canvas.RoundSurfaceBrush = false; canvas.Invalidate(); }, () => !canvas.RoundSurfaceBrush, SurfaceBrushIcon(CanvasTool.Place, 9));
        Add(tip, "圆形", () => { canvas.RoundSurfaceBrush = true; canvas.Invalidate(); }, () => canvas.RoundSurfaceBrush, SurfaceBrushIcon(CanvasTool.Place, 9, round: true));

        var mirror = new ToolStripMenuItem("实时镜像");
        parent.DropDownItems.Add(mirror);
        foreach (var (mode, label) in SurfaceMirrorChoices)
            Add(mirror, label, () => { canvas.SetMirrorMode(mode); canvas.Focus(); }, () => canvas.MirrorMode == mode);
        mirror.DropDownItems.Add(new ToolStripSeparator());
        AddMenuAction(mirror, "按结构居中", () => { canvas.CenterMirrorOnLayout(); canvas.Focus(); });
        AddMenuAction(mirror, "在画布设置轴心…", () => { canvas.Focus(); canvas.StartMirrorAxisPick(); });
        void UpdateMirrorLabel() => mirror.Text = "实时镜像 · " + SurfaceMirrorLabel(canvas.MirrorMode);
        UpdateMirrorLabel();
        canvas.SurfaceMirrorChanged += UpdateMirrorLabel;
        mirror.Disposed += (_, _) => canvas.SurfaceMirrorChanged -= UpdateMirrorLabel;

        void UpdateChecks() { foreach (var (item, selected) in checks) item.Checked = selected(); }
        parent.DropDownOpening += (_, _) => UpdateChecks();
        tip.DropDownOpening += (_, _) => UpdateChecks();
        mirror.DropDownOpening += (_, _) => UpdateChecks();
    }
}
