using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Jupang
{
    internal static class Ui
    {
        private static readonly DependencyProperty AppearanceProperty = DependencyProperty.RegisterAttached(
            "Appearance", typeof(WindowAppearance), typeof(Ui), new PropertyMetadata(null, (sender, args) => ApplyAppearance((Window)sender)));
        private static readonly DependencyProperty BackdropEnabledProperty = DependencyProperty.RegisterAttached(
            "BackdropEnabled", typeof(bool), typeof(Ui), new PropertyMetadata(true));

        internal static void ConfigureRendering()
        {
            // These small text windows do not need a persistent D3D device and its
            // driver allocations. DWM still supplies the native acrylic and shadows.
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        }

        internal static void InstallStyles(ResourceDictionary resources)
        {
            resources.MergedDictionaries.Add(new ResourceDictionary { Source = new System.Uri("/Jupang.Ui;component/Styles.xaml", System.UriKind.Relative) });
        }

        internal static TextBlock Text(string text, double size = 15, string brush = "Ink")
        {
            var block = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap };
            block.SetResourceReference(TextBlock.ForegroundProperty, brush);
            return block;
        }
        internal static Button Button(string label, RoutedEventHandler click, string icon = null)
        {
            var button = new Button();
            AutomationProperties.SetName(button, label);
            if (icon == null) button.Content = label;
            else
            {
                var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                content.Children.Add(Icon(icon));
                content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) });
                button.Content = content;
            }
            button.Click += click;
            return button;
        }
        internal static Button CloseButton(string label, RoutedEventHandler click)
        {
            var button = Button(label, click);
            button.SetResourceReference(FrameworkElement.StyleProperty, "CloseButton");
            button.Content = Icon("close", 12);
            return button;
        }
        internal static void CopyText(string text)
        {
            // Other desktop apps can briefly hold the clipboard; use the platform's bounded retry support.
            System.Windows.Forms.Clipboard.SetDataObject(text, true, 5, 50);
        }
        internal static Path Icon(string kind, double size = 18)
        {
            string path = kind == "translate" ? "M3,5.5 L14,5.5 M8.5,3 L8.5,5.5 M11.8,5.5 C11.1,10.3 8.2,13.5 3.4,15.5 M5,9 C6.3,11.3 8.4,13.2 11,14.5 M12,21 L16.4,10 L21,21 M13.5,17.3 L19.5,17.3"
                : kind == "explain" ? "M12,6 C10,4 6.3,3.4 3,4.4 L3,17.4 C6.3,16.5 10,17 12,19.2 C14,17 17.7,16.5 21,17.4 L21,4.4 C17.7,3.4 14,4 12,6 L12,19"
                : kind == "copy" ? "M10,7 L18,7 Q20,7 20,9 L20,19 Q20,21 18,21 L10,21 Q8,21 8,19 L8,9 Q8,7 10,7 M15.5,4 L6,4 Q4,4 4,6 L4,16"
                : kind == "pin" ? "M8,3 L16,3 M9,3 L9,9 L6,13 L18,13 L15,9 L15,3 M12,13 L12,21"
                : kind == "regenerate" ? "M4.25,10 A8,8 0 0 1 20,12 M17.5,9.5 L20,12 L22.5,9.5 M19.75,14 A8,8 0 0 1 4,12 M6.5,14.5 L4,12 L1.5,14.5"
                : kind == "check" ? "M5,12 L10,17 L19,7"
                : kind == "warning" ? "M12,4 L21,20 L3,20 Z M12,9 L12,13 M12,16 L12,16.5"
                : kind == "connection" ? "M8,3 L8,7 M16,3 L16,7 M6,7 L18,7 L18,11 A6,6 0 0 1 6,11 Z M12,17 L12,21"
                : kind == "models" ? "M4,4 L10,4 L10,10 L4,10 Z M14,4 L20,4 L20,10 L14,10 Z M4,14 L10,14 L10,20 L4,20 Z M14,14 L20,14 L20,20 L14,20 Z"
                : kind == "theme" ? "M20.5,13.2 A8.5,8.5 0 1 1 10.8,3.5 A6.8,6.8 0 0 0 20.5,13.2 Z"
                : kind == "startup" ? "M12,3 L12,12 M7,5.5 A8,8 0 1 0 17,5.5"
                : kind == "exit" ? "M10,4 L5,4 L5,20 L10,20 M10,12 L21,12 M17,8 L21,12 L17,16"
                : "M6.5,6.5 L17.5,17.5 M17.5,6.5 L6.5,17.5";
            bool padded = kind == "translate" || kind == "explain" || kind == "copy" || kind == "pin" || kind == "regenerate" || kind == "check" || kind == "warning"
                || kind == "connection" || kind == "models" || kind == "theme" || kind == "startup" || kind == "exit";
            double scale = padded ? size / 24 : 1;
            var geometry = Geometry.Parse(path).Clone();
            if (padded) geometry.Transform = new ScaleTransform(scale, scale);
            var element = new Path { Data = geometry, Width = size, Height = size, Stretch = padded ? Stretch.None : Stretch.Uniform, StrokeThickness = 1.6 * scale, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, VerticalAlignment = VerticalAlignment.Center };
            element.SetResourceReference(Shape.StrokeProperty, kind == "translate" || kind == "explain" ? "AccentInk" : "Muted");
            return element;
        }
        internal static Border Line(bool vertical = false)
        {
            var line = new Border();
            if (vertical) { line.Width = 1; line.Height = 16; line.VerticalAlignment = VerticalAlignment.Center; }
            else line.Height = 1;
            line.SetResourceReference(Border.BackgroundProperty, "Rule");
            return line;
        }
        internal static void PrepareWindow(Window window, bool showInTaskbar = false, bool backdropEnabled = true)
        {
            // An implicit Window style is not inherited by our SettingsWindow and PopupWindow types.
            window.SetResourceReference(FrameworkElement.StyleProperty, typeof(Window));
            window.WindowStyle = WindowStyle.None;
            window.ResizeMode = ResizeMode.NoResize;
            window.ShowInTaskbar = showInTaskbar;
            window.UseLayoutRounding = true;
            window.SetValue(BackdropEnabledProperty, backdropEnabled);
            System.Windows.Shell.WindowChrome.SetWindowChrome(window, new System.Windows.Shell.WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(0), GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(12), UseAeroCaptionButtons = false });
            window.SetResourceReference(AppearanceProperty, "WindowAppearance");
            window.SourceInitialized += (s, e) => ApplyAppearance(window);
        }
        private static void ApplyAppearance(Window window)
        {
            var appearance = window.GetValue(AppearanceProperty) as WindowAppearance;
            var handle = new WindowInteropHelper(window).Handle;
            if (appearance == null || handle == System.IntPtr.Zero) return;
            bool glass = NativeMethods.ApplyMaterial(handle, appearance.Dark, appearance.Glass && (bool)window.GetValue(BackdropEnabledProperty), appearance.BorderColor);
            System.Windows.Shell.WindowChrome.GetWindowChrome(window).GlassFrameThickness = glass ? new Thickness(-1) : new Thickness(0);
            if (glass) window.Background = Brushes.Transparent;
            else window.SetResourceReference(Window.BackgroundProperty, "Surface");
            var source = HwndSource.FromHwnd(handle);
            if (source != null && source.CompositionTarget != null)
                source.CompositionTarget.BackgroundColor = glass ? Colors.Transparent : ((SolidColorBrush)window.FindResource("Surface")).Color;
        }
    }
}
