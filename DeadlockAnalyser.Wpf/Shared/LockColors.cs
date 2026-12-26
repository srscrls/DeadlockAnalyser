using System.Windows.Media;
using DeadlockAnalyser.Core.Models;

namespace DeadlockAnalyser.Shared;

public static class LockColors
{
    public static Brush Held { get; } = ColorBrush(0xE3, 0xF4, 0xEF);
    public static Brush HeldText { get; } = ColorBrush(0x11, 0x57, 0x4B);
    public static Brush Requested { get; } = ColorBrush(0xFF, 0xF0, 0xDE);
    public static Brush RequestedText { get; } = ColorBrush(0x88, 0x44, 0x07);
    public static Brush Frame { get; } = Brushes.PaleGoldenrod;

    private static Brush ColorBrush(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }
}
