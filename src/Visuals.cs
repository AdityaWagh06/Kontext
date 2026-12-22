// Drawn parts of the hub: light that follows the pointer, and the timeline.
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

    // Today to the last date in the data file, one tick per week.
    public class Runway : FrameworkElement
    {
        List<KeyValuePair<DateTime, string>> marks = new List<KeyValuePair<DateTime, string>>();

        public void Set(IEnumerable<DateItem> dates)
        {
            marks.Clear();
            foreach (var d in dates)
            {
                DateTime t;
                if (DateTime.TryParse(d.date, CultureInfo.InvariantCulture, DateTimeStyles.None, out t) && t >= DateTime.Today) marks.Add(new KeyValuePair<DateTime, string>(t, d.label));
            }
            marks = marks.OrderBy(m => m.Key).ToList(); InvalidateVisual();
        }

        protected override void OnRender(DrawingContext d)
        {
            if (marks.Count == 0 || ActualWidth < 200) return;
            var white = Motion.Ink(255, Colors.White); var dim = Motion.Ink(255, Color.FromRgb(0x9A, 0x9A, 0x9A)); var accent = Motion.Ink(255, Motion.Accent);
            var total = Math.Max(1, (marks.Last().Key - DateTime.Today).TotalDays); var w = ActualWidth - 8; const double y = 48;
            var sweep = new LinearGradientBrush(Motion.Accent, Color.FromRgb(0x26, 0x26, 0x26), 0);
            d.DrawRectangle(sweep, null, new Rect(4, y - .75, w, 1.5));
            for (var day = 0; day <= total; day += 7) d.DrawRectangle(Motion.Ink(70, Colors.White), null, new Rect(4 + w * day / total, y - 4, 1, 8));
            d.DrawEllipse(Motion.Ink(50, Motion.Accent), null, new Point(4, y), 9, 9); d.DrawEllipse(accent, null, new Point(4, y), 4, 4);
            d.DrawText(Motion.Text("Today", 12.5, accent, FontWeights.SemiBold), new Point(0, y + 14));
            for (var i = 0; i < marks.Count; i++)
            {
                var x = 4 + w * (marks[i].Key - DateTime.Today).TotalDays / total;
                d.DrawEllipse(Brushes.Black, Motion.Line(accent, 2), new Point(x, y), 5, 5);
                var days = (int)(marks[i].Key - DateTime.Today).TotalDays;
                var a = Motion.Text(days + (days == 1 ? " day" : " days"), 17, white, FontWeights.SemiBold); var b = Motion.Text(marks[i].Value + ", " + marks[i].Key.ToString("d MMM", CultureInfo.InvariantCulture), 12.5, dim, FontWeights.Normal);
                var up = (marks.Count - 1 - i) % 2 == 1; // neighbours alternate above and below the line
                Func<FormattedText, double> left = t => Math.Max(0, Math.Min(ActualWidth - t.Width, x + 5 - t.Width));
                d.DrawText(a, new Point(left(b) + b.Width - a.Width, up ? 0 : y + 10)); d.DrawText(b, new Point(left(b), up ? 22 : y + 31));
            }
        }
    }
}
