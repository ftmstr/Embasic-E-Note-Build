using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Embasic.ENote.App;

/// <summary>Paint visible match geometry without modifying text, selection or undo history.</summary>
internal sealed class FindMatchAdorner(TextBox editor) : Adorner(editor)
{
    private static readonly Brush Highlight = CreateBrush();
    private List<int> _matches = [];
    private int _length;

    private static Brush CreateBrush()
    {
        var brush = new SolidColorBrush(Color.FromArgb(95, 255, 190, 40));
        brush.Freeze();
        return brush;
    }

    public void SetMatches(List<int> matches, int length)
    {
        _matches = matches;
        _length = length;
        IsHitTestVisible = false;
        Focusable = false;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (_length <= 0 || _matches.Count == 0 || !editor.IsVisible) return;
        int firstLine = editor.GetFirstVisibleLineIndex(), lastLine = editor.GetLastVisibleLineIndex();
        if (firstLine < 0 || lastLine < firstLine) return;
        int first = editor.GetCharacterIndexFromLineIndex(firstLine);
        string text = editor.Text;
        int last = Math.Min(text.Length, editor.GetCharacterIndexFromLineIndex(lastLine) + editor.GetLineLength(lastLine));
        if (first < 0 || last <= first) return;

        // Clip to the actual text viewport, excluding the scrollbar and border.
        var viewport = FindViewport(editor);
        if (viewport is null || !viewport.IsVisible) return;
        Rect clip = viewport.TransformToAncestor(editor).TransformBounds(new Rect(viewport.RenderSize));
        if (clip.IsEmpty || clip.Width <= 0 || clip.Height <= 0) return;
        drawing.PushClip(new RectangleGeometry(clip));
        try
        {
            int at = _matches.BinarySearch(Math.Max(0, first - _length + 1));
            if (at < 0) at = ~at;
            for (; at < _matches.Count && _matches[at] < last; at++)
            {
                int end = Math.Min(last, _matches[at] + _length);
                for (int ch = Math.Max(first, _matches[at]); ch < end; ch++)
                {
                    if (text[ch] is '\r' or '\n') continue;
                    Rect a = editor.GetRectFromCharacterIndex(ch, false);
                    Rect b = editor.GetRectFromCharacterIndex(ch, true);
                    if (a.IsEmpty || b.IsEmpty || Math.Abs(a.Y - b.Y) > 1) continue;
                    double width = Math.Abs(b.X - a.X);
                    if (width <= 0 || a.Height <= 0) continue;
                    drawing.DrawRectangle(Highlight, null, new Rect(Math.Min(a.X, b.X), a.Y, width, a.Height));
                }
            }
        }
        finally { drawing.Pop(); }
    }

    private static ScrollContentPresenter? FindViewport(DependencyObject root)
    {
        if (root is ScrollContentPresenter presenter) return presenter;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (FindViewport(VisualTreeHelper.GetChild(root, i)) is { } result) return result;
        return null;
    }
}
