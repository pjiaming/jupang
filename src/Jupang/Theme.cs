using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Windows.UI.ViewManagement;

namespace Jupang
{
    internal sealed class WindowAppearance
    {
        internal bool Dark, Glass;
        internal int BorderColor;
    }

    internal sealed class Theme : IDisposable
    {
        private readonly UISettings settings = new UISettings();
        private readonly Dispatcher dispatcher;
        private readonly ResourceDictionary resources;
        internal ThemePreference Preference { get; private set; }
        internal event Action Changed;
        public Theme(ResourceDictionary resources, Dispatcher dispatcher)
        {
            this.resources = resources;
            this.dispatcher = dispatcher;
            settings.ColorValuesChanged += OnColorsChanged;
            settings.AdvancedEffectsEnabledChanged += OnColorsChanged;
            SystemParameters.StaticPropertyChanged += OnSystemChanged;
            Refresh();
        }
        private static Color Convert(Windows.UI.Color color) { return Color.FromArgb(color.A, color.R, color.G, color.B); }
        private void OnColorsChanged(UISettings sender, object args) { dispatcher.BeginInvoke(new Action(Refresh)); }
        private void OnSystemChanged(object sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == "HighContrast") dispatcher.BeginInvoke(new Action(Refresh));
        }
        private void Refresh()
        {
            bool high = SystemParameters.HighContrast;
            Color background = high ? SystemColors.WindowColor : Convert(settings.GetColorValue(UIColorType.Background));
            Color foreground = high ? SystemColors.WindowTextColor : Convert(settings.GetColorValue(UIColorType.Foreground));
            Color accent = high ? SystemColors.HighlightColor : Convert(settings.GetColorValue(UIColorType.Accent));
            ApplySystemColors(background, foreground, accent, high, settings.AdvancedEffectsEnabled);
        }
        internal void SetPreference(ThemePreference preference)
        {
            Preference = preference;
            Refresh();
        }
        internal void ApplySystemColors(Color background, Color foreground, Color accent, bool highContrast, bool advancedEffects = true)
        {
            if (!highContrast && Preference != ThemePreference.System)
            {
                background = Preference == ThemePreference.Dark ? Colors.Black : Colors.White;
                foreground = Preference == ThemePreference.Dark ? Colors.White : Colors.Black;
            }
            Apply(background, foreground, accent, highContrast, advancedEffects);
        }
        internal Color ColorValue(string name) { return ((SolidColorBrush)resources[name]).Color; }
        internal void Apply(Color background, Color foreground, Color accent, bool highContrast, bool advancedEffects = true)
        {
            bool dark = Luminance(background) < 0.5;
            bool glass = advancedEffects && !highContrast && NativeMethods.SupportsBackdrop;
            // Both themes share neutral accents across controls and states.
            // High contrast retains the system's designated highlight.
            if (!highContrast) accent = dark ? Color.FromRgb(184, 184, 184) : Color.FromRgb(72, 72, 72);
            Color surface = highContrast ? background : dark ? Color.FromRgb(52, 52, 52) : Color.FromRgb(248, 248, 248);
            Color ink = highContrast ? foreground : dark ? Color.FromRgb(232, 232, 232) : Color.FromRgb(41, 41, 41);
            Color accentFill = highContrast ? accent : Legible(accent, Colors.White, 4.5);
            Color accentInk = highContrast ? ink : Legible(accent, surface, 4.5);
            // Lift the dark surface first, then add only a little accent. Filled
            // states stay distinct without turning each action into an outlined pill.
            Color selection = highContrast ? accent : dark ? Mix(accentInk, Mix(ink, surface, 0.21), 0.05) : Colors.White;
            Color hover = highContrast ? surface : dark ? Mix(accentInk, Mix(ink, surface, 0.16), 0.04) : Mix(ink, surface, 0.08);
            Color pressed = highContrast ? surface : dark ? Mix(accentInk, Mix(ink, surface, 0.24), 0.05) : Mix(ink, surface, 0.14);
            if (dark && !highContrast) accentInk = Legible(accentInk, pressed, 3);
            Set("Surface", surface);
            Color menuSurface = highContrast ? surface : dark ? Color.FromRgb(38, 38, 38) : Color.FromRgb(252, 252, 252);
            Color menuInk = highContrast ? ink : Mix(ink, menuSurface, 0.90);
            Set("MenuSurface", menuSurface);
            Set("MenuInk", menuInk);
            Set("MenuLine", highContrast ? ink : WithAlpha(ink, 26));
            Set("MenuHover", highContrast ? accent : Mix(ink, menuSurface, dark ? 0.09 : 0.07));
            Set("MenuHoverInk", highContrast ? ContrastingInk(accent) : menuInk);
            Set("TransparentBrush", Colors.Transparent);
            Set("WindowSurface", glass ? WithAlpha(surface, 232) : surface);
            Set("Ink", ink);
            Set("Muted", highContrast ? ink : Mix(ink, surface, dark ? 0.78 : 0.75));
            Set("ToolbarIcon", highContrast ? ink : dark ? Mix(ink, surface, 0.92) : accentInk);
            Set("Line", highContrast ? ink : WithAlpha(ink, dark ? (byte)40 : (byte)28));
            Set("Rule", highContrast ? ink : WithAlpha(ink, dark ? (byte)18 : (byte)22));
            Set("Field", highContrast ? surface : dark ? Color.FromArgb(210, 38, 38, 38) : Color.FromArgb(225, 255, 255, 255));
            Set("FieldHoverLine", highContrast ? ink : Mix(ink, surface, 0.34));
            Set("Secondary", highContrast ? surface : WithAlpha(ink, 14));
            Set("SegmentTrack", highContrast ? surface : dark ? Color.FromRgb(42, 42, 42) : Color.FromRgb(233, 233, 233));
            Set("Selection", selection);
            Set("SelectionLine", highContrast ? ink : Colors.Transparent);
            Set("SelectionInk", highContrast ? ContrastingInk(accent) : Legible(accent, selection, 4.5));
            Set("Hover", hover);
            Set("Pressed", pressed);
            Set("AccentInk", accentInk);
            Set("AccentMark", highContrast ? accent : dark ? Legible(accent, surface, 3) : Color.FromRgb(133, 133, 133));
            Set("AccentFill", accentFill);
            Set("AccentHover", highContrast ? accentFill : Mix(Colors.Black, accentFill, 0.08));
            Set("AccentPressed", highContrast ? accentFill : Mix(Colors.Black, accentFill, 0.16));
            Set("OnAccent", ContrastingInk(accentFill));
            Set("ScrollThumb", highContrast ? ink : Mix(ink, surface, 0.50));
            Set("Error", highContrast ? ink : dark ? Color.FromRgb(255, 163, 156) : Color.FromRgb(176, 42, 36));
            resources["WindowAppearance"] = new WindowAppearance { Dark = dark, Glass = glass, BorderColor = highContrast ? ink.R | ink.G << 8 | ink.B << 16 : unchecked((int)0xFFFFFFFE) };
            var handler = Changed;
            if (handler != null) handler();
        }
        private static Color WithAlpha(Color color, byte alpha) { return Color.FromArgb(alpha, color.R, color.G, color.B); }
        private static Color ContrastingInk(Color color) { return Contrast(Colors.White, color) >= 4.5 ? Colors.White : Colors.Black; }
        private void Set(string key, Color color)
        {
            var brush = resources[key] as SolidColorBrush;
            if (brush == null || brush.IsFrozen) resources[key] = new SolidColorBrush(color);
            else brush.Color = color;
        }
        internal static double Luminance(Color color)
        {
            return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
        }
        private static double Linear(byte value) { double c = value / 255.0; return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
        internal static double Contrast(Color a, Color b) { double x = Luminance(a), y = Luminance(b); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05); }
        private static Color Legible(Color color, Color surface, double contrast)
        {
            Color end = Luminance(surface) < 0.5 ? Colors.White : Colors.Black;
            for (int step = 0; step <= 100; step++)
            {
                Color candidate = Mix(end, color, step / 100.0);
                if (Contrast(candidate, surface) >= contrast) return candidate;
            }
            return end;
        }
        private static Color Mix(Color a, Color b, double amount)
        {
            return Color.FromRgb((byte)Math.Round(a.R * amount + b.R * (1 - amount)), (byte)Math.Round(a.G * amount + b.G * (1 - amount)), (byte)Math.Round(a.B * amount + b.B * (1 - amount)));
        }
        public void Dispose()
        {
            settings.ColorValuesChanged -= OnColorsChanged;
            settings.AdvancedEffectsEnabledChanged -= OnColorsChanged;
            SystemParameters.StaticPropertyChanged -= OnSystemChanged;
        }
    }
}
