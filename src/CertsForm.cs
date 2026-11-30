using System;
using System.Collections.Generic;
using System.Drawing;
using System.Security.Cryptography.X509Certificates;
using System.Windows.Forms;

namespace Dove
{
    /// <summary>Settings > Client certificates: one certificate per host (and optional port) for mutual TLS.</summary>
    public class CertsForm : Form
    {
        readonly List<ClientCert> certs;
        readonly ListView list;
        readonly TextBox host, port, pfx, crt, key, thumb, pass;
        readonly CheckBox enabled;
        readonly Label info;
        readonly RadioButton srcPfx, srcPem, srcStore;
        readonly Panel pfxPanel, pemPanel, storePanel;
        ClientCert editing;
        bool loading;

        public CertsForm(List<ClientCert> certs)
        {
            this.certs = certs;
            Text = L.T("Client certificates") + " · AFCMaster Dove";
            Font = Theme.UiFont;
            BackColor = Theme.Card;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(L.S(860), L.S(600));
            MinimumSize = new Size(L.S(700), L.S(520));
            ShowInTaskbar = false;
            MinimizeBox = false;
            Icon = Art.AppIcon();

            var note = new Label
            {
                Dock = DockStyle.Top, Height = L.S(48), ForeColor = Theme.Muted, Padding = new Padding(L.S(16), L.S(10), L.S(16), 0),
                Text = L.T("Dove sends the certificate only to the host (and port) you set here, like Postman's Settings > Certificates. Passphrases are encrypted with Windows (DPAPI) for your user on this machine.")
            };

            list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, BorderStyle = BorderStyle.None, MultiSelect = false, HeaderStyle = ColumnHeaderStyle.Nonclickable };
            list.Columns.Add(L.T("Host"), L.S(200));
            list.Columns.Add(L.T("Port"), L.S(60));
            list.Columns.Add(L.T("Certificate"), L.S(300));
            list.SelectedIndexChanged += (s, e) => Edit(list.SelectedItems.Count > 0 ? (ClientCert)list.SelectedItems[0].Tag : null);
            var listButtons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = L.S(46), Padding = new Padding(0, L.S(6), 0, 0), BackColor = Theme.Card };
            var add = new PillButton { Text = L.T("Add"), Width = L.S(100), Height = L.S(32) };
            add.Click += (s, e) => { var c = new ClientCert { Host = "api.example.com" }; certs.Add(c); Fill(c); host.Focus(); host.SelectAll(); };
            var remove = new PillButton { Primary = false, Text = L.T("Remove"), Width = L.S(100), Height = L.S(32), Font = Theme.UiFont };
            remove.Click += (s, e) => { if (editing != null) { certs.Remove(editing); Fill(null); } };
            listButtons.Controls.Add(add);
            listButtons.Controls.Add(remove);
            var left = new Panel { Dock = DockStyle.Left, Width = L.S(330), Padding = new Padding(L.S(16), L.S(6), L.S(8), L.S(8)), BackColor = Theme.Card };
            left.Controls.Add(list);
            left.Controls.Add(listButtons);

            // ---- editor
            var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(L.S(12), L.S(6), L.S(16), L.S(8)), BackColor = Theme.Card, AutoScroll = true };
            var flow = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, BackColor = Theme.Card };
            host = Box(); port = Box(); pfx = Box(); crt = Box(); key = Box(); thumb = Box();
            pass = Box(); pass.UseSystemPasswordChar = true;
            enabled = new CheckBox { Text = L.T("Use this certificate"), AutoSize = true, Checked = true, BackColor = Theme.Card };
            srcPfx = new RadioButton { Text = L.T("PFX / P12 file"), AutoSize = true, BackColor = Theme.Card };
            srcPem = new RadioButton { Text = L.T("PEM certificate + key"), AutoSize = true, BackColor = Theme.Card };
            srcStore = new RadioButton { Text = L.T("Windows certificate store"), AutoSize = true, BackColor = Theme.Card };
            var sources = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top, BackColor = Theme.Card };
            sources.Controls.AddRange(new Control[] { srcPfx, srcPem, srcStore });
            pfxPanel = Group(Row(L.T("PFX / P12 file"), pfx, Browse(pfx, "PFX/P12|*.pfx;*.p12|*.*|*.*")));
            pemPanel = Group(Row(L.T("Certificate (CRT/PEM)"), crt, Browse(crt, "Certificate|*.crt;*.pem;*.cer|*.*|*.*")), Row(L.T("Private key (KEY/PEM, RSA)"), key, Browse(key, "Key|*.key;*.pem|*.*|*.*")));
            var pick = new PillButton { Primary = false, Text = L.T("Pick..."), Width = L.S(90), Height = L.S(30), Font = Theme.UiFont };
            pick.Click += (s, e) => PickFromStore();
            storePanel = Group(Row(L.T("Thumbprint"), thumb, pick));
            info = new Label { AutoSize = true, ForeColor = Theme.Muted, MaximumSize = new Size(L.S(460), 0), BackColor = Theme.Card, Padding = new Padding(0, L.S(8), 0, 0) };
            var test = new PillButton { Primary = false, Text = L.T("Check certificate"), Width = L.S(160), Height = L.S(32), Font = Theme.UiFont };
            test.Click += (s, e) => Check();

            foreach (Control c in new Control[]
            {
                Row(L.T("Host (e.g. api.example.com or *.example.com)"), host, null), Row(L.T("Port (blank for any)"), port, null),
                Caption(L.T("Certificate source")), sources, pfxPanel, pemPanel, storePanel,
                Row(L.T("Passphrase (PFX, optional)"), pass, null), enabled, test, info
            }) flow.Controls.Add(c);
            right.Controls.Add(flow);

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = L.S(56), Padding = new Padding(L.S(16), L.S(10), L.S(16), L.S(10)), BackColor = Theme.Side };
            var close = new PillButton { Text = L.T("Done"), Dock = DockStyle.Right, Width = L.S(110) };
            close.Click += (s, e) => Close();
            bottom.Controls.Add(close);

            Controls.Add(right);
            Controls.Add(left);
            Controls.Add(note);
            Controls.Add(bottom);

            foreach (var tb in new[] { host, port, pfx, crt, key, thumb }) tb.TextChanged += (s, e) => Save();
            pass.TextChanged += (s, e) => { if (!loading && editing != null) { editing.Passphrase = pass.Text; ClientCerts.ClearCache(); } };
            enabled.CheckedChanged += (s, e) => Save();
            foreach (var rb in new[] { srcPfx, srcPem, srcStore }) rb.CheckedChanged += (s, e) => { ShowSource(); Save(); };
            FormClosing += (s, e) => { certs.RemoveAll(c => string.IsNullOrEmpty(c.Host) && string.IsNullOrEmpty(c.Source.Trim(' ', '+'))); ClientCerts.ClearCache(); };
            Fill(certs.Count > 0 ? certs[0] : null);
        }

        static TextBox Box() { return new TextBox { Width = L.S(360), BorderStyle = BorderStyle.FixedSingle }; }

        static Label Caption(string t) { return new Label { Text = t, AutoSize = true, ForeColor = Theme.Muted, Padding = new Padding(0, L.S(10), 0, L.S(2)), BackColor = Theme.Card }; }

        static Control Row(string label, TextBox box, Control extra)
        {
            var p = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, BackColor = Theme.Card, Margin = new Padding(0, L.S(4), 0, 0) };
            p.Controls.Add(Caption(label));
            var line = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Card, Margin = new Padding(0) };
            line.Controls.Add(box);
            if (extra != null) line.Controls.Add(extra);
            p.Controls.Add(line);
            return p;
        }

        static Panel Group(params Control[] rows)
        {
            var p = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, BackColor = Theme.Card };
            foreach (var r in rows) p.Controls.Add(r);
            return p;
        }

        Control Browse(TextBox target, string filter)
        {
            var b = new PillButton { Primary = false, Text = "...", Width = L.S(44), Height = L.S(28), Font = Theme.UiFont };
            b.Click += (s, e) =>
            {
                using (var d = new OpenFileDialog { Filter = filter }) if (d.ShowDialog(this) == DialogResult.OK) target.Text = d.FileName;
            };
            return b;
        }

        void Fill(ClientCert select)
        {
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var c in certs)
            {
                var it = new ListViewItem(new[] { c.Host, c.Port == 0 ? "*" : c.Port.ToString(), c.Source }) { Tag = c, ForeColor = c.Enabled ? Theme.Text : Theme.Muted };
                list.Items.Add(it);
                if (c == select) it.Selected = true;
            }
            list.EndUpdate();
            if (select == null) Edit(null);
        }

        void Edit(ClientCert c)
        {
            editing = c;
            loading = true;
            foreach (Control x in new Control[] { host, port, pfx, crt, key, thumb, pass, enabled, srcPfx, srcPem, srcStore }) x.Enabled = c != null;
            host.Text = c == null ? "" : c.Host;
            port.Text = c == null || c.Port == 0 ? "" : c.Port.ToString();
            pfx.Text = c == null ? "" : c.Pfx ?? "";
            crt.Text = c == null ? "" : c.Crt ?? "";
            key.Text = c == null ? "" : c.Key ?? "";
            thumb.Text = c == null ? "" : c.Thumbprint ?? "";
            pass.Text = c == null ? "" : (c.Passphrase ?? "");
            enabled.Checked = c == null || c.Enabled;
            if (c != null)
            {
                if (!string.IsNullOrEmpty(c.Thumbprint)) srcStore.Checked = true;
                else if (!string.IsNullOrEmpty(c.Crt)) srcPem.Checked = true;
                else srcPfx.Checked = true;
            }
            info.Text = c != null && c.PassphraseLost ? L.T("The saved passphrase cannot be read on this machine or user. Type it again.") : "";
            ShowSource();
            loading = false;
        }

        void ShowSource()
        {
            pfxPanel.Visible = srcPfx.Checked;
            pemPanel.Visible = srcPem.Checked;
            storePanel.Visible = srcStore.Checked;
        }

        void Save()
        {
            if (loading || editing == null) return;
            editing.Host = host.Text.Trim();
            int p;
            editing.Port = int.TryParse(port.Text.Trim(), out p) ? p : 0;
            editing.Pfx = srcPfx.Checked ? Empty(pfx.Text) : null;
            editing.Crt = srcPem.Checked ? Empty(crt.Text) : null;
            editing.Key = srcPem.Checked ? Empty(key.Text) : null;
            editing.Thumbprint = srcStore.Checked ? Empty(thumb.Text) : null;
            editing.Enabled = enabled.Checked;
            ClientCerts.ClearCache();
            if (list.SelectedItems.Count > 0)
            {
                var it = list.SelectedItems[0];
                it.SubItems[0].Text = editing.Host;
                it.SubItems[1].Text = editing.Port == 0 ? "*" : editing.Port.ToString();
                it.SubItems[2].Text = editing.Source;
                it.ForeColor = editing.Enabled ? Theme.Text : Theme.Muted;
            }
        }

        static string Empty(string s) { s = (s ?? "").Trim(); return s.Length == 0 ? null : s; }

        void Check()
        {
            if (editing == null) return;
            try
            {
                var c = editing.Load();
                info.ForeColor = c.HasPrivateKey && c.NotAfter > DateTime.Now ? Theme.Ok : Theme.Warn;
                info.Text = c.Subject + "\r\n" + L.T("Issuer: ") + c.Issuer + "\r\n" + L.T("Valid until: ") + c.NotAfter.ToString("yyyy-MM-dd") +
                            "\r\n" + (c.HasPrivateKey ? L.T("Private key: found") : L.T("Private key: MISSING (the server will reject it)"));
            }
            catch (Exception ex)
            {
                info.ForeColor = Theme.Bad;
                info.Text = ex.Message;
            }
        }

        void PickFromStore()
        {
            var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
            try
            {
                store.Open(OpenFlags.ReadOnly);
                var withKey = new X509Certificate2Collection();
                foreach (var c in store.Certificates) if (c.HasPrivateKey) withKey.Add(c);
                if (withKey.Count == 0) { info.ForeColor = Theme.Warn; info.Text = L.T("No certificate with a private key in your personal Windows store."); return; }
                var sel = X509Certificate2UI.SelectFromCollection(withKey, L.T("Client certificate"), L.T("Pick the certificate Dove sends to this host."), X509SelectionFlag.SingleSelection, Handle);
                if (sel.Count > 0) thumb.Text = sel[0].Thumbprint;
            }
            catch (Exception ex) { info.ForeColor = Theme.Bad; info.Text = ex.Message; }
            finally { store.Close(); }
        }
    }
}
