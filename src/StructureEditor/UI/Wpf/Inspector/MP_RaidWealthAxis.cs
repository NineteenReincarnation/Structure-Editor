using System.Windows;
using DragEventArgs = System.Windows.DragEventArgs;
using DragDropEffects = System.Windows.DragDropEffects;
using WC = System.Windows.Controls;
using WM = System.Windows.Media;
using WS = System.Windows.Shapes;
using Store = StructureEditor.Compatibility.MP_RaidWealthStore;

namespace StructureEditor;

internal sealed class MP_RaidWealthAxis : WC.Canvas
{
    private const double LabelWidth = 118;
    private const double MarginX = 28;
    private const int Rows = 3;
    private const int RowHeight = 41;
    private const double AxisY = Rows * RowHeight + 10;
    private (long Amount, int Count)[] groups = [];
    private long first, last;

    internal event Action<long, long> BandSelected;
    internal event Action<long> AmountSelected;
    internal event Action<string, long> UnitDropped;
    internal const string DragFormat = "StructureEditor.MechProtocol.RaidWealthUnit";

    private sealed record Mark(long First, long Last, int Count)
    {
        internal bool IsOverflow => First > Store.AxisMaximum;
        internal string Label => IsOverflow ? "100w+" : First == Last ? Store.Format(First)
            : $"{Store.Format(First)}–{Store.Format(Last)}";
    }

    internal MP_RaidWealthAxis()
    {
        Height = AxisY + 27;
        Background = MP_StudioTheme.Brush(MP_StudioTheme.PanelRaised);
        AllowDrop = true;
        SizeChanged += (_, _) => Redraw();
        MouseLeftButtonDown += (_, e) =>
        {
            var point = e.GetPosition(this);
            if (point.Y >= AxisY - 7 && point.X >= MarginX && point.X <= ActualWidth - MarginX)
                AmountSelected?.Invoke(AmountAt(point.X));
        };
        DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DragFormat) && DropAmount(e) > 0 ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        Drop += (_, e) =>
        {
            long amount = DropAmount(e);
            if (amount > 0 && e.Data.GetData(DragFormat) is string id)
                UnitDropped?.Invoke(id, amount);
            e.Handled = true;
        };
    }

    internal void ShowAmounts(IEnumerable<long> amounts, long selectedFirst, long selectedLast)
    {
        groups = amounts.GroupBy(amount => amount).OrderBy(group => group.Key)
            .Select(group => (group.Key, group.Count())).ToArray();
        first = selectedFirst;
        last = selectedLast;
        Redraw();
    }

    private long DropAmount(DragEventArgs e)
    {
        for (DependencyObject source = e.OriginalSource as DependencyObject;
            source is System.Windows.UIElement && source != this; source = WM.VisualTreeHelper.GetParent(source))
        {
            if (source is WC.Button { Tag: Mark mark })
                return mark.First == mark.Last ? mark.First : 0;
        }
        double x = e.GetPosition(this).X;
        return x >= MarginX && x <= ActualWidth - MarginX ? AmountAt(x) : 0;
    }

    private long AmountAt(double x) => Math.Clamp((long)Math.Round((x - MarginX) /
        (ActualWidth - 2 * MarginX) * 100, MidpointRounding.AwayFromZero), 1, 100) * Store.Wan;

    private double X(long amount) => MarginX + Math.Min(amount, Store.AxisMaximum) /
        (double)Store.AxisMaximum * (ActualWidth - 2 * MarginX);

    private double Left(Mark mark) => Math.Clamp((X(mark.First) + X(mark.Last) - LabelWidth) / 2,
        4, ActualWidth - LabelWidth - 4);

    private int[] Place(IReadOnlyList<Mark> marks, out int overflow)
    {
        double[] ends = new double[Rows];
        var lanes = new int[marks.Count];
        for (int i = 0; i < marks.Count; i++)
        {
            double left = Left(marks[i]);
            int row = Array.FindIndex(ends, end => end <= left);
            if (row < 0) { overflow = i; return lanes; }
            lanes[i] = row;
            ends[row] = left + LabelWidth + 5;
        }
        overflow = -1;
        return lanes;
    }

    private void Redraw()
    {
        Children.Clear();
        if (ActualWidth < LabelWidth + 8) return;

        List<Mark> marks = groups.Where(group => group.Amount <= Store.AxisMaximum)
            .Select(group => new Mark(group.Amount, group.Amount, group.Count)).ToList();
        var outside = groups.Where(group => group.Amount > Store.AxisMaximum).ToArray();
        if (outside.Length > 0) marks.Add(new Mark(outside[0].Amount, outside[^1].Amount, outside.Sum(group => group.Count)));

        int[] rows = Place(marks, out int overflow);
        while (overflow >= 0)
        {
            // Merge the closest clashing pair, keeping the focused amount separate when possible.
            int end = marks[overflow].IsOverflow ? overflow - 1 : overflow;
            int start = end;
            while (start > 0 && Left(marks[end]) - Left(marks[start - 1]) < LabelWidth + 5) start--;
            // A run at the right edge can overflow only because of the 100w+ marker.
            if (start == end) start = Math.Max(0, end - 1);
            int pair = Enumerable.Range(start, end - start)
                .OrderBy(i => IncludesFocus(marks[i]) || IncludesFocus(marks[i + 1]))
                .ThenBy(i => marks[i + 1].First - marks[i].Last)
                .First();
            Mark left = marks[pair], right = marks[pair + 1];
            marks[pair] = new Mark(left.First, right.Last, left.Count + right.Count);
            marks.RemoveAt(pair + 1);
            rows = Place(marks, out overflow);
        }

        Line(MarginX, AxisY, ActualWidth - MarginX, AxisY, false);
        for (int tick = 0; tick <= 100; tick += 25)
        {
            double x = X(tick * Store.Wan);
            Line(x, AxisY, x, AxisY + 5, false);
            var label = new WC.TextBlock
            {
                Text = tick + "w", Width = 52, TextAlignment = TextAlignment.Center,
                Foreground = MP_StudioTheme.Brush(MP_StudioTheme.Secondary), IsHitTestVisible = false
            };
            Children.Add(label);
            SetLeft(label, x - label.Width / 2);
            SetTop(label, AxisY + 6);
        }

        for (int i = 0; i < marks.Count; i++) DrawMark(marks[i], rows[i]);
    }

    private bool IncludesFocus(Mark mark) => first > 0 && mark.First <= last && mark.Last >= first;

    private void DrawMark(Mark mark, int row)
    {
        double x1 = X(mark.First), x2 = X(mark.Last), x = (x1 + x2) / 2;
        double y = AxisY - (row + 1) * RowHeight;
        bool active = IncludesFocus(mark);
        Line(x, y + 34, x, AxisY, active);
        Line(x1 - 2, AxisY, x2 + 2, AxisY, active, 3);
        var button = MP_RaidWealthView.Action(mark.Label + "\n" + mark.Count + " 台", () => BandSelected?.Invoke(mark.First, mark.Last));
        button.Tag = mark;
        button.Width = LabelWidth;
        button.Height = 34;
        button.Padding = new Thickness(2, 0, 2, 0);
        button.Margin = new Thickness(0);
        button.Background = MP_StudioTheme.Brush(active ? MP_StudioTheme.Active : MP_StudioTheme.Panel);
        button.Foreground = MP_StudioTheme.Brush(active ? MP_StudioTheme.ActiveText : MP_StudioTheme.Text);
        Children.Add(button);
        WC.Panel.SetZIndex(button, 1);
        SetLeft(button, Left(mark));
        SetTop(button, y);
    }

    private void Line(double x1, double y1, double x2, double y2, bool active, double thickness = 1)
    {
        Children.Add(new WS.Line
        {
            X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, StrokeThickness = thickness,
            Stroke = MP_StudioTheme.Brush(active ? MP_StudioTheme.Accent : MP_StudioTheme.Divider),
            IsHitTestVisible = false
        });
    }
}
