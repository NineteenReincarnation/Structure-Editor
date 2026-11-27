namespace StructureEditor;

public partial class MainForm
{
    private void PopulateSurfaceBrushes(ToolStripDropDownItem parent)
    {
        var checks = new List<(ToolStripMenuItem Item, Func<bool> Selected)>();
        void Add(string label, Action apply, Func<bool> selected)
        {
            var item = AddMenuAction(parent, label, apply);
            checks.Add((item, selected));
        }
        foreach (var (label, tool) in new (string, CanvasTool)[]
        {
            ("铅笔", CanvasTool.Place), ("直线", CanvasTool.Line),
            ("实心矩形", CanvasTool.Rectangle), ("空心矩形", CanvasTool.RectangleOutline),
            ("区域填充", CanvasTool.Fill)
        })
            Add(label, () => { canvas.Tool = tool; canvas.Focus(); }, () => canvas.Tool == tool);

        parent.DropDownItems.Add(new ToolStripSeparator());
        foreach (int size in new[] { 1, 3, 5, 9 })
            Add(size + " 格笔尖", () => { canvas.SurfaceBrushSize = size; canvas.Invalidate(); },
                () => canvas.SurfaceBrushSize == size);
        Add("方形笔尖", () => { canvas.RoundSurfaceBrush = false; canvas.Invalidate(); }, () => !canvas.RoundSurfaceBrush);
        Add("圆形笔尖", () => { canvas.RoundSurfaceBrush = true; canvas.Invalidate(); }, () => canvas.RoundSurfaceBrush);
        parent.DropDownOpening += (_, _) =>
        {
            foreach (var (item, selected) in checks) item.Checked = selected();
        };
    }
}
