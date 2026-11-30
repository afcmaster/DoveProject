using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Dove
{
    /// <summary>
    /// Runs every request of a collection or folder in order, with scripts and tests,
    /// like the command-line runner, and shows the result of each request.
    /// </summary>
    public class RunnerForm : Form
    {
        readonly ItemRef folder;
        readonly Store store;
        readonly EnvDoc env;
        readonly Dictionary<string, string> session;
        readonly SendOptions options;
        readonly List<ItemRef> requests;

        readonly DataGridView grid;
        readonly Pills summary;
        readonly NumericUpDown iterations, delay;
        readonly CheckBox stopOnFail;
        readonly PillButton runBtn, copyBtn;
        readonly ListView testsList;
        readonly TextBox consoleBox, bodyBox;
        readonly Label detailTitle;
        readonly LinkLabel selectAll, selectNone;

        volatile bool cancel;
        volatile HttpWebRequest active;
        Thread worker;
        int done, passed, failed, errors, testsOk, testsFail;
        long totalMs;
        readonly StringBuilder report = new StringBuilder();

        sealed class RowState
        {
            public ItemRef Item;
            public RunOutcome Last;
            public int Runs;
        }

        public RunnerForm(ItemRef folder, Store store, EnvDoc env, Dictionary<string, string> session, SendOptions options)
        {
            this.folder = folder;
            this.store = store;
            this.env = env;
            this.session = session;
            this.options = options;
            requests = folder.AllRequests().ToList();

            Text = L.T("Runner") + " · " + folder.Name;
            Font = Theme.UiFont;
            BackColor = Theme.Bg;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(L.S(1100), L.S(760));
            MinimumSize = new Size(L.S(720), L.S(480));
            Icon = Art.AppIcon();
            ShowInTaskbar = false;
            KeyPreview = true;

            // ---- top card: what runs and how
            var top = new Card { Dock = DockStyle.Top, Height = L.S(108), Padding = new Padding(L.S(14), L.S(10), L.S(14), L.S(10)) };
            var title = new Label
            {
                Dock = DockStyle.Top, Height = L.S(28), Font = new Font("Segoe UI Semibold", 12f), ForeColor = Theme.Text, AutoEllipsis = true,
                Text = (folder.IsRoot ? folder.Name : folder.Doc.Name + "  ›  " + folder.PathName) + "   ·   " + requests.Count + L.T(" requests")
                     + "   ·   " + L.T("Environment") + ": " + (env == null ? L.T("(no environment)") : env.Name)
            };
            var opts = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, BackColor = Theme.Card, Padding = new Padding(0, L.S(8), 0, 0) };
            iterations = new NumericUpDown { Minimum = 1, Maximum = 1000, Value = 1, Width = L.S(70) };
            delay = new NumericUpDown { Minimum = 0, Maximum = 600000, Value = 0, Increment = 100, Width = L.S(90) };
            stopOnFail = new CheckBox { Text = L.T("Stop on first failure"), AutoSize = true, Margin = new Padding(L.S(14), L.S(6), 0, 0), BackColor = Theme.Card };
            opts.Controls.Add(OptLabel(L.T("Iterations")));
            opts.Controls.Add(iterations);
            opts.Controls.Add(OptLabel(L.T("Delay (ms)")));
            opts.Controls.Add(delay);
            opts.Controls.Add(stopOnFail);
            runBtn = new PillButton { Text = L.T("Run"), Dock = DockStyle.Right, Width = L.S(120) };
            runBtn.Click += (s, e) => { if (worker != null && worker.IsAlive) Stop(); else Start(); };
            copyBtn = new PillButton { Primary = false, Text = L.T("Copy report"), Dock = DockStyle.Right, Width = L.S(130), Font = Theme.UiFont, Enabled = false };
            copyBtn.Click += (s, e) => CopyReport();
            var buttons = new Panel { Dock = DockStyle.Right, Width = L.S(270), BackColor = Theme.Card, Padding = new Padding(0, L.S(6), 0, L.S(2)) };
            buttons.Controls.Add(copyBtn);
            buttons.Controls.Add(new Panel { Dock = DockStyle.Right, Width = L.S(10), BackColor = Theme.Card });
            buttons.Controls.Add(runBtn);
            var row = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Card };
            row.Controls.Add(opts);
            row.Controls.Add(buttons);
            top.Controls.Add(row);
            top.Controls.Add(title);

            // ---- results card
            var resultsCard = new Card { Dock = DockStyle.Fill, Padding = new Padding(L.S(10), L.S(6), L.S(10), L.S(10)) };
            summary = new Pills { Dock = DockStyle.Top, Height = L.S(40) };
            summary.Set(Pills.P(L.T("Ready to run. Untick the requests you want to skip."), Color.Empty));
            var selRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = L.S(26), BackColor = Theme.Card, Padding = new Padding(L.S(6), 0, 0, 0) };
            selectAll = new LinkLabel { Text = L.T("Select all"), AutoSize = true, LinkColor = Theme.Accent, LinkBehavior = LinkBehavior.HoverUnderline };
            selectNone = new LinkLabel { Text = L.T("Select none"), AutoSize = true, LinkColor = Theme.Accent, LinkBehavior = LinkBehavior.HoverUnderline, Margin = new Padding(L.S(14), 3, 0, 0) };
            selectAll.LinkClicked += (s, e) => SetAll(true);
            selectNone.LinkClicked += (s, e) => SetAll(false);
            selRow.Controls.Add(selectAll);
            selRow.Controls.Add(selectNone);

            grid = new DataGridView
            {
                Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
            };
            Theme.StyleGrid(grid);
            grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "on", HeaderText = "", Width = L.S(32), AutoSizeMode = DataGridViewAutoSizeColumnMode.None });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "n", HeaderText = "#", Width = L.S(40), AutoSizeMode = DataGridViewAutoSizeColumnMode.None, ReadOnly = true });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "method", HeaderText = L.T("Method"), Width = L.S(70), AutoSizeMode = DataGridViewAutoSizeColumnMode.None, ReadOnly = true });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "name", HeaderText = L.T("Request"), FillWeight = 60, ReadOnly = true });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "status", HeaderText = L.T("Status"), FillWeight = 22, ReadOnly = true });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "time", HeaderText = L.T("Time"), Width = L.S(80), AutoSizeMode = DataGridViewAutoSizeColumnMode.None, ReadOnly = true });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "size", HeaderText = L.T("Size"), Width = L.S(80), AutoSizeMode = DataGridViewAutoSizeColumnMode.None, ReadOnly = true });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "tests", HeaderText = L.T("Tests"), FillWeight = 18, ReadOnly = true });
            grid.Columns["time"].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            grid.Columns["size"].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            grid.CurrentCellDirtyStateChanged += (s, e) => { if (grid.IsCurrentCellDirty) grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            grid.SelectionChanged += (s, e) => ShowDetail();
            grid.CellFormatting += FormatCell;
            for (int i = 0; i < requests.Count; i++)
            {
                var r = requests[i];
                int k = grid.Rows.Add(true, (i + 1).ToString(CultureInfo.InvariantCulture), Pm.Method(Pm.Req(r.Item)), r.PathName.Length > 0 ? r.PathName : r.Name, "", "", "", "");
                grid.Rows[k].Tag = new RowState { Item = r };
            }

            // ---- detail of the selected row
            var detailCard = new Card { Dock = DockStyle.Fill, Padding = new Padding(L.S(10), L.S(6), L.S(10), L.S(10)) };
            detailTitle = new Label { Dock = DockStyle.Top, Height = L.S(28), ForeColor = Theme.Muted, Font = Theme.Small, AutoEllipsis = true, Padding = new Padding(L.S(4), L.S(8), 0, 0), Text = L.T("Pick a row to see its tests, console and response.") };
            var tabs = new WebTabs();
            testsList = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, BorderStyle = BorderStyle.None, HeaderStyle = ColumnHeaderStyle.Nonclickable, Font = Theme.UiFont };
            testsList.Columns.Add(L.T("Result"), L.S(110));
            testsList.Columns.Add(L.T("Test"), L.S(320));
            testsList.Columns.Add(L.T("Detail"), L.S(420));
            consoleBox = Code();
            bodyBox = Code();
            var tpT = new TabPage(L.T("Tests")); tpT.Controls.Add(testsList);
            var tpC = new TabPage("Console"); tpC.Controls.Add(consoleBox);
            var tpB = new TabPage(L.T("Response")); tpB.Controls.Add(bodyBox);
            tabs.Tabs.TabPages.AddRange(new[] { tpT, tpC, tpB });
            detailCard.Controls.Add(tabs);
            detailCard.Controls.Add(detailTitle);

            resultsCard.Controls.Add(grid);
            resultsCard.Controls.Add(selRow);
            resultsCard.Controls.Add(summary);

            var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = L.S(10), BackColor = Theme.Bg };
            split.Panel1.BackColor = Theme.Bg;
            split.Panel2.BackColor = Theme.Bg;
            split.Panel1.Controls.Add(resultsCard);
            split.Panel2.Controls.Add(detailCard);
            var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(L.S(12), L.S(10), L.S(12), L.S(12)), BackColor = Theme.Bg };
            body.Controls.Add(split);
            body.Controls.Add(new Panel { Dock = DockStyle.Top, Height = L.S(10), BackColor = Theme.Bg });
            body.Controls.Add(top);
            Controls.Add(body);
            Load += (s, e) => { try { split.SplitterDistance = split.Height * 58 / 100; } catch { } };

            FormClosing += (s, e) =>
            {
                if (worker != null && worker.IsAlive)
                {
                    Stop();
                    e.Cancel = true;
                    summary.Set(Pills.P(L.T("Stopping..."), Theme.Warn));
                    var t = new System.Windows.Forms.Timer { Interval = 300 };
                    t.Tick += (a, b) => { if (worker == null || !worker.IsAlive) { t.Stop(); t.Dispose(); Close(); } };
                    t.Start();
                }
            };
        }

        static Label OptLabel(string text)
        {
            return new Label { Text = text, AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(L.S(10), L.S(6), L.S(6), 0), BackColor = Theme.Card };
        }

        static TextBox Code()
        {
            return new TextBox
            {
                Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = Theme.Mono,
                BorderStyle = BorderStyle.None, BackColor = Theme.Card, ForeColor = Theme.Text, MaxLength = 0
            };
        }

        void SetAll(bool on)
        {
            if (worker != null && worker.IsAlive) return;
            foreach (DataGridViewRow r in grid.Rows) r.Cells["on"].Value = on;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.Enter)) { if (worker != null && worker.IsAlive) Stop(); else Start(); return true; }
            if (keyData == Keys.Escape && (worker == null || !worker.IsAlive)) { Close(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // ================= running =================

        void Start()
        {
            var rows = grid.Rows.Cast<DataGridViewRow>().Where(r => r.Cells["on"].Value is bool && (bool)r.Cells["on"].Value).ToList();
            if (rows.Count == 0) { summary.Set(Pills.P(L.T("Tick at least one request to run."), Theme.Warn)); return; }
            foreach (DataGridViewRow r in grid.Rows)
            {
                var st = (RowState)r.Tag;
                st.Last = null;
                st.Runs = 0;
                r.Cells["status"].Value = rows.Contains(r) ? L.T("waiting") : L.T("skipped");
                r.Cells["time"].Value = r.Cells["size"].Value = r.Cells["tests"].Value = "";
            }
            done = passed = failed = errors = testsOk = testsFail = 0;
            totalMs = 0;
            report.Length = 0;
            cancel = false;
            int iters = (int)iterations.Value, wait = (int)delay.Value;
            bool stopFirst = stopOnFail.Checked;
            var plan = rows.Select(r => new KeyValuePair<DataGridViewRow, RowState>(r, (RowState)r.Tag)).ToList();
            int total = plan.Count * iters;

            report.AppendLine("AFCMaster Dove " + L.Version + " runner: " + (folder.IsRoot ? folder.Name : folder.Doc.Name + "/" + folder.PathName));
            report.AppendLine(L.T("Environment") + ": " + (env == null ? L.T("(no environment)") : env.Name) + "   " + L.T("Iterations") + ": " + iters + "   " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            Log.Info("runner started: " + (folder.IsRoot ? folder.Name : folder.Doc.Name + "/" + folder.PathName) + ", " + plan.Count + " requests x " + iters + " iterations");

            SetRunning(true);
            UpdateSummary(total, false);
            worker = new Thread(() =>
            {
                bool stoppedByFailure = false;
                for (int it = 1; it <= iters && !cancel && !stoppedByFailure; it++)
                {
                    if (iters > 1) Ui(() => report.AppendLine().AppendLine(L.T("Iteration") + " " + it));
                    foreach (var p in plan)
                    {
                        if (cancel) break;
                        var row = p.Key;
                        var st = p.Value;
                        Ui(() => { row.Cells["status"].Value = L.T("running..."); grid.InvalidateRow(row.Index); });
                        RunOutcome o;
                        try { o = Exec.Run(st.Item, store, env, session, options, r => active = r); }
                        catch (Exception ex) { o = new RunOutcome { Result = new HttpResult { Error = ex.Message } }; }
                        active = null;
                        bool bad = o.Result.Error != null || o.Tests.Any(t => t.State == "fail");
                        Ui(() => Record(row, st, o, total));
                        if (bad && stopFirst) { stoppedByFailure = true; break; }
                        if (wait > 0 && !cancel)
                            for (int ms = 0; ms < wait && !cancel; ms += 50) Thread.Sleep(Math.Min(50, wait - ms));
                    }
                }
                bool wasCancelled = cancel;
                Ui(() => Finish(total, wasCancelled, stoppedByFailure));
            });
            worker.IsBackground = true;
            worker.Start();
        }

        void Ui(Action a)
        {
            try { if (!IsDisposed) Invoke(a); } catch (ObjectDisposedException) { } catch (InvalidOperationException) { }
        }

        void Stop()
        {
            cancel = true;
            var r = active;
            if (r != null) { try { r.Abort(); } catch { } }
        }

        void SetRunning(bool running)
        {
            runBtn.Text = running ? L.T("Stop") : L.T("Run");
            runBtn.Fill = running ? Theme.Bad : Theme.Accent;
            runBtn.Invalidate();
            copyBtn.Enabled = !running && report.Length > 0;
            iterations.Enabled = delay.Enabled = stopOnFail.Enabled = !running;
            grid.Columns["on"].ReadOnly = running;
            selectAll.Enabled = selectNone.Enabled = !running;
        }

        void Record(DataGridViewRow row, RowState st, RunOutcome o, int total)
        {
            st.Last = o;
            st.Runs++;
            done++;
            var r = o.Result;
            int ok = o.Tests.Count(t => t.State == "ok"), fail = o.Tests.Count(t => t.State == "fail");
            testsOk += ok;
            testsFail += fail;
            totalMs += r.Ms;
            if (r.Error != null) { errors++; row.Cells["status"].Value = L.T("Error"); }
            else
            {
                row.Cells["status"].Value = r.Status + " " + r.StatusText;
                if (fail > 0) failed++; else passed++;
            }
            row.Cells["time"].Value = r.Ms + " ms";
            row.Cells["size"].Value = r.Error != null ? "" : FormatSize(r.Body.Length);
            row.Cells["tests"].Value = o.Tests.Count == 0 ? "–" : ok + "/" + o.Tests.Count + (fail > 0 ? "  ✘" : "  ✔");
            grid.InvalidateRow(row.Index);
            if (grid.CurrentRow == row) ShowDetail();

            report.AppendLine();
            report.AppendLine("→ " + st.Item.PathName);
            if (r.Request != null) report.AppendLine("  " + r.Request.Method + " " + Log.SafeUrl(r.Request.Url));
            report.AppendLine(r.Error != null ? "  " + L.T("ERROR: ") + FirstLine(r.Error) : "  " + r.Status + " " + r.StatusText + "  " + r.Ms + " ms  " + r.Body.Length + " B");
            foreach (var t in o.Tests)
                report.AppendLine("  " + (t.State == "ok" ? "✔" : t.State == "fail" ? "✘" : "–") + " " + t.Name + (t.Detail != null ? "  (" + t.Detail + ")" : ""));
            UpdateSummary(total, false);
        }

        void Finish(int total, bool wasCancelled, bool stoppedByFailure)
        {
            SetRunning(false);
            UpdateSummary(total, true, wasCancelled ? L.T("Stopped") : stoppedByFailure ? L.T("Stopped at the first failure") : null);
            report.AppendLine();
            report.AppendLine(done + L.T(" request(s), ") + (failed + errors) + L.T(" failure(s)") + ", " + testsOk + "/" + (testsOk + testsFail) + L.T(" tests passed") + ", " + totalMs + " ms");
            copyBtn.Enabled = report.Length > 0;
            Log.Info("runner finished: " + done + " requests, " + passed + " passed, " + failed + " failed, " + errors + " errors" + (wasCancelled ? " (stopped)" : ""));
        }

        void UpdateSummary(int total, bool finished, string note = null)
        {
            var p = new List<KeyValuePair<string, Color>>();
            p.Add(Pills.P(done + " / " + total, finished ? Theme.Muted : Theme.Accent));
            if (passed > 0) p.Add(Pills.P(passed + L.T(" passed"), Theme.Ok));
            if (failed > 0) p.Add(Pills.P(failed + L.T(" failed"), Theme.Bad));
            if (errors > 0) p.Add(Pills.P(errors + L.T(" errors"), Theme.Bad));
            if (testsOk + testsFail > 0) p.Add(Pills.P(testsOk + "/" + (testsOk + testsFail) + L.T(" tests"), testsFail > 0 ? Theme.Warn : Theme.Ok));
            p.Add(Pills.P(totalMs + " ms", Theme.Muted));
            if (note != null) p.Add(Pills.P(note, Theme.Warn));
            else if (!finished) p.Add(Pills.P(L.T("Running..."), Color.Empty));
            summary.Set(p.ToArray());
        }

        void FormatCell(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0) return;
            string col = grid.Columns[e.ColumnIndex].Name;
            var st = grid.Rows[e.RowIndex].Tag as RowState;
            if (col == "method" && e.Value != null)
            {
                e.CellStyle.ForeColor = Theme.MethodColor(Convert.ToString(e.Value));
                e.CellStyle.Font = Theme.SmallBold;
            }
            else if ((col == "status" || col == "tests") && st != null && st.Last != null)
            {
                var r = st.Last.Result;
                bool fail = st.Last.Tests.Any(t => t.State == "fail");
                e.CellStyle.ForeColor = r.Error != null || fail || r.Status >= 400 ? Theme.Bad : r.Status >= 300 ? Theme.Warn : Theme.Ok;
            }
            else if (col == "status") e.CellStyle.ForeColor = Theme.Muted;
            e.CellStyle.SelectionForeColor = e.CellStyle.ForeColor;   // keep the colors on the selected row
        }

        void ShowDetail()
        {
            // the grid raises SelectionChanged while rows are added, before the detail pane exists
            if (testsList == null || detailTitle == null || consoleBox == null || bodyBox == null) return;
            var row = grid.CurrentRow;
            var st = row == null ? null : row.Tag as RowState;
            testsList.BeginUpdate();
            testsList.Items.Clear();
            if (st == null || st.Last == null)
            {
                testsList.EndUpdate();
                detailTitle.Text = st == null ? L.T("Pick a row to see its tests, console and response.") : st.Item.PathName + "   ·   " + L.T("not run yet");
                consoleBox.Text = bodyBox.Text = "";
                return;
            }
            var o = st.Last;
            foreach (var t in o.Tests)
            {
                string label = t.State == "ok" ? L.T("✔ passed") : t.State == "fail" ? L.T("✘ failed") : L.T("– skipped");
                var li = new ListViewItem(new[] { label, t.Name, t.Detail ?? "" });
                li.ForeColor = t.State == "ok" ? Theme.Ok : t.State == "fail" ? Theme.Bad : Theme.Muted;
                testsList.Items.Add(li);
            }
            testsList.EndUpdate();
            var r = o.Result;
            detailTitle.Text = st.Item.PathName + (r.Request != null ? "   ·   " + r.Request.Method + " " + Log.SafeUrl(r.Request.Url) : "");
            var con = new StringBuilder();
            foreach (string l in o.Log) con.AppendLine(l);
            if (r.Error != null) con.AppendLine(r.Error);
            consoleBox.Text = con.ToString().Replace("\r\n", "\n").Replace("\n", "\r\n");
            string text = r.Error != null ? r.Error : r.LooksBinary ? L.T("(binary content, ") + FormatSize(r.Body.Length) + ")" : r.Text;
            object v;
            if (r.Error == null && text.Length < 400000 && Json.TryParse(text, out v)) text = Json.Write(v, "  ");
            if (text.Length > 400000) text = text.Substring(0, 400000) + "\n...";
            bodyBox.Text = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
        }

        void CopyReport()
        {
            try { Clipboard.SetText(report.ToString()); summary.Set(Pills.P(L.T("Report copied"), Theme.Accent)); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "AFCMaster Dove"); }
        }

        static string FirstLine(string s)
        {
            int i = s.IndexOfAny(new[] { '\r', '\n' });
            return i < 0 ? s : s.Substring(0, i);
        }

        static string FormatSize(long n)
        {
            if (n < 1024) return n + " B";
            if (n < 1024 * 1024) return (n / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
            return (n / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        }
    }
}
