using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace StructureEditor;

public partial class StructureCanvas
{
    private bool showTurretFiringRanges;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowTurretFiringRanges
    {
        get => showTurretFiringRanges;
        set
        {
            if (showTurretFiringRanges == value) return;
            showTurretFiringRanges = value;
            Invalidate();
        }
    }

    private void DrawTurretFiringRange(Graphics graphics, PlacedItem item, RectangleF viewport, bool preview = false)
    {
        if (item.Kind != "Building") return;
        CatalogItem asset = Catalog.Find(item.Kind, item.DefName);
        if (asset?.TurretFiringRange is not float maximum || !float.IsFinite(maximum) || maximum <= 0) return;
        float minimum = asset.TurretMinimumRange ?? 0;
        PointF center = Screen(item.X, item.Z);
        RectangleF Bounds(float radius)
        {
            float pixels = radius * cellSize;
            return new(center.X - pixels, center.Y - pixels, 2 * pixels, 2 * pixels);
        }
        var outer = Bounds(maximum);
        if (!float.IsFinite(outer.Width) || !outer.IntersectsWith(viewport)) return;
        bool hasBlindSpot = float.IsFinite(minimum) && minimum > 0 && minimum < maximum;
        Color color = Color.FromArgb(202, 159, 248);
        using var coverage = new GraphicsPath(FillMode.Alternate);
        coverage.AddEllipse(outer);
        RectangleF inner = hasBlindSpot ? Bounds(minimum) : RectangleF.Empty;
        if (hasBlindSpot) coverage.AddEllipse(inner);

        var state = graphics.Save();
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var tint = new SolidBrush(Color.FromArgb(preview ? 23 : 14, color));
        using var edge = new Pen(Color.FromArgb(205, color), 1.6f)
        { DashStyle = preview ? DashStyle.Dash : DashStyle.Solid };
        graphics.FillPath(tint, coverage);
        graphics.DrawEllipse(edge, outer);
        if (hasBlindSpot)
        {
            edge.DashStyle = DashStyle.Dot;
            graphics.DrawEllipse(edge, inner);
        }
        graphics.Restore(state);

        if (cellSize >= 12 && viewport.Contains(center))
        {
            string distance = hasBlindSpot ? $"{minimum:0.##}–{maximum:0.##}" : $"{maximum:0.##}";
            TextRenderer.DrawText(graphics, $"射程 {distance} 格", Font,
                Point.Round(new(center.X + 8, center.Y - Font.Height - 7)),
                color, MP_StudioTheme.Canvas, TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping);
        }
    }
}
