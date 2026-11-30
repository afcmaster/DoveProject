using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace Dove
{
    /// <summary>
    /// Looks at a collection before it is imported and lists what deserves a second look: scripts that send
    /// requests, addresses written inside scripts, file fields, and the hosts that auth settings send
    /// credentials to. Returns null when there is nothing to point out.
    /// </summary>
    public static class ImportReview
    {
        static readonly Regex UrlRx = new Regex(@"https?://[^\s'""`)\\]+", RegexOptions.IgnoreCase);

        sealed class Scan
        {
            public int Requests, Scripts, SendRequest, Crypto, Files;
            public readonly SortedSet<string> RequestHosts = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly SortedSet<string> ScriptHosts = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly SortedSet<string> AuthHosts = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly List<string> FileNames = new List<string>();
        }

        public static string Check(JObj root)
        {
            var sc = new Scan();
            Walk(root, sc, true);
            bool risky = sc.SendRequest > 0 || sc.Files > 0 || sc.ScriptHosts.Count > 0;
            if (!risky) return null;
            var sb = new StringBuilder();
            sb.AppendLine(sc.Requests + L.T(" requests, ") + sc.Scripts + L.T(" scripts."));
            if (sc.SendRequest > 0) sb.AppendLine("• " + sc.SendRequest + L.T(" script(s) send requests of their own (pm.sendRequest). Dove asks before each new host."));
            if (sc.ScriptHosts.Count > 0) sb.AppendLine("• " + L.T("Addresses written in scripts: ") + List(sc.ScriptHosts));
            if (sc.Files > 0) sb.AppendLine("• " + sc.Files + L.T(" file field(s) that upload a file from this computer when sent: ") + string.Join(", ", sc.FileNames.ToArray()));
            if (sc.AuthHosts.Count > 0) sb.AppendLine("• " + L.T("Auth settings send credentials to: ") + List(sc.AuthHosts));
            if (sc.RequestHosts.Count > 0) sb.AppendLine("• " + L.T("Requests go to: ") + List(sc.RequestHosts));
            if (sc.Crypto > 0) sb.AppendLine("• " + sc.Crypto + L.T(" script(s) use CryptoJS (usually request signing)."));
            sb.AppendLine();
            sb.AppendLine(L.T("If you did not write this collection or do not trust its source, open the Scripts tab of each request before running it."));
            return sb.ToString();
        }

        static string List(SortedSet<string> set)
        {
            var l = new List<string>(set);
            if (l.Count > 6) return string.Join(", ", l.GetRange(0, 6).ToArray()) + L.T(" and ") + (l.Count - 6) + L.T(" more");
            return string.Join(", ", l.ToArray());
        }

        static void Walk(JObj item, Scan sc, bool root)
        {
            ScanScripts(item, sc);
            var auth = root || item.Arr("item") != null ? item.Obj("auth") : null;
            if (auth != null) ScanAuth(auth, sc);
            var children = item.Arr("item");
            if (children != null)
            {
                foreach (object o in children) { var c = o as JObj; if (c != null) Walk(c, sc, false); }
                return;
            }
            if (root) return;
            sc.Requests++;
            var req = item["request"] as JObj;
            if (req == null) return;
            AddHost(sc.RequestHosts, Pm.UrlRaw(req));
            var ra = req.Obj("auth");
            if (ra != null) ScanAuth(ra, sc);
            var body = req.Obj("body");
            if (body == null) return;
            if (body.Str("mode") == "file")
            {
                var f = body.Obj("file");
                string src = f == null ? null : Json.AsString(f["src"]);
                if (!string.IsNullOrEmpty(src)) { sc.Files++; sc.FileNames.Add(src); }
            }
            foreach (object o in body.Arr("formdata") ?? new List<object>())
            {
                var j = o as JObj;
                if (j == null || j.Str("type") != "file" || j.Bool("disabled")) continue;
                object src = j["src"];
                var list = src as List<object>;
                string s = list != null ? (list.Count > 0 ? Json.AsString(list[0]) : null) : Json.AsString(src);
                if (!string.IsNullOrEmpty(s)) { sc.Files++; sc.FileNames.Add(s); }
            }
        }

        static void ScanScripts(JObj item, Scan sc)
        {
            foreach (string listen in new[] { "prerequest", "test" })
            {
                string code = Pm.Script(item, listen);
                if (code.Trim().Length == 0) continue;
                sc.Scripts++;
                if (code.Contains("sendRequest")) sc.SendRequest++;
                if (code.Contains("CryptoJS") || code.Contains("crypto-js")) sc.Crypto++;
                foreach (Match m in UrlRx.Matches(code)) AddHost(sc.ScriptHosts, m.Value);
            }
        }

        static void ScanAuth(JObj auth, Scan sc)
        {
            string type = auth.Str("type");
            if (type != "oauth2") return;
            foreach (string k in new[] { "accessTokenUrl", "authUrl", "refreshTokenUrl" }) AddHost(sc.AuthHosts, Pm.AuthParam(auth, k));
        }

        static void AddHost(SortedSet<string> set, string url)
        {
            if (string.IsNullOrEmpty(url) || url.Contains("{{")) return;
            Uri u;
            if (Uri.TryCreate(url.Trim(), UriKind.Absolute, out u) && (u.Scheme == "http" || u.Scheme == "https")) set.Add(u.Host);
        }
    }
}
