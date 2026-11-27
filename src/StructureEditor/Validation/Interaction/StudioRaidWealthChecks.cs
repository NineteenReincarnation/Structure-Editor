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
            CheckRosterProfile(folder.FullName);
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
        axis.ShowAmounts(Enumerable.Repeat(100_000L, 30).Concat(new[] { 81_000L, 100_000L, 101_000L, 1_000_000L, 1_200_000L }), 100_000);
        axis.Measure(size);
        axis.Arrange(new W.Rect(size));
        axis.UpdateLayout();
        var markers = Descendants(axis).OfType<WC.Button>()
            .Where(button => WA.AutomationProperties.GetName(button).EndsWith(" 台")).ToArray();
        var ten = markers.Single(button => WA.AutomationProperties.GetName(button) == "10w · 31 台");
        Need(markers.Any(button => WA.AutomationProperties.GetName(button) == "10.1w · 1 台") &&
            markers.Any(button => WA.AutomationProperties.GetName(button) == "120w · 1 台") &&
            markers.Sum(button => int.Parse((string)button.Content)) == 35,
            "The histogram must give every exact amount its own bar, including decimals and over 100w.");
        long opened = 0;
        axis.BandSelected += amount => opened = amount;
        ten.RaiseEvent(new W.RoutedEventArgs(WC.Button.ClickEvent));
        Need(opened == 100_000, "A histogram bar must open precisely the wealth it counted.");
        double right = 0;
        foreach (WC.Button button in markers.OrderBy(WC.Canvas.GetLeft))
        {
            double left = WC.Canvas.GetLeft(button);
            Need(left >= right && left + button.Width <= size.Width, "Histogram bars must not overlap or clip.");
            right = left + button.Width;
        }
    }

    private static void CheckRosterProfile(string folder)
    {
        string legacy = Path.Combine(folder, "Mod_Workshop_MechProtocolMod.xml");
        const string contents = """
            <SettingsBlock><ModSettings><MP_UnitRosters><overrides>
              <li><scope>Ordinary:MP_DropMixed</scope><unit>MP_FleshScyther</unit><package>Anno.MechProtocol</package>
                <values><keys><li>weight</li><li>enabled</li></keys><values><li>0.5</li><li>False</li></values></values></li>
              <li><scope>Ordinary:MP_DropMixed</scope><unit>FixtureMemberA</unit>
                <values><keys><li>enabled</li></keys><values><li>True</li></values></values></li>
              <li><scope>Ordinary:MP_DropMixed</scope><unit>FixtureMemberB</unit>
                <values><keys><li>enabled</li></keys><values><li>True</li></values></values></li>
              <li><scope>Cocoon</scope><unit>MissingPawn</unit><package>mod.absent</package>
                <values><keys><li>family</li></keys><values><li>Custom</li></values></values></li>
            </overrides></MP_UnitRosters><Unrelated>True</Unrelated></ModSettings></SettingsBlock>
            """;
        File.WriteAllText(legacy, contents);
        var profile = new StructureEditor.Compatibility.MP_RosterProfile(folder, null);
        var prior = profile.Load();
        Need(prior.Get("Ordinary:MP_DropMixed", "MP_FleshMilitor", "weight") == "0.5" &&
            prior.Entries[("Cocoon", "MissingPawn")].Package == "mod.absent",
            "Desktop rosters must migrate exact legacy scalars, aliases and missing packages.");
        using var catalog = new Catalog();
        catalog.Items.Add(new CatalogItem { Kind = "Pawn", DefName = "FixtureAutomatic", Group = "作业机械体", PackageId = "test.automatic" });
        var view = new MP_RaidRosterView(profile, catalog, null, new StudioPaths(), _ => true);
        var area = new W.Size(920, 595);
        view.Measure(area);
        view.Arrange(new W.Rect(area));
        view.UpdateLayout();
        var board = Descendants(view).OfType<WC.ListBox>().Single(list => list.SelectionMode == WC.SelectionMode.Extended);
        var groups = board.Items.Groups.Cast<System.Windows.Data.CollectionViewGroup>().ToArray();
        Need(groups.Select(item => item.Name).SequenceEqual(new[] { "已授权", "游戏判定", "未授权" }) &&
            groups.Select(item => item.ItemCount).SequenceEqual(new[] { 2, 1, 1 }),
            "The roster board must organize different authorization states in separate visual lanes.");
        var tiles = VisualDescendants(board).OfType<WC.ListBoxItem>().Take(2).ToArray();
        Need(tiles.Length == 2 && tiles[0].TranslatePoint(new W.Point(), board).X < tiles[1].TranslatePoint(new W.Point(), board).X &&
            tiles[0].TranslatePoint(new W.Point(), board).Y == tiles[1].TranslatePoint(new W.Point(), board).Y,
            "The first authorized members must share a card row in the desktop layout.");
        Descendants(view).OfType<WC.Button>().Single(button => Equals(button.Content, "未授权 1"))
            .RaiseEvent(new W.RoutedEventArgs(WC.Button.ClickEvent));
        Need(board.Items.Count == 1 && !view.HasEdits, "Filtering the board must not change roster data.");
        Descendants(view).OfType<WC.Button>().Single(button => Equals(button.Content, "单位参数"))
            .RaiseEvent(new W.RoutedEventArgs(WC.Button.ClickEvent));
        var boxes = Descendants(view).OfType<WC.TextBox>().ToArray();
        boxes.Single(box => box.Text == "0.5").Text = "7.25";
        Need(view.HasEdits && view.Save() && profile.Load().Get("Ordinary:MP_DropMixed", "MP_FleshMilitor", "weight") == "7.25",
            "The roster workspace must save edits through the standalone profile.");
        var current = profile.Load();
        Need(current.Get("Cocoon", "MissingPawn", "family") == "Custom" && File.ReadAllText(legacy) == contents,
            "The standalone file must preserve missing records and leave ModSettings byte-identical.");
        try
        {
            profile.Save(prior, prior);
            throw new InvalidOperationException("A stale roster draft overwrote the new file.");
        }
        catch (IOException) { }
        profile.Save(new StructureEditor.Compatibility.MP_RosterOverrides(), current);
        Need(profile.Load().Entries.Count == 0, "An empty standalone roster must override legacy customizations.");
    }

    private static IEnumerable<W.DependencyObject> VisualDescendants(W.DependencyObject root)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var descendant in VisualDescendants(child)) yield return descendant;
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
        Need(controls.OfType<WC.Button>().Any(button => WA.AutomationProperties.GetName(button) == "120w · 1 台"),
            "Thresholds past the histogram must still have exact, selectable entries.");
        Need(view.HandleKey(Keys.Right), "The main-window shortcut route must handle Right.");
        Need(Descendants(view).OfType<WC.TextBlock>().Any(text => text.Text == "11w 档 · 1 台"),
            "Right must select the next exact threshold.");
        Need(view.HandleKey(Keys.A), "A must select the previous exact threshold.");
        var input = controls.OfType<WC.TextBox>().Single(box => box.Text == "10w");
        input.Text = "12.5w";
        Need(view.HasEdits, "A pending threshold must be protected from accidental close.");
        controls.OfType<WC.Button>().Single(button => Equals(button.Content, "保存并应用"))
            .RaiseEvent(new W.RoutedEventArgs(WC.Button.ClickEvent));
        Need(!view.HasEdits && disk["First"] == 125_000 && disk["Second"] == 100_000,
            "Save must apply an exact pending edit and keep the workspace open.");
        input.Text = "14w";
        Need(view.Save() && disk["First"] == 140_000 && !view.HasEdits, "The workspace must support successive saves.");
        input.Text = "15w";
        controls.OfType<WC.Button>().Single(button => Equals(button.Content, "设置门槛"))
            .RaiseEvent(new W.RoutedEventArgs(WC.Button.ClickEvent));
        Need(view.HasEdits && view.HandleKey(Keys.Control | Keys.Z) && !view.HasEdits,
            "Ctrl+Z must undo a staged threshold in the active wealth workspace.");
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
            using var form = new ShortcutForm();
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
            Need(workspaces.MP_SelectedPageTitle == "袭击设置" && ReferenceEquals(view, host.Child)
                && input.Text == "15w" && view.HasEdits && store.Load()["FixturePawn"] == 100_000,
                "Switching to the structure workspace must preserve the wealth draft without saving it.");
            var raidPages = (MP_SectionTabs)form.Controls.Find("RaidSettingsPages", true).Single();
            raidPages.SelectedIndex = 1;
            var roster = (System.Windows.Forms.Integration.ElementHost)form.Controls.Find("RaidRosterWorkspace", true).Single();
            Need(form.InRaidRoster && roster.Child is MP_RaidRosterView, "Raid rosters must open inside the main window.");
            raidPages.SelectedIndex = 0;
            Need(ReferenceEquals(view, host.Child) && view.HasEdits, "The roster tab must not replace an unsaved wealth draft.");
            Need(form.Dispatch(Keys.Control | Keys.Z) && input.Text == "10w" && !view.HasEdits,
                "The native form shortcut path must undo a pending wealth edit across page switches.");
        }
        finally { Program.Paths = originalPaths; }
    }

    private sealed class ShortcutForm : MainForm
    {
        internal bool Dispatch(Keys keys)
        {
            Message message = default;
            return ProcessCmdKey(ref message, keys);
        }
    }

    private static IEnumerable<W.DependencyObject> Descendants(W.DependencyObject root)
        => W.LogicalTreeHelper.GetChildren(root).OfType<W.DependencyObject>()
            .SelectMany(child => new[] { child }.Concat(Descendants(child)));

    private static void Need(bool passed, string message)
    {
        if (!passed) throw new InvalidOperationException(message);
    }
}
