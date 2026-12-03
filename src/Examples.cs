using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace Dove
{
    /// <summary>Postman examples: building one from a response, masking secrets and showing saved ones.</summary>
    public static class Examples
    {
        public const string Hidden = "<hidden>";

        public static bool IsSensitiveHeader(string name)
        {
            string n = (name ?? "").Trim().ToLowerInvariant();
            switch (n)
            {
                case "authorization": case "proxy-authorization": case "cookie": case "set-cookie":
                case "x-api-key": case "api-key": case "x-auth-token":
                    return true;
            }
            return n.Contains("token") || n.Contains("secret") || n.Contains("password");
        }

        /// <summary>Body field names whose values are hidden: access_token, password, client_secret, apiKey...</summary>
        public static bool IsSensitiveField(string name)
        {
            string n = (name ?? "").ToLowerInvariant().Replace("_", "").Replace("-", "");
            if (n == "pwd" || n == "pass") return true;
            if (n == "tokentype") return false; // "Bearer", not a secret
            return n.Contains("token") || n.Contains("password") || n.Contains("passwd") || n.Contains("secret")
                || n.Contains("apikey") || n.Contains("authorization") || n.Contains("credential");
        }

        static int MaskJson(object v)
        {
            int n = 0;
            var o = v as JObj;
            if (o != null)
            {
                foreach (string k in o.Keys.ToArray())
                {
                    object x = o[k];
                    if ((x is string || x is JNum) && IsSensitiveField(k)) { o[k] = Hidden; n++; }
                    else if (x is string)
                    {
                        // a JSON or form body carried as text (echo services, logs): hide inside it too
                        string str = (string)x, masked = MaskBody(str);
                        if (!ReferenceEquals(masked, str) && masked != str) { o[k] = masked; n++; }
                    }
                    else n += MaskJson(x);
                }
                return n;
            }
            var l = v as List<object>;
            if (l != null) foreach (object x in l) n += MaskJson(x);
            return n;
        }

        /// <summary>Hides sensitive fields in a JSON or form-urlencoded body; other bodies are returned as they are.</summary>
        public static string MaskBody(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            string t = text.TrimStart();
            object v;
            if ((t.StartsWith("{") || t.StartsWith("[")) && Json.TryParse(text, out v))
                return MaskJson(v) > 0 ? Json.Write(v, "  ") : text;
            if (t.IndexOf('=') > 0 && t.IndexOfAny(new[] { ' ', '\n', '\r', '<', '{' }) < 0)
            {
                var parts = text.Split('&');
                bool changed = false;
                for (int i = 0; i < parts.Length; i++)
                {
                    int eq = parts[i].IndexOf('=');
                    if (eq > 0 && IsSensitiveField(Uri.UnescapeDataString(parts[i].Substring(0, eq).Replace("+", " "))))
                    {
                        parts[i] = parts[i].Substring(0, eq + 1) + Uri.EscapeDataString(Hidden);
                        changed = true;
                    }
                }
                if (changed) return string.Join("&", parts);
            }
            return text;
        }

        static List<object> HeaderList(IEnumerable<KeyValuePair<string, string>> headers, bool hide)
        {
            var list = new List<object>();
            if (headers == null) return list;
            foreach (var h in headers)
            {
                var o = new JObj();
                o["key"] = h.Key;
                o["value"] = hide && IsSensitiveHeader(h.Key) ? Hidden : h.Value;
                list.Add(o);
            }
            return list;
        }

        static string PreviewLanguage(HttpResult r)
        {
            string ct = (r.ContentType ?? "").ToLowerInvariant();
            if (ct.Contains("json")) return "json";
            if (ct.Contains("html")) return "html";
            if (ct.Contains("xml")) return "xml";
            string t = r.LooksBinary ? "" : (r.Text ?? "").TrimStart();
            object v;
            if ((t.StartsWith("{") || t.StartsWith("[")) && Json.TryParse(t, out v)) return "json";
            return "text";
        }

        /// <summary>Default example name: "200 OK".</summary>
        public static string DefaultName(HttpResult r)
        {
            return (r.Status + " " + (r.StatusText ?? "")).Trim();
        }

        /// <summary>Builds a Postman v2.1 example from a response.</summary>
        public static JObj Build(HttpResult r, string name, bool hide)
        {
            var ex = new JObj();
            ex["name"] = name;
            var req = r.Request;
            if (req != null)
            {
                var oreq = new JObj();
                oreq["method"] = req.Method;
                oreq["header"] = HeaderList(req.Headers, hide);
                var url = new JObj();
                url["raw"] = hide ? Log.MaskQuery(req.Url) : req.Url;
                oreq["url"] = url;
                if (req.Body != null && req.Body.Length > 0)
                {
                    var body = new JObj();
                    body["mode"] = "raw";
                    string raw = Encoding.UTF8.GetString(req.Body);
                    body["raw"] = hide ? MaskBody(raw) : raw;
                    oreq["body"] = body;
                }
                ex["originalRequest"] = oreq;
            }
            ex["status"] = r.StatusText ?? "";
            ex["code"] = new JNum(r.Status.ToString());
            ex["_postman_previewlanguage"] = PreviewLanguage(r);
            ex["header"] = HeaderList(r.Headers, hide);
            ex["cookie"] = new List<object>();
            if (!r.LooksBinary) ex["body"] = hide ? MaskBody(r.Text ?? "") : (r.Text ?? "");
            return ex;
        }

        public static List<object> Of(JObj requestItem)
        {
            return requestItem == null ? null : requestItem.Arr("response");
        }

        public static int Count(JObj requestItem)
        {
            int n = 0;
            var l = Of(requestItem);
            if (l != null) foreach (object o in l) if (o is JObj) n++;
            return n;
        }

        public static string BodyOf(JObj ex)
        {
            object b = ex["body"];
            return b == null ? "" : (Json.AsString(b) ?? "");
        }

        public static string PrettyBody(string text)
        {
            string t = (text ?? "").TrimStart();
            if (t.Length > 0 && t.Length < 4 * 1024 * 1024 && (t.StartsWith("{") || t.StartsWith("[")))
            {
                object v;
                if (Json.TryParse(text, out v)) return Json.Write(v, "  ").Replace("\r\n", "\n").Replace("\n", "\r\n");
            }
            return (text ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n");
        }

        /// <summary>Status line, headers and pretty body of a saved example.</summary>
        public static string Describe(JObj ex)
        {
            var sb = new StringBuilder();
            string code = Json.AsString(ex["code"]);
            sb.AppendLine(((code ?? "") + " " + (ex.Str("status") ?? "")).Trim());
            var hs = ex.Arr("header");
            if (hs != null)
                foreach (object o in hs)
                {
                    var h = o as JObj;
                    if (h != null) sb.AppendLine(h.Str("key") + ": " + h.Str("value"));
                }
            string body = BodyOf(ex);
            if (body.Length > 0) sb.AppendLine().Append(PrettyBody(body));
            return sb.ToString();
        }

        /// <summary>Method, URL, headers and body of the request saved with an example (empty when there is none).</summary>
        public static string DescribeRequest(JObj ex)
        {
            var q = ex.Obj("originalRequest");
            if (q == null) return "";
            var sb = new StringBuilder();
            var u = q["url"];
            string url = u is JObj ? ((JObj)u).Str("raw") : Json.AsString(u);
            sb.AppendLine(((q.Str("method") ?? "") + " " + (url ?? "")).Trim());
            var hs = q.Arr("header");
            if (hs != null)
                foreach (object o in hs)
                {
                    var h = o as JObj;
                    if (h != null) sb.AppendLine(h.Str("key") + ": " + h.Str("value"));
                }
            var b = q.Obj("body");
            string raw = b == null ? null : b.Str("raw");
            if (!string.IsNullOrEmpty(raw)) sb.AppendLine().Append(PrettyBody(raw));
            return sb.ToString();
        }

        static string Cut(string text, int bodyLines)
        {
            var lines = (text ?? "").Replace("\r\n", "\n").Split('\n');
            int blank = Array.IndexOf(lines, "");
            var outp = new List<string>();
            for (int i = 0; i < lines.Length; i++)
            {
                if (blank >= 0 && i > blank + bodyLines) { outp.Add("..."); break; }
                outp.Add(lines[i].Length > 200 ? lines[i].Substring(0, 200) + "..." : lines[i]);
            }
            return string.Join("\r\n", outp.ToArray()).TrimEnd();
        }

        /// <summary>Shows the save dialog. Returns false when cancelled.</summary>
        public static bool Ask(IWin32Window owner, HttpResult r, out string name, out bool hide)
        {
            name = null; hide = true;
            // Docked layout, so it fits at any display scale: fields on top, preview in the middle, buttons at the bottom.
            using (var f = new Form { Text = L.T("Save response as example"), FormBorderStyle = FormBorderStyle.Sizable, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, ClientSize = new Size(L.S(620), L.S(460)), MinimumSize = new Size(L.S(420), L.S(320)), Font = new Font("Segoe UI", 9f), Padding = new Padding(L.S(12)) })
            {
                var lbl = new Label { Text = L.T("Example name"), Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, 0, 0, L.S(4)) };
                var nameBox = new TextBox { Text = DefaultName(r), Dock = DockStyle.Top };
                var chk = new CheckBox { Text = L.T("Hide secrets (sensitive headers, query values, token and password fields)"), Checked = true, Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, L.S(10), 0, L.S(6)) };
                var lbl2 = new Label { Text = L.T("What will be saved"), Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, L.S(4), 0, L.S(4)) };
                var prev = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = Theme.Mono, BackColor = Theme.Card };
                var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(0, L.S(10), 0, 0) };
                var cancel = new Button { Text = L.T("Cancel"), DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(L.S(84), 0), Padding = new Padding(L.S(6), L.S(2), L.S(6), L.S(2)) };
                var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true, MinimumSize = new Size(L.S(84), 0), Padding = new Padding(L.S(6), L.S(2), L.S(6), L.S(2)) };
                bar.Controls.Add(cancel);
                bar.Controls.Add(ok);
                Action refresh = delegate
                {
                    var ex = Build(r, nameBox.Text, chk.Checked);
                    var sb = new StringBuilder();
                    string req = DescribeRequest(ex);
                    if (req.Length > 0) sb.Append(L.T("REQUEST")).Append("\r\n").Append(Cut(req, 8)).Append("\r\n\r\n");
                    sb.Append(L.T("RESPONSE")).Append("\r\n").Append(Cut(Describe(ex), 12));
                    if (r.LooksBinary) sb.Append("\r\n\r\n").Append(L.T("(binary body: not saved)"));
                    prev.Text = sb.ToString();
                };
                chk.CheckedChanged += (s, e) => refresh();
                refresh();
                f.Controls.AddRange(new Control[] { prev, bar, lbl2, chk, nameBox, lbl });
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                f.Icon = Art.AppIcon();
                f.ActiveControl = nameBox;
                if (f.ShowDialog(owner) != DialogResult.OK) return false;
                name = nameBox.Text.Trim();
                if (name.Length == 0) name = DefaultName(r);
                hide = chk.Checked;
                return true;
            }
        }
    }
}
