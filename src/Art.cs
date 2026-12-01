using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace Dove
{
    /// <summary>
    /// Mascot and icons drawn in code from SVG-style paths (M, L, C, Q, Z).
    /// The same drawing is in docs/dove.svg. No image file ships inside the exe.
    /// </summary>
    public static class Art
    {
        // Peace dove flying left, wing raised, olive branch in its beak. Box 0..100.
        public const string Body = "M20 46 C20 39 26 35 32 37 C37 38 41 42 46 46 C56 52 70 52 94 42 C88 50 84 54 88 60 C78 58 70 62 62 64 C46 70 30 64 25 55 C23 51 20 50 20 46 Z";
        public const string Wing = "M40 48 C36 34 42 20 56 10 C56 18 60 22 66 22 C64 28 68 32 76 32 C72 40 64 48 54 52 C48 54 42 52 40 48 Z";
        public const string Beak = "M21 44 L12 47 L21 49 Z";
        public const string Stem = "M14 47 C11 54 9 61 6 70";
        public static readonly string[] Leaves =
        {
            "M12 52 Q3 48 0 54 Q7 58 12 52 Z",
            "M11 56 Q19 55 21 62 Q13 63 11 56 Z",
            "M8 62 Q0 59 -2 66 Q5 69 8 62 Z",
            "M7 66 Q14 66 15 73 Q8 74 7 66 Z",
        };
        public static readonly PointF Eye = new PointF(28, 42);

        public static readonly Color Olive = Color.FromArgb(110, 160, 60);
        public static readonly Color OliveDark = Color.FromArgb(80, 120, 40);
        public static readonly Color Beakc = Color.FromArgb(245, 180, 60);

        public static GraphicsPath Path(string d)
        {
            var gp = new GraphicsPath();
            var t = Tokens(d);
            int i = 0;
            PointF cur = PointF.Empty, start = PointF.Empty;
            char cmd = 'M';
            Func<PointF> P = () => { var p = new PointF(F(t[i]), F(t[i + 1])); i += 2; return p; };
            while (i < t.Count)
            {
                if (char.IsLetter(t[i][0])) cmd = t[i++][0];
                switch (cmd)
                {
                    case 'M': cur = start = P(); gp.StartFigure(); cmd = 'L'; break;
                    case 'L': { var p = P(); gp.AddLine(cur, p); cur = p; break; }
                    case 'C': { var a = P(); var b = P(); var c = P(); gp.AddBezier(cur, a, b, c); cur = c; break; }
                    case 'Q':
                        {
                            var q = P(); var e = P();
                            var c1 = new PointF(cur.X + 2f / 3f * (q.X - cur.X), cur.Y + 2f / 3f * (q.Y - cur.Y));
                            var c2 = new PointF(e.X + 2f / 3f * (q.X - e.X), e.Y + 2f / 3f * (q.Y - e.Y));
                            gp.AddBezier(cur, c1, c2, e);
                            cur = e;
                            break;
                        }
                    case 'Z': gp.CloseFigure(); cur = start; break;
                    default: i++; break;
                }
            }
            return gp;
        }

        static float F(string s) { return float.Parse(s, CultureInfo.InvariantCulture); }

        static List<string> Tokens(string d)
        {
            var list = new List<string>();
            int i = 0;
            while (i < d.Length)
            {
                char c = d[i];
                if (char.IsLetter(c)) { list.Add(c.ToString()); i++; continue; }
                if (c == '-' || c == '.' || char.IsDigit(c))
                {
                    int s = i++;
                    while (i < d.Length && (char.IsDigit(d[i]) || d[i] == '.')) i++;
                    list.Add(d.Substring(s, i - s));
                    continue;
                }
                i++;
            }
            return list;
        }

        /// <summary>Draws the dove inside the rectangle, keeping its proportions.</summary>
        public static void DrawDove(Graphics g, RectangleF r, Color dove, Color line)
        {
            var st = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = Math.Min(r.Width / 96f, r.Height / 74f);
            g.TranslateTransform(r.X + (r.Width - 96 * s) / 2f, r.Y + (r.Height - 74 * s) / 2f - 4 * s);
            g.ScaleTransform(s, s);
            using (var b = new SolidBrush(Olive))
            using (var pen = new Pen(OliveDark, 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                using (var p = Path(Stem)) g.DrawPath(pen, p);
                foreach (string l in Leaves) using (var p = Path(l)) g.FillPath(b, p);
            }
            using (var b = new SolidBrush(Beakc)) using (var p = Path(Beak)) g.FillPath(b, p);
            using (var b = new SolidBrush(dove))
            {
                using (var p = Path(Body)) g.FillPath(b, p);
                using (var p = Path(Wing)) g.FillPath(b, p);
            }
            if (line != Color.Empty)
                using (var pen = new Pen(line, 1.6f) { LineJoin = LineJoin.Round })
                {
                    using (var p = Path(Body)) g.DrawPath(pen, p);
                    using (var p = Path(Wing)) g.DrawPath(pen, p);
                }
            using (var b = new SolidBrush(Color.FromArgb(40, 50, 70))) g.FillEllipse(b, Eye.X - 1.8f, Eye.Y - 1.8f, 3.6f, 3.6f);
            g.Restore(st);
        }

        /// <summary>App icon: blue circle with the white dove.</summary>
        public static Bitmap Logo(int size)
        {
            var bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
                DrawLogo(g, new RectangleF(0, 0, size - 1, size - 1));
            return bmp;
        }

        /// <summary>The app icon drawn at any size: blue circle with the white dove (also the welcome screen).</summary>
        public static void DrawLogo(Graphics g, RectangleF r)
        {
            var st = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new LinearGradientBrush(new RectangleF(r.X, r.Y, r.Width + 1, r.Height + 1), Theme.Accent, Theme.AccentDark, 60f))
                g.FillEllipse(b, r);
            float m = r.Width * 0.14f;
            DrawDove(g, new RectangleF(r.X + m, r.Y + m * 1.15f, r.Width - 2 * m, r.Height - 2 * m), Color.White, Color.Empty);
            g.Restore(st);
        }

        /// <summary>Standalone mascot (transparent background) for the welcome screen.</summary>
        public static Bitmap Mascot(int w, int h)
        {
            var bmp = new Bitmap(w, h);
            using (var g = Graphics.FromImage(bmp))
                DrawDove(g, new RectangleF(0, 0, w, h), Color.White, Color.FromArgb(150, 165, 190));
            return bmp;
        }

        public static Icon AppIcon()
        {
            try { return Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { return Icon.FromHandle(Logo(32).GetHicon()); }
        }
    }
}
