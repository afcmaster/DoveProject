using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Dove
{
    /// <summary>Edits variables: environments, globals, collection and session.</summary>
    public class VarsForm : Form
    {
        readonly Store store;
        readonly CollectionDoc col;
        readonly Dictionary<string, string> session;
        readonly ComboBox scope;
        readonly KvGrid grid;
        readonly PillButton rename, delete;
        readonly List<object> scopes = new List<object>();
        List<object> sessionList;

        public VarsForm(Store store, EnvDoc env, CollectionDoc col, Dictionary<string, string> session)
        {
            this.store = store;
            this.col = col;
            this.session = session;
            Text = L.T("Variables");
            Font = Theme.UiFont;
            BackColor = Theme.Card;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(L.S(720), L.S(480));
            MinimumSize = new Size(L.S(480), L.S(300));
            ShowInTaskbar = false;

            var top = new Panel { Dock = DockStyle.Top, Height = L.S(40), Padding = new Padding(L.S(8)) };
            scope = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat };
            var newBtn = new PillButton { Text = L.T("New environment"), Dock = DockStyle.Right, Width = L.S(120) };
            rename = new PillButton { Primary = false, Font = Theme.UiFont, Text = L.T("Rename"), Dock = DockStyle.Right, Width = L.S(90) };
            delete = new PillButton { Primary = false, Font = Theme.UiFont, Text = L.T("Delete"), Dock = DockStyle.Right, Width = L.S(80) };
            top.Controls.Add(scope);
            top.Controls.Add(rename);
            top.Controls.Add(delete);
            top.Controls.Add(newBtn);
            grid = new KvGrid(KvGrid.Flag.Enabled, false);
            grid.Changed += OnChanged;
            var note = new Label { Dock = DockStyle.Bottom, Height = L.S(34), ForeColor = Theme.Muted, Padding = new Padding(L.S(8), L.S(4), L.S(8), L.S(4)), Text = L.T("Lookup order: session › environment › collection › globals. Changes stay pending until File → Save all (Ctrl+S).") };
            Controls.Add(grid);
            Controls.Add(top);
            Controls.Add(note);

            Fill(env);
            scope.SelectedIndexChanged += (s, e) => Bind();
            newBtn.Click += (s, e) =>
            {
                string n = MainForm.Prompt(L.T("Environment name"), L.T("New environment"));
                if (string.IsNullOrEmpty(n)) return;
                Fill(store.NewEnv(n));
            };
            rename.Click += (s, e) =>
            {
                var d = Current as EnvDoc;
                if (d == null || d == store.Globals) return;
                string n = MainForm.Prompt(L.T("New name"), d.Name);
                if (string.IsNullOrEmpty(n)) return;
                d.Root["name"] = n;
                d.Dirty = true;
                store.SortEnvs();
                Fill(d);
            };
            delete.Click += (s, e) =>
            {
                var d = Current as EnvDoc;
                if (d == null || d == store.Globals) return;
                if (MessageBox.Show(this, L.T("Delete environment \"") + d.Name + "\"?", "AFCMaster Dove", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                store.Delete(d);
                Fill(null);
            };
        }

        object Current { get { int i = scope.SelectedIndex; return i >= 0 && i < scopes.Count ? scopes[i] : null; } }

        void Fill(EnvDoc select)
        {
            scopes.Clear();
            scope.Items.Clear();
            int sel = 0;
            foreach (var e in store.Envs)
            {
                if (e == select) sel = scopes.Count;
                scopes.Add(e);
                scope.Items.Add(L.T("Environment: ") + e.Name);
            }
            scopes.Add(store.Globals);
            scope.Items.Add(L.T("Globals"));
            if (col != null)
            {
                scopes.Add(col);
                scope.Items.Add("Collection: " + col.Name);
            }
            scopes.Add("session");
            scope.Items.Add(L.T("Session (pm.variables, until exit)"));
            scope.SelectedIndex = sel;
            Bind();
        }

        void Bind()
        {
            object c = Current;
            var env = c as EnvDoc;
            rename.Enabled = delete.Enabled = env != null && env != store.Globals;
            if (env != null) grid.Bind(env.Values);
            else if (c is CollectionDoc) grid.Bind(((CollectionDoc)c).Vars);
            else
            {
                sessionList = new List<object>();
                foreach (var kv in session)
                {
                    var j = new JObj();
                    j["key"] = kv.Key;
                    j["value"] = kv.Value;
                    sessionList.Add(j);
                }
                grid.Bind(sessionList);
            }
        }

        void OnChanged(object sender, EventArgs e)
        {
            object c = Current;
            var d = c as Doc;
            if (d != null) { d.Dirty = true; return; }
            session.Clear();
            foreach (object o in sessionList)
            {
                var j = o as JObj;
                if (j != null && !string.IsNullOrEmpty(j.Str("key")) && VarList.IsEnabled(j)) session[j.Str("key")] = j.Str("value") ?? "";
            }
        }
    }
}
