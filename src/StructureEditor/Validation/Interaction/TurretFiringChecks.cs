using System.Xml.Linq;

namespace StructureEditor;

internal static class TurretFiringChecks
{
    internal static void Run()
    {
        var weapon = XElement.Parse("""
            <ThingDef><verbs>
                <li><isPrimary>false</isPrimary><range>70</range></li>
                <li><range>12.5</range><minRange>3.25</minRange></li>
            </verbs></ThingDef>
            """);
        Require(Catalog.ReadTurretFiringRanges(weapon) == (12.5f, 3.25f), "The primary verb supplies both ranges.");
        weapon.Descendants("minRange").Single().Value = "NaN";
        Require(Catalog.ReadTurretFiringRanges(weapon) == (12.5f, 0f), "An invalid minimum does not suppress a valid range.");

        using var catalog = new Catalog();
        catalog.Items.Add(new CatalogItem
        {
            Kind = "Building", DefName = "TestTurret", Label = "Test turret",
            TurretFiringRange = 8, TurretMinimumRange = 3
        });
        var document = new StructureDocument { Items = [new() { DefName = "TestTurret" }] };
        using var canvas = new CheckCanvas { Catalog = catalog, Document = document, Size = new(600, 470), Tool = CanvasTool.Select, ShowGrid = false };
        canvas.RestoreView(new(300, 235), 20);
        Require(!canvas.ShowTurretFiringRanges, "Firing range is initially off.");
        using var off = canvas.Frame();
        canvas.ShowTurretFiringRanges = true;
        using var on = canvas.Frame();
        Require(Pixel(off, new(5, 0)) != Pixel(on, new(5, 0)), "The firing area is tinted.");
        Require(Pixel(off, new(2, 0)) == Pixel(on, new(2, 0)), "The minimum range leaves a hole.");
        Require(Pixel(off, new(10, 0)) == Pixel(on, new(10, 0)), "Cells outside the firing radius stay unchanged.");
        canvas.VisibleLayers.Remove("Building");
        using var hidden = canvas.Frame();
        Require(Pixel(off, new(5, 0)) == Pixel(hidden, new(5, 0)), "Hidden buildings hide the firing overlay.");

        canvas.VisibleLayers.Add("Building");
        canvas.Document = new StructureDocument();
        canvas.Brush = catalog.Items[0];
        canvas.Tool = CanvasTool.Place;
        canvas.MoveTo(Point.Empty);
        using var ghost = canvas.Frame();
        Require(Pixel(off, new(5, 0)) != Pixel(ghost, new(5, 0)), "The selected turret shows its range before placement.");
        canvas.SetStamp(document.Items);
        using var stamp = canvas.Frame();
        Require(Pixel(off, new(5, 0)) != Pixel(stamp, new(5, 0)), "The pasted turret preview shows its range.");

        Color Pixel(Bitmap image, Point cell)
        {
            Point point = canvas.ClientFromCell(cell);
            return image.GetPixel(point.X, point.Y);
        }
    }

    internal static void CheckSwitch(MainForm form)
    {
        var menu = form.MainMenuStrip.Items.Find("TurretFiringRanges", true).OfType<ToolStripMenuItem>().Single();
        ToolStripButton button = Descendants(form).OfType<ToolStrip>().SelectMany(strip => strip.Items.OfType<ToolStripButton>())
            .Single(item => item.Name == "TurretFiringRanges");
        var canvas = Descendants(form).OfType<StructureCanvas>().Single();
        Require(!menu.Checked && !button.Checked && !canvas.ShowTurretFiringRanges, "Toolbar and View menu start off.");
        button.PerformClick();
        Require(menu.Checked && button.Checked && canvas.ShowTurretFiringRanges, "Toolbar turns on the menu and canvas.");
        menu.PerformClick();
        Require(!menu.Checked && !button.Checked && !canvas.ShowTurretFiringRanges, "Menu turns off the toolbar and canvas.");
    }

    private static IEnumerable<Control> Descendants(Control control)
    {
        foreach (Control child in control.Controls)
        {
            yield return child;
            foreach (Control descendant in Descendants(child)) yield return descendant;
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class CheckCanvas : StructureCanvas
    {
        internal void MoveTo(Point cell)
        {
            Point point = ClientFromCell(cell);
            OnMouseMove(new(MouseButtons.None, 0, point.X, point.Y, 0));
        }

        internal Bitmap Frame()
        {
            var frame = new Bitmap(Width, Height);
            using Graphics graphics = Graphics.FromImage(frame);
            graphics.Clear(BackColor);
            OnPaint(new(graphics, ClientRectangle));
            return frame;
        }
    }
}
