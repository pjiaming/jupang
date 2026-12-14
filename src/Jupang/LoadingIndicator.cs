using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Jupang
{
    internal sealed class LoadingIndicator : FrameworkElement
    {
        private static readonly DependencyProperty PhaseProperty = DependencyProperty.Register(
            "Phase", typeof(double), typeof(LoadingIndicator), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        private static readonly DependencyProperty InkProperty = DependencyProperty.Register(
            "Ink", typeof(Brush), typeof(LoadingIndicator), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        internal LoadingIndicator()
        {
            Width = 18;
            Height = 16;
            VerticalAlignment = VerticalAlignment.Center;
            IsHitTestVisible = false;
            SetResourceReference(InkProperty, "Muted");
            IsVisibleChanged += (s, e) => UpdateAnimation();
        }

        private void UpdateAnimation()
        {
            BeginAnimation(PhaseProperty, null);
            if (!IsVisible || !SystemParameters.ClientAreaAnimation) return;
            var animation = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(1200)) { RepeatBehavior = RepeatBehavior.Forever };
            Timeline.SetDesiredFrameRate(animation, 30);
            BeginAnimation(PhaseProperty, animation);
        }

        protected override void OnRender(DrawingContext drawing)
        {
            var ink = (Brush)GetValue(InkProperty);
            double phase = (double)GetValue(PhaseProperty);
            for (int i = 0; i < 3; i++)
            {
                drawing.PushOpacity(SystemParameters.ClientAreaAnimation ? 0.35 + 0.65 * (0.5 + 0.5 * Math.Sin(phase * Math.PI * 2 - i * Math.PI / 2)) : 0.7);
                drawing.DrawEllipse(ink, null, new Point(3 + i * 6, 8), 1.6, 1.6);
                drawing.Pop();
            }
        }
    }
}
