using W = System.Windows;
using WA = System.Windows.Automation;
using WC = System.Windows.Controls;
using Store = StructureEditor.Compatibility.MP_RaidWealthStore;

namespace StructureEditor;

internal static class StudioRaidWealthChecks
{
    internal static void Run()
    {
        var folder = Directory.CreateTempSubdirectory("StructureEditorRaidWealth-");
        try
        {
            CheckStore(folder.FullName);
            CheckMainWindow(folder.FullName);
        }
        finally
        {
            foreach (var file in folder.GetFiles()) file.Delete();
            folder.Delete();
        }
        CheckAxis();
        CheckView();
    }

    private static void CheckStore(string folder)
    {
        var store = new Store(folder);
        const string legacy = """
            <SettingsBlock><ModSettings><MP_RaidWealthThresholds>
              <keys><li>First</li><li>Second</li><li>Beyond</li></keys>
              <values><li>10000</li><li>10000</li><li>120000</li></values>
            </MP_RaidWealthThresholds><OtherSetting>True</OtherSetting></ModSettings></SettingsBlock>
            """;
        string legacyFile = Path.Combine(folder, "Mod_Workshop_MechProtocolMod.xml");
        File.WriteAllText(legacyFile, legacy);
        var baseline = store.Load();
        Need(baseline.Count == 3 && baseline["First"] == 100_000 && baseline["Beyond"] == 1_200_000,
            "Legacy thresholds must migrate the old scale and preserve high or missing units.");
        var draft = new Dictionary<string, long>(baseline) { ["Second"] = 102_501 };
        store.Save(draft, baseline);
        Need(Store.Same(store.Load(), draft) && File.ReadAllText(legacyFile) == legacy,
            "Saving an exact threshold must preserve the unrelated legacy settings.");
        try
        {
            store.Save(baseline, baseline);
            throw new InvalidOperationException("An out-of-date draft replaced newer raid thresholds.");
        }
        catch (IOException) { }
        store.Save(new Dictionary<string, long>(), draft);
        Need(store.Load().Count == 0, "A saved empty file must override the nonempty legacy settings.");
    }

    private static void CheckAxis()
    {
        var axis = new MP_RaidWealthAxis();
        var size = new W.Size(380, 160);
        axis.Measure(size);
        axis.Arrange(new W.Rect(size));
        axis.ShowAmounts(Enumerable.Repeat(100_000L, 30)
            .Concat(Enumerable.Range(81, 30).Select(value => 1000L * value))
            .Append(1_000_000L).Append(1_200_000L), 100_000, 100_000, 100_000);
        var markers = axis.Children.OfType<WC.Button>().ToArray();
        var ten = markers.Single(button => WA.AutomationProperties.GetName(button).StartsWith("10w"));
        Need((string)ten.Content == "41" && markers.Sum(button => int.Parse((string)button.Content)) == 61,
            "The histogram must assign exact boundaries once and exclude wealth beyond 100w.");
        (long First, long Last) opened = default;
        axis.BandSelected += (first, last) => opened = (first, last);
        ten.RaiseEvent(new W.RoutedEventArgs(WC.Button.ClickEvent));
        Need(opened == (100_000, 199_999), "A histogram bar must open precisely the range it counted.");
        double right = 0;
        foreach (WC.Button button in markers.OrderBy(WC.Canvas.GetLeft))
        {
            double left = WC.Canvas.GetLeft(button);
            Need(left >= right && left + button.Width <= size.Width, "Histogram bars must not overlap or clip.");
            right = left + button.Width;
        }
    }

    private static void CheckView()
    {
        var disk = new Dictionary<string, long> { ["First"] = 100_000, ["Second"] = 100_000, ["Other"] = 110_000, ["Beyond"] = 1_200_000 };
        var view = new MP_RaidWealthView(null, () => disk, (values, baseline) =>
        {
            Need(Store.Same(disk, baseline), "Saving twice in one workspace must use the last saved baseline.");
            disk = new Dictionary<string, long>(values);
        }, "", () => true);
        var size = new W.Size(715, 505);
        view.Measure(size);
        view.Arrange(new W.Rect(size));
        view.UpdateLayout();
        var controls = Descendants(view).ToArray();
        Need(controls.OfType<WC.TextBlock>().Any(text => text.Text == "10w 档 · 2 台"), "The view must open the 10w list.");
        Need(controls.OfType<WC.Button>().Any(button => WA.AutomationProperties.GetName(button) == "120w 档 · 1 台"),
            "Thresholds past the histogram must still have exact, selectable entries.");
        controls.OfType<WC.Button>().Single(button => WA.AutomationProperties.GetName(button) == "11w 档 · 1 台")
            .RaiseEvent(new W.RoutedEventArgs(WC.Button.ClickEvent));
        Need(Descendants(view).OfType<WC.TextBlock>().Any(text => text.Text == "11w 档 · 1 台"),
            "Selecting an exact chip must replace the gallery with that exact group.");
        controls.OfType<WC.Button>().Single(button => WA.AutomationProperties.GetName(button) == "10w 档 · 2 台")
            .RaiseEvent(new W.RoutedEventArgs(WC.Button.ClickEvent));
        var input = controls.OfType<WC.TextBox>().Single(box => box.Text == "10w");
        input.Text = "12.5w";
        Need(view.HasEdits, "A pending threshold must be protected from accidental close.");
        controls.OfType<WC.Button>().Single(button => Equals(button.Content, "保存并应用"))
            .RaiseEvent(new W.RoutedEventArgs(WC.Button.ClickEvent));
        Need(!view.HasEdits && disk["First"] == 125_000 && disk["Second"] == 100_000,
            "Save must apply an exact pending edit and keep the workspace open.");
        input.Text = "14w";
        Need(view.Save() && disk["First"] == 140_000 && !view.HasEdits, "The workspace must support successive saves.");
    }

    private static void CheckMainWindow(string folder)
    {
        var originalPaths = Program.Paths;
        try
        {
            Program.Paths = new StudioPaths { ModsConfigPath = Path.Combine(folder, "ModsConfig.xml") };
            var store = new Store(folder);
            store.Save(new Dictionary<string, long> { ["FixturePawn"] = 100_000 }, store.Load());
            using var catalog = new Catalog();
            using var form = new MainForm();
            var document = new StructureDocument { DefName = "SE_WealthWorkspaceFixture" };
            form.BindForChecks(catalog, document);
            var workspaces = (MP_SectionTabs)form.Controls.Find("PrimaryWorkspaces", true).Single();
            var host = (System.Windows.Forms.Integration.ElementHost)form.Controls.Find("RaidWealthWorkspace", true).Single();
            Need(workspaces.MP_SelectedPageTitle == "结构编辑" && host.Child == null, "The main window must start on the structure workspace.");
            form.SelectPrimaryWorkspace(true);
            var view = (MP_RaidWealthView)host.Child;
            var input = Descendants(view).OfType<WC.TextBox>().Single(box => box.Text == "10w");
            input.Text = "15w";
            form.SelectPrimaryWorkspace(false);
            var canvas = (StructureCanvas)typeof(MainForm).GetField("canvas",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(form)!;
            Need(ReferenceEquals(canvas.Document, document), "Switching workspaces must keep the same structure document.");
            form.SelectPrimaryWorkspace(true);
            Need(workspaces.MP_SelectedPageTitle == "袭击财富线" && ReferenceEquals(view, host.Child)
                && input.Text == "15w" && view.HasEdits && store.Load()["FixturePawn"] == 100_000,
                "Switching to the structure workspace must preserve the wealth draft without saving it.");
        }
        finally { Program.Paths = originalPaths; }
    }

    private static IEnumerable<W.DependencyObject> Descendants(W.DependencyObject root)
        => W.LogicalTreeHelper.GetChildren(root).OfType<W.DependencyObject>()
            .SelectMany(child => new[] { child }.Concat(Descendants(child)));

    private static void Need(bool passed, string message)
    {
        if (!passed) throw new InvalidOperationException(message);
    }
}
