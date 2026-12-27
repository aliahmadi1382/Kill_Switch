using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace KillSwitch
{
    enum Gate { Open, Shut, Bypassed }

    /// <summary>
    /// The live picture of what the filters do: packets leave the protected programs and must pass the VPN gate.
    /// Open, they run through to the internet. Shut, they hit the gate and die there; those already past it finish.
    /// </summary>
    sealed class Flow : FrameworkElement
    {
        sealed class Packet { public int Source; public double U, Hit = -1, Speed; }

        const double GateAt = 0.6, Tile = 30, MidY = 70;
        readonly List<Packet> packets = new List<Packet>();
        readonly Stopwatch clock = Stopwatch.StartNew();
        List<ImageSource> icons = new List<ImageSource>();
        int more;
        Gate gate = Gate.Open;
        double open = 1, velocity, pulse, last, presence = 1;
        bool running;

        public Flow()
        {
            Height = 150;
            IsVisibleChanged += delegate { Run(IsVisible); };
            Unloaded += delegate { Run(false); };
        }

        /// <param name="extra">Programs beyond the icons shown.</param>
        public void SetSources(List<ImageSource> sources, int extra)
        {
            int before = icons.Count + (more > 0 ? 1 : 0), now = sources.Count + (extra > 0 ? 1 : 0);
            icons = sources; more = extra;
            if (before != now)
            {
                packets.Clear();
                int perSource = now > 2 ? 2 : 3;
                for (int s = 0; s < now; s++)
                    for (int i = 0; i < perSource; i++)
                        packets.Add(new Packet { Source = s, U = ((double)i / perSource + s * 0.137) % 1, Speed = 0.34 + 0.03 * ((s * 2 + i) % 3) });
            }
            InvalidateVisual();
        }

        public void SetGate(Gate value)
        {
            if (gate == value) return;
            if ((value == Gate.Shut) != (gate == Gate.Shut)) pulse = 1;
            gate = value;
            if (!SystemParameters.ClientAreaAnimation) Settle();
            InvalidateVisual();
        }

        void Settle() { open = gate == Gate.Shut ? 0 : 1; presence = gate == Gate.Bypassed ? 0.3 : 1; velocity = pulse = 0; }

        void Run(bool on)
        {
            on = on && SystemParameters.ClientAreaAnimation; // honours "Show animations in Windows"
            if (on == running) return;
            running = on;
            last = clock.Elapsed.TotalSeconds;
            if (on) CompositionTarget.Rendering += Tick; else CompositionTarget.Rendering -= Tick;
        }

        void Tick(object sender, EventArgs e)
        {
            var w = Window.GetWindow(this);
            if (w == null || w.WindowState == WindowState.Minimized) { last = clock.Elapsed.TotalSeconds; return; }
            double now = clock.Elapsed.TotalSeconds, dt = now - last;
            double target = gate == Gate.Shut ? 0 : 1;
            bool moving = pulse > 0.01 || Math.Abs(open - target) > 0.002;
            if (dt < (moving ? 0.010 : 0.028)) return; // steady flow needs no more than about 30 frames a second
            last = now;
            dt = Math.Min(dt, 0.05);

            velocity += ((target - open) * 260 - velocity * 19) * dt;
            open += velocity * dt;
            if (open < 0) { open = 0; velocity = -velocity * 0.25; } // the halves knock together
            pulse = Math.Max(0, pulse - dt * 1.5);
            presence += ((gate == Gate.Bypassed ? 0.3 : 1) - presence) * Math.Min(1, dt * 6);

            foreach (var p in packets)
            {
                if (p.Hit >= 0)
                {
                    p.Hit += dt * 2.2;
                    if (p.Hit >= 1) { p.Hit = -1; p.U = 0; }
                    continue;
                }
                double next = p.U + p.Speed * dt;
                if (gate == Gate.Shut && p.U < GateAt && next >= GateAt) { p.U = GateAt; p.Hit = 0; continue; }
                p.U = next >= 1 ? 0 : next;
            }
            InvalidateVisual();
        }

        static Brush White(double alpha)
        {
            var b = new SolidColorBrush(Color.FromArgb((byte)(255 * Math.Max(0, Math.Min(1, alpha))), 255, 255, 255));
            b.Freeze();
            return b;
        }

        static Pen Line(double alpha, double width) { var p = new Pen(White(alpha), width); p.Freeze(); return p; }

        double SourceY(int i, int n) { return MidY + (i - (n - 1) / 2.0) * Math.Min(36, 108.0 / Math.Max(1, n - 1)); }

        Point At(double u, int source, int count)
        {
            double gx = ActualWidth * 0.56, x0 = Tile + 6;
            if (u >= GateAt) return new Point(gx + (ActualWidth - 42 - gx) * (u - GateAt) / (1 - GateAt), MidY);
            double t = u / GateAt, k = 1 - t, y = SourceY(source, count);
            double b0 = k * k * k, b1 = 3 * k * k * t, b2 = 3 * k * t * t, b3 = t * t * t;
            return new Point(b0 * x0 + b1 * (x0 + (gx - x0) * 0.55) + b2 * (x0 + (gx - x0) * 0.45) + b3 * gx, (b0 + b1) * y + (b2 + b3) * MidY);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, gx = w * 0.56;
            int n = icons.Count + (more > 0 ? 1 : 0);
            if (w < 100 || n == 0) return;
            double way = Math.Max(0, Math.Min(1, open));

            for (int i = 0; i < n; i++)
            {
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    double y = SourceY(i, n), x0 = Tile + 6;
                    c.BeginFigure(new Point(x0, y), false, false);
                    c.BezierTo(new Point(x0 + (gx - x0) * 0.55, y), new Point(x0 + (gx - x0) * 0.45, MidY), new Point(gx, MidY), true, false);
                }
                g.Freeze();
                dc.DrawGeometry(null, Line(0.26, 1.5), g);
            }
            dc.DrawLine(Line(0.26 * way, 1.5), new Point(gx, MidY), new Point(w - 42, MidY));
            var dashed = new Pen(White(0.4 * (1 - way)), 1.5) { DashStyle = new DashStyle(new[] { 2.0, 4.0 }, 0) };
            dc.DrawLine(dashed, new Point(gx + 8, MidY), new Point(w - 42, MidY));

            foreach (var p in packets)
            {
                if (p.Source >= n) continue;
                if (p.Hit >= 0)
                {
                    // Bounces off the gate and burns out.
                    double back = Math.Sin(Math.Min(1, p.Hit * 1.6) * Math.PI / 2) * 0.07;
                    var at = At(GateAt - 0.012 - back, p.Source, n);
                    dc.DrawEllipse(White(1 - p.Hit), null, at, 3 + p.Hit * 2.5, 3 + p.Hit * 2.5);
                    continue;
                }
                double fade = Math.Min(1, Math.Min(p.U / 0.06, (1 - p.U) / 0.06));
                for (int tail = 5; tail >= 0; tail--)
                {
                    double u = p.U - tail * 0.011;
                    if (u < 0) continue;
                    double r = 3 - tail * 0.35;
                    dc.DrawEllipse(White(fade * (1 - tail / 6.0) * (tail == 0 ? 1 : 0.55)), null, At(u, p.Source, n), r, r);
                }
            }

            // The gate: two halves that part when a trusted VPN is up.
            double gap = 13 * Math.Max(0, open), half = 27;
            if (pulse > 0)
            {
                double r = 14 + 46 * (1 - pulse);
                dc.DrawEllipse(null, Line(pulse * 0.6, 2), new Point(gx, MidY), r, r);
            }
            dc.DrawRoundedRectangle(White(presence), null, new Rect(gx - 3.5, MidY - gap - half, 7, half), 3, 3);
            dc.DrawRoundedRectangle(White(presence), null, new Rect(gx - 3.5, MidY + gap, 7, half), 3, 3);
            Text(dc, "VPN", gx, MidY + 46, 12, "Segoe UI", 0.35 + 0.65 * presence);

            double reach = 0.45 + 0.55 * way;
            Text(dc, "\uE774", w - 20, MidY - 14, 27, "Segoe MDL2 Assets", reach);
            Text(dc, "Internet", w - 22, MidY + 18, 12, "Segoe UI", reach);

            for (int i = 0; i < n; i++)
            {
                var box = new Rect(0, SourceY(i, n) - Tile / 2, Tile, Tile);
                dc.DrawRoundedRectangle(White(i < icons.Count ? 0.96 : 0.22), null, box, 8, 8);
                if (i >= icons.Count) Text(dc, "+" + more, Tile / 2, box.Y + 6, 12, "Segoe UI", 1);
                else if (icons[i] != null) dc.DrawImage(icons[i], new Rect(box.X + 4, box.Y + 4, Tile - 8, Tile - 8));
            }
        }

        static void Text(DrawingContext dc, string s, double centerX, double y, double size, string font, double alpha)
        {
            var face = new Typeface(new FontFamily(font), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
#pragma warning disable 618 // the per-monitor overload needs a visual; this process is system-DPI aware
            var t = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, White(alpha));
#pragma warning restore 618
            dc.DrawText(t, new Point(centerX - t.Width / 2, y));
        }

        /// <summary>Icon for "Claude in every browser": a small browser window.</summary>
        public static ImageSource BrowserIcon()
        {
            var g = new DrawingGroup();
            using (var dc = g.Open())
            {
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x0E, 0x6A, 0x54)), null, new Rect(0, 0, 32, 32), 7, 7);
                dc.DrawRoundedRectangle(null, Line(1, 2), new Rect(6, 8, 20, 16), 2.5, 2.5);
                dc.DrawLine(Line(1, 2), new Point(6, 13), new Point(26, 13));
            }
            var image = new DrawingImage(g);
            image.Freeze();
            return image;
        }
    }
}
