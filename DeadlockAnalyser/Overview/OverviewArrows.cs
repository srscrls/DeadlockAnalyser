using System.Windows.Controls;
using System.Windows.Media;
using System.Windows;
using DeadlockAnalyser.Core.Overview;

namespace DeadlockAnalyser.Overview;

public sealed class OverviewArrows : FrameworkElement
{
    private readonly HashSet<Border> cards = [];
    private readonly record struct Anchor(LockEntry Entry, Point Point, bool Hovered);
    private Anchor[] anchors = [];
    private Rect viewport;

    internal void Register(Border card) => cards.Add(card);
    internal void Unregister(Border card) => cards.Remove(card);

    internal void Update(DataGrid grid)
    {
        if (!IsVisible || !grid.IsArrangeValid || !IsArrangeValid) return;
        var presenter = grid.Template.FindName("DG_ScrollViewer", grid) as ScrollViewer;
        var body = presenter?.Template.FindName("PART_ScrollContentPresenter", presenter) as FrameworkElement;
        if (body == null) return;

        var origin = body.TranslatePoint(new Point(), this);
        var frozen = grid.Columns[0].ActualWidth;
        var bounds = new Rect(origin.X + frozen, origin.Y, Math.Max(0, body.ActualWidth - frozen), body.ActualHeight);
        var next = new List<Anchor>();
        foreach (var card in cards)
        {
            if (!card.IsVisible || !card.IsArrangeValid || card.DataContext is not LockEntry entry ||
                !card.IsDescendantOf(grid)) continue;
            var point = card.TranslatePoint(new Point(entry.Pending ? 0 : card.ActualWidth,
                card.ActualHeight / 2), this);
            next.Add(new(entry, point, card.IsMouseOver));
        }

        if (bounds == viewport && next.SequenceEqual(anchors)) return;
        viewport = bounds;
        anchors = next.ToArray();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.PushClip(new RectangleGeometry(viewport));
        var owners = anchors.Where(a => a.Entry.Link.Role == "Owner").ToLookup(a => a.Entry.Number);
        bool tracing = anchors.Any(a => a.Hovered);
        var links = from source in anchors
                    where source.Entry.Link.Role == "Waiter"
                    from target in owners[source.Entry.Number]
                    where source.Entry.Link.Request.ProcessId != target.Entry.Link.Request.ProcessId
                    orderby source.Hovered || target.Hovered
                    select (source, target);
        foreach (var (source, target) in links)
        {
            var a = source.Point;
            var b = target.Point;
            if (Math.Max(a.Y, b.Y) < viewport.Top || Math.Min(a.Y, b.Y) > viewport.Bottom) continue;
            bool active = source.Hovered || target.Hovered;
            bool queued = target.Entry.Pending;
            var color = queued ? Brushes.DarkGoldenrod : source.Entry.Exchange ? Brushes.DarkOrchid : Brushes.SteelBlue;
            var pen = new Pen(color, active ? 3.5 : 2.5)
            {
                DashStyle = queued ? DashStyles.Dot : source.Entry.Exchange ? DashStyles.Dash : DashStyles.Solid
            };

            // Run up and down on different tracks. Queued owners are in the request column.
            double track = queued ? a.X - 47 : b.X + (a.X - b.X) * (a.Y < b.Y ? 0.35 : 0.65);
            int direction = queued ? 1 : -1;
            var tail = new Point(b.X - direction * 10, b.Y);
            var curve = new StreamGeometry();
            using (var path = curve.Open())
            {
                path.BeginFigure(a, false, false);
                path.BezierTo(new Point(track, a.Y), new Point(track, b.Y), tail, true, false);
            }
            var head = new StreamGeometry();
            using (var path = head.Open())
            {
                path.BeginFigure(b, true, true);
                path.LineTo(new Point(tail.X, tail.Y - 5), false, false);
                path.LineTo(new Point(tail.X, tail.Y + 5), false, false);
            }
            dc.PushOpacity(tracing && !active ? 0.13 : 1);
            dc.DrawGeometry(null, new Pen(Brushes.White, pen.Thickness + 3), curve);
            dc.DrawGeometry(null, pen, curve);
            dc.DrawEllipse(color, null, a, 3.5, 3.5);
            dc.DrawGeometry(color, null, head);
            dc.Pop();
        }
        dc.Pop();
    }
}
