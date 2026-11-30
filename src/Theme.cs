using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;
using System.Windows.Forms;

namespace Dove
{
    /// <summary>Web-like look: flat colors, rounded corners, underlined tabs. All GDI+, no extra DLL.</summary>
    public static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(240, 242, 246);
        public static readonly Color Card = Color.White;
        public static readonly Color Side = Color.FromArgb(248, 249, 251);
        public static readonly Color Border = Color.FromArgb(223, 227, 234);
        public static readonly Color Text = Color.FromArgb(31, 41, 55);
        public static readonly Color Muted = Color.FromArgb(107, 114, 128);
        public static readonly Color Accent = Color.FromArgb(59, 130, 246);
        public static readonly Color AccentDark = Color.FromArgb(37, 99, 235);
        public static readonly Color AccentSoft = Color.FromArgb(232, 240, 254);
        public static readonly Color Hover = Color.FromArgb(241, 244, 249);
        public static readonly Color Ok = Color.FromArgb(22, 163, 74);
        public static readonly Color Warn = Color.FromArgb(217, 119, 6);
        public static readonly Color Bad = Color.FromArgb(220, 38, 38);

        public static Font UiFont = new Font("Segoe UI", 9.75f);
        public static Font UiBold = new Font("Segoe UI Semibold", 9.75f);
        public static Font Small = new Font("Segoe UI", 8.5f);
        public static Font SmallBold = new Font("Segoe UI", 8f, FontStyle.Bold);
        public static Font Mono = new Font("Consolas", 10f);

        public static Color MethodColor(string m)
        {
            switch (m)
            {
                case "GET": return Color.FromArgb(22, 163, 74);
                case "POST": return Color.FromArgb(217, 119, 6);
                case "PUT": return Color.FromArgb(37, 99, 235);
                case "PATCH": return Color.FromArgb(147, 51, 234);
                case "DELETE": return Color.FromArgb(220, 38, 38);
                default: return Color.FromArgb(75, 85, 99);
            }
        }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 1) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void FillRound(Graphics g, Color c, RectangleF r, float radius)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Round(r, radius)) using (var b = new SolidBrush(c)) g.FillPath(b, p);
        }

        public static void DrawRound(Graphics g, Color c, RectangleF r, float radius)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Round(r, radius)) using (var pen = new Pen(c)) g.DrawPath(pen, p);
        }

        public static Color Mix(Color a, Color b, float t)
        {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        public static void StyleGrid(DataGridView g)
        {
            g.BackgroundColor = Card;
            g.BorderStyle = BorderStyle.None;
            g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            g.GridColor = Color.FromArgb(236, 239, 243);
            g.EnableHeadersVisualStyles = false;
            g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            g.ColumnHeadersDefaultCellStyle.BackColor = Side;
            g.ColumnHeadersDefaultCellStyle.ForeColor = Muted;
            g.ColumnHeadersDefaultCellStyle.Font = Small;
            g.ColumnHeadersDefaultCellStyle.SelectionBackColor = Side;
            g.ColumnHeadersDefaultCellStyle.Padding = new Padding(L.S(4), 0, 0, 0);
            g.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            g.ColumnHeadersHeight = L.S(30);
            g.RowHeadersVisible = false;
            g.RowTemplate.Height = L.S(30);
            g.DefaultCellStyle.Font = UiFont;
            g.DefaultCellStyle.ForeColor = Text;
            g.DefaultCellStyle.SelectionBackColor = AccentSoft;
            g.DefaultCellStyle.SelectionForeColor = Text;
            g.DefaultCellStyle.Padding = new Padding(L.S(4), 0, L.S(4), 0);
        }

        // ---------- colored JSON (RTF) ----------

        static readonly string RtfHead = @"{\rtf1\ansi\deff0{\fonttbl{\f0 Consolas;}}{\colortbl;\red31\green41\blue55;\red180\green83\blue9;\red22\green120\blue74;\red37\green99\blue235;\red147\green51\blue234;\red107\green114\blue128;}\f0\fs20 ";

        /// <summary>Builds RTF with keys, strings, numbers and literals in different colors.</summary>
        public static string JsonRtf(string json)
        {
            var sb = new StringBuilder(json.Length * 2);
            sb.Append(RtfHead);
            int i = 0;
            while (i < json.Length)
            {
                char c = json[i];
                if (c == '"')
                {
                    int j = i + 1;
                    while (j < json.Length && json[j] != '"') { if (json[j] == '\\') j++; j++; }
                    j = Math.Min(j, json.Length - 1);
                    int k = j + 1;
                    while (k < json.Length && (json[k] == ' ' || json[k] == '\t')) k++;
                    bool isKey = k < json.Length && json[k] == ':';
                    sb.Append(isKey ? @"\cf4 " : @"\cf3 ");
                    Esc(sb, json.Substring(i, j - i + 1));
                    i = j + 1;
                    continue;
                }
                if (c == '-' || char.IsDigit(c))
                {
                    int j = i;
                    while (j < json.Length && "0123456789+-.eE".IndexOf(json[j]) >= 0) j++;
                    sb.Append(@"\cf2 ");
                    Esc(sb, json.Substring(i, j - i));
                    i = j;
                    continue;
                }
                if (char.IsLetter(c))
                {
                    int j = i;
                    while (j < json.Length && char.IsLetter(json[j])) j++;
                    sb.Append(@"\cf5 ");
                    Esc(sb, json.Substring(i, j - i));
                    i = j;
                    continue;
                }
                sb.Append(@"\cf6 ");
                Esc(sb, c.ToString());
                i++;
            }
            sb.Append('}');
            return sb.ToString();
        }

        static void Esc(StringBuilder sb, string s)
        {
            foreach (char c in s)
            {
                if (c == '\\' || c == '{' || c == '}') sb.Append('\\').Append(c);
                else if (c == '\n') sb.Append(@"\par" + "\n");
                else if (c == '\r') { }
                else if (c > 127) sb.Append(@"\u").Append((int)(short)c).Append('?');
                else sb.Append(c);
            }
        }
    }

    /// <summary>Flat, light menu.</summary>
    public class FlatRenderer : ToolStripProfessionalRenderer
    {
        public FlatRenderer() : base(new FlatColors()) { RoundedEdges = false; }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            if (e.ToolStrip is ToolStripDropDown) { base.OnRenderToolStripBorder(e); return; }
            using (var p = new Pen(Theme.Border)) e.Graphics.DrawLine(p, 0, e.AffectedBounds.Bottom - 1, e.AffectedBounds.Right, e.AffectedBounds.Bottom - 1);
        }

        class FlatColors : ProfessionalColorTable
        {
            public override Color MenuStripGradientBegin { get { return Theme.Card; } }
            public override Color MenuStripGradientEnd { get { return Theme.Card; } }
            public override Color ToolStripDropDownBackground { get { return Theme.Card; } }
            public override Color ImageMarginGradientBegin { get { return Theme.Card; } }
            public override Color ImageMarginGradientMiddle { get { return Theme.Card; } }
            public override Color ImageMarginGradientEnd { get { return Theme.Card; } }
            public override Color MenuItemSelected { get { return Theme.Hover; } }
            public override Color MenuItemSelectedGradientBegin { get { return Theme.Hover; } }
            public override Color MenuItemSelectedGradientEnd { get { return Theme.Hover; } }
            public override Color MenuItemPressedGradientBegin { get { return Theme.AccentSoft; } }
            public override Color MenuItemPressedGradientEnd { get { return Theme.AccentSoft; } }
            public override Color MenuItemBorder { get { return Theme.Border; } }
            public override Color MenuBorder { get { return Theme.Border; } }
            public override Color SeparatorDark { get { return Theme.Border; } }
            public override Color SeparatorLight { get { return Theme.Card; } }
            public override Color CheckBackground { get { return Theme.AccentSoft; } }
            public override Color CheckSelectedBackground { get { return Theme.AccentSoft; } }
            public override Color ButtonSelectedBorder { get { return Theme.Border; } }
        }
    }

    /// <summary>Rounded button (blue primary or outlined secondary).</summary>
    public class PillButton : Button
    {
        public bool Primary = true;
        bool hover, down;

        public PillButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            Font = Theme.UiBold;
        }

        public Color Fill = Theme.Accent;

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Card);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            float rad = L.S(7);
            if (Primary)
            {
                Color c = !Enabled ? Theme.Mix(Fill, Color.White, 0.5f) : down ? Theme.Mix(Fill, Color.Black, 0.2f) : hover ? Theme.Mix(Fill, Color.Black, 0.1f) : Fill;
                Theme.FillRound(g, c, r, rad);
                TextRenderer.DrawText(g, Text, Font, Rectangle.Round(r), Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }
            else
            {
                Theme.FillRound(g, hover ? Theme.Hover : Theme.Card, r, rad);
                Theme.DrawRound(g, Theme.Border, r, rad);
                TextRenderer.DrawText(g, Text, Font, Rectangle.Round(r), Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }
        }
    }

    /// <summary>
    /// TabControl without the native frame: pages fill the whole area and a separately drawn strip shows the tabs
    /// (text plus an underline on the active one), like a website.
    /// </summary>
    public class WebTabs : Panel
    {
        public readonly TabControl Tabs;
        readonly Strip strip;

        public WebTabs()
        {
            Dock = DockStyle.Fill;
            BackColor = Theme.Card;
            Tabs = new Headless { Dock = DockStyle.Fill };
            strip = new Strip(this) { Dock = DockStyle.Top, Height = L.S(38) };
            Controls.Add(Tabs);
            Controls.Add(strip);
            Tabs.SelectedIndexChanged += (s, e) => strip.Invalidate();
            Tabs.ControlAdded += (s, e) => { e.Control.BackColor = Theme.Card; e.Control.TextChanged += (a, b) => strip.Invalidate(); strip.Invalidate(); };
            Tabs.ControlRemoved += (s, e) => strip.Invalidate();
        }

        class Headless : TabControl
        {
            protected override void WndProc(ref Message m)
            {
                // TCM_ADJUSTRECT: return the whole area, no native header or border
                if (m.Msg == 0x1328 && !DesignMode) { m.Result = (IntPtr)1; return; }
                base.WndProc(ref m);
            }
        }

        class Strip : Control
        {
            readonly WebTabs owner;
            int hot = -1;
            readonly List<Rectangle> rects = new List<Rectangle>();

            public Strip(WebTabs o)
            {
                owner = o;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                BackColor = Theme.Card;
                Font = Theme.UiFont;
                Cursor = Cursors.Hand;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(BackColor);
                rects.Clear();
                int x = L.S(10);
                var tabs = owner.Tabs;
                for (int i = 0; i < tabs.TabPages.Count; i++)
                {
                    var page = tabs.TabPages[i];
                    bool sel = i == tabs.SelectedIndex;
                    var f = sel ? Theme.UiBold : Theme.UiFont;
                    int w = TextRenderer.MeasureText(g, page.Text, f).Width + L.S(16);
                    var r = new Rectangle(x, 0, w, Height);
                    rects.Add(r);
                    if (i == hot && !sel) Theme.FillRound(g, Theme.Hover, new RectangleF(r.X + 2, L.S(5), r.Width - 4, Height - L.S(10)), L.S(5));
                    TextRenderer.DrawText(g, page.Text, f, r, sel ? Theme.Text : Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                    if (sel) using (var b = new SolidBrush(Theme.Accent)) g.FillRectangle(b, r.X + L.S(6), Height - L.S(3), r.Width - L.S(12), L.S(3));
                    x += w + L.S(2);
                }
                using (var p = new Pen(Theme.Border)) g.DrawLine(p, 0, Height - 1, Width, Height - 1);
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                int h = rects.FindIndex(r => r.Contains(e.Location));
                if (h != hot) { hot = h; Invalidate(); }
            }

            protected override void OnMouseLeave(EventArgs e) { hot = -1; Invalidate(); }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                int i = rects.FindIndex(r => r.Contains(e.Location));
                if (i >= 0 && i < owner.Tabs.TabPages.Count) owner.Tabs.SelectedIndex = i;
            }
        }
    }

    /// <summary>Row of "pills": status, time, size, tests.</summary>
    public class Pills : Control
    {
        readonly List<KeyValuePair<string, Color>> items = new List<KeyValuePair<string, Color>>();

        public Pills()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Card;
        }

        public void Set(params KeyValuePair<string, Color>[] list)
        {
            items.Clear();
            items.AddRange(list);
            Invalidate();
        }

        public static KeyValuePair<string, Color> P(string text, Color c) { return new KeyValuePair<string, Color>(text, c); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            int x = L.S(10);
            int h = L.S(24), y = (Height - h) / 2;
            foreach (var it in items)
            {
                if (it.Value == Color.Empty)
                {
                    TextRenderer.DrawText(g, it.Key, Theme.UiFont, new Rectangle(x, y, Width - x, h), Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                    x += TextRenderer.MeasureText(g, it.Key, Theme.UiFont).Width + L.S(8);
                    continue;
                }
                int w = TextRenderer.MeasureText(g, it.Key, Theme.UiBold).Width + L.S(16);
                Theme.FillRound(g, Theme.Mix(it.Value, Color.White, 0.86f), new RectangleF(x, y, w, h), h / 2f);
                TextRenderer.DrawText(g, it.Key, Theme.UiBold, new Rectangle(x, y, w, h), it.Value, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                x += w + L.S(6);
            }
        }
    }

    /// <summary>White panel with a rounded border (card).</summary>
    public class Card : Panel
    {
        public int Radius = 8;
        public Color BorderColor = Theme.Border;

        public Card()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Card;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Theme.FillRound(g, BackColor, r, L.S(Radius));
            Theme.DrawRound(g, BorderColor, r, L.S(Radius));
        }

        protected override void OnPaint(PaintEventArgs e) { }
    }

    /// <summary>Colored HTTP method; click opens the list (or type a custom method).</summary>
    public class MethodPicker : Control
    {
        static readonly string[] Methods = { "GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS" };
        bool hover;

        public MethodPicker()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            BackColor = Theme.Side;
            TabStop = true;
        }

        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            if (hover) Theme.FillRound(g, Theme.Hover, new RectangleF(1, 1, Width - 2, Height - 2), L.S(5));
            var r = new Rectangle(L.S(8), 0, Width - L.S(26), Height);
            TextRenderer.DrawText(g, Text, Font, r, Theme.MethodColor(Text), TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float cx = Width - L.S(14), cy = Height / 2f, a = L.S(4);
            using (var pen = new Pen(Theme.Muted, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLines(pen, new[] { new PointF(cx - a, cy - a / 2), new PointF(cx, cy + a / 2), new PointF(cx + a, cy - a / 2) });
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            var menu = new ContextMenuStrip { Renderer = new FlatRenderer(), Font = Font };
            foreach (string m in Methods)
            {
                string mm = m;
                var it = new ToolStripMenuItem(m) { ForeColor = Theme.MethodColor(m) };
                it.Click += (s, a) => Text = mm;
                menu.Items.Add(it);
            }
            menu.Items.Add(new ToolStripSeparator());
            var other = new ToolStripMenuItem(L.T("Other...")) { ForeColor = Theme.Muted };
            other.Click += (s, a) =>
            {
                string v = MainForm.Prompt(L.T("HTTP method"), Text);
                if (!string.IsNullOrEmpty(v)) Text = v.ToUpperInvariant();
            };
            menu.Items.Add(other);
            menu.Show(this, new Point(0, Height));
        }
    }
}
