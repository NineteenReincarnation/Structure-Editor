using W = System.Windows;
using WC = System.Windows.Controls;
using WS = System.Windows.Shapes;
using Store = StructureEditor.Compatibility.MP_RaidWealthStore;

namespace StructureEditor;

internal sealed class MP_RaidWealthAxis : WC.Canvas
{
    private const double LeftInset = 35, RightInset = 24, PlotTop = 13, CaptionHeight = 29;
    private const long Step = 10 * Store.Wan;
    internal const string DragFormat = "StructureEditor.MechProtocol.RaidWealthUnit";
    internal event Action<long, long> BandSelected;
    internal event Action<long> AmountSelected;
    internal event Action<string, long> UnitDropped;

    private readonly WS.Line dropGuide = new();
    private readonly WC.TextBlock dropLabel = AxisLabel("");
    private int[] counts = new int[10];
    private long first, last, exact;
    private double AxisY => ActualHeight - CaptionHeight;
    private double PlotWidth => Math.Max(0, ActualWidth - LeftInset - RightInset);

    internal MP_RaidWealthAxis()
    {
        Background = MP_StudioTheme.Brush(MP_StudioTheme.PanelRaised);
        ClipToBounds = true;
        AllowDrop = true;
        SizeChanged += (_, _) => Redraw();
        MouseLeftButtonDown += (_, e) =>
        {
            W.Point point = e.GetPosition(this);
            if (point.Y >= AxisY && TryGetAmount(point.X, out long amount)) AmountSelected?.Invoke(amount);
        };
        DragOver += (_, e) =>
        {
            long amount = 0;
            bool valid = e.Data.GetDataPresent(DragFormat) && TryGetAmount(e.GetPosition(this).X, out amount);
            ShowDropTarget(valid ? amount : 0);
            e.Effects = valid ? W.DragDropEffects.Copy : W.DragDropEffects.None;
            e.Handled = true;
        };
        DragLeave += (_, _) => ShowDropTarget(0);
        Drop += (_, e) =>
        {
            ShowDropTarget(0);
            if (e.Data.GetData(DragFormat) is string id && TryGetAmount(e.GetPosition(this).X, out long amount))
                UnitDropped?.Invoke(id, amount);
            e.Handled = true;
        };
    }

    internal void ShowAmounts(IEnumerable<long> amounts, long selectedFirst, long selectedLast, long selectedAmount)
    {
        Array.Clear(counts);
        foreach (long amount in amounts)
            if (amount is > 0 and <= Store.AxisMaximum) counts[Math.Min((int)(amount / Step), counts.Length - 1)]++;
        first = selectedFirst;
        last = selectedLast;
        exact = selectedAmount;
        Redraw();
    }

    internal static string BandLabel(long minimum, long maximum)
    {
        if (minimum == maximum) return Store.Format(minimum);
        return maximum == Store.AxisMaximum
            ? $"{Store.Format(minimum)}–{Store.Format(maximum)}"
            : $"{Store.Format(minimum)}–< {Store.Format(maximum + 1)}";
    }

    private bool TryGetAmount(double x, out long amount)
    {
        amount = 0;
        if (PlotWidth <= 0 || x < LeftInset || x > LeftInset + PlotWidth) return false;
        amount = Math.Clamp((long)Math.Round((x - LeftInset) / PlotWidth * 100,
            MidpointRounding.AwayFromZero), 1, 100) * Store.Wan;
        return true;
    }

    private double At(long amount) => LeftInset + amount / (double)Store.AxisMaximum * PlotWidth;

    private void Redraw()
    {
        Children.Clear();
        if (PlotWidth <= 30 || AxisY <= PlotTop + 20) return;
        int division = Math.Max(1, (int)Math.Ceiling(counts.Max() / 3d));
        double plotHeight = AxisY - PlotTop - 5;
        for (int row = 0; row <= 3; row++)
        {
            double y = AxisY - plotHeight * row / 3;
            AddLine(LeftInset, y, LeftInset + PlotWidth, y, row == 0 ? (byte)200 : (byte)70);
            var label = AxisLabel((row * division).ToString());
            label.Width = LeftInset - 6;
            label.TextAlignment = W.TextAlignment.Right;
            Place(label, 0, y - 8);
        }
        int tickStep = PlotWidth < 380 ? 25 : 10;
        for (int tick = 0; tick <= 100; tick += tickStep)
        {
            double x = At(tick * Store.Wan);
            AddLine(x, AxisY, x, AxisY + 5, 155);
            var label = AxisLabel(tick + "w");
            label.Width = 46;
            label.TextAlignment = W.TextAlignment.Center;
            Place(label, x - label.Width / 2, AxisY + 7);
        }
        for (int index = 0; index < counts.Length; index++)
        {
            int count = counts[index];
            if (count == 0) continue;
            long minimum = index * Step;
            long maximum = index == counts.Length - 1 ? Store.AxisMaximum : minimum + Step - 1;
            bool active = last > 0 && minimum <= last && maximum >= first;
            double barWidth = Math.Min(60, PlotWidth / counts.Length * .74);
            double barHeight = plotHeight * count / (division * 3d);
            bool countAbove = barHeight < 25;
            double center = At(minimum + Step / 2);
            var fill = new WS.Rectangle
            {
                Width = barWidth, Height = barHeight, IsHitTestVisible = false,
                Fill = active ? MP_StudioTheme.Brush(MP_StudioTheme.Active) : MP_StudioTheme.Brush(52, MP_StudioTheme.Accent),
                Stroke = active ? MP_StudioTheme.Brush(MP_StudioTheme.Active) : MP_StudioTheme.Brush(105, MP_StudioTheme.Accent),
                StrokeThickness = Math.Min(1, barHeight * .5)
            };
            Place(fill, center - barWidth / 2, AxisY - barHeight);
            var bar = MP_RaidWealthView.Action(count.ToString(), () => BandSelected?.Invoke(minimum, maximum));
            bar.ToolTip = $"{BandLabel(minimum, maximum)} · {count} 台";
            W.Automation.AutomationProperties.SetName(bar, (string)bar.ToolTip);
            bar.Width = barWidth;
            bar.Height = countAbove ? barHeight + 19 : barHeight;
            bar.MinHeight = 0;
            bar.Padding = new W.Thickness(0);
            bar.Margin = new W.Thickness(0);
            bar.Background = bar.BorderBrush = W.Media.Brushes.Transparent;
            bar.Foreground = MP_StudioTheme.Brush(active && !countAbove ? MP_StudioTheme.ActiveText : MP_StudioTheme.Text);
            bar.VerticalContentAlignment = countAbove ? W.VerticalAlignment.Top : W.VerticalAlignment.Center;
            Place(bar, center - barWidth / 2, AxisY - bar.Height);
        }
        if (exact is > 0 and <= Store.AxisMaximum)
        {
            double x = At(exact);
            AddLine(x, PlotTop, x, AxisY + 4, 220);
            var diamond = new WS.Rectangle
            {
                Width = 7, Height = 7, Fill = MP_StudioTheme.Brush(MP_StudioTheme.Accent),
                RenderTransform = new W.Media.RotateTransform(45, 3.5, 3.5), IsHitTestVisible = false
            };
            Place(diamond, x - 3.5, AxisY - 3.5);
        }
        dropGuide.Stroke = MP_StudioTheme.Brush(MP_StudioTheme.Accent);
        dropGuide.IsHitTestVisible = false;
        dropLabel.Background = MP_StudioTheme.Brush(MP_StudioTheme.Active);
        dropLabel.Foreground = MP_StudioTheme.Brush(MP_StudioTheme.ActiveText);
        dropLabel.Padding = new W.Thickness(5, 1, 5, 1);
        Children.Add(dropGuide);
        Children.Add(dropLabel);
        ShowDropTarget(0);
    }

    private void ShowDropTarget(long amount)
    {
        dropGuide.Visibility = dropLabel.Visibility = amount > 0 ? W.Visibility.Visible : W.Visibility.Collapsed;
        if (amount <= 0) return;
        double x = At(amount);
        dropGuide.X1 = dropGuide.X2 = x;
        dropGuide.Y1 = PlotTop;
        dropGuide.Y2 = AxisY;
        dropLabel.Text = Store.Format(amount);
        SetLeft(dropLabel, Math.Clamp(x + 5, 0, ActualWidth - 46));
        SetTop(dropLabel, PlotTop - 4);
    }

    private void Place(W.UIElement element, double x, double y)
    {
        Children.Add(element);
        SetLeft(element, x);
        SetTop(element, y);
    }

    private void AddLine(double x1, double y1, double x2, double y2, byte opacity)
    {
        Children.Add(new WS.Line
        {
            X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, StrokeThickness = 1,
            Stroke = MP_StudioTheme.Brush(opacity, MP_StudioTheme.Accent), IsHitTestVisible = false
        });
    }

    private static WC.TextBlock AxisLabel(string text) => new()
    {
        Text = text, FontSize = 12, Foreground = MP_StudioTheme.Brush(MP_StudioTheme.Secondary), IsHitTestVisible = false
    };
}
