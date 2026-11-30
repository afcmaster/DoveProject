using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace Dove
{
    /// <summary>A tree item: the collection root, a folder or a request.</summary>
    public class ItemRef
    {
        public CollectionDoc Doc;
        public JObj Item;
        public ItemRef Parent;

        public ItemRef(CollectionDoc doc, JObj item, ItemRef parent) { Doc = doc; Item = item; Parent = parent; }

        public bool IsRoot { get { return Parent == null; } }
        public bool IsFolder { get { return IsRoot || Item.Arr("item") != null; } }
        public bool IsRequest { get { return !IsFolder; } }

        public string Name
        {
            get { return IsRoot ? Doc.Name : (Item.Str("name") ?? ""); }
            set { if (IsRoot) Doc.Rename(value); else Item["name"] = value; }
        }

        public string PathName
        {
            get
            {
                var parts = new List<string>();
                for (var r = this; r != null && !r.IsRoot; r = r.Parent) parts.Insert(0, r.Name);
                return string.Join("/", parts.ToArray());
            }
        }

        public IEnumerable<ItemRef> Children()
        {
            var arr = Item.Arr("item");
            if (arr == null) yield break;
            foreach (object o in arr)
            {
                var j = o as JObj;
                if (j != null) yield return new ItemRef(Doc, j, this);
            }
        }

        public IEnumerable<ItemRef> AllRequests()
        {
            foreach (var c in Children())
            {
                if (c.IsRequest) yield return c;
                else foreach (var r in c.AllRequests()) yield return r;
            }
        }

        /// <summary>Chain root → ... → this item (the order in which Postman runs scripts).</summary>
        public List<ItemRef> Chain()
        {
            var list = new List<ItemRef>();
            for (var r = this; r != null; r = r.Parent) list.Insert(0, r);
            return list;
        }
    }

    public static class Pm
    {
        public const string Schema21 = "https://schema.getpostman.com/json/collection/v2.1.0/collection.json";
        public static readonly string[] AuthTypes = { "inherit", "noauth", "bearer", "basic", "apikey", "oauth2", "ntlm", "digest" };
        public static readonly string[] BodyModes = { "none", "raw", "urlencoded", "formdata", "file", "graphql" };
        public static readonly string[] RawLangs = { "json", "text", "xml", "html", "javascript" };

        public static List<object> EnsureArr(JObj o, string k)
        {
            var a = o.Arr(k);
            if (a == null) { a = new List<object>(); o[k] = a; }
            return a;
        }

        public static JObj EnsureObj(JObj o, string k)
        {
            var x = o.Obj(k);
            if (x == null) { x = new JObj(); o[k] = x; }
            return x;
        }

        public static JObj NewRequestItem(string name)
        {
            var it = new JObj();
            it["name"] = name;
            var r = new JObj();
            r["method"] = "GET";
            r["header"] = new List<object>();
            var u = new JObj();
            u["raw"] = "";
            r["url"] = u;
            it["request"] = r;
            it["response"] = new List<object>();
            return it;
        }

        public static JObj NewFolderItem(string name)
        {
            var it = new JObj();
            it["name"] = name;
            it["item"] = new List<object>();
            return it;
        }

        // ---------- request ----------

        public static JObj Req(JObj item)
        {
            object r = item["request"];
            if (r is string)
            {
                var o = new JObj();
                o["method"] = "GET";
                o["url"] = r;
                item["request"] = o;
                return o;
            }
            var ro = r as JObj;
            if (ro == null)
            {
                ro = new JObj();
                ro["method"] = "GET";
                ro["url"] = "";
                item["request"] = ro;
            }
            return ro;
        }

        public static string Method(JObj req)
        {
            string m = req.Str("method");
            return string.IsNullOrEmpty(m) ? "GET" : m.ToUpperInvariant();
        }

        public static string UrlRaw(JObj req)
        {
            object u = req["url"];
            if (u == null) return "";
            if (u is string) return (string)u;
            var uo = u as JObj;
            if (uo == null) return "";
            string raw = uo.Str("raw");
            return raw ?? BuildRaw(uo);
        }

        static string JoinPart(object v, string sep)
        {
            var a = v as List<object>;
            if (a == null) return Json.AsString(v) ?? "";
            var parts = new List<string>();
            foreach (object x in a)
            {
                var xo = x as JObj;
                parts.Add(xo != null ? (xo.Str("value") ?? "") : (Json.AsString(x) ?? ""));
            }
            return string.Join(sep, parts.ToArray());
        }

        static string BuildRaw(JObj u)
        {
            var sb = new StringBuilder();
            string proto = u.Str("protocol");
            if (!string.IsNullOrEmpty(proto)) sb.Append(proto).Append("://");
            sb.Append(JoinPart(u["host"], "."));
            string port = u.Str("port");
            if (!string.IsNullOrEmpty(port)) sb.Append(':').Append(port);
            if (u["path"] != null)
            {
                string path = JoinPart(u["path"], "/");
                if (path.Length > 0) sb.Append('/').Append(path);
            }
            string q = QueryString(u.Arr("query"));
            if (q.Length > 0) sb.Append('?').Append(q);
            return sb.ToString();
        }

        public static JObj UrlObj(JObj req)
        {
            object u = req["url"];
            var uo = u as JObj;
            if (uo == null)
            {
                string raw = (u as string) ?? "";
                uo = new JObj();
                req["url"] = uo;
                Fill(uo, raw);
            }
            else if (uo.Str("raw") == null)
            {
                uo["raw"] = BuildRaw(uo);
            }
            return uo;
        }

        public static void SetUrlRaw(JObj req, string raw) { Fill(UrlObj(req), raw); }

        public static string QueryString(List<object> q)
        {
            if (q == null) return "";
            var parts = new List<string>();
            foreach (object o in q)
            {
                var j = o as JObj;
                if (j == null || j.Bool("disabled")) continue;
                string k = j.Str("key") ?? "";
                object v = j["value"];
                if (k.Length == 0 && v == null) continue;
                parts.Add(v == null ? k : k + "=" + Json.AsString(v));
            }
            return string.Join("&", parts.ToArray());
        }

        public static string WithoutQuery(string raw)
        {
            int i = raw.IndexOf('?');
            return i < 0 ? raw : raw.Substring(0, i);
        }

        /// <summary>Rebuilds url.raw from the query list (when the Params tab is edited).</summary>
        public static void RebuildRawFromQuery(JObj req)
        {
            var uo = UrlObj(req);
            string q = QueryString(uo.Arr("query"));
            uo["raw"] = WithoutQuery(uo.Str("raw") ?? "") + (q.Length > 0 ? "?" + q : "");
        }

        static readonly Regex PathVarRx = new Regex(@"^:([A-Za-z0-9_.\-]+)$");

        static void Fill(JObj uo, string raw)
        {
            uo["raw"] = raw;
            string rest = raw;
            string qs = null;
            int hi = rest.IndexOf('#');
            if (hi >= 0) rest = rest.Substring(0, hi);
            int qi = rest.IndexOf('?');
            if (qi >= 0) { qs = rest.Substring(qi + 1); rest = rest.Substring(0, qi); }

            string proto = null;
            int pi = rest.IndexOf("://", StringComparison.Ordinal);
            if (pi > 0) { proto = rest.Substring(0, pi); rest = rest.Substring(pi + 3); }
            int si = rest.IndexOf('/');
            string hostPart = si >= 0 ? rest.Substring(0, si) : rest;
            string pathPart = si >= 0 ? rest.Substring(si + 1) : null;
            string port = null;
            int ci = hostPart.LastIndexOf(':');
            if (ci >= 0 && ci > hostPart.LastIndexOf("}}", StringComparison.Ordinal))
            {
                port = hostPart.Substring(ci + 1);
                hostPart = hostPart.Substring(0, ci);
            }

            if (proto != null) uo["protocol"] = proto; else uo.Remove("protocol");
            var host = new List<object>();
            if (hostPart.Length > 0) foreach (string h in hostPart.Split('.')) host.Add(h);
            uo["host"] = host;
            if (port != null) uo["port"] = port; else uo.Remove("port");
            var path = new List<object>();
            if (pathPart != null) foreach (string p in pathPart.Split('/')) path.Add(p);
            if (pathPart != null) uo["path"] = path; else uo.Remove("path");

            // query: keep disabled entries (not in raw) and descriptions
            var old = uo.Arr("query") ?? new List<object>();
            var nq = new List<object>();
            if (!string.IsNullOrEmpty(qs))
            {
                foreach (string pair in qs.Split('&'))
                {
                    if (pair.Length == 0) continue;
                    int ei = pair.IndexOf('=');
                    var j = new JObj();
                    string key = ei >= 0 ? pair.Substring(0, ei) : pair;
                    j["key"] = key;
                    j["value"] = ei >= 0 ? (object)pair.Substring(ei + 1) : null;
                    var prev = VarList.Find(old, key);
                    if (prev != null && prev.Has("description")) j["description"] = prev["description"];
                    nq.Add(j);
                }
            }
            foreach (object o in old)
            {
                var j = o as JObj;
                if (j != null && j.Bool("disabled")) nq.Add(j);
            }
            if (nq.Count > 0) uo["query"] = nq; else uo.Remove("query");

            // path variables (/users/:id)
            var oldVars = uo.Arr("variable") ?? new List<object>();
            var nv = new List<object>();
            foreach (object p in path)
            {
                var m = PathVarRx.Match((string)p);
                if (!m.Success) continue;
                string key = m.Groups[1].Value;
                var prev = VarList.Find(oldVars, key);
                if (prev == null) { prev = new JObj(); prev["key"] = key; prev["value"] = ""; }
                nv.Add(prev);
            }
            if (nv.Count > 0) uo["variable"] = nv; else uo.Remove("variable");
        }

        public static List<object> Headers(JObj req)
        {
            object h = req["header"];
            if (h is string)
            {
                var list = new List<object>();
                foreach (string line in ((string)h).Split('\n'))
                {
                    int i = line.IndexOf(':');
                    if (i <= 0) continue;
                    var j = new JObj();
                    j["key"] = line.Substring(0, i).Trim();
                    j["value"] = line.Substring(i + 1).Trim();
                    list.Add(j);
                }
                req["header"] = list;
                return list;
            }
            return EnsureArr(req, "header");
        }

        // ---------- auth ----------

        public static JObj AuthHolder(ItemRef r) { return r.IsRequest ? Req(r.Item) : r.Item; }

        /// <summary>Effective auth, walking up folders to the collection. null = no auth.</summary>
        public static JObj EffectiveAuth(ItemRef r, out ItemRef from)
        {
            for (var x = r; x != null; x = x.Parent)
            {
                var a = AuthHolder(x).Obj("auth");
                if (a == null) continue;
                string t = a.Str("type");
                if (string.IsNullOrEmpty(t) || t == "inherit") continue;
                from = x;
                return t == "noauth" ? null : a;
            }
            from = null;
            return null;
        }

        /// <summary>Auth parameters always as a [{key,value}] list (v2.0 uses an object: converted).</summary>
        public static List<object> AuthParams(JObj auth)
        {
            string t = auth.Str("type") ?? "";
            object p = auth[t];
            var list = p as List<object>;
            if (list != null) return list;
            list = new List<object>();
            var po = p as JObj;
            if (po != null)
            {
                foreach (string k in po.Keys)
                {
                    var j = new JObj();
                    j["key"] = k;
                    j["value"] = po[k];
                    j["type"] = "string";
                    list.Add(j);
                }
            }
            auth[t] = list;
            return list;
        }

        public static string AuthParam(JObj auth, string key)
        {
            foreach (object o in AuthParams(auth))
            {
                var j = o as JObj;
                if (j != null && j.Str("key") == key) return j.Str("value");
            }
            return null;
        }

        /// <summary>Sets (or adds) one auth parameter, keeping Postman's [{key, value, type}] shape.</summary>
        public static void SetAuthParam(JObj auth, string key, string value)
        {
            var list = AuthParams(auth);
            foreach (object o in list)
            {
                var j = o as JObj;
                if (j != null && j.Str("key") == key) { j["value"] = value; return; }
            }
            var n = new JObj();
            n["key"] = key;
            n["value"] = value;
            n["type"] = "string";
            list.Add(n);
        }

        public static string[] AuthDefaults(string type)
        {
            switch (type)
            {
                case "bearer": return new[] { "token", "" };
                case "basic": return new[] { "username", "", "password", "" };
                case "apikey": return new[] { "key", "", "value", "", "in", "header" };
                case "oauth2": return new[] { "grant_type", "authorization_code", "authUrl", "", "accessTokenUrl", "", "clientId", "", "clientSecret", "", "scope", "", "redirect_uri", OAuth.PostmanCallback, "state", "", "username", "", "password", "", "client_authentication", "header", "challengeAlgorithm", "S256", "accessToken", "", "headerPrefix", "Bearer", "addTokenTo", "header" };
                case "ntlm": return new[] { "username", "", "password", "", "domain", "" };
                case "digest": return new[] { "username", "", "password", "" };
                default: return new string[0];
            }
        }

        /// <summary>Changes the item's auth type. inherit = remove the key (Postman's default).</summary>
        public static void SetAuthType(JObj holder, string type)
        {
            if (type == "inherit") { holder.Remove("auth"); return; }
            var a = new JObj();
            a["type"] = type;
            if (type != "noauth")
            {
                var old = holder.Obj("auth");
                var list = new List<object>();
                string[] d = AuthDefaults(type);
                for (int i = 0; i + 1 < d.Length; i += 2)
                {
                    var j = new JObj();
                    j["key"] = d[i];
                    string prev = old != null && old.Str("type") == type ? AuthParam(old, d[i]) : null;
                    j["value"] = prev ?? d[i + 1];
                    j["type"] = "string";
                    list.Add(j);
                }
                a[type] = list;
            }
            holder["auth"] = a;
        }

        // ---------- scripts ----------

        public static string Script(JObj item, string listen)
        {
            var ev = item.Arr("event");
            if (ev == null) return "";
            foreach (object o in ev)
            {
                var e = o as JObj;
                if (e == null || e.Str("listen") != listen) continue;
                if (e.Bool("disabled")) continue;
                var s = e.Obj("script");
                if (s == null) continue;
                object ex = s["exec"];
                var lines = ex as List<object>;
                if (lines != null)
                {
                    var parts = new List<string>();
                    foreach (object l in lines) parts.Add(Json.AsString(l) ?? "");
                    return string.Join("\n", parts.ToArray());
                }
                return Json.AsString(ex) ?? "";
            }
            return "";
        }

        public static void SetScript(JObj item, string listen, string text)
        {
            text = (text ?? "").Replace("\r\n", "\n");
            var ev = item.Arr("event");
            JObj found = null;
            if (ev != null)
                foreach (object o in ev)
                {
                    var e = o as JObj;
                    if (e != null && e.Str("listen") == listen) { found = e; break; }
                }
            if (text.Trim().Length == 0)
            {
                if (found != null) ev.Remove(found);
                if (ev != null && ev.Count == 0) item.Remove("event");
                return;
            }
            if (found == null)
            {
                ev = EnsureArr(item, "event");
                found = new JObj();
                found["listen"] = listen;
                ev.Add(found);
            }
            var script = EnsureObj(found, "script");
            var exec = new List<object>();
            foreach (string l in text.Split('\n')) exec.Add(l);
            script["exec"] = exec;
            if (!script.Has("type")) script["type"] = "text/javascript";
        }
    }
}
