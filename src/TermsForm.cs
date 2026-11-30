using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace Dove
{
    /// <summary>Shows TERMS.md (embedded in the exe at build time) as readable text.</summary>
    public class TermsForm : Form
    {
        public static void Open(IWin32Window owner)
        {
            using (var f = new TermsForm()) f.ShowDialog(owner);
        }

        public static string Markdown()
        {
            try
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("TERMS.md"))
                    if (s != null) using (var r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd();
            }
            catch { }
            return "Terms of use: https://github.com/afcmaster/DoveProject/blob/main/TERMS.md";
        }

        /// <summary>Very small Markdown-to-RTF: headings, bold, bullets and links (link text only).</summary>
        static string ToRtf(string md)
        {
            var sb = new StringBuilder(@"{\rtf1\ansi\deff0{\fonttbl{\f0 Segoe UI;}}{\colortbl;\red31\green41\blue55;\red37\green99\blue235;}\f0\fs20\cf1 ");
            foreach (string raw in md.Replace("\r\n", "\n").Split('\n'))
            {
                string line = Regex.Replace(raw, @"\[([^\]]+)\]\([^)]+\)", "$1").Replace("`", "");
                if (line.StartsWith("# ")) { sb.Append(@"{\fs32\b\cf2 "); Esc(sb, line.Substring(2)); sb.Append(@"}\par "); continue; }
                if (line.StartsWith("## ")) { sb.Append(@"{\fs24\b "); Esc(sb, line.Substring(3)); sb.Append(@"}\par "); continue; }
                if (line.StartsWith("- ")) { sb.Append(@"\li300 \bullet  "); Inline(sb, line.Substring(2)); sb.Append(@"\par\li0 "); continue; }
                if (line.Trim().Length == 0) { sb.Append(@"\par "); continue; }
                Inline(sb, line);
                sb.Append(@"\par ");
            }
            sb.Append('}');
            return sb.ToString();
        }

        static void Inline(StringBuilder sb, string s)
        {
            string[] parts = s.Split(new[] { "**" }, StringSplitOptions.None);
            for (int i = 0; i < parts.Length; i++)
            {
                if (i % 2 == 1) sb.Append(@"{\b ");
                Esc(sb, parts[i]);
                if (i % 2 == 1) sb.Append('}');
            }
        }

        static void Esc(StringBuilder sb, string s)
        {
            foreach (char c in s)
            {
                if (c == '\\' || c == '{' || c == '}') sb.Append('\\').Append(c);
                else if (c > 127) sb.Append(@"\u").Append((int)(short)c).Append('?');
                else sb.Append(c);
            }
        }

        TermsForm()
        {
            Text = L.T("Terms of use") + " · AFCMaster Dove";
            Font = Theme.UiFont;
            BackColor = Theme.Card;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(L.S(760), L.S(640));
            MinimumSize = new Size(L.S(480), L.S(360));
            ShowInTaskbar = false;
            MinimizeBox = false;
            Icon = Art.AppIcon();

            var box = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Theme.Card, DetectUrls = false, Font = Theme.UiFont };
            // Set the text after the form is built: applying a Font later would wipe the RTF formatting.
            Load += (s, e) => { try { box.Rtf = ToRtf(Markdown()); } catch { box.Text = Markdown(); } box.Select(0, 0); };
            var host = new Panel { Dock = DockStyle.Fill, Padding = new Padding(L.S(20), L.S(16), L.S(12), L.S(8)), BackColor = Theme.Card };
            host.Controls.Add(box);
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = L.S(56), Padding = new Padding(L.S(20), L.S(10), L.S(20), L.S(10)), BackColor = Theme.Side };
            var close = new PillButton { Text = L.T("Close"), Dock = DockStyle.Right, Width = L.S(110) };
            close.Click += (s, e) => Close();
            bottom.Controls.Add(close);
            Controls.Add(host);
            Controls.Add(bottom);
            AcceptButton = close;
            CancelButton = close;
        }
    }
}
