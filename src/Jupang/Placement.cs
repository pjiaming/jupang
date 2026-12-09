using System;
using System.Windows;

namespace Jupang
{
    internal static class Placement
    {
        // Input and output are physical screen pixels; UI sizes and gaps are DIP.
        internal static Rect Calculate(Rect anchor, Point release, Rect work, Size size, double scale, Rect? exclusion = null)
        {
            double gap = 8 * scale;
            double width = Math.Min(size.Width * scale, work.Width);
            double height = Math.Min(size.Height * scale, work.Height);
            bool hasBounds = !anchor.IsEmpty && anchor.Width > 0 && anchor.Height > 0;
            double top = hasBounds ? anchor.Top : release.Y;
            double bottom = hasBounds ? anchor.Bottom : release.Y;
            Rect avoid = exclusion ?? Rect.Empty;
            if (!avoid.IsEmpty)
            {
                avoid.Intersect(work);
                if (!avoid.IsEmpty)
                {
                    top = Math.Min(top, avoid.Top);
                    bottom = Math.Max(bottom, avoid.Bottom);
                }
            }
            double left = hasBounds ? anchor.Left : !avoid.IsEmpty ? avoid.Left : release.X;
            double x = Math.Max(work.Left, Math.Min(left, work.Right - width));
            double y = bottom + gap;
            if (y + height > work.Bottom) y = top - gap - height;
            y = Math.Max(work.Top, Math.Min(y, work.Bottom - height));
            var placed = new Rect(x, y, width, height);
            // A tall multi-line selection can leave neither vertical side free. Keep
            // the text visible by moving beside it instead of clamping onto its middle.
            if (!avoid.IsEmpty && avoid.IntersectsWith(placed))
            {
                if (avoid.Right + gap + width <= work.Right) placed.X = avoid.Right + gap;
                else if (avoid.Left - gap - width >= work.Left) placed.X = avoid.Left - gap - width;
            }
            return placed;
        }

    }

    internal sealed class SelectionSnapshot
    {
        public string Text;
        public IntPtr SourceWindow;
        public Rect Anchor;
        public Rect Exclusion = Rect.Empty;
        public Point Release;
        public Point Start;
        public long Gesture;
    }
}
