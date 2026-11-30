using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Dove
{
    /// <summary>Key/value grid bound straight to a Postman list (keeps fields it does not show).</summary>
    public class KvGrid : DataGridView
    {
        public enum Flag { Disabled, Enabled, None }
        readonly Flag flag;
        readonly bool typeCol;
        List<object> arr;
        bool binding;
        public event EventHandler Changed;
        public bool FixedKeys;

        public KvGrid(Flag flag, bool typeCol)
        {
            this.flag = flag;
            this.typeCol = typeCol;
            Dock = DockStyle.Fill;
            Theme.StyleGrid(this);
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            AllowUserToResizeRows = false;
            EditMode = DataGridViewEditMode.EditOnEnter;
            if (flag != Flag.None)
                Columns.Add(new DataGridViewCheckBoxColumn { Name = "on", HeaderText = "", Width = L.S(28), AutoSizeMode = DataGridViewAutoSizeColumnMode.None });
            Columns.Add(new DataGridViewTextBoxColumn { Name = "key", HeaderText = L.T("Key"), FillWeight = 40 });
            if (typeCol)
            {
                var c = new DataGridViewComboBoxColumn { Name = "type", HeaderText = L.T("Type"), Width = L.S(70), AutoSizeMode = DataGridViewAutoSizeColumnMode.None, FlatStyle = FlatStyle.Flat };
                c.Items.AddRange("text", "file");
                Columns.Add(c);
            }
            Columns.Add(new DataGridViewTextBoxColumn { Name = "value", HeaderText = L.T("Value"), FillWeight = 60 });

            CurrentCellDirtyStateChanged += (s, e) =>
            {
                if (IsCurrentCellDirty && (CurrentCell is DataGridViewCheckBoxCell || CurrentCell is DataGridViewComboBoxCell)) CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            CellValueChanged += (s, e) => Sync();
            UserDeletedRow += (s, e) => Sync();
            DefaultValuesNeeded += (s, e) =>
            {
                if (flag != Flag.None) e.Row.Cells["on"].Value = true;
                if (typeCol) e.Row.Cells["type"].Value = "text";
            };
            DataError += (s, e) => { e.ThrowException = false; };
            CellDoubleClick += OnDoubleClick;
        }

        void OnDoubleClick(object sender, DataGridViewCellEventArgs e)
        {
            if (!typeCol || e.RowIndex < 0 || Columns[e.ColumnIndex].Name != "value") return;
            var row = Rows[e.RowIndex];
            if (Convert.ToString(row.Cells["type"].Value) != "file") return;
            using (var d = new OpenFileDialog())
                if (d.ShowDialog(FindForm()) == DialogResult.OK) row.Cells["value"].Value = d.FileName;
        }

        public void Bind(List<object> list)
        {
            binding = true;
            arr = list;
            Rows.Clear();
            AllowUserToAddRows = list != null && !FixedKeys;
            AllowUserToDeleteRows = !FixedKeys;
            Columns["key"].ReadOnly = FixedKeys;
            if (list != null)
                foreach (object o in list)
                {
                    var j = o as JObj;
                    if (j == null) continue;
                    int i = Rows.Add();
                    var row = Rows[i];
                    row.Tag = j;
                    if (flag != Flag.None) row.Cells["on"].Value = VarList.IsEnabled(j);
                    row.Cells["key"].Value = j.Str("key") ?? "";
                    bool isFile = typeCol && j.Str("type") == "file";
                    if (typeCol) row.Cells["type"].Value = isFile ? "file" : "text";
                    object val = isFile ? j["src"] : j["value"];
                    var la = val as List<object>;
                    row.Cells["value"].Value = la != null ? (la.Count > 0 ? Json.AsString(la[0]) : "") : (Json.AsString(val) ?? "");
                }
            binding = false;
        }

        void Sync()
        {
            if (binding || arr == null) return;
            arr.Clear();
            foreach (DataGridViewRow row in Rows)
            {
                if (row.IsNewRow) continue;
                var j = row.Tag as JObj;
                string key = Convert.ToString(row.Cells["key"].Value) ?? "";
                string val = Convert.ToString(row.Cells["value"].Value) ?? "";
                if (j == null)
                {
                    if (key.Length == 0 && val.Length == 0) continue;
                    j = new JObj();
                    row.Tag = j;
                }
                j["key"] = key;
                bool isFile = typeCol && Convert.ToString(row.Cells["type"].Value) == "file";
                if (typeCol)
                {
                    j["type"] = isFile ? "file" : "text";
                    if (isFile) { j["src"] = val; j.Remove("value"); }
                    else { j["value"] = val; j.Remove("src"); }
                }
                else j["value"] = val;
                if (flag != Flag.None)
                {
                    object on = row.Cells["on"].Value;
                    bool enabled = on == null || (on is bool && (bool)on);
                    if (flag == Flag.Disabled)
                    {
                        if (enabled) j.Remove("disabled"); else j["disabled"] = true;
                    }
                    else
                    {
                        j["enabled"] = enabled;
                    }
                }
                arr.Add(j);
            }
            if (Changed != null) Changed(this, EventArgs.Empty);
        }
    }
}
