using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Xml.Linq;

namespace Dove
{
    public class MainForm : Form
    {
        readonly Store store = new Store();
        readonly Dictionary<string, string> session = new Dictionary<string, string>();
        readonly SendOptions options = new SendOptions();

        TreeView tree;
        TextBox filterBox;
        ToolStripComboBox envCombo;
        ToolStripMenuItem miVerifySsl, miFollow;
        Panel urlPanel, emptyView;
        MethodPicker methodBox;
        TextBox urlBox;
        PillButton sendBtn;
        Label crumb;
        WebTabs reqTabsHost, respTabsHost;
        TabControl reqTabs;
        TabPage tpParams, tpAuth, tpHeaders, tpBody, tpScripts, tpVars, tpInfo;
        KvGrid paramsGrid, pathGrid, headersGrid, urlencGrid, formGrid, authGrid, colVarsGrid;
        ComboBox authType;
        Panel oauthBar;
        Label oauthStatus;
        PillButton oauthGet, oauthRefresh, oauthClear;
        Label authInfo;
        ComboBox bodyMode, rawLang;
        TextBox bodyText, gqlQuery, gqlVars, fileBox, preScript, testScript, nameBox, descBox;
        Panel bodyHost, pRaw, pUrlenc, pForm, pFile, pGql, pNone;
        Pills respStatus;
        TabControl respTabs;
        TabPage tpTests, tpExamples;
        ListView exList;
        bool exFilling; // true while the list is refilled, so selecting by code does not show an example
        ItemRef lastResultItem;
        ToolStripMenuItem miSaveExample;
        RichTextBox respBody;
        TextBox respHeaders, consoleBox;
        ListView testsList;
        SplitContainer mainSplit, rightSplit, paramsSplit;
        int savedTop; // request/response split kept while the welcome screen hides the response card

        ItemRef current;
        bool loading;
        HttpWebRequest activeReq;
        HttpResult lastResult;
        static readonly Font Mono = Theme.Mono;

        public MainForm(string[] args)
        {
            Text = "AFCMaster Dove";
            Font = Theme.UiFont;
            BackColor = Theme.Bg;
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(L.S(1240), L.S(800));
            MinimumSize = new Size(L.S(720), L.S(480));
            KeyPreview = true;
            AllowDrop = true;
            Icon = Art.AppIcon();

            store.Dir = Store.DefaultDir();
            store.Load();
            ReadConfig();
            BuildUi();
            options.AskScriptRequest = (method, url) =>
            {
                bool ok = false;
                Action ask = () =>
                {
                    ok = MessageBox.Show(this,
                        L.T("A script in this collection wants to send a request:") + "\r\n\r\n" + method + " " + Log.SafeUrl(url) + "\r\n\r\n" +
                        L.T("Allow scripts to send requests to this host until Dove closes? Allow only if you trust this collection: a script can send your variables (tokens, passwords) to this address."),
                        L.T("Script request"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
                };
                try { if (InvokeRequired) Invoke(ask); else ask(); } catch { ok = false; }
                return ok;
            };
            BuildTree(null);
            RefreshEnvCombo();
            ShowEmpty();

            DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragDrop += (s, e) => ImportFiles((string[])e.Data.GetData(DataFormats.FileDrop));
            Shown += (s, e) =>
            {
                ShowOfficialSourceNotice();
                if (store.LoadErrors.Count > 0) MessageBox.Show(this, string.Join("\n", store.LoadErrors.ToArray()), L.T("Files not loaded"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                var files = args.Where(File.Exists).ToArray();
                if (files.Length > 0) ImportFiles(files);
            };
            FormClosing += OnClosing;
            UpdateTitle();
        }

        // ================= UI =================

        static Label Caption(string text)
        {
            return new Label { Dock = DockStyle.Top, Height = L.S(26), Text = text, ForeColor = Theme.Muted, Font = Theme.Small, Padding = new Padding(L.S(2), L.S(8), 0, 0) };
        }

        void BuildUi()
        {
            SuspendLayout();
            mainSplit = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, SplitterWidth = L.S(4), BackColor = Theme.Border };
            mainSplit.Panel1.BackColor = Theme.Side;
            mainSplit.Panel2.BackColor = Theme.Bg;
            mainSplit.Panel2.Padding = new Padding(L.S(10), L.S(10), L.S(10), L.S(10));
            rightSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = L.S(10), BackColor = Theme.Bg };
            rightSplit.Panel1.BackColor = Theme.Bg;
            rightSplit.Panel2.BackColor = Theme.Bg;
            mainSplit.Panel2.Controls.Add(rightSplit);

            // ---- sidebar: search + import + tree
            tree = new TreeView
            {
                Dock = DockStyle.Fill, HideSelection = false, BorderStyle = BorderStyle.None, ShowLines = false, ShowPlusMinus = false, ShowRootLines = false,
                FullRowSelect = true, HotTracking = true, ItemHeight = L.S(30), LabelEdit = true, DrawMode = TreeViewDrawMode.OwnerDrawAll,
                BackColor = Theme.Side, Indent = L.S(14), Font = Theme.UiFont
            };
            tree.DrawNode += DrawNode;
            tree.AfterSelect += (s, e) => ShowItem(e.Node == null ? null : e.Node.Tag as ItemRef);
            tree.NodeMouseClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Right) tree.SelectedNode = e.Node;
                else if (e.Node.Nodes.Count > 0 && e.X < NodeIndent(e.Node) + L.S(22)) e.Node.Toggle();
            };
            tree.BeforeLabelEdit += (s, e) => { var r = e.Node.Tag as ItemRef; if (r == null) e.CancelEdit = true; else e.Node.Text = r.Name; };
            tree.AfterLabelEdit += OnRenamed;
            tree.ContextMenuStrip = BuildTreeMenu();

            var search = new Card { Dock = DockStyle.Fill, Padding = new Padding(L.S(10), L.S(7), L.S(8), L.S(4)) };
            filterBox = new TextBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = Theme.Card, Font = Theme.UiFont };
            SetCue(filterBox, "🔍  " + L.T("Search requests"));
            filterBox.TextChanged += (s, e) => BuildTree(current);
            search.Controls.Add(filterBox);
            var importBtn = new PillButton { Text = "+", Dock = DockStyle.Right, Width = L.S(34), Font = new Font("Segoe UI", 12f, FontStyle.Bold) };
            importBtn.Click += (s, e) => ImportDialog();
            new ToolTip().SetToolTip(importBtn, L.T("Import collection or environment (Ctrl+O)"));
            var leftTop = new Panel { Dock = DockStyle.Top, Height = L.S(50), Padding = new Padding(L.S(10), L.S(10), L.S(10), L.S(6)), BackColor = Theme.Side };
            leftTop.Controls.Add(search);
            leftTop.Controls.Add(new Panel { Dock = DockStyle.Right, Width = L.S(6), BackColor = Theme.Side });
            leftTop.Controls.Add(importBtn);
            var treeHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(L.S(6), 0, L.S(4), 0), BackColor = Theme.Side };
            treeHost.Controls.Add(tree);
            mainSplit.Panel1.Controls.Add(treeHost);
            mainSplit.Panel1.Controls.Add(leftTop);

            // ---- request card: breadcrumb + URL bar + tabs
            var reqCard = new Card { Dock = DockStyle.Fill, Padding = new Padding(L.S(12), L.S(8), L.S(12), L.S(8)) };
            crumb = new Label { Dock = DockStyle.Top, Height = L.S(26), ForeColor = Theme.Muted, Font = Theme.Small, AutoEllipsis = true, Padding = new Padding(L.S(2), L.S(4), 0, 0) };

            urlPanel = new Panel { Dock = DockStyle.Top, Height = L.S(44), BackColor = Theme.Card, Padding = new Padding(0, L.S(2), 0, L.S(4)) };
            var bar = new Card { Dock = DockStyle.Fill, Padding = new Padding(L.S(4), L.S(4), L.S(10), L.S(4)), BackColor = Theme.Side };
            methodBox = new MethodPicker { Dock = DockStyle.Left, Width = L.S(96) };
            methodBox.TextChanged += (s, e) => Edit(() => { Pm.Req(current.Item)["method"] = methodBox.Text.Trim().ToUpperInvariant(); RefreshNodeText(); });
            urlBox = new TextBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = Theme.Side, Font = new Font("Consolas", 10.5f) };
            var urlHolder = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Side, Padding = new Padding(L.S(8), L.S(7), 0, 0) };
            urlHolder.Controls.Add(urlBox);
            urlBox.TextChanged += (s, e) => Edit(() =>
            {
                var req = Pm.Req(current.Item);
                Pm.SetUrlRaw(req, urlBox.Text);
                BindParams();
            });
            var sep = new Panel { Dock = DockStyle.Left, Width = 1, BackColor = Theme.Border };
            bar.Controls.Add(urlHolder);
            bar.Controls.Add(sep);
            bar.Controls.Add(methodBox);
            sendBtn = new PillButton { Dock = DockStyle.Right, Width = L.S(104), Text = L.T("Send") };
            sendBtn.Click += (s, e) => SendOrCancel();
            urlPanel.Controls.Add(bar);
            urlPanel.Controls.Add(new Panel { Dock = DockStyle.Right, Width = L.S(8), BackColor = Theme.Card });
            urlPanel.Controls.Add(sendBtn);

            reqTabsHost = new WebTabs();
            reqTabs = reqTabsHost.Tabs;
            tpParams = new TabPage("Params");
            paramsGrid = new KvGrid(KvGrid.Flag.Disabled, false);
            paramsGrid.Changed += (s, e) => Edit(() =>
            {
                var req = Pm.Req(current.Item);
                Pm.RebuildRawFromQuery(req);
                urlBox.Text = Pm.UrlRaw(req);
            });
            pathGrid = new KvGrid(KvGrid.Flag.None, false) { FixedKeys = true };
            pathGrid.Changed += (s, e) => Edit(null);
            paramsSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, BackColor = Theme.Card, SplitterWidth = L.S(6) };
            paramsSplit.Panel1.Controls.Add(paramsGrid);
            paramsSplit.Panel2.Controls.Add(pathGrid);
            paramsSplit.Panel2.Controls.Add(Caption(L.T("PATH VARIABLES  (:name)")));
            tpParams.Controls.Add(paramsSplit);
            paramsSplit.Resize += (s, e) => FitPathGrid();

            tpAuth = new TabPage("Auth");
            authType = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = L.S(170), Location = new Point(L.S(2), L.S(8)), FlatStyle = FlatStyle.Flat, BackColor = Theme.Card };
            authType.Items.AddRange(Pm.AuthTypes.Cast<object>().ToArray());
            authType.SelectedIndexChanged += (s, e) => Edit(() =>
            {
                var holder = Pm.AuthHolder(current);
                Pm.SetAuthType(holder, (string)authType.SelectedItem);
                BindAuth();
            });
            authInfo = new Label { AutoSize = true, Location = new Point(L.S(186), L.S(12)), ForeColor = Theme.Muted };
            var authTop = new Panel { Dock = DockStyle.Top, Height = L.S(44) };
            authTop.Controls.Add(authType);
            authTop.Controls.Add(authInfo);
            authGrid = new KvGrid(KvGrid.Flag.None, false) { FixedKeys = false };
            authGrid.Changed += (s, e) => Edit(null);
            oauthBar = new Panel { Dock = DockStyle.Top, Height = L.S(46), Padding = new Padding(0, L.S(4), 0, L.S(6)), Visible = false };
            oauthGet = new PillButton { Text = L.T("Get new access token"), Dock = DockStyle.Left, Width = L.S(200) };
            oauthGet.Click += (s, e) => GetToken();
            oauthRefresh = new PillButton { Primary = false, Text = L.T("Refresh token"), Dock = DockStyle.Left, Width = L.S(140), Font = Theme.UiFont };
            oauthRefresh.Click += (s, e) => RefreshTokenNow();
            oauthClear = new PillButton { Primary = false, Text = L.T("Clear token"), Dock = DockStyle.Left, Width = L.S(120), Font = Theme.UiFont };
            oauthClear.Click += (s, e) => ClearToken();
            oauthStatus = new Label { Dock = DockStyle.Fill, ForeColor = Theme.Muted, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(L.S(12), 0, 0, 0), AutoEllipsis = true };
            oauthBar.Controls.Add(oauthStatus);
            oauthBar.Controls.Add(oauthClear);
            oauthBar.Controls.Add(new Panel { Dock = DockStyle.Left, Width = L.S(8) });
            oauthBar.Controls.Add(oauthRefresh);
            oauthBar.Controls.Add(new Panel { Dock = DockStyle.Left, Width = L.S(8) });
            oauthBar.Controls.Add(oauthGet);
            tpAuth.Controls.Add(authGrid);
            tpAuth.Controls.Add(oauthBar);
            tpAuth.Controls.Add(authTop);

            tpHeaders = new TabPage("Headers");
            headersGrid = new KvGrid(KvGrid.Flag.Disabled, false);
            headersGrid.Changed += (s, e) => Edit(null);
            tpHeaders.Controls.Add(headersGrid);

            tpBody = new TabPage("Body");
            BuildBodyTab();

            tpScripts = new TabPage("Scripts");
            preScript = CodeBox(false);
            testScript = CodeBox(false);
            preScript.TextChanged += (s, e) => Edit(() => Pm.SetScript(current.Item, "prerequest", preScript.Text));
            testScript.TextChanged += (s, e) => Edit(() => Pm.SetScript(current.Item, "test", testScript.Text));
            var scSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, BackColor = Theme.Card, SplitterWidth = L.S(6) };
            scSplit.Panel1.Controls.Add(preScript);
            scSplit.Panel1.Controls.Add(Caption(L.T("PRE-REQUEST")));
            scSplit.Panel2.Controls.Add(testScript);
            scSplit.Panel2.Controls.Add(Caption(L.T("TESTS (POST-RESPONSE)")));
            var scNote = new Label
            {
                Dock = DockStyle.Bottom,
                Height = L.S(40),
                ForeColor = Theme.Muted,
                Font = Theme.Small,
                Padding = new Padding(L.S(2), L.S(4), L.S(4), L.S(2)),
                Text = L.T("Dove runs the common pm.* subset: store response values in variables, pm.test with expect/status, if and console.log. Unrecognized lines are listed in Console.")
            };
            tpScripts.Controls.Add(scSplit);
            tpScripts.Controls.Add(scNote);

            tpVars = new TabPage(L.T("Variables"));
            colVarsGrid = new KvGrid(KvGrid.Flag.Disabled, false);
            colVarsGrid.Changed += (s, e) => Edit(null);
            tpVars.Controls.Add(colVarsGrid);

            tpInfo = new TabPage("Info");
            var nameHolder = new Card { Dock = DockStyle.Top, Height = L.S(34), Padding = new Padding(L.S(8), L.S(8), L.S(8), 0) };
            nameBox = new TextBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = Theme.Card };
            nameHolder.Controls.Add(nameBox);
            nameBox.TextChanged += (s, e) => Edit(() => { current.Name = nameBox.Text; RefreshNodeText(); });
            descBox = CodeBox(false);
            descBox.Font = Theme.UiFont;
            descBox.WordWrap = true;
            descBox.ScrollBars = ScrollBars.Vertical;
            descBox.TextChanged += (s, e) => Edit(() =>
            {
                JObj holder = current.IsRoot ? Pm.EnsureObj(current.Doc.Root, "info") : (current.IsRequest ? Pm.Req(current.Item) : current.Item);
                if (descBox.Text.Length == 0) holder.Remove("description"); else holder["description"] = descBox.Text.Replace("\r\n", "\n");
            });
            tpInfo.Controls.Add(descBox);
            tpInfo.Controls.Add(Caption(L.T("DESCRIPTION")));
            tpInfo.Controls.Add(nameHolder);
            tpInfo.Controls.Add(Caption(L.T("NAME")));

            tpExamples = new TabPage(L.T("Examples"));
            exList = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, BorderStyle = BorderStyle.None, HeaderStyle = ColumnHeaderStyle.Nonclickable, Font = Theme.UiFont };
            exList.Columns.Add(L.T("Name"), L.S(320));
            exList.Columns.Add(L.T("Code"), L.S(80));
            exList.Columns.Add(L.T("Size"), L.S(100));
            var exMenu = new ContextMenuStrip();
            exMenu.Items.Add(L.T("Rename..."), null, (s, e) => RenameExample());
            exMenu.Items.Add(L.T("Delete"), null, (s, e) => DeleteExample());
            exList.ContextMenuStrip = exMenu;
            exList.SelectedIndexChanged += (s, e) => { if (!exFilling) ShowExample(); };
            exList.KeyDown += (s, e) => { if (e.KeyCode == Keys.Delete) { DeleteExample(); e.Handled = true; } else if (e.KeyCode == Keys.F2) { RenameExample(); e.Handled = true; } };
            var exBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = L.S(36), Padding = new Padding(L.S(4), L.S(4), 0, 0) };
            var exRename = new Button { Text = L.T("Rename..."), AutoSize = true };
            exRename.Click += (s, e) => RenameExample();
            var exDelete = new Button { Text = L.T("Delete"), AutoSize = true };
            exDelete.Click += (s, e) => DeleteExample();
            exBar.Controls.Add(exRename);
            exBar.Controls.Add(exDelete);
            // The list fills the tab; the selected example opens in the response card below, which has room for it.
            var exHint = new Label { AutoSize = true, ForeColor = Theme.Muted, Font = Theme.Small, Text = L.T("Select an example to see it in the response panel below."), Margin = new Padding(L.S(10), L.S(8), 0, 0) };
            exBar.Controls.Add(exHint);
            // The name column takes the width left by the others, so there is no horizontal scroll bar.
            exList.Resize += (s, e) => { int w = exList.ClientSize.Width - exList.Columns[1].Width - exList.Columns[2].Width; if (w > L.S(80)) exList.Columns[0].Width = w; };
            tpExamples.Controls.Add(exList);
            tpExamples.Controls.Add(exBar);

            emptyView = BuildEmptyView();
            reqCard.Controls.Add(reqTabsHost);
            reqCard.Controls.Add(urlPanel);
            reqCard.Controls.Add(crumb);
            reqCard.Controls.Add(emptyView);
            rightSplit.Panel1.Controls.Add(reqCard);

            // ---- response card
            var respCard = new Card { Dock = DockStyle.Fill, Padding = new Padding(L.S(8), L.S(6), L.S(8), L.S(8)) };
            respStatus = new Pills { Dock = DockStyle.Top, Height = L.S(40) };
            respStatus.Set(Pills.P(L.T("Response"), Color.Empty));
            respTabsHost = new WebTabs();
            respTabs = respTabsHost.Tabs;
            respBody = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Theme.Card, Font = Mono, WordWrap = false, DetectUrls = false, HideSelection = false, ForeColor = Theme.Text };
            respHeaders = CodeBox(true);
            consoleBox = CodeBox(true);
            testsList = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, BorderStyle = BorderStyle.None, HeaderStyle = ColumnHeaderStyle.Nonclickable, Font = Theme.UiFont };
            testsList.Columns.Add(L.T("Result"), L.S(110));
            testsList.Columns.Add(L.T("Test"), L.S(320));
            testsList.Columns.Add(L.T("Detail"), L.S(420));
            var tpRb = new TabPage(L.T("Body")); tpRb.Controls.Add(respBody);
            var tpRh = new TabPage("Headers"); tpRh.Controls.Add(respHeaders);
            tpTests = new TabPage(L.T("Tests")); tpTests.Controls.Add(testsList);
            var tpCo = new TabPage("Console"); tpCo.Controls.Add(consoleBox);
            respTabs.TabPages.AddRange(new[] { tpRb, tpRh, tpTests, tpCo });
            respCard.Controls.Add(respTabsHost);
            respCard.Controls.Add(respStatus);
            rightSplit.Panel2.Controls.Add(respCard);

            Controls.Add(mainSplit);
            Controls.Add(BuildMenu());
            ResumeLayout();

            Load += (s, e) =>
            {
                try
                {
                    mainSplit.SplitterDistance = Math.Min(Math.Max(L.S(200), ConfigInt("leftWidth", L.S(300))), Math.Max(L.S(200), Width / 2));
                    int top = Math.Max(L.S(150), Math.Min(rightSplit.Height - L.S(150), ConfigInt("topHeight", rightSplit.Height * 48 / 100)));
                    if (rightSplit.Panel2Collapsed) savedTop = top; else rightSplit.SplitterDistance = top;
                }
                catch { }
                // reopen the last request
                string last = store.Config.Str("last");
                if (!string.IsNullOrEmpty(last))
                {
                    var hit = FindByKey(last);
                    if (hit != null) BuildTree(hit);
                }
            };
        }

        Panel BuildEmptyView()
        {
            var p = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Card };
            var btn = new PillButton { Text = L.T("Import a Postman collection"), Size = new Size(L.S(260), L.S(40)) };
            btn.Click += (s, e) => ImportDialog();
            p.Controls.Add(btn);
            string privacy = L.T("Dove collects nothing and sends nothing except the requests you run.");
            string terms = L.T("Terms of use");
            var note = new LinkLabel
            {
                Text = privacy + "  " + terms,
                AutoSize = true,
                ForeColor = Theme.Muted,
                LinkColor = Theme.Accent,
                ActiveLinkColor = Theme.AccentDark,
                LinkBehavior = LinkBehavior.HoverUnderline,
                Font = Theme.Small,
                TextAlign = ContentAlignment.TopCenter,
                BackColor = Theme.Card
            };
            note.LinkArea = new LinkArea(privacy.Length + 2, terms.Length);
            note.LinkClicked += (s, e) => TermsForm.Open(this);
            p.Controls.Add(note);
            string title = L.T("Welcome to Dove");
            string hint = L.T("Import a Postman collection or environment (or drop the file on the window) and pick a request on the left.");
            var titleFont = new Font("Segoe UI Semibold", 14f);
            // One centered column: logo, title, hint, button, note. The logo shrinks (or hides) first when space is short.
            int logo = 0, top = 0, titleH = 0, hintH = 0;
            Action layout = () =>
            {
                int w = Math.Max(L.S(100), p.Width - L.S(40));
                note.MaximumSize = new Size(w, 0); // wraps instead of being cut on a narrow window
                titleH = TextRenderer.MeasureText(title, titleFont).Height;
                hintH = TextRenderer.MeasureText(hint, Theme.UiFont, new Size(w, 0), TextFormatFlags.WordBreak).Height;
                int rest = titleH + L.S(6) + hintH + L.S(18) + btn.Height + L.S(12) + note.Height;
                int room = p.Height - L.S(24) - rest - L.S(16);
                logo = Math.Min(L.S(140), room);
                if (logo < L.S(48)) logo = 0;
                int total = rest + (logo > 0 ? logo + L.S(16) : 0);
                top = Math.Max(L.S(12), (p.Height - total) / 2);
                int y = top + (logo > 0 ? logo + L.S(16) : 0) + titleH + L.S(6) + hintH + L.S(18);
                btn.Left = (p.Width - btn.Width) / 2;
                btn.Top = y;
                note.Left = Math.Max(L.S(8), (p.Width - note.Width) / 2);
                note.Top = btn.Bottom + L.S(12);
            };
            p.Resize += (s, e) => { layout(); p.Invalidate(); };
            p.Paint += (s, e) =>
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                int y = top;
                // The app icon itself, so the welcome screen, the window and Dove.exe show the same dove.
                if (logo > 0)
                {
                    Art.DrawLogo(g, new RectangleF((p.Width - logo) / 2f, y, logo, logo));
                    y += logo + L.S(16);
                }
                TextRenderer.DrawText(g, title, titleFont, new Rectangle(0, y, p.Width, titleH), Theme.Text, TextFormatFlags.HorizontalCenter);
                y += titleH + L.S(6);
                TextRenderer.DrawText(g, hint, Theme.UiFont, new Rectangle(L.S(20), y, p.Width - L.S(40), hintH), Theme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak);
            };
            return p;
        }

        int NodeIndent(TreeNode n) { return L.S(4) + n.Level * L.S(16); }

        void DrawNode(object sender, DrawTreeNodeEventArgs e)
        {
            var g = e.Graphics;
            var n = e.Node;
            var r = n.Tag as ItemRef;
            var row = new Rectangle(0, e.Bounds.Y, tree.ClientSize.Width, e.Bounds.Height);
            if (row.Height <= 0 || r == null) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(Theme.Side)) g.FillRectangle(b, row);
            bool sel = n.IsSelected, hot = (e.State & TreeNodeStates.Hot) != 0;
            if (sel || hot) Theme.FillRound(g, sel ? Theme.AccentSoft : Theme.Hover, new RectangleF(row.X + 1, row.Y + 2, row.Width - 3, row.Height - 4), L.S(6));
            int x = NodeIndent(n);
            int cy = row.Y + row.Height / 2;
            if (n.Nodes.Count > 0)
            {
                using (var pen = new Pen(Theme.Muted, L.S(2) * 0.75f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    float a = L.S(4);
                    float cx = x + L.S(8);
                    if (n.IsExpanded) g.DrawLines(pen, new[] { new PointF(cx - a, cy - a / 2), new PointF(cx, cy + a / 2), new PointF(cx + a, cy - a / 2) });
                    else g.DrawLines(pen, new[] { new PointF(cx - a / 2, cy - a), new PointF(cx + a / 2, cy), new PointF(cx - a / 2, cy + a) });
                }
            }
            x += L.S(20);
            Font f = r.IsRoot ? Theme.UiBold : Theme.UiFont;
            if (r.IsRequest)
            {
                string m = Pm.Method(Pm.Req(r.Item));
                string label = m == "DELETE" ? "DEL" : m.Length > 5 ? m.Substring(0, 4) : m;
                TextRenderer.DrawText(g, label, Theme.SmallBold, new Rectangle(x, row.Y, L.S(44), row.Height), Theme.MethodColor(m), TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
                x += L.S(44);
            }
            else
            {
                Color c = r.IsRoot ? Theme.Accent : Color.FromArgb(234, 179, 8);
                var box = new RectangleF(x, cy - L.S(6), L.S(15), L.S(12));
                if (r.IsRoot) Theme.FillRound(g, c, box, L.S(3));
                else
                {
                    Theme.FillRound(g, c, new RectangleF(box.X, box.Y - L.S(2), L.S(7), L.S(5)), L.S(1));
                    Theme.FillRound(g, c, box, L.S(2));
                }
                x += L.S(24);
            }
            TextRenderer.DrawText(g, r.Name, f, new Rectangle(x, row.Y, row.Width - x - L.S(4), row.Height), sel ? Theme.AccentDark : Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        void BuildBodyTab()
        {
            var top = new Panel { Dock = DockStyle.Top, Height = L.S(44) };
            bodyMode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = L.S(130), Location = new Point(L.S(2), L.S(8)), FlatStyle = FlatStyle.Flat, BackColor = Theme.Card };
            bodyMode.Items.AddRange(Pm.BodyModes.Cast<object>().ToArray());
            rawLang = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = L.S(110), Location = new Point(L.S(142), L.S(8)), FlatStyle = FlatStyle.Flat, BackColor = Theme.Card };
            rawLang.Items.AddRange(Pm.RawLangs.Cast<object>().ToArray());
            var beautify = new PillButton { Primary = false, Text = L.T("Beautify"), Location = new Point(L.S(262), L.S(6)), Size = new Size(L.S(96), L.S(30)), Font = Theme.UiFont };
            beautify.Click += (s, e) =>
            {
                object v;
                if (Json.TryParse(bodyText.Text, out v)) bodyText.Text = Json.Write(v, "  ").Replace("\n", "\r\n");
            };
            top.Controls.AddRange(new Control[] { bodyMode, rawLang, beautify });
            bodyHost = new Panel { Dock = DockStyle.Fill };
            pNone = new Panel { Dock = DockStyle.Fill };
            pNone.Controls.Add(new Label { Text = L.T("This request has no body."), Location = new Point(L.S(4), L.S(10)), AutoSize = true, ForeColor = Theme.Muted });
            pRaw = new Panel { Dock = DockStyle.Fill };
            bodyText = CodeBox(false);
            pRaw.Controls.Add(bodyText);
            pUrlenc = new Panel { Dock = DockStyle.Fill };
            urlencGrid = new KvGrid(KvGrid.Flag.Disabled, false);
            pUrlenc.Controls.Add(urlencGrid);
            pForm = new Panel { Dock = DockStyle.Fill };
            formGrid = new KvGrid(KvGrid.Flag.Disabled, true);
            pForm.Controls.Add(formGrid);
            pForm.Controls.Add(new Label { Dock = DockStyle.Bottom, Height = L.S(24), Text = L.T("File type: double-click the value to pick a file."), ForeColor = Theme.Muted, Font = Theme.Small, Padding = new Padding(L.S(2), L.S(4), 0, 0) });
            pFile = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, L.S(4), 0, 0) };
            var fileCard = new Card { Dock = DockStyle.Top, Height = L.S(34), Padding = new Padding(L.S(8), L.S(8), L.S(8), 0) };
            fileBox = new TextBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = Theme.Card };
            fileCard.Controls.Add(fileBox);
            var browse = new PillButton { Primary = false, Text = L.T("Choose file..."), Dock = DockStyle.Right, Width = L.S(140), Font = Theme.UiFont };
            browse.Click += (s, e) =>
            {
                using (var d = new OpenFileDialog()) if (d.ShowDialog(this) == DialogResult.OK) fileBox.Text = d.FileName;
            };
            var fileRow = new Panel { Dock = DockStyle.Top, Height = L.S(34) };
            fileRow.Controls.Add(fileCard);
            fileRow.Controls.Add(new Panel { Dock = DockStyle.Right, Width = L.S(8) });
            fileRow.Controls.Add(browse);
            pFile.Controls.Add(fileRow);
            pGql = new Panel { Dock = DockStyle.Fill };
            gqlQuery = CodeBox(false);
            gqlVars = CodeBox(false);
            var gs = new SplitContainer { Dock = DockStyle.Fill, BackColor = Theme.Card, SplitterWidth = L.S(8) };
            gs.Panel1.Controls.Add(gqlQuery);
            gs.Panel1.Controls.Add(Caption("QUERY"));
            gs.Panel2.Controls.Add(gqlVars);
            gs.Panel2.Controls.Add(Caption(L.T("VARIABLES (JSON)")));
            pGql.Controls.Add(gs);
            foreach (var p in new[] { pNone, pRaw, pUrlenc, pForm, pFile, pGql }) { p.Visible = false; bodyHost.Controls.Add(p); }
            tpBody.Controls.Add(bodyHost);
            tpBody.Controls.Add(top);

            bodyMode.SelectedIndexChanged += (s, e) => Edit(() =>
            {
                var body = Pm.EnsureObj(Pm.Req(current.Item), "body");
                string m = (string)bodyMode.SelectedItem;
                if (m == "none") Pm.Req(current.Item).Remove("body");
                else body["mode"] = m;
                BindBody();
            });
            rawLang.SelectedIndexChanged += (s, e) => Edit(() =>
            {
                var body = Pm.EnsureObj(Pm.Req(current.Item), "body");
                var raw = Pm.EnsureObj(Pm.EnsureObj(body, "options"), "raw");
                raw["language"] = (string)rawLang.SelectedItem;
            });
            bodyText.TextChanged += (s, e) => Edit(() => Pm.EnsureObj(Pm.Req(current.Item), "body")["raw"] = bodyText.Text.Replace("\r\n", "\n"));
            urlencGrid.Changed += (s, e) => Edit(null);
            formGrid.Changed += (s, e) => Edit(null);
            fileBox.TextChanged += (s, e) => Edit(() => Pm.EnsureObj(Pm.EnsureObj(Pm.Req(current.Item), "body"), "file")["src"] = fileBox.Text);
            gqlQuery.TextChanged += (s, e) => Edit(() => Pm.EnsureObj(Pm.EnsureObj(Pm.Req(current.Item), "body"), "graphql")["query"] = gqlQuery.Text.Replace("\r\n", "\n"));
            gqlVars.TextChanged += (s, e) => Edit(() => Pm.EnsureObj(Pm.EnsureObj(Pm.Req(current.Item), "body"), "graphql")["variables"] = gqlVars.Text.Replace("\r\n", "\n"));
        }

        static TextBox CodeBox(bool readOnly)
        {
            var t = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                Font = Mono,
                AcceptsTab = true,
                AcceptsReturn = true,
                MaxLength = 0,
                BorderStyle = BorderStyle.None,
                ReadOnly = readOnly,
                HideSelection = false
            };
            t.BackColor = Theme.Card;
            t.ForeColor = Theme.Text;
            t.KeyDown += (s, e) => { if (e.Control && e.KeyCode == Keys.A) { t.SelectAll(); e.SuppressKeyPress = true; } };
            return t;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);

        static void SetCue(TextBox t, string cue)
        {
            t.HandleCreated += (s, e) => SendMessage(t.Handle, 0x1501, (IntPtr)1, cue);
        }

        MenuStrip BuildMenu()
        {
            var ms = new MenuStrip { Dock = DockStyle.Top, Renderer = new FlatRenderer(), BackColor = Theme.Card, Padding = new Padding(L.S(8), L.S(6), L.S(8), L.S(6)), Font = Theme.UiFont };
            ms.Items.Add(new ToolStripLabel("Dove", Art.Logo(L.S(26))) { Font = new Font("Segoe UI Semibold", 11f), ForeColor = Theme.Text, ImageScaling = ToolStripItemImageScaling.None, Margin = new Padding(0, 0, L.S(14), 0) });
            var file = new ToolStripMenuItem(L.T("&File"));
            ((ToolStripMenuItem)file.DropDownItems.Add(L.T("&Import (collection, environment)..."), null, (s, e) => ImportDialog())).ShortcutKeys = Keys.Control | Keys.O;
            file.DropDownItems.Add(L.T("&New collection"), null, (s, e) => NewCollection());
            ((ToolStripMenuItem)file.DropDownItems.Add(L.T("&Save all"), null, (s, e) => SaveAll())).ShortcutKeys = Keys.Control | Keys.S;
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add(L.T("Open data folder"), null, (s, e) => Process.Start("explorer.exe", "\"" + store.Dir + "\""));
            file.DropDownItems.Add(new ToolStripSeparator());
            file.DropDownItems.Add(L.T("E&xit"), null, (s, e) => Close());

            var req = new ToolStripMenuItem(L.T("&Request"));
            ((ToolStripMenuItem)req.DropDownItems.Add(L.T("&Send"), null, (s, e) => SendOrCancel())).ShortcutKeys = Keys.Control | Keys.Enter;
            req.DropDownItems.Add(L.T("Copy as &cURL"), null, (s, e) => CopyCurl());
            ((ToolStripMenuItem)req.DropDownItems.Add(L.T("&Run collection or folder..."), null, (s, e) => RunFolder())).ShortcutKeys = Keys.Control | Keys.R;
            req.DropDownItems.Add(L.T("Save &response to file..."), null, (s, e) => SaveResponse());
            miSaveExample = (ToolStripMenuItem)req.DropDownItems.Add(L.T("Save response as e&xample..."), null, (s, e) => SaveExample());
            miSaveExample.ShortcutKeys = Keys.Control | Keys.Shift | Keys.E;
            miSaveExample.Enabled = false;

            var envs = new ToolStripMenuItem(L.T("E&nvironments"));
            ((ToolStripMenuItem)envs.DropDownItems.Add(L.T("&Edit variables..."), null, (s, e) => EditVars())).ShortcutKeys = Keys.Control | Keys.E;
            envs.DropDownItems.Add(L.T("&New environment"), null, (s, e) => NewEnv());

            var cfg = new ToolStripMenuItem(L.T("&Settings"));
            miVerifySsl = new ToolStripMenuItem(L.T("Verify SSL certificate")) { CheckOnClick = true, Checked = options.VerifySsl };
            miVerifySsl.CheckedChanged += (s, e) => { options.VerifySsl = miVerifySsl.Checked; store.Config["verifySsl"] = options.VerifySsl; store.SaveConfig(); };
            miFollow = new ToolStripMenuItem(L.T("Follow redirects")) { CheckOnClick = true, Checked = options.FollowRedirects };
            miFollow.CheckedChanged += (s, e) => { options.FollowRedirects = miFollow.Checked; store.Config["followRedirects"] = options.FollowRedirects; store.SaveConfig(); };
            cfg.DropDownItems.Add(miVerifySsl);
            cfg.DropDownItems.Add(miFollow);
            var scriptReq = new ToolStripMenuItem(L.T("Script requests (pm.sendRequest)"));
            foreach (var pol in new[] { new[] { "ask", L.T("Ask for each host (recommended)") }, new[] { "allow", L.T("Always allow") }, new[] { "block", L.T("Block") } })
            {
                string code = pol[0];
                var it = new ToolStripMenuItem(pol[1]) { Checked = options.ScriptRequests == code };
                it.Click += (s, e) =>
                {
                    options.ScriptRequests = code;
                    lock (options.ScriptHostsAllowed) { options.ScriptHostsAllowed.Clear(); options.ScriptHostsBlocked.Clear(); }
                    store.Config["scriptRequests"] = code;
                    store.SaveConfig();
                    foreach (ToolStripItem x in scriptReq.DropDownItems) { var mi = x as ToolStripMenuItem; if (mi != null) mi.Checked = mi == it; }
                };
                scriptReq.DropDownItems.Add(it);
            }
            cfg.DropDownItems.Add(scriptReq);
            cfg.DropDownItems.Add(L.T("Maximum response size..."), null, (s, e) =>
            {
                string v = Prompt(L.T("Maximum response size in MB (0 for no limit)"), (options.MaxResponseBytes / (1024 * 1024)).ToString());
                int mb;
                if (v != null && int.TryParse(v, out mb) && mb >= 0)
                {
                    options.MaxResponseBytes = mb * 1024L * 1024L;
                    store.Config["maxResponseMB"] = new JNum(mb.ToString());
                    store.SaveConfig();
                }
            });
            cfg.DropDownItems.Add(L.T("Client certificates (mTLS)..."), null, (s, e) =>
            {
                using (var f = new CertsForm(options.Certificates)) f.ShowDialog(this);
                ClientCerts.ToConfig(store.Config, options.Certificates);
                store.SaveConfig();
            });
            cfg.DropDownItems.Add(L.T("Timeout..."), null, (s, e) =>
            {
                string v = Prompt(L.T("Timeout in seconds"), (options.TimeoutMs / 1000).ToString());
                int sec;
                if (v != null && int.TryParse(v, out sec) && sec > 0) { options.TimeoutMs = sec * 1000; store.Config["timeoutMs"] = new JNum(options.TimeoutMs.ToString()); store.SaveConfig(); }
            });
            var lang = new ToolStripMenuItem(L.T("Language"));
            var packs = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("en", "English") };
            foreach (var p in L.Available()) if (!p.Code.Equals("en", StringComparison.OrdinalIgnoreCase)) packs.Add(new KeyValuePair<string, string>(p.Code, p.Name));
            foreach (var pk in packs)
            {
                string code = pk.Key;
                var it = new ToolStripMenuItem(pk.Value) { Checked = code.Equals(L.Code, StringComparison.OrdinalIgnoreCase) };
                it.Click += (s, e) =>
                {
                    store.Config["lang"] = code; // saved even for English, so the Windows language no longer applies
                    store.SaveConfig();
                    foreach (ToolStripItem x in lang.DropDownItems) { var mi = x as ToolStripMenuItem; if (mi != null) mi.Checked = mi == it; }
                    MessageBox.Show(this, L.T("The language changes the next time Dove starts."), "AFCMaster Dove");
                };
                lang.DropDownItems.Add(it);
            }
            lang.DropDownItems.Add(new ToolStripSeparator());
            lang.DropDownItems.Add(L.T("Open languages folder"), null, (s, e) =>
            {
                try { Directory.CreateDirectory(L.LanguagesDir); Process.Start("explorer.exe", "\"" + L.LanguagesDir + "\""); }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, "AFCMaster Dove"); }
            });
            cfg.DropDownItems.Add(lang);
            cfg.DropDownItems.Add(L.T("Clear session cookies"), null, (s, e) => { options.Cookies = new CookieContainer(); session.Clear(); });

            var help = new ToolStripMenuItem(L.T("&Help"));
            help.DropDownItems.Add(L.T("Open log (dove.log)"), null, (s, e) => { if (Log.FilePath != null && File.Exists(Log.FilePath)) Process.Start("notepad.exe", "\"" + Log.FilePath + "\""); });
            help.DropDownItems.Add(L.T("Terms of use"), null, (s, e) => TermsForm.Open(this));
            help.DropDownItems.Add(L.T("Project page"), null, (s, e) => Process.Start("https://github.com/afcmaster/DoveProject"));
            help.DropDownItems.Add(L.T("Check for updates..."), null, (s, e) => CheckForUpdates());
            help.DropDownItems.Add(L.T("About"), null, (s, e) => MessageBox.Show(this,
                "AFCMaster Dove " + L.Version + "\r\n" + L.T("Lightweight portable API client, compatible with Postman collections.") +
                "\r\n\r\n" + L.T("For testing APIs in controlled environments where you are authorized to do so.") +
                "\r\n" + L.T("Dove collects nothing and sends nothing except the requests you run.") +
                "\r\n\r\n" + L.T("Data: ") + store.Dir + "\r\n" + L.T("Log: ") + Log.FilePath + "\r\n\r\n" + L.T("Created by ") + "Anderson Ferreira Carvalho" + "\r\nMIT License · " + L.T("Help → Terms of use"), "AFCMaster Dove"));

            ms.Items.AddRange(new ToolStripItem[] { file, req, envs, cfg, help });
            foreach (ToolStripItem it in new ToolStripItem[] { file, req, envs, cfg, help }) it.ForeColor = Theme.Muted;

            envCombo = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Alignment = ToolStripItemAlignment.Right, Width = L.S(200), AutoSize = false, FlatStyle = FlatStyle.Flat, BackColor = Theme.Side };
            envCombo.SelectedIndexChanged += (s, e) =>
            {
                if (loading) return;
                var env = SelectedEnv();
                store.Config["env"] = env == null ? null : env.Name;
                store.SaveConfig();
            };
            ms.Items.Add(envCombo);
            ms.Items.Add(new ToolStripLabel(L.T("Environment")) { Alignment = ToolStripItemAlignment.Right, ForeColor = Theme.Muted });
            return ms;
        }

        ContextMenuStrip BuildTreeMenu()
        {
            var m = new ContextMenuStrip();
            var miNewReq = m.Items.Add(L.T("New request"), null, (s, e) => AddItem(false));
            var miNewFolder = m.Items.Add(L.T("New folder"), null, (s, e) => AddItem(true));
            m.Items.Add(new ToolStripSeparator());
            var miRename = m.Items.Add(L.T("Rename") + "\tF2", null, (s, e) => { if (tree.SelectedNode != null) tree.SelectedNode.BeginEdit(); });
            var miDup = m.Items.Add(L.T("Duplicate"), null, (s, e) => Duplicate());
            var miUp = m.Items.Add(L.T("Move up"), null, (s, e) => MoveItem(-1));
            var miDown = m.Items.Add(L.T("Move down"), null, (s, e) => MoveItem(1));
            var miCurl = m.Items.Add(L.T("Copy as cURL"), null, (s, e) => CopyCurl());
            var miRun = m.Items.Add(L.T("Run folder...") + "	Ctrl+R", null, (s, e) => RunFolder());
            m.Items.Add(new ToolStripSeparator());
            var miExport = m.Items.Add(L.T("Export collection..."), null, (s, e) => ExportCollection());
            var miDel = m.Items.Add(L.T("Delete"), null, (s, e) => DeleteSelected());
            m.Opening += (s, e) =>
            {
                var r = tree.SelectedNode == null ? null : tree.SelectedNode.Tag as ItemRef;
                bool any = r != null;
                miNewReq.Enabled = miNewFolder.Enabled = any;
                miRename.Enabled = miDel.Enabled = miExport.Enabled = any;
                miDup.Enabled = miUp.Enabled = miDown.Enabled = any && !r.IsRoot;
                miCurl.Enabled = any && r.IsRequest;
                miRun.Enabled = any && r.IsFolder;
            };
            return m;
        }

        // ================= tree =================

        void BuildTree(ItemRef keep)
        {
            string f = filterBox == null ? "" : filterBox.Text.Trim();
            tree.BeginUpdate();
            tree.Nodes.Clear();
            TreeNode toSelect = null;
            foreach (var doc in store.Collections)
            {
                var root = new ItemRef(doc, doc.Root, null);
                var n = MakeNode(root);
                bool any = AddChildren(n, root, f, keep, ref toSelect);
                if (f.Length == 0 || any || doc.Name.IndexOf(f, StringComparison.CurrentCultureIgnoreCase) >= 0) { tree.Nodes.Add(n); n.Expand(); }
                if (keep != null && keep.IsRoot && keep.Doc == doc) toSelect = n;
            }
            if (f.Length > 0) tree.ExpandAll();
            tree.EndUpdate();
            if (toSelect != null)
            {
                loading = true;
                tree.SelectedNode = toSelect;
                loading = false;
                toSelect.EnsureVisible();
                var r = (ItemRef)toSelect.Tag;
                if (current == null || current.Item != r.Item) ShowItem(r);
                else current = r;
            }
        }

        static string KeyOf(ItemRef r) { return r.Doc.Name + "\u0001" + r.PathName; }

        ItemRef FindByKey(string key)
        {
            foreach (var doc in store.Collections)
            {
                var root = new ItemRef(doc, doc.Root, null);
                if (KeyOf(root) == key) return root;
                var stack = new Stack<ItemRef>();
                stack.Push(root);
                while (stack.Count > 0)
                    foreach (var c in stack.Pop().Children())
                    {
                        if (KeyOf(c) == key) return c;
                        if (c.IsFolder) stack.Push(c);
                    }
            }
            return null;
        }

        bool AddChildren(TreeNode parent, ItemRef r, string filter, ItemRef keep, ref TreeNode toSelect)
        {
            bool any = false;
            foreach (var c in r.Children())
            {
                var n = MakeNode(c);
                bool match;
                if (c.IsFolder) match = AddChildren(n, c, filter, keep, ref toSelect) || (filter.Length > 0 && c.Name.IndexOf(filter, StringComparison.CurrentCultureIgnoreCase) >= 0);
                else match = filter.Length == 0 || c.Name.IndexOf(filter, StringComparison.CurrentCultureIgnoreCase) >= 0 || Pm.UrlRaw(Pm.Req(c.Item)).IndexOf(filter, StringComparison.CurrentCultureIgnoreCase) >= 0;
                if (filter.Length == 0 || match) { parent.Nodes.Add(n); any = true; }
                if (keep != null && keep.Item == c.Item) toSelect = n;
            }
            return any;
        }

        static TreeNode MakeNode(ItemRef r)
        {
            var n = new TreeNode(NodeText(r)) { Tag = r };
            return n;
        }

        static string NodeText(ItemRef r)
        {
            if (r.IsRequest) return Pm.Method(Pm.Req(r.Item)).PadRight(7).Substring(0, 7) + r.Name;
            return r.Name;
        }

        static Color MethodColor(string m)
        {
            switch (m)
            {
                case "GET": return Color.FromArgb(0, 120, 60);
                case "POST": return Color.FromArgb(170, 95, 0);
                case "PUT": return Color.FromArgb(0, 90, 170);
                case "PATCH": return Color.FromArgb(110, 70, 160);
                case "DELETE": return Color.FromArgb(180, 30, 30);
                default: return Color.FromArgb(60, 60, 60);
            }
        }

        void RefreshNodeText()
        {
            var n = tree.SelectedNode;
            if (n == null || current == null) return;
            n.Text = NodeText(current);
            tree.Invalidate();
            crumb.Text = Crumb(current);
        }

        void OnRenamed(object sender, NodeLabelEditEventArgs e)
        {
            var r = e.Node.Tag as ItemRef;
            e.CancelEdit = true;
            if (r == null) return;
            if (!string.IsNullOrEmpty(e.Label) && e.Label.Trim().Length > 0) { r.Name = e.Label.Trim(); MarkDirty(r.Doc); }
            e.Node.Text = NodeText(r);
            if (r == current || (current != null && r.Item == current.Item)) { loading = true; nameBox.Text = r.Name; loading = false; crumb.Text = Crumb(r); }
        }

        ItemRef Selected { get { return tree.SelectedNode == null ? null : tree.SelectedNode.Tag as ItemRef; } }

        void AddItem(bool folder)
        {
            var r = Selected;
            if (r == null) return;
            var parent = r.IsFolder ? r : r.Parent;
            var item = folder ? Pm.NewFolderItem(L.T("New folder")) : Pm.NewRequestItem(L.T("New request"));
            Pm.EnsureArr(parent.Item, "item").Add(item);
            MarkDirty(parent.Doc);
            BuildTree(new ItemRef(parent.Doc, item, parent));
            if (tree.SelectedNode != null) tree.SelectedNode.BeginEdit();
        }

        void Duplicate()
        {
            var r = Selected;
            if (r == null || r.IsRoot) return;
            var copy = (JObj)Json.Clone(r.Item);
            copy["name"] = r.Name + L.T(" (copy)");
            copy.Remove("id");
            var list = r.Parent.Item.Arr("item");
            list.Insert(list.IndexOf(r.Item) + 1, copy);
            MarkDirty(r.Doc);
            BuildTree(new ItemRef(r.Doc, copy, r.Parent));
        }

        void MoveItem(int delta)
        {
            var r = Selected;
            if (r == null || r.IsRoot) return;
            var list = r.Parent.Item.Arr("item");
            int i = list.IndexOf(r.Item), j = i + delta;
            if (j < 0 || j >= list.Count) return;
            list.RemoveAt(i);
            list.Insert(j, r.Item);
            MarkDirty(r.Doc);
            BuildTree(r);
        }

        void DeleteSelected()
        {
            var r = Selected;
            if (r == null) return;
            string what = r.IsRoot ? L.T("the collection ") : (r.IsFolder ? L.T("the folder ") : L.T("the request "));
            if (MessageBox.Show(this, L.T("Delete ") + what + "\"" + r.Name + "\"?", "AFCMaster Dove", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            if (r.IsRoot) store.Delete(r.Doc);
            else { r.Parent.Item.Arr("item").Remove(r.Item); MarkDirty(r.Doc); }
            if (current != null && (current.Doc == r.Doc && (r.IsRoot || current.Item == r.Item))) ShowEmpty();
            BuildTree(r.IsRoot ? null : r.Parent);
        }

        // ================= editing =================

        /// <summary>Applies a UI edit to the JSON (ignored while the UI is being filled).</summary>
        void Edit(Action a)
        {
            if (loading || current == null) return;
            if (a != null) a();
            MarkDirty(current.Doc);
        }

        void MarkDirty(Doc d)
        {
            d.Dirty = true;
            UpdateTitle();
        }

        /// <summary>Opens the runner for the selected collection or folder (or the folder of the selected request).</summary>
        void RunFolder()
        {
            var r = Selected ?? current;
            if (r == null) { MessageBox.Show(this, L.T("Pick a collection or folder in the tree first."), "AFCMaster Dove"); return; }
            if (r.IsRequest) r = r.Parent;
            if (!r.AllRequests().Any()) { MessageBox.Show(this, L.T("This folder has no requests."), "AFCMaster Dove"); return; }
            Validate();
            using (var f = new RunnerForm(r, store, SelectedEnv(), session, options)) f.ShowDialog(this);
            UpdateTitle();
            if (current != null && current.IsRoot) ShowItem(current);
        }

        void UpdateTitle()
        {
            Text = (store.AnyDirty() ? "● " : "") + "AFCMaster Dove " + L.Version;
        }

        string Crumb(ItemRef r)
        {
            var parts = r.Chain().Select(x => x.Name).ToArray();
            return string.Join("  ›  ", parts);
        }

        void ShowEmpty()
        {
            current = null;
            loading = true;
            crumb.Text = L.T("Import a Postman collection (Ctrl+O or drop the file on the window) and pick a request on the left.");
            urlPanel.Visible = false;
            reqTabsHost.Visible = false;
            crumb.Visible = false;
            emptyView.Visible = true;
            emptyView.BringToFront();
            // The welcome screen gets the whole right side: there is no response to show yet.
            if (!rightSplit.Panel2Collapsed)
            {
                savedTop = rightSplit.SplitterDistance;
                rightSplit.Panel2Collapsed = true;
            }
            loading = false;
        }

        void ShowItem(ItemRef r)
        {
            if (loading) return;
            if (r == null) { ShowEmpty(); return; }
            current = r;
            store.Config["last"] = KeyOf(r);
            loading = true;
            try
            {
                crumb.Text = Crumb(r);
                emptyView.Visible = false;
                if (rightSplit.Panel2Collapsed)
                {
                    rightSplit.Panel2Collapsed = false;
                    if (savedTop > 0) try { rightSplit.SplitterDistance = Math.Max(L.S(150), Math.Min(rightSplit.Height - L.S(150), savedTop)); } catch { }
                }
                crumb.Visible = true;
                urlPanel.Visible = r.IsRequest;
                reqTabsHost.Visible = true;
                reqTabsHost.BringToFront();
                var want = new List<TabPage>();
                if (r.IsRequest) want.AddRange(new[] { tpParams, tpAuth, tpHeaders, tpBody, tpScripts, tpInfo, tpExamples });
                else if (r.IsRoot) want.AddRange(new[] { tpAuth, tpVars, tpScripts, tpInfo });
                else want.AddRange(new[] { tpAuth, tpScripts, tpInfo });
                var selectedBefore = reqTabs.SelectedTab;
                if (!reqTabs.TabPages.Cast<TabPage>().SequenceEqual(want))
                {
                    reqTabs.TabPages.Clear();
                    reqTabs.TabPages.AddRange(want.ToArray());
                    if (selectedBefore != null && want.Contains(selectedBefore)) reqTabs.SelectedTab = selectedBefore;
                }

                if (r.IsRequest)
                {
                    var req = Pm.Req(r.Item);
                    methodBox.Text = Pm.Method(req);
                    urlBox.Text = Pm.UrlRaw(req);
                    BindParams();
                    headersGrid.Bind(Pm.Headers(req));
                    BindBody();
                    descBox.Text = (Json.AsString(req["description"]) ?? "").Replace("\n", "\r\n");
                    RefreshExamples(-1);
                }
                else if (r.IsRoot)
                {
                    colVarsGrid.Bind(r.Doc.Vars);
                    var info = r.Doc.Root.Obj("info");
                    descBox.Text = (info == null ? "" : (Json.AsString(info["description"]) ?? "")).Replace("\n", "\r\n");
                }
                else descBox.Text = (Json.AsString(r.Item["description"]) ?? "").Replace("\n", "\r\n");
                BindAuth();
                preScript.Text = Pm.Script(r.Item, "prerequest").Replace("\n", "\r\n");
                testScript.Text = Pm.Script(r.Item, "test").Replace("\n", "\r\n");
                nameBox.Text = r.Name;
            }
            finally { loading = false; }
            UpdateExampleMenu();
        }

        void BindParams()
        {
            bool was = loading;
            loading = true;
            var uo = Pm.UrlObj(Pm.Req(current.Item));
            paramsGrid.Bind(Pm.EnsureArr(uo, "query"));
            if (uo.Arr("query").Count == 0) uo.Remove("query");
            var vars = uo.Arr("variable");
            pathGrid.Bind(vars ?? new List<object>());
            paramsSplit.Panel2Collapsed = vars == null || vars.Count == 0;
            FitPathGrid();
            loading = was;
        }

        void FitPathGrid()
        {
            if (paramsSplit.Panel2Collapsed) return;
            int want = L.S(26) + L.S(30) * (pathGrid.Rows.Count + 1) + L.S(4);
            try { paramsSplit.SplitterDistance = Math.Max(L.S(80), paramsSplit.Height - paramsSplit.SplitterWidth - want); } catch { }
        }

        // ================= OAuth 2.0 =================

        JObj OAuthAuth(out ItemRef from)
        {
            from = null;
            if (current == null) return null;
            var a = Pm.AuthHolder(current).Obj("auth");
            if (a != null && a.Str("type") == "oauth2") { from = current; return a; }
            return null;
        }

        Func<string, string> OAuthParams(JObj auth)
        {
            return OAuth.Params(auth, Exec.MakeResolver(store, SelectedEnv(), current.Doc, session));
        }

        void UpdateOAuthStatus()
        {
            ItemRef from;
            var auth = OAuthAuth(out from);
            if (auth == null) return;
            var P = OAuthParams(auth);
            var t = OAuth.Cached(P);
            string token = Pm.AuthParam(auth, "accessToken") ?? "";
            oauthRefresh.Enabled = t != null && !string.IsNullOrEmpty(t.Refresh);
            oauthClear.Enabled = token.Length > 0;
            oauthStatus.ForeColor = Theme.Muted;
            if (t != null && t.Access == token) oauthStatus.Text = t.Describe();
            else oauthStatus.Text = token.Length > 0 ? L.T("token set") : L.T("no token yet (") + OAuth.Grant(P) + ")";
        }

        void RebindAuthGrid(JObj auth)
        {
            bool was = loading;
            loading = true;
            authGrid.Bind(Pm.AuthParams(auth));
            loading = was;
        }

        void TokenDone(JObj auth, Func<string, string> P, ItemRef from, TokenInfo t)
        {
            OAuth.Store(auth, P, t, from.Doc);
            UpdateTitle();
            RebindAuthGrid(auth);
            UpdateOAuthStatus();
            oauthStatus.ForeColor = Theme.Ok;
        }

        void GetToken()
        {
            ItemRef from;
            var auth = OAuthAuth(out from);
            if (auth == null) return;
            Validate();
            var P = OAuthParams(auth);
            string grant = OAuth.Grant(P);
            if (OAuth.Interactive(grant))
            {
                try
                {
                    using (var f = new OAuthForm(P, auth, options))
                        if (f.ShowDialog(this) == DialogResult.OK && f.Result != null) TokenDone(auth, P, from, f.Result);
                }
                catch (Exception ex) { oauthStatus.ForeColor = Theme.Bad; oauthStatus.Text = ex.Message; }
                return;
            }
            RunTokenStep(auth, P, from, log => grant == "client_credentials" ? OAuth.ClientCredentials(P, auth, options, log) : OAuth.Password(P, auth, options, log));
        }

        void RefreshTokenNow()
        {
            ItemRef from;
            var auth = OAuthAuth(out from);
            if (auth == null) return;
            var P = OAuthParams(auth);
            var t = OAuth.Cached(P);
            if (t == null || string.IsNullOrEmpty(t.Refresh)) return;
            RunTokenStep(auth, P, from, log => OAuth.RefreshToken(P, auth, t.Refresh, options, log));
        }

        void ClearToken()
        {
            ItemRef from;
            var auth = OAuthAuth(out from);
            if (auth == null) return;
            OAuth.Forget(auth, OAuthParams(auth), from.Doc);
            UpdateTitle();
            RebindAuthGrid(auth);
            UpdateOAuthStatus();
        }

        void RunTokenStep(JObj auth, Func<string, string> P, ItemRef from, Func<List<string>, TokenInfo> step)
        {
            oauthGet.Enabled = oauthRefresh.Enabled = false;
            oauthStatus.ForeColor = Theme.Muted;
            oauthStatus.Text = L.T("Requesting a token...");
            var t = new Thread(() =>
            {
                var log = new List<string>();
                TokenInfo tok = null;
                string err = null;
                try { tok = step(log); } catch (Exception ex) { err = ex.Message; }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        oauthGet.Enabled = true;
                        if (err != null)
                        {
                            UpdateOAuthStatus();
                            oauthStatus.ForeColor = Theme.Bad;
                            oauthStatus.Text = err;
                            return;
                        }
                        TokenDone(auth, P, from, tok);
                    }));
                }
                catch { }
            }) { IsBackground = true };
            t.Start();
        }

        void BindAuth()
        {
            bool was = loading;
            loading = true;
            var holder = Pm.AuthHolder(current);
            var a = holder.Obj("auth");
            string type = a == null ? "inherit" : (a.Str("type") ?? "inherit");
            if (current.IsRoot && type == "inherit") type = "noauth";
            authType.Items.Clear();
            foreach (string t in Pm.AuthTypes) if (!(current.IsRoot && t == "inherit")) authType.Items.Add(t);
            if (!authType.Items.Contains(type)) authType.Items.Add(type);
            authType.SelectedItem = type;
            if (a != null && type != "noauth" && type != "inherit")
            {
                authGrid.Bind(Pm.AuthParams(a));
                authGrid.Visible = true;
            }
            else
            {
                authGrid.Bind(null);
                authGrid.Visible = false;
            }
            if (type == "inherit")
            {
                ItemRef from;
                var eff = Pm.EffectiveAuth(current.Parent, out from);
                authInfo.Text = eff == null ? L.T("inheriting: no auth") : L.T("inheriting from ") + "\"" + from.Name + "\" (" + eff.Str("type") + ")";
            }
            else if (type == "digest" || type == "ntlm") authInfo.Text = L.T("credentials handled by Windows");
            else if (type == "oauth2") authInfo.Text = L.T("Postman grant types: authorization code (with or without PKCE), implicit, password, client credentials");
            else authInfo.Text = "";
            oauthBar.Visible = type == "oauth2";
            if (type == "oauth2") UpdateOAuthStatus();
            loading = was;
        }

        void BindBody()
        {
            bool was = loading;
            loading = true;
            var req = Pm.Req(current.Item);
            var body = req.Obj("body");
            string mode = body == null ? "none" : (body.Str("mode") ?? "none");
            if (!bodyMode.Items.Contains(mode)) bodyMode.Items.Add(mode);
            bodyMode.SelectedItem = mode;
            rawLang.Visible = mode == "raw";
            foreach (Control c in bodyHost.Controls) c.Visible = false;
            switch (mode)
            {
                case "raw":
                    {
                        var opt = body.Obj("options");
                        var ro = opt == null ? null : opt.Obj("raw");
                        string lang = ro == null ? "text" : (ro.Str("language") ?? "text");
                        if (!rawLang.Items.Contains(lang)) rawLang.Items.Add(lang);
                        rawLang.SelectedItem = lang;
                        bodyText.Text = (body.Str("raw") ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n");
                        pRaw.Visible = true;
                        break;
                    }
                case "urlencoded": urlencGrid.Bind(Pm.EnsureArr(body, "urlencoded")); pUrlenc.Visible = true; break;
                case "formdata": formGrid.Bind(Pm.EnsureArr(body, "formdata")); pForm.Visible = true; break;
                case "file":
                    {
                        var f = body.Obj("file");
                        fileBox.Text = f == null ? "" : (Json.AsString(f["src"]) ?? "");
                        pFile.Visible = true;
                        break;
                    }
                case "graphql":
                    {
                        var g = body.Obj("graphql") ?? new JObj();
                        gqlQuery.Text = (g.Str("query") ?? "").Replace("\n", "\r\n");
                        gqlVars.Text = (g.Str("variables") ?? "").Replace("\n", "\r\n");
                        pGql.Visible = true;
                        break;
                    }
                default: pNone.Visible = true; break;
            }
            loading = was;
        }

        // ================= sending =================

        void SendOrCancel()
        {
            if (activeReq != null) { try { activeReq.Abort(); } catch { } return; }
            if (current == null || !current.IsRequest) return;
            Validate();
            var item = current;
            var env = SelectedEnv();
            sendBtn.Text = L.T("Cancel");
            sendBtn.BackColor = Color.FromArgb(150, 40, 40);
            respStatus.Set(Pills.P(L.T("Sending..."), Color.Empty));
            var t = new Thread(() =>
            {
                RunOutcome o;
                try { o = Exec.Run(item, store, env, session, options, r => activeReq = r); }
                catch (Exception ex) { o = new RunOutcome { Result = new HttpResult { Error = ex.Message } }; }
                activeReq = null;
                try { BeginInvoke((Action)(() => ShowOutcome(item, o))); } catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        void ShowOutcome(ItemRef item, RunOutcome o)
        {
            sendBtn.Text = L.T("Send");
            sendBtn.BackColor = Color.FromArgb(0, 102, 204);
            var r = o.Result;
            lastResult = r;
            lastResultItem = item;
            UpdateExampleMenu();
            UpdateTitle();

            var con = new StringBuilder();
            if (r.Request != null)
            {
                con.AppendLine(r.Request.Method + " " + r.Request.Url);
                foreach (var h in r.Request.Headers) con.AppendLine("  " + h.Key + ": " + h.Value);
                if (r.Request.Body != null && r.Request.Body.Length > 0)
                {
                    string bt = Encoding.UTF8.GetString(r.Request.Body);
                    con.AppendLine().AppendLine(bt.Length > 4000 ? bt.Substring(0, 4000) + "..." : bt);
                }
                con.AppendLine();
            }
            foreach (string l in o.Log) con.AppendLine(l);
            consoleBox.Text = con.ToString().Replace("\n", "\r\n").Replace("\r\r\n", "\r\n");

            testsList.BeginUpdate();
            testsList.Items.Clear();
            int ok = 0, fail = 0;
            foreach (var t in o.Tests)
            {
                string label = t.State == "ok" ? L.T("✔ passed") : t.State == "fail" ? L.T("✘ failed") : L.T("– skipped");
                var li = new ListViewItem(new[] { label, t.Name, t.Detail ?? "" });
                li.ForeColor = t.State == "ok" ? Theme.Ok : t.State == "fail" ? Theme.Bad : Theme.Muted;
                testsList.Items.Add(li);
                if (t.State == "ok") ok++; else if (t.State == "fail") fail++;
            }
            testsList.EndUpdate();
            tpTests.Text = L.T("Tests") + (o.Tests.Count > 0 ? " (" + ok + "/" + o.Tests.Count + ")" : "");

            if (r.Error != null)
            {
                respStatus.Set(Pills.P(L.T("Error"), Theme.Bad), Pills.P(r.Ms > 0 ? r.Ms + " ms" : "", Color.Empty));
                respBody.Clear();
                respBody.Text = r.Error;
                respHeaders.Text = "";
                respTabs.SelectedIndex = 0;
                return;
            }
            Color sc = r.Status < 300 ? Theme.Ok : r.Status < 400 ? Theme.Warn : Theme.Bad;
            var pills = new List<KeyValuePair<string, Color>> { Pills.P(r.Status + " " + r.StatusText, sc), Pills.P(r.Ms + " ms", Theme.Accent), Pills.P(FormatSize(r.Body.Length), Theme.Muted) };
            if (o.Tests.Count > 0) pills.Add(Pills.P(fail > 0 ? fail + L.T(" test(s) failed") : ok + L.T(" tests passed"), fail > 0 ? Theme.Bad : Theme.Ok));
            respStatus.Set(pills.ToArray());
            respHeaders.Text = string.Join("\r\n", r.Headers.Select(h => h.Key + ": " + h.Value).ToArray());
            ShowBody(Pretty(r));
            respBody.SelectionStart = 0;
            respBody.ScrollToCaret();
        }

        void ShowBody(string text)
        {
            string t = text.TrimStart();
            if (text.Length < 400000 && (t.StartsWith("{") || t.StartsWith("[")))
            {
                object v;
                if (Json.TryParse(text, out v)) { respBody.Rtf = Theme.JsonRtf(text.Replace("\r\n", "\n")); return; }
            }
            respBody.Clear();
            respBody.Text = text;
        }

        static string FormatSize(long n)
        {
            if (n < 1024) return n + " B";
            if (n < 1024 * 1024) return (n / 1024.0).ToString("0.0") + " KB";
            return (n / 1048576.0).ToString("0.0") + " MB";
        }

        static string Pretty(HttpResult r)
        {
            if (r.Body.Length == 0) return "";
            if (r.LooksBinary) return L.T("(binary content, ") + FormatSize(r.Body.Length) + L.T(" — use Request → Save response)");
            string text = r.Text;
            const int max = 4 * 1024 * 1024;
            string ct = (r.ContentType ?? "").ToLowerInvariant();
            string t = text.TrimStart();
            if (text.Length < max && (ct.Contains("json") || t.StartsWith("{") || t.StartsWith("[")))
            {
                object v;
                if (Json.TryParse(text, out v)) return Json.Write(v, "  ").Replace("\n", "\r\n");
            }
            if (text.Length < max && (ct.Contains("xml") || t.StartsWith("<?xml")))
            {
                try { return XDocument.Parse(text).ToString(); } catch { }
            }
            if (text.Length > max) text = text.Substring(0, max) + "\r\n...";
            return text.Replace("\r\n", "\n").Replace("\n", "\r\n");
        }

        void SaveResponse()
        {
            if (lastResult == null || lastResult.Error != null) return;
            using (var d = new SaveFileDialog { FileName = "response" + GuessExt(lastResult.ContentType) })
                if (d.ShowDialog(this) == DialogResult.OK) File.WriteAllBytes(d.FileName, lastResult.Body);
        }

        // ================= examples =================

        bool CanSaveExample()
        {
            return lastResult != null && lastResult.Error == null && lastResultItem != null && current != null
                && current.IsRequest && ReferenceEquals(lastResultItem.Item, current.Item);
        }

        void UpdateExampleMenu()
        {
            if (miSaveExample != null) miSaveExample.Enabled = CanSaveExample();
        }

        void SaveExample()
        {
            if (!CanSaveExample()) return;
            string name; bool hide;
            if (!Examples.Ask(this, lastResult, out name, out hide)) return;
            var list = current.Item.Arr("response");
            if (list == null) { list = new List<object>(); current.Item["response"] = list; }
            list.Add(Examples.Build(lastResult, name, hide));
            MarkDirty(current.Doc);
            RefreshExamples(Examples.Count(current.Item) - 1);
            if (reqTabs.TabPages.Contains(tpExamples)) reqTabs.SelectedTab = tpExamples;
        }

        List<JObj> ExampleObjs()
        {
            var res = new List<JObj>();
            if (current == null || !current.IsRequest) return res;
            var l = Examples.Of(current.Item);
            if (l != null) foreach (object o in l) { var j = o as JObj; if (j != null) res.Add(j); }
            return res;
        }

        void RefreshExamples(int select)
        {
            var exs = ExampleObjs();
            exList.BeginUpdate();
            exList.Items.Clear();
            foreach (var ex in exs)
            {
                var li = new ListViewItem(new[] { ex.Str("name") ?? "", Json.AsString(ex["code"]) ?? "", FormatSize(Encoding.UTF8.GetByteCount(Examples.BodyOf(ex))) });
                li.Tag = ex;
                exList.Items.Add(li);
            }
            exList.EndUpdate();
            tpExamples.Text = L.T("Examples") + (exs.Count > 0 ? " (" + exs.Count + ")" : "");
            // Selecting here only marks the row: the response card keeps what it shows until the user picks an example.
            exFilling = true;
            try { if (select >= 0 && exList.Items.Count > 0) exList.Items[Math.Max(0, Math.Min(select, exList.Items.Count - 1))].Selected = true; }
            finally { exFilling = false; }
        }

        JObj SelectedExample()
        {
            return exList.SelectedItems.Count == 0 ? null : exList.SelectedItems[0].Tag as JObj;
        }

        // Shows the selected example in the response card: status, headers, body and, in Console, the request it came from.
        void ShowExample()
        {
            var ex = SelectedExample();
            if (ex == null) return;
            string code = Json.AsString(ex["code"]) ?? "";
            int c; int.TryParse(code, out c);
            string body = Examples.BodyOf(ex);
            Color sc = c == 0 ? Theme.Muted : c < 300 ? Theme.Ok : c < 400 ? Theme.Warn : Theme.Bad;
            respStatus.Set(Pills.P(L.T("Example") + ": " + (ex.Str("name") ?? ""), Theme.Accent),
                Pills.P((code + " " + (ex.Str("status") ?? "")).Trim(), sc),
                Pills.P(FormatSize(Encoding.UTF8.GetByteCount(body)), Theme.Muted));
            var hs = new List<string>();
            var hl = ex.Arr("header");
            if (hl != null) foreach (object o in hl) { var h = o as JObj; if (h != null) hs.Add(h.Str("key") + ": " + h.Str("value")); }
            respHeaders.Text = string.Join("\r\n", hs.ToArray());
            ShowBody(Examples.PrettyBody(body));
            respBody.SelectionStart = 0;
            respBody.ScrollToCaret();
            consoleBox.Text = Examples.DescribeRequest(ex).Replace("\r\n", "\n").Replace("\n", "\r\n");
            testsList.Items.Clear();
            tpTests.Text = L.T("Tests");
            respTabs.SelectedIndex = 0;
            // What is on screen is an example now, not a response that could be saved.
            lastResultItem = null;
            UpdateExampleMenu();
        }

        void RenameExample()
        {
            var ex = SelectedExample();
            if (ex == null) return;
            string name = Prompt(L.T("Example name"), ex.Str("name") ?? "");
            if (string.IsNullOrEmpty(name)) return;
            ex["name"] = name;
            MarkDirty(current.Doc);
            RefreshExamples(exList.SelectedIndices[0]);
        }

        void DeleteExample()
        {
            var ex = SelectedExample();
            if (ex == null) return;
            if (MessageBox.Show(this, L.T("Delete this example?") + "\r\n" + (ex.Str("name") ?? ""), "AFCMaster Dove", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            int idx = exList.SelectedIndices[0];
            current.Item.Arr("response").Remove(ex);
            MarkDirty(current.Doc);
            RefreshExamples(idx);
        }

        static string GuessExt(string ct)
        {
            ct = (ct ?? "").ToLowerInvariant();
            if (ct.Contains("json")) return ".json";
            if (ct.Contains("xml")) return ".xml";
            if (ct.Contains("html")) return ".html";
            if (ct.Contains("pdf")) return ".pdf";
            if (ct.Contains("png")) return ".png";
            if (ct.Contains("jpeg")) return ".jpg";
            if (ct.Contains("zip")) return ".zip";
            return ".txt";
        }

        void CopyCurl()
        {
            var r = Selected ?? current;
            if (r == null || !r.IsRequest) return;
            var log = new List<string>();
            var p = Runner.Prepare(r, Exec.MakeResolver(store, SelectedEnv(), r.Doc, session), log);
            var sb = new StringBuilder("curl");
            if (p.Method != "GET") sb.Append(" -X ").Append(p.Method);
            sb.Append(" '").Append(p.Url.Replace("'", "'\\''")).Append('\'');
            foreach (var h in p.Headers) sb.Append(" \\\n  -H '").Append((h.Key + ": " + h.Value).Replace("'", "'\\''")).Append('\'');
            if (p.Body != null && p.Body.Length > 0) sb.Append(" \\\n  --data-raw '").Append(Encoding.UTF8.GetString(p.Body).Replace("'", "'\\''")).Append('\'');
            if (!options.VerifySsl) sb.Append(" -k");
            Clipboard.SetText(sb.ToString().Replace("\n", "\r\n"));
            respStatus.Set(Pills.P(L.T("cURL copied"), Theme.Accent));
        }

        // ================= environments =================

        EnvDoc SelectedEnv()
        {
            int i = envCombo.SelectedIndex - 1;
            return i >= 0 && i < store.Envs.Count ? store.Envs[i] : null;
        }

        void RefreshEnvCombo()
        {
            loading = true;
            string want = store.Config.Str("env");
            envCombo.Items.Clear();
            envCombo.Items.Add(L.T("(no environment)"));
            int sel = 0;
            for (int i = 0; i < store.Envs.Count; i++)
            {
                envCombo.Items.Add(store.Envs[i].Name);
                if (store.Envs[i].Name == want) sel = i + 1;
            }
            envCombo.SelectedIndex = sel;
            loading = false;
        }

        void EditVars()
        {
            using (var f = new VarsForm(store, SelectedEnv(), current == null ? null : current.Doc, session))
            {
                f.ShowDialog(this);
            }
            store.Config["env"] = envCombo.SelectedIndex > 0 ? envCombo.Text : null;
            RefreshEnvCombo();
            UpdateTitle();
            if (current != null && current.IsRoot) ShowItem(current);
        }

        void NewEnv()
        {
            string name = Prompt(L.T("Environment name"), L.T("New environment"));
            if (string.IsNullOrEmpty(name)) return;
            var e = store.NewEnv(name);
            store.Config["env"] = e.Name;
            RefreshEnvCombo();
            EditVars();
        }

        // ================= files =================

        void ImportDialog()
        {
            using (var d = new OpenFileDialog { Multiselect = true, Filter = L.T("Postman files (*.json)|*.json|All files (*.*)|*.*") })
                if (d.ShowDialog(this) == DialogResult.OK) ImportFiles(d.FileNames);
        }

        void ImportFiles(string[] files)
        {
            var report = new List<string>();
            ItemRef last = null;
            foreach (string f in files)
            {
                try
                {
                    var root = Json.Parse(File.ReadAllText(f, Encoding.UTF8)) as JObj;
                    var kind = Store.Detect(root);
                    switch (kind)
                    {
                        case Store.Kind.Collection: last = ImportCollection(root, report); break;
                        case Store.Kind.Environment: ImportEnv(root, report); break;
                        case Store.Kind.Globals:
                            foreach (object o in root.Arr("values"))
                            {
                                var v = o as JObj;
                                if (v != null && v.Str("key") != null) VarList.Set(store.Globals.Values, v.Str("key"), v.Str("value") ?? "");
                            }
                            store.Save(store.Globals);
                            report.Add(L.T("Globals: ") + root.Arr("values").Count + L.T(" variables"));
                            break;
                        case Store.Kind.Dump:
                            foreach (object o in root.Arr("collections") ?? new List<object>()) { var c = o as JObj; if (c != null && Store.Detect(c) == Store.Kind.Collection) last = ImportCollection(c, report); }
                            foreach (object o in root.Arr("environments") ?? new List<object>()) { var e = o as JObj; if (e != null) ImportEnv(e, report); }
                            break;
                        default:
                            report.Add(Path.GetFileName(f) + L.T(": not a Postman collection or environment"));
                            break;
                    }
                }
                catch (Exception ex) { report.Add(Path.GetFileName(f) + ": " + ex.Message); Log.Error("import failed: " + f, ex); }
            }
            RefreshEnvCombo();
            BuildTree(last);
            if (last != null && tree.SelectedNode != null) tree.SelectedNode.Expand();
            if (report.Count > 0) MessageBox.Show(this, string.Join("\r\n", report.ToArray()), L.T("Import"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        ItemRef ImportCollection(JObj root, List<string> report)
        {
            var info = root.Obj("info");
            string schema = info == null ? "" : (info.Str("schema") ?? "");
            if (schema.Contains("v1.")) { report.Add(L.T("v1 format not supported: export as v2.1 from Postman.")); return null; }
            var tmp = new CollectionDoc { Root = root };
            string review = ImportReview.Check(root);
            if (review != null && MessageBox.Show(this, L.T("Review before importing \"") + tmp.Name + "\":\r\n\r\n" + review + "\r\n" + L.T("Import this collection?"),
                    L.T("Import review"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                report.Add(L.T("Collection \"") + tmp.Name + L.T("\": not imported (you declined after the review)"));
                Log.Info("import declined after review: " + tmp.Name);
                return null;
            }
            var existing = store.Collections.FirstOrDefault(c => c.Name == tmp.Name);
            CollectionDoc doc;
            if (existing != null && MessageBox.Show(this, L.T("A collection named \"") + tmp.Name + L.T("\" already exists. Replace it?"), "AFCMaster Dove", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                store.Replace(existing, root);
                doc = existing;
                if (current != null && current.Doc == existing) ShowEmpty();
            }
            else
            {
                doc = store.AddCollection(root);
                store.Collections.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            }
            var rr = new ItemRef(doc, doc.Root, null);
            report.Add(L.T("Collection \"") + doc.Name + "\": " + rr.AllRequests().Count() + L.T(" requests"));
            return rr;
        }

        void ImportEnv(JObj root, List<string> report)
        {
            var tmp = new EnvDoc { Root = root };
            var existing = store.Envs.FirstOrDefault(e => e.Name == tmp.Name);
            if (existing != null)
            {
                var ans = MessageBox.Show(this, L.T("An environment named \"") + tmp.Name + L.T("\" already exists. Replace its variables with the imported ones?") + "\r\n\r\n" +
                    L.T("Yes: replace   No: import as a copy   Cancel: skip") + "\r\n\r\n" +
                    L.T("Replace only if you trust the file: an environment decides where your requests and credentials go."),
                    L.T("Import environment"), MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (ans == DialogResult.Cancel) { report.Add(L.T("Environment \"") + tmp.Name + L.T("\": skipped")); return; }
                if (ans == DialogResult.Yes) { existing.Root = root; store.Save(existing); }
                else { root["name"] = tmp.Name + L.T(" (imported)"); root["id"] = Guid.NewGuid().ToString(); store.AddEnv(root); }
            }
            else store.AddEnv(root);
            if (store.Config.Str("env") == null) store.Config["env"] = tmp.Name;
            report.Add(L.T("Environment \"") + tmp.Name + "\": " + tmp.Values.Count + L.T(" variables"));
        }

        void ExportCollection()
        {
            var r = Selected;
            if (r == null) return;
            using (var d = new SaveFileDialog { FileName = Store.SafeName(r.Doc.Name) + ".postman_collection.json", Filter = "JSON|*.json" })
                if (d.ShowDialog(this) == DialogResult.OK) Store.WriteFile(d.FileName, r.Doc.Root);
        }

        void NewCollection()
        {
            string name = Prompt(L.T("Collection name"), L.T("New collection"));
            if (string.IsNullOrEmpty(name)) return;
            var d = store.NewCollection(name);
            store.Collections.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            BuildTree(new ItemRef(d, d.Root, null));
        }

        void SaveAll()
        {
            Validate();
            try { store.SaveAll(); }
            catch (Exception ex) { Log.Error("save failed", ex); MessageBox.Show(this, ex.Message, "AFCMaster Dove", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            UpdateTitle();
        }

        // Shown once, on the first start: where to get Dove safely. Dove is free and has no registration,
        // so a copy from anywhere else is never needed.
        void ShowOfficialSourceNotice()
        {
            if (store.Config["officialSourceNotice"] is bool) return;
            store.Config["officialSourceNotice"] = true;
            store.SaveConfig();
            // In the interface language, which follows Windows until the user picks one.
            MessageBox.Show(this,
                L.T("AFCMaster Dove is free: no payment, no registration, no account.") + "\r\n\r\n" +
                L.T("Get it only from the official project page or from the project's official contributors:") + "\r\n" +
                "https://github.com/afcmaster/DoveProject/releases\r\n\r\n" +
                L.T("If you are not sure where this copy came from, delete it and download it again, free, from the official page.") + "\r\n\r\n" +
                L.T("This message appears only once. The official page is always in Help → Project page."),
                L.T("Get Dove from the official page"), MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        bool updateBusy, restartAfterClose;

        // Help > Check for updates. Only runs when the user clicks it: Dove never checks on its own.
        void CheckForUpdates()
        {
            if (updateBusy) return;
            updateBusy = true;
            UseWaitCursor = true;
            RunInBackground(() => Updater.Check(), r =>
            {
                if (r.UpToDate)
                {
                    MessageBox.Show(this, L.T("You have the latest version.") + "\r\n\r\nAFCMaster Dove " + r.Current, L.T("Check for updates"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return true;
                }
                var m = r.Latest;
                var ask = MessageBox.Show(this,
                    L.T("A new version is available:") + " " + m.Version + "\r\n" + L.T("You have:") + " " + r.Current +
                    "\r\n\r\n" + L.T("The update is signed by the Dove maintainer and was verified. Download and install it now?") +
                    "\r\n\r\n" + L.T("Yes: download and install. No: open the release page. Cancel: do nothing."),
                    L.T("Check for updates"), MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (ask == DialogResult.No) { try { Process.Start(Updater.ReleasePage(m)); } catch { } return true; }
                if (ask != DialogResult.Yes) return true;
                RunInBackground(() => Updater.DownloadAndInstall(m), res =>
                {
                    if (res.SavedCopy != null)
                    {
                        MessageBox.Show(this, L.T("Dove cannot write to its own folder, so the verified new version was saved here:") + "\r\n\r\n" + res.SavedCopy +
                            "\r\n\r\n" + L.T("Close Dove and replace Dove.exe with this file."), L.T("Check for updates"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                        try { Process.Start("explorer.exe", "/select,\"" + res.SavedCopy + "\""); } catch { }
                        return true;
                    }
                    if (MessageBox.Show(this, L.T("Dove was updated to") + " " + m.Version + ".\r\n\r\n" + L.T("Restart Dove now?"),
                        L.T("Check for updates"), MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                    {
                        restartAfterClose = true;
                        Close();
                        if (!IsDisposed) restartAfterClose = false; // closing was cancelled
                    }
                    return true;
                });
                return false; // still busy: downloading
            });
        }

        // Runs work off the UI thread; done() runs on the UI thread and returns true when the update flow is over.
        void RunInBackground<T>(Func<T> work, Func<T, bool> done)
        {
            UseWaitCursor = true;
            var t = new System.Threading.Thread(() =>
            {
                T result = default(T);
                Exception error = null;
                try { result = work(); }
                catch (Exception ex) { error = ex; }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        UseWaitCursor = false;
                        bool over = true;
                        try
                        {
                            if (error != null)
                            {
                                if (!(error is UpdateException)) Log.Error("update", error);
                                else Log.Warn("update: " + error.Message);
                                MessageBox.Show(this, error.Message, L.T("Check for updates"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            }
                            else over = done(result);
                        }
                        finally { if (over) updateBusy = false; }
                    }));
                }
                catch (InvalidOperationException) { } // window already closed
            });
            t.IsBackground = true;
            t.Start();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            if (restartAfterClose)
            {
                try { Process.Start(Updater.ExePath); }
                catch (Exception ex) { Log.Error("restart after update", ex); }
            }
        }

        void OnClosing(object sender, FormClosingEventArgs e)
        {
            Validate();
            if (store.AnyDirty())
            {
                var r = MessageBox.Show(this, L.T("Save changes before exiting?"), "AFCMaster Dove", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (r == DialogResult.Cancel) { e.Cancel = true; return; }
                if (r == DialogResult.Yes) store.SaveAll();
            }
            if (WindowState == FormWindowState.Normal)
            {
                store.Config["w"] = new JNum(Width.ToString());
                store.Config["h"] = new JNum(Height.ToString());
            }
            store.Config["max"] = WindowState == FormWindowState.Maximized;
            store.Config["leftWidth"] = new JNum(mainSplit.SplitterDistance.ToString());
            store.Config["topHeight"] = new JNum((rightSplit.Panel2Collapsed && savedTop > 0 ? savedTop : rightSplit.SplitterDistance).ToString());
            store.SaveConfig();
        }

        void ReadConfig()
        {
            object v = store.Config["verifySsl"];
            if (v is bool) options.VerifySsl = (bool)v;
            v = store.Config["followRedirects"];
            if (v is bool) options.FollowRedirects = (bool)v;
            options.Certificates = ClientCerts.FromConfig(store.Config);
            string sr = store.Config.Str("scriptRequests");
            if (sr == "ask" || sr == "allow" || sr == "block") options.ScriptRequests = sr;
            int maxMb = ConfigInt("maxResponseMB", 100);
            if (maxMb >= 0) options.MaxResponseBytes = maxMb * 1024L * 1024L;
            int t = ConfigInt("timeoutMs", 30000);
            if (t > 0) options.TimeoutMs = t;
            int w = ConfigInt("w", 0), h = ConfigInt("h", 0);
            var screen = Screen.PrimaryScreen.WorkingArea;
            if (w >= 640 && h >= 420) Size = new Size(w, h);
            Size = new Size(Math.Min(Width, screen.Width), Math.Min(Height, screen.Height));
            if (store.Config.Bool("max")) WindowState = FormWindowState.Maximized;
        }

        int ConfigInt(string k, int def)
        {
            var n = store.Config[k] as JNum;
            return n == null ? def : (int)n.Value;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.Enter)) { SendOrCancel(); return true; }
            if (keyData == (Keys.Control | Keys.L) && urlPanel.Visible) { urlBox.Focus(); urlBox.SelectAll(); return true; }
            if (keyData == Keys.F2 && tree.Focused && tree.SelectedNode != null) { tree.SelectedNode.BeginEdit(); return true; }
            if (keyData == Keys.Delete && tree.Focused) { DeleteSelected(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        public static string Prompt(string title, string value)
        {
            using (var f = new Form { Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, ClientSize = new Size(L.S(360), L.S(84)), Font = new Font("Segoe UI", 9f) })
            {
                var t = new TextBox { Text = value, Location = new Point(L.S(12), L.S(12)), Width = L.S(336) };
                var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(L.S(192), L.S(46)), Width = L.S(75) };
                var cancel = new Button { Text = L.T("Cancel"), DialogResult = DialogResult.Cancel, Location = new Point(L.S(273), L.S(46)), Width = L.S(75) };
                f.Controls.AddRange(new Control[] { t, ok, cancel });
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                return f.ShowDialog() == DialogResult.OK ? t.Text.Trim() : null;
            }
        }
    }
}
