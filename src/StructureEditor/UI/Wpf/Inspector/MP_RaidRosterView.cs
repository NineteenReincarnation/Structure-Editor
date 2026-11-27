using StructureEditor.Compatibility;
using W = System.Windows;
using WC = System.Windows.Controls;
using WI = System.Windows.Input;
using UI = StructureEditor.MP_RaidWealthView;

namespace StructureEditor;

internal sealed partial class MP_RaidRosterView : WC.UserControl
{
    private readonly MP_RosterProfile profile;
    private readonly Func<string, bool> confirm;
    private MP_RosterOverrides baseline, draft;
    private readonly Stack<MP_RosterOverrides> undo = new();
    private readonly WC.TextBox search = UI.Input("搜索编组机械体或模组");
    private readonly WC.ListBox queues = List(), units = List();
    private readonly WC.StackPanel details = new();
    private readonly WC.TextBlock status = UI.Copy("", 13, true), count = UI.Copy("", 13, true);
    private readonly WC.Button[] sections = new WC.Button[4];
    private readonly WC.Button save, discard, undoButton, newGroup, addUnits, removeUnits;
    private readonly WC.TextBlock heading = UI.Copy("", 18);
    private MP_RosterDefaults defaults = new();
    private Catalog catalog;
    private MP_RosterSection section;
    private MP_RosterGroup group;
    private Dictionary<string, CatalogItem> assets = new();
    private string[] catalogUnits = [];
    private Dictionary<string, string> packages = new(StringComparer.OrdinalIgnoreCase);
    private bool rebuilding, unitDetails;

    internal bool HasEdits => !draft.SameAs(baseline);

    internal MP_RaidRosterView(MP_RosterProfile profile, Catalog catalog, string modRoot, StudioPaths paths, Func<string, bool> confirm)
    {
        this.profile = profile;
        this.confirm = confirm;
        baseline = profile.Load();
        draft = baseline.Copy();
        MP_LiltTheme.Apply(this);
        Background = MP_StudioTheme.Brush(MP_StudioTheme.Window);

        var root = new WC.Grid { Margin = new W.Thickness(14, 10, 14, 0) };
        root.RowDefinitions.Add(new WC.RowDefinition { Height = W.GridLength.Auto });
        root.RowDefinitions.Add(new WC.RowDefinition());
        root.RowDefinitions.Add(new WC.RowDefinition { Height = W.GridLength.Auto });
        var categories = new WC.WrapPanel { Margin = new W.Thickness(0, 0, 0, 9) };
        string[] captions = ["普通战术", "肃清主力", "机械卵鞘", "第三方兼容"];
        for (int i = 0; i < captions.Length; i++)
        {
            var target = (MP_RosterSection)i;
            sections[i] = UI.Action(captions[i], () => { section = target; group = null; unitDetails = false; RefreshQueues(); });
            categories.Children.Add(sections[i]);
        }
        Put(root, categories, 0, 0);

        var body = new WC.Grid();
        body.ColumnDefinitions.Add(new WC.ColumnDefinition { Width = new W.GridLength(205) });
        body.ColumnDefinitions.Add(new WC.ColumnDefinition());
        body.ColumnDefinitions.Add(new WC.ColumnDefinition { Width = new W.GridLength(275) });
        var left = new WC.DockPanel();
        Top(left, UI.Copy("战术队列", 17));
        newGroup = UI.Action("新建主力队列", AddGroup);
        WC.DockPanel.SetDock(newGroup, WC.Dock.Bottom);
        left.Children.Add(newGroup);
        left.Children.Add(WithScrollRail(queues));
        Put(body, Panel(left, new W.Thickness(0, 0, 10, 0)), 0, 0);

        var middle = new WC.DockPanel();
        var title = new WC.DockPanel { Margin = new W.Thickness(0, 0, 0, 5) };
        count.TextTrimming = W.TextTrimming.CharacterEllipsis;
        WC.DockPanel.SetDock(count, WC.Dock.Right);
        title.Children.Add(count);
        title.Children.Add(heading);
        Top(middle, title);
        Top(middle, BuildBoardSummary());
        var boardTools = new WC.DockPanel { Margin = new W.Thickness(0, 0, 0, 10) };
        var memberActions = new WC.StackPanel { Orientation = WC.Orientation.Horizontal };
        addUnits = UI.Action("加入所选", () => SetMembership(true));
        removeUnits = UI.Action("移出所选", () => SetMembership(false));
        memberActions.Children.Add(addUnits);
        memberActions.Children.Add(removeUnits);
        WC.DockPanel.SetDock(memberActions, WC.Dock.Right);
        boardTools.Children.Add(memberActions);
        search.ToolTip = "按名称、DefName 或模组搜索";
        var searchHost = new WC.Grid();
        var hint = UI.Copy("搜索机械体…", 12, true);
        hint.Margin = new W.Thickness(8, 0, 0, 0);
        hint.IsHitTestVisible = false;
        search.TextChanged += (_, _) => hint.Visibility = search.Text.Length == 0 ? W.Visibility.Visible : W.Visibility.Collapsed;
        searchHost.Children.Add(search);
        searchHost.Children.Add(hint);
        boardTools.Children.Add(searchHost);
        Top(middle, boardTools);
        ConfigureBoard();
        units.AllowDrop = true;
        units.DragOver += (_, e) => SetDragEffect(e);
        units.Drop += (_, e) => AcceptDrop(e);
        W.Point? dragStart = null;
        units.PreviewMouseLeftButtonDown += (_, e) => dragStart = e.GetPosition(units);
        units.PreviewMouseLeftButtonUp += (_, _) => dragStart = null;
        units.PreviewMouseMove += (_, e) =>
        {
            if (dragStart is not W.Point start || e.LeftButton != WI.MouseButtonState.Pressed) return;
            W.Vector distance = e.GetPosition(units) - start;
            if (Math.Abs(distance.X) < W.SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(distance.Y) < W.SystemParameters.MinimumVerticalDragDistance) return;
            dragStart = null;
            string[] ids = SelectedIds();
            if (ids.Length > 0) W.DragDrop.DoDragDrop(units, new W.DataObject(DragFormat, ids), W.DragDropEffects.Copy);
        };
        var board = WithScrollRail(units);
        board.Children.Add(boardEmpty);
        middle.Children.Add(board);
        Put(body, Panel(middle, new W.Thickness(0)), 0, 1);
        Put(body, Panel(UI.Scroll(details), new W.Thickness(10, 0, 0, 0)), 0, 2);
        Put(root, body, 1, 0);

        var footer = new WC.DockPanel { Margin = new W.Thickness(0, 9, 0, 8) };
        var buttons = new WC.WrapPanel();
        undoButton = UI.Action("撤销", Undo);
        var reset = UI.Action("恢复全部默认", () =>
        {
            if (!confirm("恢复所有编组的发布默认值？保存后生效。")) return;
            Change(() => draft.Entries.Clear(), RefreshQueues);
        });
        discard = UI.Action("放弃更改", Discard);
        save = UI.Action("保存并应用", () => Save());
        save.ToolTip = profile.FilePath;
        UI.PaintChoice(save, true);
        foreach (var button in new[] { undoButton, reset, discard, save }) buttons.Children.Add(button);
        WC.DockPanel.SetDock(buttons, WC.Dock.Right);
        footer.Children.Add(buttons);
        status.TextWrapping = W.TextWrapping.Wrap;
        footer.Children.Add(status);
        Put(root, footer, 2, 0);
        Content = root;

        SizeChanged += (_, _) =>
        {
            body.ColumnDefinitions[0].Width = new W.GridLength(Math.Clamp(ActualWidth * .18, 128, 232));
            body.ColumnDefinitions[2].Width = new W.GridLength(Math.Clamp(ActualWidth * .24, 170, 310));
        };
        queues.SelectionChanged += (_, _) =>
        {
            if (rebuilding) return;
            group = (queues.SelectedItem as WC.ListBoxItem)?.Tag as MP_RosterGroup;
            unitDetails = false;
            RefreshUnits();
        };
        units.SelectionChanged += (_, _) =>
        {
            if (rebuilding) return;
            unitDetails = units.SelectedItem != null;
            DrawDetails();
            UpdateSelectionActions();
        };
        search.TextChanged += (_, _) => RefreshUnits();
        PreviewKeyDown += (_, e) =>
        {
            Keys key = (Keys)WI.KeyInterop.VirtualKeyFromKey(e.Key);
            if (WI.Keyboard.Modifiers.HasFlag(WI.ModifierKeys.Control)) key |= Keys.Control;
            if (WI.Keyboard.Modifiers.HasFlag(WI.ModifierKeys.Shift)) key |= Keys.Shift;
            if (WI.Keyboard.Modifiers.HasFlag(WI.ModifierKeys.Alt)) key |= Keys.Alt;
            e.Handled = HandleKey(key);
        };
        SetCatalog(catalog, modRoot, paths);
    }

    internal void SetCatalog(Catalog source, string modRoot, StudioPaths paths)
    {
        catalog = source;
        portraits.SetCatalog(source);
        defaults = MP_RosterDefaults.Load(modRoot, catalog, paths);
        assets = (catalog?.Items ?? []).Where(item => item.Kind == "Pawn")
            .DistinctBy(item => item.DefName).ToDictionary(item => item.DefName);
        catalogUnits = assets.Values.Where(item => item.Group?.EndsWith("机械体", StringComparison.Ordinal) == true)
            .Select(item => item.DefName).Concat(defaults.RegisteredUnits)
            .Concat(defaults.Groups.SelectMany(item => item.Entries.Keys))
            .Distinct().Where(assets.ContainsKey).ToArray();
        packages = (catalog?.Sources ?? []).Where(source => MP_RosterDefaults.ThirdParty(source.PackageId))
            .DistinctBy(source => source.PackageId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(source => source.PackageId.ToLowerInvariant(), source => source.Name, StringComparer.OrdinalIgnoreCase);
        RefreshQueues();
    }

    internal void RefreshConfiguration()
    {
        if (HasEdits) return;
        var current = profile.Load();
        if (current.SameAs(baseline)) return;
        baseline = current;
        draft = current.Copy();
        undo.Clear();
        RefreshQueues();
    }

    private IEnumerable<MP_RosterGroup> Groups(MP_RosterSection page)
    {
        if (page == MP_RosterSection.Compatibility)
        {
            yield return MP_RosterDefaults.Fallback(page, "Global", "全局自动兼容");
            foreach (string id in packages.Keys.Concat(draft.Entries.Where(pair => pair.Key.Scope == "Compatibility")
                .Select(pair => pair.Key.Unit)).Concat(draft.Entries.Values.Select(entry => entry.Package))
                .Where(MP_RosterDefaults.ThirdParty).Select(id => id.ToLowerInvariant()).Distinct().Order())
                yield return MP_RosterDefaults.Fallback(page, id, packages.GetValueOrDefault(id) ?? id);
            yield break;
        }
        var published = defaults.Groups.Where(candidate => candidate.Section == page).ToArray();
        foreach (var item in published) yield return item;
        string prefix = page == MP_RosterSection.Main ? "Main:" : "Ordinary:";
        string settingsScope = page == MP_RosterSection.Main ? "MainGroup" : "Strategy";
        if (page == MP_RosterSection.Cocoon)
        {
            if (published.Length == 0) yield return MP_RosterDefaults.Fallback(page, "Cocoon", "机械卵鞘");
            yield break;
        }
        foreach (string id in draft.Entries.Keys.Where(key => key.Scope == settingsScope || key.Scope.StartsWith(prefix, StringComparison.Ordinal))
            .Select(key => key.Scope == settingsScope ? key.Unit : key.Scope[prefix.Length..]).Where(id => id.Length > 0)
            .Distinct().Except(published.Select(item => item.Id)).Order())
            yield return MP_RosterDefaults.Fallback(page, id, id.StartsWith("MP_CustomGroup_", StringComparison.Ordinal) ? "自定义队列 " + id[15..] : id);
    }

    private void RefreshQueues()
    {
        rebuilding = true;
        string previous = group?.Id;
        queues.Items.Clear();
        foreach (var item in Groups(section))
        {
            var row = new WC.ListBoxItem { Tag = item, AllowDrop = true };
            row.Content = QueueLabel(item);
            row.DragOver += (_, e) => SetDragEffect(e);
            row.Drop += (_, e) =>
            {
                if (section == MP_RosterSection.Compatibility || !e.Data.GetDataPresent(DragFormat)) return;
                queues.SelectedItem = row;
                AcceptDrop(e);
            };
            queues.Items.Add(row);
            if (item.Id == previous) queues.SelectedItem = row;
        }
        if (queues.SelectedIndex < 0 && queues.Items.Count > 0) queues.SelectedIndex = 0;
        group = (queues.SelectedItem as WC.ListBoxItem)?.Tag as MP_RosterGroup;
        newGroup.Visibility = section == MP_RosterSection.Main ? W.Visibility.Visible : W.Visibility.Collapsed;
        foreach (var (button, index) in sections.Select((button, index) => (button, index))) UI.PaintChoice(button, index == (int)section);
        rebuilding = false;
        RefreshUnits();
    }

    private string Label(MP_RosterGroup item)
        => draft.Get("MainGroup", item.Id, "name") is { Length: > 0 } name ? name : item.Label;
    private string UnitPackage(string id) => assets.GetValueOrDefault(id)?.PackageId ?? (group != null &&
        draft.Entries.TryGetValue((group.Scope, id), out var entry) && entry.Package != null ? entry.Package :
        draft.Entries.Where(pair => pair.Key.Unit == id).Select(pair => pair.Value.Package).FirstOrDefault(package => package != null));

    private bool? Membership(string id) => MemberState(group, id);

    private bool? MemberState(MP_RosterGroup item, string id)
    {
        string raw = draft.Get(item.Scope, id, "enabled");
        if (bool.TryParse(raw, out bool manual)) return manual;
        string package = assets.GetValueOrDefault(id)?.PackageId ??
            (draft.Entries.TryGetValue((item.Scope, id), out var row) ? row.Package : null);
        return defaults.InheritedEnabled(item, id, package, draft);
    }

    private string[] UnitIds() => group == null ? [] : catalogUnits.Concat(group.Entries.Keys)
        .Concat(draft.Entries.Keys.Where(key => key.Scope == group.Scope).Select(key => key.Unit)).Distinct().ToArray();

    private void RefreshUnits()
    {
        string[] selected = SelectedIds();
        rebuilding = true;
        bool editingUnits = group != null && section != MP_RosterSection.Compatibility;
        boardRows.Clear();
        int[] totals = new int[BoardStates.Length];
        if (editingUnits)
        {
            string term = search.Text.Trim();
            foreach (string id in UnitIds().OrderBy(id => assets.GetValueOrDefault(id)?.Label ?? id, StringComparer.CurrentCultureIgnoreCase))
            {
                CatalogItem asset = assets.GetValueOrDefault(id);
                string label = asset?.Label ?? id, package = UnitPackage(id);
                if (!label.Contains(term, StringComparison.CurrentCultureIgnoreCase) && !id.Contains(term, StringComparison.OrdinalIgnoreCase) &&
                    !(asset?.Pack ?? package ?? "").Contains(term, StringComparison.OrdinalIgnoreCase)) continue;
                int state = BoardState(Membership(id));
                totals[state]++;
                if (boardFilter >= 0 && state != boardFilter) continue;
                boardRows.Add(new UnitRow(id, label, package, asset, state, draft.Get(group.Scope, id, "enabled")));
            }
        }
        var grouped = new System.Windows.Data.ListCollectionView(boardRows.OrderBy(row => row.State).ToList());
        grouped.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(nameof(UnitRow.Lane)));
        units.ItemsSource = grouped;
        foreach (UnitRow row in units.Items)
            if (selected.Contains(row.Id)) units.SelectedItems.Add(row);
        if (units.SelectedIndex < 0 && units.Items.Count > 0) units.SelectedIndex = 0;
        rebuilding = false;
        heading.Text = group == null ? "未读取到战术队列" : Label(group);
        units.Visibility = search.Visibility = addUnits.Visibility = removeUnits.Visibility = boardSummary.Visibility =
            editingUnits ? W.Visibility.Visible : W.Visibility.Collapsed;
        boardEmpty.Text = editingUnits ? "这个视图里没有机械体" : "";
        boardEmpty.Visibility = editingUnits && boardRows.Count == 0 ? W.Visibility.Visible : W.Visibility.Collapsed;
        UpdateBoardSummary(totals, editingUnits);
        UpdateSelectionActions();
        RefreshBoardWeights();
        RefreshImages();
        DrawDetails();
        UpdateStatus();
    }

    private void DrawDetails()
    {
        details.Children.Clear();
        inspectorPortrait = null;
        inspectorAsset = null;
        if (group == null) return;
        void Header(string label)
        {
            var title = UI.Copy(label, 16);
            title.Margin = new W.Thickness(0, 8, 0, 7);
            details.Children.Add(title);
        }
        if (section == MP_RosterSection.Compatibility)
        {
            Header("自动兼容");
            Choice("Compatibility", group.Id, "enabled", "允许自动兼容",
                (group.Id == "Global" ? defaults.GlobalAuto : true).ToString(), ["True", "False"]);
            var hint = UI.Copy("第三方机械体的 Combat 资格和战术适配由游戏根据已加载的 Def 判定。", 12, true);
            hint.TextWrapping = W.TextWrapping.Wrap;
            details.Children.Add(hint);
            return;
        }
        var modes = new WC.WrapPanel { Margin = new W.Thickness(0, 0, 0, 5) };
        var queueMode = UI.Action("队列参数", () => { unitDetails = false; DrawDetails(); });
        var unitMode = UI.Action("单位参数", () => { unitDetails = true; DrawDetails(); });
        unitMode.IsEnabled = units.SelectedItem != null;
        UI.PaintChoice(queueMode, !unitDetails || !unitMode.IsEnabled);
        UI.PaintChoice(unitMode, unitDetails && unitMode.IsEnabled);
        modes.Children.Add(queueMode);
        modes.Children.Add(unitMode);
        details.Children.Add(modes);
        if (unitDetails && units.SelectedItem is UnitRow unit)
        {
            details.Children.Add(InspectUnit(unit));
            Choice(group.Scope, unit.Id, "enabled", "参与授权", defaults.InheritedEnabled(group, unit.Id, unit.Package, draft)?.ToString() ?? "游戏自动判定",
                ["True", "False"], unit.Package, RefreshUnits);
            void Value(string key, string label) => EditField(group.Scope, unit.Id, key, label, defaults.MemberDefault(group, unit.Id, key), unit.Package);
            void Option(string key, string label, string[] options) => Choice(group.Scope, unit.Id, key, label, defaults.MemberDefault(group, unit.Id, key), options, unit.Package);
            Value("weight", section == MP_RosterSection.Main ? "变种权重" : "单位权重");
            if (section == MP_RosterSection.Ordinary)
            {
                Option("role", "战斗角色", ["MP_Auto", "MP_Melee", "MP_Ranged"]);
                Option("class", "重量级", ["MP_Auto", "MP_Light", "MP_Medium", "MP_Heavy"]);
                Option("breacher", "破障", ["True", "False"]);
                Option("siege", "攻城", ["True", "False"]);
                Option("exception", "近战例外", ["True", "False"]);
            }
            if (section == MP_RosterSection.Cocoon)
            {
                Value("family", "族系"); Value("variant", "变种标识"); Value("role", "战术角色");
                Value("tier", "层级"); Value("cost", "费用（-1 继承）"); Option("default", "标准变种", ["True", "False"]);
            }
            return;
        }
        if (section == MP_RosterSection.Ordinary)
        {
            EditField("Strategy", group.Id, "weight", "战术权重", Default("weight", "1"));
            Choice("Strategy", group.Id, "filter", "筛选", Default("filter", "MP_Mixed"), ["MP_Mixed", "MP_Melee", "MP_Ranged", "MP_Breacher", "MP_Siege"]);
            EditField("Strategy", group.Id, "min", "最少数量", Default("min", "1"));
            EditField("Strategy", group.Id, "max", "最多数量", Default("max", "3"));
            EditField("Strategy", group.Id, "cpMin", "最低 CP", Default("cpMin", "120"));
            EditField("Strategy", group.Id, "cpMax", "最高 CP", Default("cpMax", "420"));
            Choice("Strategy", group.Id, "heavy", "允许重型", Default("heavy", "False"), ["True", "False"]);
        }
        if (section == MP_RosterSection.Main)
        {
            EditField("MainGroup", group.Id, "name", "队列名称", group.Label);
            EditField("MainGroup", group.Id, "weight", "类别权重", Default("weight", "1"));
        }
        details.Children.Add(UI.Action("恢复此队列默认", () => Change(() =>
        {
            foreach (var key in draft.Entries.Keys.Where(key => key.Scope == group.Scope ||
                key.Scope == group.SettingsScope && key.Unit == group.Id).ToArray()) draft.Entries.Remove(key);
        }, RefreshQueues)));

    }

    private string Default(string key, string fallback) => group.Settings.GetValueOrDefault(key, fallback);

    private void EditField(string scope, string id, string field, string label, string inherited, string package = null)
    {
        var box = UI.Input(label);
        box.Text = draft.Get(scope, id, field, inherited) ?? "";
        box.ToolTip = "发布默认 · " + inherited;
        box.TextChanged += (_, _) => Change(() => draft.Set(scope, id, field, box.Text == inherited ? null : box.Text.Trim(), package));
        var row = Field(label, box);
        var inherit = UI.Action("继承", () =>
        {
            box.Text = inherited ?? "";
            Change(() => draft.Set(scope, id, field, null));
        });
        WC.DockPanel.SetDock(inherit, WC.Dock.Right);
        row.Children.Insert(0, inherit);
    }

    private void Choice(string scope, string id, string key, string label, string inherited, string[] values,
        string package = null, Action refresh = null)
    {
        static string Display(string value) => value switch
        {
            "True" or "true" => "是", "False" or "false" => "否", "MP_Auto" => "自动",
            "MP_Melee" => "近战", "MP_Ranged" => "远程", "MP_Light" => "轻型", "MP_Medium" => "中型",
            "MP_Heavy" => "重型", "MP_Mixed" => "混编", "MP_Breacher" => "破障", "MP_Siege" => "攻城", _ => value
        };
        string selected = draft.Get(scope, id, key);
        string Caption(string value) => (value == null ? "继承 · " + Display(inherited) : Display(value)) + " ▾";
        var menu = new WC.ContextMenu
        {
            Background = MP_StudioTheme.Brush(MP_StudioTheme.PanelRaised),
            Foreground = MP_StudioTheme.Brush(MP_StudioTheme.Text)
        };
        var picker = UI.Action(Caption(selected), () => menu.IsOpen = true);
        picker.Margin = new W.Thickness(0);
        menu.PlacementTarget = picker;
        menu.Placement = WC.Primitives.PlacementMode.Bottom;
        foreach (string value in new string[] { null }.Concat(values))
        {
            var option = new WC.MenuItem { Header = value == null ? "继承 · " + Display(inherited) : Display(value),
                Foreground = MP_StudioTheme.Brush(MP_StudioTheme.Text) };
            option.Click += (_, _) =>
            {
                Change(() => draft.Set(scope, id, key, value, package), refresh);
                picker.Content = Caption(value);
            };
            menu.Items.Add(option);
        }
        Field(label, picker);
    }

    private WC.DockPanel Field(string label, W.FrameworkElement field)
    {
        var title = UI.Copy(label, 12, true);
        title.Margin = new W.Thickness(0, 6, 0, 3);
        details.Children.Add(title);
        var row = new WC.DockPanel { Margin = new W.Thickness(0, 0, 0, 2) };
        row.Children.Add(field);
        details.Children.Add(row);
        return row;
    }

    private void AddGroup()
    {
        var used = Groups(MP_RosterSection.Main).Select(item => item.Id).ToHashSet();
        int index = 1;
        while (used.Contains("MP_CustomGroup_" + index)) index++;
        string id = "MP_CustomGroup_" + index;
        group = MP_RosterDefaults.Fallback(section, id, $"自定义队列 {index}");
        Change(() => draft.Set("MainGroup", id, "weight", "1"), RefreshQueues);
    }

    private const string DragFormat = "StructureEditor.MechProtocol.RosterUnits";
    private string[] SelectedIds() => units.SelectedItems.OfType<UnitRow>().Select(unit => unit.Id).ToArray();
    private void SetMembership(bool enabled) => SetMembership(SelectedIds(), enabled);

    private void SetMembership(string[] ids, bool enabled)
    {
        if (group == null || ids.Length == 0 || section == MP_RosterSection.Compatibility) return;
        Change(() =>
        {
            foreach (string id in ids)
                if (!enabled || section != MP_RosterSection.Main || id != "Mech_WarUrchin")
                    draft.Set(group.Scope, id, "enabled", enabled.ToString(), UnitPackage(id));
        }, RefreshUnits);
    }

    private void SetDragEffect(W.DragEventArgs e)
    {
        e.Effects = section != MP_RosterSection.Compatibility && e.Data.GetDataPresent(DragFormat) ? W.DragDropEffects.Copy : W.DragDropEffects.None;
        e.Handled = true;
    }

    private void AcceptDrop(W.DragEventArgs e)
    {
        if (e.Data.GetData(DragFormat) is string[] ids) SetMembership(ids, true);
        e.Handled = true;
    }

    private void Change(Action update, Action refresh = null)
    {
        MP_RosterOverrides previous = draft.Copy();
        update();
        if (!previous.SameAs(draft)) undo.Push(previous);
        if (refresh != null) refresh();
        else
        {
            RefreshBoardWeights();
            RefreshQueueLabels();
            UpdateStatus();
        }
    }

    private void Undo()
    {
        if (!undo.TryPop(out var previous)) return;
        draft = previous;
        RefreshQueues();
    }

    private void Discard()
    {
        if (!confirm("放弃未保存的袭击编组修改？")) return;
        try
        {
            baseline = profile.Load();
            draft = baseline.Copy();
            undo.Clear();
            RefreshQueues();
        }
        catch (Exception error) { status.Text = error.Message; }
    }

    internal bool Save()
    {
        if (!HasEdits) return true;
        string invalid = defaults.Validate(draft);
        if (invalid != null) { status.Text = invalid; return false; }
        string[] emptied = defaults.Groups.Where(item => HasKnownMembers(item, baseline) && !HasKnownMembers(item, draft))
            .Select(Label).Distinct().ToArray();
        if (emptied.Length > 0 && !confirm("这些队列将没有已确认授权且权重大于零的单位：" + string.Join("、", emptied) + "。仍然保存？"))
            return false;
        try
        {
            profile.Save(draft, baseline);
            baseline = draft.Copy();
            undo.Clear();
            UpdateStatus();
            status.Text = "编组已保存，游戏会在后续生成时读取。";
            return true;
        }
        catch (Exception error) { status.Text = error.Message; return false; }
    }

    private bool HasKnownMembers(MP_RosterGroup item, MP_RosterOverrides settings)
    {
        if (item.Section == MP_RosterSection.Main && settings.Get("MainGroup", item.Id, "weight", item.Settings.GetValueOrDefault("weight", "1")) == "0")
            return false;
        var members = item.Entries.Keys.Concat(settings.Entries.Keys.Where(key => key.Scope == item.Scope).Select(key => key.Unit)).Distinct();
        foreach (string id in members)
        {
            string enabled = settings.Get(item.Scope, id, "enabled");
            if (bool.TryParse(enabled, out bool manual) ? !manual : defaults.InheritedEnabled(item, id, assets.GetValueOrDefault(id)?.PackageId, settings) != true)
                continue;
            string weight = settings.Get(item.Scope, id, "weight", defaults.MemberDefault(item, id, "weight"));
            if (double.TryParse(weight, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double value) && value > 0)
                return true;
        }
        return false;
    }

    private void UpdateStatus()
    {
        save.IsEnabled = discard.IsEnabled = HasEdits;
        undoButton.IsEnabled = undo.Count > 0;
        status.Text = HasEdits ? "有未保存的编组修改" : defaults.Loaded ? "未修改的字段继承发布配置" : "尚未读取到 MechProtocol 的发布队列，可查看已有覆盖。";
    }

    internal void FocusSelection()
    {
        if (units.Visibility == W.Visibility.Visible && units.Items.Count > 0)
        { units.Focus(); if (units.SelectedItem != null) units.ScrollIntoView(units.SelectedItem); }
        else queues.Focus();
    }

    internal bool HandleKey(Keys key)
    {
        var input = WI.Keyboard.FocusedElement as WC.TextBox;
        bool typing = input != null && IsAncestorOf(input);
        switch (key)
        {
            case Keys.Control | Keys.S: Save(); return true;
            case Keys.Control | Keys.F: if (search.Visibility == W.Visibility.Visible) search.Focus(); return true;
            case Keys.Control | Keys.Z when !typing || !input.CanUndo: Undo(); return true;
            case Keys.Escape when typing: FocusSelection(); return true;
        }
        if (typing) return false;
        bool inQueue = queues.IsKeyboardFocusWithin || units.Items.Count == 0;
        if (inQueue && key is Keys.Right or Keys.D) { FocusSelection(); return true; }
        if (inQueue && key is Keys.Left or Keys.A) return false;
        if (key is not (Keys.A or Keys.Left or Keys.W or Keys.Up or Keys.D or Keys.Right or Keys.S or Keys.Down)) return false;
        WC.ListBox target = inQueue ? queues : units;
        bool vertical = key is Keys.W or Keys.Up or Keys.S or Keys.Down;
        int stride = vertical && !inQueue ? Math.Max(1, (int)(units.ActualWidth / (CardWidth + CardGap))) : 1;
        int direction = key is Keys.W or Keys.Up or Keys.A or Keys.Left ? -1 : 1;
        if (!inQueue && !vertical && direction < 0 && target.SelectedIndex == 0)
        { queues.Focus(); return true; }
        int next = UI.StepIndex(target.SelectedIndex, stride * direction, target.Items.Count);
        if (next >= 0)
        {
            target.SelectedIndex = next;
            target.ScrollIntoView(target.SelectedItem);
            (target.ItemContainerGenerator.ContainerFromIndex(next) as WC.ListBoxItem)?.Focus();
        }
        return true;
    }

    private static WC.ListBox List()
    {
        var list = new WC.ListBox { Background = MP_StudioTheme.Brush(MP_StudioTheme.PanelRaised),
            Foreground = MP_StudioTheme.Brush(MP_StudioTheme.Text), BorderThickness = new W.Thickness(0),
            HorizontalContentAlignment = W.HorizontalAlignment.Stretch };
        list.Resources[W.SystemColors.HighlightBrushKey] = MP_StudioTheme.Brush(MP_StudioTheme.Active);
        list.Resources[W.SystemColors.HighlightTextBrushKey] = MP_StudioTheme.Brush(MP_StudioTheme.ActiveText);
        var rows = new W.Style(typeof(WC.ListBoxItem));
        rows.Setters.Add(new W.Setter(MinHeightProperty, 29d));
        rows.Setters.Add(new W.Setter(WC.Control.PaddingProperty, new W.Thickness(7, 3, 7, 3)));
        list.ItemContainerStyle = rows;
        WC.ScrollViewer.SetHorizontalScrollBarVisibility(list, WC.ScrollBarVisibility.Disabled);
        WC.ScrollViewer.SetVerticalScrollBarVisibility(list, WC.ScrollBarVisibility.Hidden);
        return list;
    }

    private static WC.Border Panel(W.UIElement content, W.Thickness margin) => new()
    {
        Child = content, Margin = margin, Padding = new W.Thickness(10), Background = MP_StudioTheme.Brush(MP_StudioTheme.PanelRaised)
    };
    private static void Put(WC.Grid panel, W.UIElement child, int row, int column)
    { WC.Grid.SetRow(child, row); WC.Grid.SetColumn(child, column); panel.Children.Add(child); }
    private static void Top(WC.DockPanel panel, W.UIElement child) { WC.DockPanel.SetDock(child, WC.Dock.Top); panel.Children.Add(child); }
}
