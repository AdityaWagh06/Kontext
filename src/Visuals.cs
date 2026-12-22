// Drawn parts of the hub: light that follows the pointer, the timeline, and the map of work and skills.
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

    // Work on the left arc, skills on the right arc, a curve for every link. Light travels along the links.
    public class SkillMap : FrameworkElement
    {
        class Node { public string Name; public bool Skill; public Point At; public int Links; public Rect Hit; }
        class Link { public Node A, B; public PathGeometry Path; }

        public Action<string> Picked;
        readonly DrawingVisual still = new DrawingVisual(), moving = new DrawingVisual();
        List<Node> nodes = new List<Node>(); List<Link> links = new List<Link>();
        Node hot; TimeSpan last; bool running;
        static readonly Color Warm = Color.FromRgb(0xFF, 0xFF, 0xFF);

        public SkillMap()
        {
            AddVisualChild(still); AddVisualChild(moving); ClipToBounds = true;
            IsVisibleChanged += (o, e) => Watch(); Loaded += (o, e) => { var w = Window.GetWindow(this); w.Activated += (a, b) => Watch(); w.Deactivated += (a, b) => Watch(); Watch(); };
            SizeChanged += (o, e) => Arrange();
        }

        protected override int VisualChildrenCount { get { return 2; } }
        protected override Visual GetVisualChild(int i) { return i == 0 ? still : moving; }
        protected override HitTestResult HitTestCore(PointHitTestParameters p) { return new PointHitTestResult(this, p.HitPoint); }

        // Runs only while the window is in front, so it costs nothing in the background.
        void Watch()
        {
            var w = Window.GetWindow(this); var want = IsVisible && w != null && w.IsActive && Motion.On;
            if (want == running) return;
            running = want;
            if (want) CompositionTarget.Rendering += Frame; else { CompositionTarget.Rendering -= Frame; using (moving.RenderOpen()) { } }
        }

        public void Set(List<KeyValuePair<string, string>> proof)
        {
            var skills = proof.GroupBy(p => p.Value).OrderByDescending(g => g.Count()).Take(22).Select(g => g.Key).ToList();
            var kept = proof.Where(p => skills.Contains(p.Value)).ToList();
            var left = kept.GroupBy(p => p.Key).OrderByDescending(g => g.Count()).Take(18).ToDictionary(g => g.Key, g => new Node { Name = g.Key, Links = g.Count() });
            var right = skills.ToDictionary(s => s, s => new Node { Name = s, Skill = true, Links = kept.Count(p => p.Value == s) });
            links = kept.Where(p => left.ContainsKey(p.Key)).Select(p => new Link { A = left[p.Key], B = right[p.Value] }).ToList();
            nodes = left.Values.Concat(right.Values.Where(r => links.Any(l => l.B == r))).ToList();
            hot = null; Arrange();
        }

        // Strongest nodes sit in the middle of each arc, so most curves stay short.
        static List<Node> Middle(IEnumerable<Node> n)
        {
            var r = new List<Node>(); var i = 0;
            foreach (var x in n.OrderByDescending(v => v.Links)) if (i++ % 2 == 0) r.Add(x); else r.Insert(0, x);
            return r;
        }

        void Arrange()
        {
            if (ActualWidth < 300 || nodes.Count == 0) return;
            var c = new Point(ActualWidth / 2, ActualHeight / 2 + 26); var ry = ActualHeight / 2 - 50; var rx = Math.Min(ActualWidth / 2 - 210, 330);
            foreach (var side in new[] { false, true })
            {
                var list = Middle(nodes.Where(n => n.Skill == side));
                for (var i = 0; i < list.Count; i++)
                {
                    // Even vertical steps keep the labels from touching.
                    var t = list.Count == 1 ? 0 : -1 + 2.0 * i / (list.Count - 1);
                    list[i].At = new Point(c.X + (side ? 1 : -1) * rx * Math.Sqrt(1 - .72 * t * t), c.Y + ry * t);
                }
            }
            foreach (var l in links)
            {
                var f = new PathFigure { StartPoint = l.A.At };
                f.Segments.Add(new BezierSegment(new Point(c.X - rx * .12, l.A.At.Y * .45 + c.Y * .55), new Point(c.X + rx * .12, l.B.At.Y * .45 + c.Y * .55), l.B.At, true));
                l.Path = new PathGeometry(new[] { f }); l.Path.Freeze();
            }
            Paint();
        }

        void Paint()
        {
            var near = new HashSet<Node>(links.Where(l => l.A == hot || l.B == hot).SelectMany(l => new[] { l.A, l.B }));
            using (var d = still.RenderOpen())
            {
                d.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
                var faint = Motion.Line(Motion.Ink((byte)(hot == null ? 46 : 14), Motion.Accent), 1); var strong = Motion.Line(Motion.Ink(210, Motion.Accent), 1.4);
                foreach (var l in links) if (l.A != hot && l.B != hot) d.DrawGeometry(null, faint, l.Path);
                foreach (var l in links) if (hot != null && (l.A == hot || l.B == hot)) d.DrawGeometry(null, strong, l.Path);
                foreach (var n in nodes)
                {
                    var on = hot == null || near.Contains(n); var color = n.Skill ? Motion.Accent : Warm;
                    var r = 2.6 + Math.Min(4.5, n.Links * .45);
                    if (n == hot) d.DrawEllipse(Motion.Ink(46, color), null, n.At, r + 8, r + 8);
                    d.DrawEllipse(Motion.Ink((byte)(on ? 255 : 60), color), null, n.At, r, r);
                    var t = Motion.Text(n.Name, 12.5, Motion.Ink((byte)(on ? (hot == null ? 215 : 255) : 80), Colors.White), n == hot ? FontWeights.SemiBold : FontWeights.Normal);
                    t.MaxTextWidth = 185; t.MaxLineCount = 1; t.Trimming = TextTrimming.CharacterEllipsis;
                    var x = n.Skill ? n.At.X + 14 : n.At.X - 14 - t.Width;
                    d.DrawText(t, new Point(x, n.At.Y - t.Height / 2));
                    n.Hit = new Rect(Math.Min(x, n.At.X) - 8, n.At.Y - 10, t.Width + 34, 20);
                }
            }
        }

        void Frame(object o, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime;
            if (now - last < TimeSpan.FromMilliseconds(30)) return; // about 30 frames a second is plenty
            last = now;
            using (var d = moving.RenderOpen())
            {
                var lit = hot != null ? links.Where(l => l.A == hot || l.B == hot).ToList() : links.Where((l, i) => i % 5 == 0).ToList();
                var core = Motion.Ink(255, Colors.White); var halo = Motion.Ink(70, Motion.Accent);
                for (var i = 0; i < lit.Count && i < 30; i++)
                {
                    var t = (now.TotalSeconds * (hot != null ? .55 : .16) + i * .381) % 1; Point p, tangent;
                    if (hot != null && hot.Skill) t = 1 - t; // light runs out of the node you point at
                    lit[i].Path.GetPointAtFractionLength(t, out p, out tangent);
                    d.DrawEllipse(halo, null, p, 4.5, 4.5); d.DrawEllipse(core, null, p, 1.5, 1.5);
                }
            }
        }

        void Aim(Node n) { if (n == hot) return; hot = n; Cursor = n == null ? null : Cursors.Hand; Paint(); }
        protected override void OnMouseMove(MouseEventArgs e) { var p = e.GetPosition(this); Aim(nodes.FirstOrDefault(n => n.Hit.Contains(p))); }
        protected override void OnMouseLeave(MouseEventArgs e) { Aim(null); }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { if (hot != null && Picked != null) Picked(hot.Name); }
    }
}
