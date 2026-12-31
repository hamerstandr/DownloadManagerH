using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace DownloadManagerH.Models
{
    // UI-only snapshot populated from groups.json by the existing group-menu refresh.
    // No file reads, settings writes, or download dependency in the binding converter.
    public sealed class GroupColorConverter : IValueConverter
    {
        private static Dictionary<string, Color> palette = new(StringComparer.Ordinal);
        private static readonly Color DefaultColor = Color.FromRgb(45, 103, 145);

        public static void SetPalette(IEnumerable<KeyValuePair<string, string>> groups)
        {
            var colors = new Dictionary<string, Color>(StringComparer.Ordinal);
            foreach (var pair in groups)
            {
                if (!string.IsNullOrWhiteSpace(pair.Key) && TryColor(pair.Value, out var color))
                    colors[pair.Key] = color;
            }
            palette = colors;
        }

        private static bool TryColor(string? value, out Color color)
        {
            color = DefaultColor;
            if (string.IsNullOrWhiteSpace(value) || !value.StartsWith("#", StringComparison.Ordinal)) return false;
            try
            {
                if (ColorConverter.ConvertFromString(value) is not Color parsed) return false;
                // Make badge surfaces opaque: contrast is independent of alternating or selected row.
                color = Color.FromRgb(parsed.R, parsed.G, parsed.B);
                return true;
            }
            catch (FormatException) { return false; }
            catch (NotSupportedException) { return false; }
        }

        private static double Luminance(Color color)
        {
            static double L(byte c)
            {
                double v = c / 255.0;
                return v <= .04045 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4);
            }
            return .2126 * L(color.R) + .7152 * L(color.G) + .0722 * L(color.B);
        }

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string group = value is string name && !string.IsNullOrWhiteSpace(name) ? name : "پیش‌فرض";
            if (Equals(parameter, "label")) return group;
            if (!palette.TryGetValue(group, out var surface) && !TryColor(group, out surface))
                surface = DefaultColor;
            Color color = Equals(parameter, "foreground") ? (Luminance(surface) > .1791288 ? Colors.Black : Colors.White) : surface;
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => Binding.DoNothing;
    }
}
