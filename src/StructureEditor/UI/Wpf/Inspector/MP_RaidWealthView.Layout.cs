using W = System.Windows;
using WA = System.Windows.Automation;
using WC = System.Windows.Controls;
using WI = System.Windows.Input;
using WM = System.Windows.Media;
using Store = StructureEditor.Compatibility.MP_RaidWealthStore;

namespace StructureEditor;

internal sealed partial class MP_RaidWealthView
{
    private readonly MP_RaidWealthAxis axis = new();
    private readonly WC.StackPanel palette = new();
    private readonly WC.WrapPanel chips = new();
    private readonly WC.Primitives.UniformGrid cards = new() { VerticalAlignment = W.VerticalAlignment.Top };
    private readonly WC.TextBox search = Input("搜索机械体"), exact = Input("财富门槛（w）");
    private readonly WC.TextBlock libraryCount = Copy("", 12, true), bandTitle = Copy("", 19), emptyGallery = Copy("", 13, true);
    private readonly WC.TextBlock total = Copy("", 13), groupCount = Copy("", 13, true), overflow = Copy("", 13, true);
    private readonly WC.TextBlock unitTitle = Copy("", 19), unitId = Copy("", 12, true), unitSource = Copy("", 12, true);
    private readonly WC.TextBlock feedback = Copy("", 13), draftState = Copy("", 13, true), noPortrait = Copy("暂无缩略图", 12, true);
    private readonly WC.TextBlock unset = Copy("未设", 18, true);
    private readonly WC.TextBlock inputLabel = Copy("财富门槛（w）", 13, true);
    private readonly WC.StackPanel thresholdReadout = new();
    private readonly WC.Image portrait = new() { Stretch = WM.Stretch.Uniform, Margin = new W.Thickness(12) };
    private readonly MP_PixelReadout readout = new() { Foreground = MP_StudioTheme.Brush(MP_StudioTheme.Accent) };
    private readonly WC.Button[] filters = new WC.Button[3];
    private WC.Button applyButton, clearButton, undoButton, discardButton, saveButton;
    private WC.Grid portraitPanel;
    private double GalleryTileHeight => ActualHeight < 440 ? 53 : 72;

    private void BuildLayout(string configPath)
    {
        MP_LiltTheme.Apply(this);
        Background = MP_StudioTheme.Brush(MP_StudioTheme.Window);
        Foreground = MP_StudioTheme.Brush(MP_StudioTheme.Text);
        var root = new WC.Grid { Margin = new W.Thickness(18, 14, 18, 0) };
        root.RowDefinitions.Add(new WC.RowDefinition());
        root.RowDefinitions.Add(new WC.RowDefinition { Height = W.GridLength.Auto });

        var body = new WC.Grid();
        body.ColumnDefinitions.Add(new WC.ColumnDefinition());
        body.ColumnDefinitions.Add(new WC.ColumnDefinition());
        body.ColumnDefinitions.Add(new WC.ColumnDefinition());
        Put(root, body, 0);
        Put(body, BuildLibrary(), 0, 0);
        Put(body, BuildDistribution(), 0, 1);
        WC.Border inspector = BuildInspector();
        Put(body, inspector, 0, 2);
        Put(root, BuildFooter(configPath), 1);
        Content = root;

        void FitViewport()
        {
            double width = Math.Max(480, ActualWidth);
            double height = Math.Max(280, ActualHeight);
            root.Margin = new W.Thickness(width < 830 ? 10 : 18, height < 480 ? 8 : 14, width < 830 ? 10 : 18, 0);
            body.ColumnDefinitions[0].Width = new W.GridLength(Math.Clamp(width * .206, 150, 280));
            body.ColumnDefinitions[1].Width = new W.GridLength(1, W.GridUnitType.Star);
            body.ColumnDefinitions[2].Width = new W.GridLength(Math.Clamp(width * .206, 156, 275));
            inspector.Margin = new W.Thickness(width < 830 ? 8 : 13, 0, 0, 0);
            bool compact = height < 440;
            inspector.Padding = new W.Thickness(compact ? 8 : 10);
            axis.Height = Math.Clamp(height * .29, 96, 232);
            portraitPanel.Height = compact ? 57 : Math.Clamp(height * .23, 90, 175);
            portraitPanel.Margin = compact ? new W.Thickness(0, 6, 0, 6) : new W.Thickness(0, 10, 0, 13);
            portrait.Margin = new W.Thickness(compact ? 4 : 12);
            unitSource.Visibility = compact ? W.Visibility.Collapsed : W.Visibility.Visible;
            thresholdReadout.Margin = compact ? new W.Thickness(0, 5, 0, 6) : new W.Thickness(0, 9, 0, 10);
            inputLabel.Margin = compact ? new W.Thickness(0, 6, 0, 4) : new W.Thickness(0, 11, 0, 5);
            foreach (WC.Button card in cards.Children.OfType<WC.Button>()) card.Height = GalleryTileHeight;
        }
        SizeChanged += (_, _) => FitViewport();
        FitViewport();

        search.TextChanged += (_, _) => RefreshPalette();
        exact.TextChanged += (_, _) => UpdateDraftControls();
        exact.KeyDown += (_, e) =>
        {
            if (e.Key != WI.Key.Enter) return;
            CommitInput();
            e.Handled = true;
        };
        PreviewKeyDown += (_, e) =>
        {
            if (WI.Keyboard.Modifiers != WI.ModifierKeys.Control) return;
            switch (e.Key)
            {
                case WI.Key.S: Save(); break;
                case WI.Key.F: FocusSearch(); break;
                case WI.Key.Z when e.OriginalSource is not WC.Primitives.TextBoxBase: Undo(); break;
                default: return;
            }
            e.Handled = true;
        };
        axis.BandSelected += OpenBand;
        axis.AmountSelected += amount => ChangeAmount(selected, amount);
        axis.UnitDropped += ChangeAmount;
    }

    private WC.Border BuildLibrary()
    {
        var left = new WC.DockPanel { LastChildFill = true };
        var header = new WC.DockPanel { Margin = new W.Thickness(0, 0, 0, 9) };
        Dock(header, libraryCount, WC.Dock.Right);
        header.Children.Add(Copy("机械体库", 18));
        Dock(left, header, WC.Dock.Top);
        search.ToolTip = "按名称、DefName 或模组搜索";
        var input = new WC.Grid { Margin = new W.Thickness(0, 0, 0, 8) };
        var hint = Copy("搜索机械体…", 12, true);
        hint.Margin = new W.Thickness(8, 0, 0, 0);
        hint.IsHitTestVisible = false;
        search.TextChanged += (_, _) => hint.Visibility = search.Text.Length == 0 ? W.Visibility.Visible : W.Visibility.Collapsed;
        input.Children.Add(search);
        input.Children.Add(hint);
        Dock(left, input, WC.Dock.Top);
        var choices = new WC.Primitives.UniformGrid { Columns = 3, Rows = 1, Margin = new W.Thickness(0, 0, 0, 9) };
        string[] labels = ["全部", "已设", "未设"];
        for (int i = 0; i < labels.Length; i++)
        {
            int choice = i;
            filters[i] = Action(labels[i], () => { filter = choice; RefreshPalette(); });
            filters[i].Margin = new W.Thickness(0, 0, 3, 0);
            filters[i].Padding = new W.Thickness(2, 2, 2, 2);
            choices.Children.Add(filters[i]);
        }
        Dock(left, choices, WC.Dock.Top);
        left.Children.Add(Scroll(palette));
        return new WC.Border
        {
            Child = left, Margin = new W.Thickness(0, 0, 13, 0), Padding = new W.Thickness(10),
            Background = MP_StudioTheme.Brush(MP_StudioTheme.PanelRaised)
        };
    }

    private WC.Grid BuildDistribution()
    {
        var center = new WC.Grid();
        for (int i = 0; i < 3; i++) center.RowDefinitions.Add(new WC.RowDefinition { Height = W.GridLength.Auto });
        center.RowDefinitions.Add(new WC.RowDefinition());

        var title = new WC.DockPanel { Margin = new W.Thickness(0, 0, 0, 9) };
        var metrics = new WC.WrapPanel { VerticalAlignment = W.VerticalAlignment.Center, HorizontalAlignment = W.HorizontalAlignment.Right };
        metrics.Children.Add(total);
        groupCount.Margin = new W.Thickness(11, 0, 0, 0);
        metrics.Children.Add(groupCount);
        Dock(title, metrics, WC.Dock.Right);
        title.Children.Add(Copy("财富分布", 21));
        Put(center, title, 0);
        axis.ToolTip = "点柱条查看财富区间。点底部刻度或拖入机械体可按 1w 设置门槛。";
        Put(center, axis, 1);

        var thresholds = new WC.DockPanel { Margin = new W.Thickness(0, 9, 0, 6) };
        var chipHeader = new WC.DockPanel { Margin = new W.Thickness(0, 0, 0, 4) };
        Dock(chipHeader, overflow, WC.Dock.Right);
        chipHeader.Children.Add(Copy("精确档位", 14));
        Dock(thresholds, chipHeader, WC.Dock.Top);
        var chipView = Scroll(chips);
        chipView.MaxHeight = 76;
        thresholds.Children.Add(chipView);
        Put(center, thresholds, 2);

        var gallery = new WC.DockPanel();
        bandTitle.Margin = new W.Thickness(0, 2, 0, 6);
        Dock(gallery, bandTitle, WC.Dock.Top);
        var cardView = Scroll(cards);
        cardView.Children.Add(emptyGallery);
        cardView.SizeChanged += (_, _) => cards.Columns = Math.Max(1, (int)((cardView.ActualWidth - 12) / 150));
        gallery.Children.Add(cardView);
        Put(center, gallery, 3);

        center.SizeChanged += (_, _) =>
        {
            groupCount.Visibility = center.ActualWidth < 318 ? W.Visibility.Collapsed : W.Visibility.Visible;
            chipView.MaxHeight = center.ActualHeight < 435 ? 36 : 76;
        };
        return center;
    }

    private WC.Border BuildInspector()
    {
        var content = new WC.StackPanel();
        content.Children.Add(Copy("门槛编辑", 18));
        portraitPanel = new WC.Grid
        {
            Height = 150, Margin = new W.Thickness(0, 10, 0, 13), Background = PortraitBackdrop(),
            ClipToBounds = true
        };
        WM.RenderOptions.SetBitmapScalingMode(portrait, WM.BitmapScalingMode.NearestNeighbor);
        portraitPanel.Children.Add(portrait);
        noPortrait.HorizontalAlignment = W.HorizontalAlignment.Center;
        portraitPanel.Children.Add(noPortrait);
        content.Children.Add(portraitPanel);
        unitTitle.TextWrapping = W.TextWrapping.Wrap;
        content.Children.Add(unitTitle);
        unitId.TextTrimming = W.TextTrimming.CharacterEllipsis;
        content.Children.Add(unitId);
        unitSource.TextTrimming = W.TextTrimming.CharacterEllipsis;
        unitSource.Margin = new W.Thickness(0, 0, 0, 14);
        content.Children.Add(unitSource);

        thresholdReadout.Children.Add(Copy("当前门槛", 12, true));
        readout.Margin = new W.Thickness(0, 7, 0, 2);
        thresholdReadout.Children.Add(readout);
        thresholdReadout.Children.Add(unset);
        content.Children.Add(new WC.Border
        {
            Child = thresholdReadout, BorderBrush = MP_StudioTheme.Brush(MP_StudioTheme.Divider),
            BorderThickness = new W.Thickness(0, 1, 0, 1)
        });

        content.Children.Add(inputLabel);
        content.Children.Add(exact);
        var actions = new WC.WrapPanel { Margin = new W.Thickness(0, 5, 0, 0) };
        applyButton = Action("设置门槛", () => CommitInput());
        applyButton.Margin = new W.Thickness(0, 0, 5, 5);
        clearButton = Action("清除", () => ChangeAmount(selected, 0));
        clearButton.Margin = new W.Thickness(0, 0, 0, 5);
        actions.Children.Add(applyButton);
        actions.Children.Add(clearButton);
        content.Children.Add(actions);
        return new WC.Border
        {
            Child = Scroll(content), Padding = new W.Thickness(10),
            Background = MP_StudioTheme.Brush(MP_StudioTheme.PanelRaised)
        };
    }

    private WC.Border BuildFooter(string configPath)
    {
        var footer = new WC.DockPanel { Margin = new W.Thickness(0, 8, 0, 8) };
        var buttons = new WC.StackPanel { Orientation = WC.Orientation.Horizontal, VerticalAlignment = W.VerticalAlignment.Center };
        undoButton = Action("撤销", Undo);
        discardButton = Action("放弃更改", Discard);
        discardButton.ToolTip = "撤销本页修改并重新读取当前配置";
        saveButton = Action("保存并应用", () => Save());
        saveButton.ToolTip = configPath;
        PaintChoice(saveButton, true);
        buttons.Children.Add(undoButton);
        buttons.Children.Add(discardButton);
        buttons.Children.Add(saveButton);
        Dock(footer, buttons, WC.Dock.Right);
        var status = new WC.StackPanel { VerticalAlignment = W.VerticalAlignment.Center, Margin = new W.Thickness(0, 0, 8, 0) };
        feedback.TextWrapping = W.TextWrapping.Wrap;
        WA.AutomationProperties.SetLiveSetting(feedback, WA.AutomationLiveSetting.Polite);
        status.Children.Add(draftState);
        status.Children.Add(feedback);
        footer.Children.Add(status);
        return new WC.Border
        {
            BorderBrush = MP_StudioTheme.Brush(MP_StudioTheme.Divider),
            BorderThickness = new W.Thickness(0, 1, 0, 0), Margin = new W.Thickness(0, 12, 0, 0), Child = footer
        };
    }

    private void UpdateInspector(long amount, string pendingInput)
    {
        CatalogItem asset = selected == null ? null : assets.GetValueOrDefault(selected);
        unitTitle.Text = selected == null ? "未选中机械体" : UnitName(selected);
        unitId.Text = asset == null ? "" : selected;
        unitId.ToolTip = selected;
        unitSource.Text = asset?.Pack ?? (selected == null ? "" : "素材未加载");
        unitSource.ToolTip = asset?.Pack;
        QueueImage(portrait, asset);
        UpdatePortraitPlaceholder();
        string formatted = Store.Format(amount);
        readout.Text = CultureInvariantReadout(formatted);
        readout.PixelSize = readout.Text.Length <= 6 ? 3 : readout.Text.Length <= 11 ? 2 : 1;
        readout.Visibility = amount > 0 ? W.Visibility.Visible : W.Visibility.Collapsed;
        unset.Visibility = amount == 0 ? W.Visibility.Visible : W.Visibility.Collapsed;
        exact.Text = pendingInput ?? (selected == null ? "" : formatted);
        exact.IsEnabled = selected != null;
        clearButton.IsEnabled = amount > 0;
    }

    private static string CultureInvariantReadout(string formatted)
        => formatted.Replace(System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator, ".");

    private void UpdatePortraitPlaceholder()
    {
        noPortrait.Visibility = portrait.Source == null ? W.Visibility.Visible : W.Visibility.Collapsed;
    }

    private void UpdateDraftControls()
    {
        bool edited = HasEdits;
        draftState.Text = edited ? "有未保存的修改" : "无未保存修改";
        saveButton.IsEnabled = discardButton.IsEnabled = edited;
        undoButton.IsEnabled = undo.Count > 0 || PendingInput;
        applyButton.IsEnabled = PendingInput;
    }

    private static WM.Brush PortraitBackdrop()
    {
        var group = new WM.DrawingGroup();
        group.Children.Add(new WM.GeometryDrawing(MP_StudioTheme.Brush(MP_StudioTheme.Canvas), null,
            new WM.RectangleGeometry(new W.Rect(0, 0, 18, 18))));
        var rule = new WM.Pen(MP_StudioTheme.Brush(80, MP_StudioTheme.Divider), 1);
        group.Children.Add(new WM.GeometryDrawing(null, rule, new WM.LineGeometry(new W.Point(.5, 0), new W.Point(.5, 18))));
        group.Children.Add(new WM.GeometryDrawing(null, rule, new WM.LineGeometry(new W.Point(0, .5), new W.Point(18, .5))));
        return new WM.DrawingBrush(group)
        {
            Viewport = new W.Rect(0, 0, 18, 18), ViewportUnits = WM.BrushMappingMode.Absolute, TileMode = WM.TileMode.Tile
        };
    }

    internal static WC.Border LoadFailure(string error, Action reload)
    {
        var panel = new WC.StackPanel { Width = 420, VerticalAlignment = W.VerticalAlignment.Center };
        var message = Copy(error, 14, true);
        message.TextWrapping = W.TextWrapping.Wrap;
        message.Margin = new W.Thickness(0, 8, 0, 12);
        panel.Children.Add(Copy("财富配置读取失败", 21));
        panel.Children.Add(message);
        var retry = Action("重新读取", reload);
        retry.HorizontalAlignment = W.HorizontalAlignment.Left;
        panel.Children.Add(retry);
        var frame = new WC.Border { Child = panel, Padding = new W.Thickness(12), Background = MP_StudioTheme.Brush(MP_StudioTheme.Window) };
        MP_LiltTheme.Apply(frame);
        return frame;
    }

    private static WC.TextBox Input(string name)
    {
        var box = new WC.TextBox
        {
            Background = MP_StudioTheme.Brush(MP_StudioTheme.Input), Foreground = MP_StudioTheme.Brush(MP_StudioTheme.Text),
            BorderBrush = MP_StudioTheme.Brush(MP_StudioTheme.Divider), CaretBrush = MP_StudioTheme.Brush(MP_StudioTheme.Accent),
            Padding = new W.Thickness(7, 4, 7, 4), MinHeight = MP_StudioTheme.FieldHeight
        };
        WA.AutomationProperties.SetName(box, name);
        return box;
    }

    private static WC.TextBlock Copy(string value, double size, bool muted = false) => new()
    {
        Text = value, FontSize = size, VerticalAlignment = W.VerticalAlignment.Center,
        Foreground = MP_StudioTheme.Brush(muted ? MP_StudioTheme.Secondary : MP_StudioTheme.Text),
        FontFamily = MP_LiltTheme.WpfFont
    };

    private static void PaintChoice(WC.Button button, bool selected, bool inRange = false)
    {
        button.Background = selected ? MP_StudioTheme.Brush(MP_StudioTheme.Active)
            : inRange ? MP_StudioTheme.Brush(45, MP_StudioTheme.Accent) : MP_StudioTheme.Brush(MP_StudioTheme.PanelRaised);
        button.Foreground = MP_StudioTheme.Brush(selected ? MP_StudioTheme.ActiveText : MP_StudioTheme.Text);
    }

    internal static WC.Button Action(string label, Action invoke)
    {
        var button = new WC.Button
        {
            Content = label, Style = ButtonStyle, Padding = new W.Thickness(8, 3, 8, 3),
            MinHeight = MP_StudioTheme.FieldHeight, Margin = new W.Thickness(5, 0, 0, 0),
            FontFamily = MP_LiltTheme.WpfFont, VerticalContentAlignment = W.VerticalAlignment.Center
        };
        button.Click += (_, _) => invoke();
        return button;
    }

    private static readonly W.Style ButtonStyle = MakeButtonStyle();

    private static W.Style MakeButtonStyle()
    {
        var style = new W.Style(typeof(WC.Button));
        style.Setters.Add(new W.Setter(WC.Control.BackgroundProperty, MP_StudioTheme.Brush(MP_StudioTheme.PanelRaised)));
        style.Setters.Add(new W.Setter(WC.Control.BorderBrushProperty, MP_StudioTheme.Brush(MP_StudioTheme.Divider)));
        style.Setters.Add(new W.Setter(WC.Control.ForegroundProperty, MP_StudioTheme.Brush(MP_StudioTheme.Text)));
        var border = new W.FrameworkElementFactory(typeof(WC.Border), "Outline");
        border.SetValue(WC.Border.BorderBrushProperty, new W.TemplateBindingExtension(WC.Control.BorderBrushProperty));
        border.SetValue(WC.Border.BackgroundProperty, new W.TemplateBindingExtension(WC.Control.BackgroundProperty));
        border.SetValue(WC.Border.BorderThicknessProperty, new W.Thickness(1));
        var content = new W.FrameworkElementFactory(typeof(WC.ContentPresenter));
        content.SetValue(W.FrameworkElement.MarginProperty, new W.TemplateBindingExtension(WC.Control.PaddingProperty));
        content.SetValue(W.FrameworkElement.HorizontalAlignmentProperty, new W.TemplateBindingExtension(WC.Control.HorizontalContentAlignmentProperty));
        content.SetValue(W.FrameworkElement.VerticalAlignmentProperty, new W.TemplateBindingExtension(WC.Control.VerticalContentAlignmentProperty));
        border.AppendChild(content);
        var template = new WC.ControlTemplate(typeof(WC.Button)) { VisualTree = border };
        foreach (var state in new[] { W.UIElement.IsMouseOverProperty, W.UIElement.IsKeyboardFocusedProperty })
        {
            var trigger = new W.Trigger { Property = state, Value = true };
            trigger.Setters.Add(new W.Setter(WC.Border.BorderBrushProperty, MP_StudioTheme.Brush(MP_StudioTheme.Accent), "Outline"));
            template.Triggers.Add(trigger);
        }
        var disabled = new W.Trigger { Property = W.UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new W.Setter(W.UIElement.OpacityProperty, .45, "Outline"));
        template.Triggers.Add(disabled);
        style.Setters.Add(new W.Setter(WC.Control.TemplateProperty, template));
        return style;
    }

    private static WC.Grid Scroll(W.UIElement content)
    {
        var grid = new WC.Grid { ClipToBounds = true };
        var scroller = new WC.ScrollViewer { Content = content, VerticalScrollBarVisibility = WC.ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = WC.ScrollBarVisibility.Disabled, Margin = new W.Thickness(0, 0, 12, 0) };
        grid.Children.Add(scroller);
        grid.Children.Add(new MP_WpfScrollRail(scroller, null));
        return grid;
    }

    private static void Put(WC.Grid parent, W.UIElement child, int row, int column = 0)
    {
        WC.Grid.SetRow(child, row);
        WC.Grid.SetColumn(child, column);
        parent.Children.Add(child);
    }

    private static void Dock(WC.DockPanel parent, W.UIElement child, WC.Dock side)
    {
        WC.DockPanel.SetDock(child, side);
        parent.Children.Add(child);
    }
}
