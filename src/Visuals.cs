// Drawn parts of the hub: light that follows the pointer, and the ring of weeks.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Kontext
{
    static class Motion
    {
        // Follows the Windows "Animation effects" setting.
        public static bool On { get { return SystemParameters.ClientAreaAnimation; } }

        public static void Enter(FrameworkElement e, int ms, double rise)
        {
            if (!On) return;
            var t = e.RenderTransform as TranslateTransform;
            if (t == null || t.IsFrozen) e.RenderTransform = t = new TranslateTransform();
            var d = TimeSpan.FromMilliseconds(ms); var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, d) { FillBehavior = FillBehavior.Stop });
            t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(rise, 0, d) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        }

        public static Color Accent = Color.FromRgb(0x5C, 0xE1, 0xE6);
        public static Brush Ink(byte alpha, Color c) { var b = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B)); b.Freeze(); return b; }
        public static Pen Line(Brush b, double w) { var p = new Pen(b, w); p.Freeze(); return p; }
        public static FormattedText Text(string s, double size, Brush b, FontWeight w)
        {
            return new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface((FontFamily)Application.Current.Resources["Ui"], FontStyles.Normal, w, FontStretches.Normal), size, b, 1.25);
        }
    }

    // A panel whose edge lights up near the pointer.
    public class Glow : Decorator
    {
        public static readonly DependencyProperty FillProperty = DependencyProperty.Register("Fill", typeof(Brush), typeof(Glow), new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.AffectsRender));
        public Brush Fill { get { return (Brush)GetValue(FillProperty); } set { SetValue(FillProperty, value); } }
        public Brush Line { get; set; }
        public double Radius { get; set; }
        const double Reach = 190;
        Window host; Point at = new Point(-9999, -9999); bool lit;

        public Glow()
        {
            Line = Motion.Ink(255, Color.FromRgb(0x20, 0x20, 0x20)); Radius = 10;
            Loaded += (o, e) => { Leave(); host = Window.GetWindow(this); if (host != null) { host.PreviewMouseMove += Track; host.MouseLeave += Out; } };
            Unloaded += (o, e) => Leave();
        }

        void Leave() { if (host != null) { host.PreviewMouseMove -= Track; host.MouseLeave -= Out; host = null; } }
        void Out(object o, MouseEventArgs e) { if (lit) { lit = false; InvalidateVisual(); } }
        void Track(object o, MouseEventArgs e)
        {
            if (!IsVisible) return;
            var p = e.GetPosition(this);
            var near = p.X > -Reach && p.Y > -Reach && p.X < ActualWidth + Reach && p.Y < ActualHeight + Reach;
            if (!near && !lit) return;
            lit = near; at = p; InvalidateVisual();
        }

        protected override void OnRender(DrawingContext d)
        {
            var r = new Rect(.5, .5, Math.Max(0, ActualWidth - 1), Math.Max(0, ActualHeight - 1));
            d.DrawRoundedRectangle(Fill, new Pen(Line, 1), r, Radius, Radius);
            if (!lit) return;
            var light = new RadialGradientBrush(Color.FromArgb(230, 0x5C, 0xE1, 0xE6), Color.FromArgb(0, 0x5C, 0xE1, 0xE6)) { MappingMode = BrushMappingMode.Absolute, Center = at, GradientOrigin = at, RadiusX = Reach, RadiusY = Reach };
            d.DrawRoundedRectangle(null, new Pen(light, 1), r, Radius, Radius);
        }
    }

    // Equal columns that fill the width.
    public class Columns : Panel
    {
        public double MinWidthPerItem { get; set; }
        public double Gap { get; set; }
        int Count(double w) { return Math.Max(1, (int)((w + Gap) / (MinWidthPerItem + Gap))); }

        protected override Size MeasureOverride(Size s)
        {
            var n = Count(s.Width); var w = (s.Width - Gap * (n - 1)) / n; double y = 0, row = 0;
            for (var i = 0; i < InternalChildren.Count; i++)
            {
                if (i % n == 0 && i > 0) { y += row + Gap; row = 0; }
                InternalChildren[i].Measure(new Size(w, double.PositiveInfinity)); row = Math.Max(row, InternalChildren[i].DesiredSize.Height);
            }
            return new Size(s.Width, y + row);
        }

        protected override Size ArrangeOverride(Size s)
        {
            var n = Count(s.Width); var w = (s.Width - Gap * (n - 1)) / n; double y = 0;
            for (var i = 0; i < InternalChildren.Count; i += n)
            {
                var row = InternalChildren.Cast<UIElement>().Skip(i).Take(n).ToList(); var h = row.Max(c => c.DesiredSize.Height);
                for (var k = 0; k < row.Count; k++) row[k].Arrange(new Rect(k * (w + Gap), y, w, h));
                y += h + Gap;
            }
            return s;
        }
    }

    // Weeks left as a ring: 52 marks for a year, one lit for each week still to go.
    public class WeekRing : FrameworkElement
    {
        public static readonly DependencyProperty SweepProperty = DependencyProperty.Register("Sweep", typeof(double), typeof(WeekRing), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));
        int days = -1;

        public void Set(int daysLeft)
        {
            if (days == daysLeft) return;
            days = daysLeft; InvalidateVisual();
            if (Motion.On) BeginAnimation(SweepProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(700)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
        }

        protected override void OnRender(DrawingContext d)
        {
            if (days < 0 || ActualWidth < 40) return;
            var c = new Point(ActualWidth / 2, ActualHeight / 2); var r = Math.Min(ActualWidth, ActualHeight) / 2 - 2; var sweep = (double)GetValue(SweepProperty);
            var lit = Math.Min(52, (int)Math.Ceiling(days / 7.0)) * sweep;
            for (var i = 0; i < 52; i++)
            {
                var t = i / 52.0 * 2 * Math.PI - Math.PI / 2; var on = i < lit; var dir = new Vector(Math.Cos(t), Math.Sin(t));
                var pen = new Pen(on ? Motion.Ink((byte)(255 - 120 * i / 52), Motion.Accent) : Motion.Ink(255, Color.FromRgb(0x24, 0x24, 0x24)), 3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                d.DrawLine(pen, c + dir * (r - (on ? 13 : 9)), c + dir * r);
            }
            var n = Motion.Text(days.ToString(CultureInfo.InvariantCulture), r * .62, Motion.Ink(255, Colors.White), FontWeights.SemiBold); var l = Motion.Text(days == 1 ? "day" : "days", 13, Motion.Ink(255, Color.FromRgb(0x9A, 0x9A, 0x9A)), FontWeights.Normal);
            d.DrawText(n, new Point(c.X - n.Width / 2, c.Y - n.Height / 2 - 8)); d.DrawText(l, new Point(c.X - l.Width / 2, c.Y + n.Height / 2 - 14));
        }
    }
}
