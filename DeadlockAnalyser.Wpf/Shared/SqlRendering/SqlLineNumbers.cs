using System.Globalization;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows;
using DeadlockAnalyser.Core.Inspection;

namespace DeadlockAnalyser.Shared.SqlRendering;

// Position numbers from the laid-out SQL so wrapping and scrolling never change source line numbers.
internal sealed class SqlLineNumbers : FrameworkElement
{
    private readonly int firstLine;
    private readonly int activeLine;
    private readonly Brush? activeInk;
    private readonly RichTextBox editor;
    private readonly IReadOnlyList<TextPointer> starts;
    private readonly (int First, int Last, bool HasEnd)[] scopes;
    private readonly double numberWidth;
    private readonly Typeface face;
    private readonly Brush ink = new SolidColorBrush(Color.FromRgb(85, 105, 126));

    public SqlLineNumbers(RichTextBox editor, IReadOnlyList<TextPointer> starts, SqlInspection sql, int activeLine = -1, Brush? activeInk = null)
    {
        firstLine = sql.FirstLine;
        this.activeLine = activeLine;
        this.activeInk = activeInk;
        this.editor = editor;
        this.starts = starts;
        face = new Typeface(editor.FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        numberWidth = 18 + Math.Max(2, (firstLine - 1 + starts.Count).ToString(CultureInfo.InvariantCulture).Length) * editor.FontSize * 0.65;
        // Scope offsets are exclusive at the end. Count source lines, not wrapped display rows.
        int LineAt(int offset)
        {
            int line = 0;
            for (int i = 0; i < offset; i++)
                if (sql.Text[i] == '\n' || (sql.Text[i] == '\r' && (i + 1 == sql.Text.Length || sql.Text[i + 1] != '\n'))) line++;
            return line;
        }
        scopes = sql.Scopes.OrderBy(x => x.Start).Select(x =>
            (LineAt(x.Start), LineAt(x.End - 1), x.HasEnd)).ToArray();
        Width = numberWidth + scopes.Length * 13;
        ClipToBounds = true;
        IsHitTestVisible = false;
        editor.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => InvalidateVisual()));
        editor.SizeChanged += (_, _) => InvalidateVisual();
        editor.Loaded += (_, _) => InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        dc.DrawRectangle(Brushes.White, null, new Rect(RenderSize));
        dc.DrawRectangle(Brushes.AliceBlue, null, new Rect(0, 0, numberWidth, ActualHeight));
        if (!editor.IsLoaded || !editor.IsArrangeValid || starts.Count == 0) return;
        var offset = editor.TranslatePoint(new Point(), this).Y;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        Rect Position(int index) => starts[index].GetCharacterRect(LogicalDirection.Forward);
        for (int index = 0; index < scopes.Length; index++)
        {
            var (first, last, hasEnd) = scopes[index];
            var top = Position(first);
            var bottom = Position(last);
            if (top.IsEmpty || bottom.IsEmpty) continue;
            double y = top.Top + offset;
            double end = (last + 1 < starts.Count ? Position(last + 1).Top : bottom.Bottom) + offset;
            dc.DrawRectangle(Brushes.Lavender, null, new Rect(0, y, numberWidth, Math.Max(0, end - y)));
            double x = numberWidth + index * 13;
            double a = Math.Round(y + top.Height / 2 - 1.5);
            double b = Math.Round(bottom.Top + offset + bottom.Height / 2 - 1.5);
            dc.DrawRectangle(Brushes.MediumPurple, null, new Rect(x, a, 3, Math.Max(3, (hasEnd ? b + 3 : end) - a)));
            dc.DrawRectangle(Brushes.MediumPurple, null, new Rect(x, a, 12, 3));
            if (hasEnd) dc.DrawRectangle(Brushes.MediumPurple, null, new Rect(x, b, 12, 3));
        }

        int low = 0, high = starts.Count;
        while (low < high)
        {
            int mid = (low + high) / 2;
            if (Position(mid).Bottom + offset < 0) low = mid + 1;
            else high = mid;
        }
        for (int i = low; i < starts.Count; i++)
        {
            var rect = Position(i);
            if (rect.IsEmpty || rect.Top + offset > ActualHeight) break;
            var color = scopes.Any(s => i >= s.First && i <= s.Last) ? Brushes.DarkSlateBlue : ink;
            if (i == activeLine && activeInk != null)
            {
                dc.DrawRectangle(activeInk, null, new Rect(0, rect.Top + offset, numberWidth, rect.Height));
                color = Brushes.White;
            }
            var number = new FormattedText((i + firstLine).ToString(CultureInfo.InvariantCulture),
                CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, editor.FontSize, color, dpi);
            dc.DrawText(number, new Point(numberWidth - number.Width - 7, rect.Top + offset));
        }
    }
}
