using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Dove
{
    public class TestResult
    {
        public string Name;
        public string State; // ok | fail | skip
        public string Detail;
    }

    /// <summary>
    /// Runs the most common subset of Postman scripts without a JavaScript engine:
    /// store response values in variables, pm.test with common assertions, simple if and console.log.
    /// Anything it does not recognize is listed in the Console, never half-run silently.
    /// </summary>
    public partial class ScriptEngine
    {
        public Resolver Vars;
        public Store Store;
        public EnvDoc Env;
        public CollectionDoc Collection;
        public HttpResult Response;
        public readonly List<string> Log = new List<string>();
        public readonly List<TestResult> Tests = new List<TestResult>();
        Dictionary<string, object> aliases = new Dictionary<string, object>();
        static readonly object Unknown = new object();
        object respJson = Unknown;
        string scriptLabel = "";

        sealed class TestCtx
        {
            public int Assertions, Unknown;
            public bool Ok = true;
            public string Detail;
        }

        public void Run(string code, string label)
        {
            if (string.IsNullOrEmpty(code) || code.Trim().Length == 0) return;
            if (code.Length > 256 * 1024 || Nesting(code) > 200)
            {
                Log.Add("⚠ " + L.T("script not run: larger than 256 KB or nested more than 200 levels (") + label + ")");
                Dove.Log.Warn("script refused by size or nesting limit: " + label);
                return;
            }
            aliases = new Dictionary<string, object>();
            scriptLabel = label;
            foreach (string st in Split(StripComments(code))) Exec(st, null);
        }

        static int Nesting(string code)
        {
            int depth = 0, max = 0;
            foreach (char c in code)
            {
                if (c == '(' || c == '[' || c == '{') { if (++depth > max) max = depth; }
                else if (c == ')' || c == ']' || c == '}') depth--;
            }
            return max;
        }

        // ---------- execution ----------

        bool Exec(string s, TestCtx t)
        {
            s = s.Trim();
            while (s.EndsWith(";")) s = s.Substring(0, s.Length - 1).TrimEnd();
            if (s.Length == 0 || s == "}" || s == "})" || s == "{" || s == "'use strict'" || s == "\"use strict\"") return true;

            if (s.StartsWith("pm.test(")) { RunTest(s); return true; }
            bool? extra = ExecExtra(s, t);
            if (extra.HasValue) return extra.Value;
            if (s.StartsWith("if") && (s.Length > 2 && (s[2] == '(' || s[2] == ' '))) return RunIf(s, t);

            string args;
            if (TryCall(s, "console.log(", out args) || TryCall(s, "console.info(", out args) || TryCall(s, "console.warn(", out args) || TryCall(s, "console.error(", out args))
            {
                var parts = new List<string>();
                foreach (string a in SplitTop(args, ',')) { object v = Eval(a); parts.Add(v == Unknown ? a.Trim() : Text(v)); }
                Log.Add("console: " + string.Join(" ", parts.ToArray()));
                return true;
            }

            string[] scopes = { "environment", "collectionVariables", "globals", "variables" };
            foreach (string sc in scopes)
            {
                if (TryCall(s, "pm." + sc + ".set(", out args)) return DoSet(sc, args);
                if (TryCall(s, "pm." + sc + ".unset(", out args)) return DoUnset(sc, args);
                if (TryCall(s, "pm." + sc + ".clear(", out args)) { Log.Add("⚠ " + L.T("skipped: ") + Short(s)); return false; }
            }
            if (TryCall(s, "postman.setEnvironmentVariable(", out args)) return DoSet("environment", args);
            if (TryCall(s, "postman.setGlobalVariable(", out args)) return DoSet("globals", args);
            if (TryCall(s, "postman.clearEnvironmentVariable(", out args)) return DoUnset("environment", args);
            if (TryCall(s, "postman.clearGlobalVariable(", out args)) return DoUnset("globals", args);

            if (s.StartsWith("tests[")) return LegacyTest(s);

            bool? a2 = Assert(s, t);
            if (a2.HasValue)
            {
                if (t == null)
                {
                    Tests.Add(new TestResult { Name = Short(s), State = a2.Value ? "ok" : "fail", Detail = lastAssertDetail });
                }
                return true;
            }

            // var/let/const x = expr  or  x = expr
            string decl = s;
            foreach (string kw in new[] { "var ", "let ", "const " })
                if (decl.StartsWith(kw)) { decl = decl.Substring(kw.Length).TrimStart(); break; }
            int eq = TopIndexOf(decl, '=');
            if (eq > 0 && eq + 1 < decl.Length && decl[eq + 1] != '=' && "!<>=".IndexOf(decl[eq - 1]) < 0)
            {
                string name = decl.Substring(0, eq).Trim();
                if (IsIdent(name))
                {
                    object v = Eval(decl.Substring(eq + 1));
                    if (v != Unknown) { aliases[name] = v; return true; }
                }
            }

            Log.Add("⚠ " + L.T("not executed") + " (" + scriptLabel + "): " + Short(s));
            return false;
        }

        bool DoSet(string scope, string args)
        {
            var a = SplitTop(args, ',');
            if (a.Count < 1) return false;
            object n = Eval(a[0]);
            if (n == Unknown) { Log.Add("⚠ " + L.T("unrecognized variable name: ") + a[0].Trim()); return false; }
            string name = Text(n);
            object v = a.Count > 1 ? Eval(a[1]) : (object)"";
            if (v == Unknown)
            {
                Log.Add("⚠ " + L.T("value not evaluated for ") + name + ": " + Short(a[1]));
                return false;
            }
            string value = v == null ? "" : Text(v);
            SetVar(scope, name, value);
            Log.Add(scope + ".set(" + name + ") = " + Short(value));
            return true;
        }

        bool DoUnset(string scope, string args)
        {
            object n = Eval(args);
            if (n == Unknown) return false;
            string name = Text(n);
            switch (scope)
            {
                case "environment":
                    if (Env != null && VarList.Unset(Env.Values, name)) Env.Dirty = true;
                    break;
                case "collectionVariables":
                    if (Collection != null && VarList.Unset(Collection.Vars, name)) Collection.Dirty = true;
                    break;
                case "globals":
                    if (Store != null && VarList.Unset(Store.Globals.Values, name)) Store.Globals.Dirty = true;
                    break;
                default:
                    Vars.Session.Remove(name);
                    break;
            }
            Log.Add(scope + ".unset(" + name + ")");
            return true;
        }

        void SetVar(string scope, string name, string value)
        {
            switch (scope)
            {
                case "environment":
                    if (Env == null)
                    {
                        Vars.Session[name] = value;
                        Log.Add("⚠ " + L.T("no environment selected: ") + name + L.T(" kept for this session only"));
                        return;
                    }
                    VarList.Set(Env.Values, name, value);
                    Env.Dirty = true;
                    break;
                case "collectionVariables":
                    if (Collection == null) { Vars.Session[name] = value; return; }
                    VarList.Set(Collection.Vars, name, value);
                    Collection.Dirty = true;
                    break;
                case "globals":
                    if (Store == null) { Vars.Session[name] = value; return; }
                    VarList.Set(Store.Globals.Values, name, value);
                    Store.Globals.Dirty = true;
                    break;
                default:
                    Vars.Session[name] = value;
                    break;
            }
        }

        void RunTest(string s)
        {
            string args;
            if (!TryCall(s, "pm.test(", out args)) return;
            var a = SplitTop(args, ',');
            string name = a.Count > 0 ? Text(Eval(a[0])) : "?";
            if (a.Count > 0 && Eval(a[0]) == Unknown) name = a[0].Trim();
            string fn = a.Count > 1 ? string.Join(",", a.GetRange(1, a.Count - 1).ToArray()).Trim() : "";
            string inner = FunctionBody(fn);
            var t = new TestCtx();
            foreach (string st in Split(inner))
            {
                string x = st.Trim();
                while (x.EndsWith(";")) x = x.Substring(0, x.Length - 1).TrimEnd();
                if (x.Length == 0) continue;
                bool? r = Assert(x, t);
                if (r.HasValue)
                {
                    t.Assertions++;
                    if (!r.Value && t.Ok) { t.Ok = false; t.Detail = lastAssertDetail; }
                    continue;
                }
                if (!Exec(x, t)) t.Unknown++;
            }
            var res = new TestResult { Name = name };
            if (!t.Ok) { res.State = "fail"; res.Detail = t.Detail; }
            else if (t.Assertions == 0 && t.Unknown > 0) { res.State = "skip"; res.Detail = L.T("assertions not recognized (see Console)"); }
            else
            {
                res.State = "ok";
                if (t.Unknown > 0) res.Detail = t.Unknown + L.T(" line(s) not evaluated");
            }
            Tests.Add(res);
        }

        static string FunctionBody(string fn)
        {
            int arrow = TopIndexOfStr(fn, "=>");
            int fi = fn.IndexOf('{');
            if (arrow >= 0 && (fi < 0 || fi > arrow))
            {
                string after = fn.Substring(arrow + 2).Trim();
                if (after.StartsWith("{") && after.EndsWith("}")) return after.Substring(1, after.Length - 2);
                return after;
            }
            int li = fn.LastIndexOf('}');
            if (fi >= 0 && li > fi) return fn.Substring(fi + 1, li - fi - 1);
            return "";
        }

        bool LegacyTest(string s)
        {
            // tests["name"] = expression
            int close = MatchClose(s, 5);
            if (close < 0) return false;
            object n = Eval(s.Substring(6, close - 6));
            string rest = s.Substring(close + 1).Trim();
            if (!rest.StartsWith("=")) return false;
            bool? c = Cond(rest.Substring(1));
            var tr = new TestResult { Name = n == Unknown ? "?" : Text(n) };
            if (!c.HasValue) { tr.State = "skip"; tr.Detail = L.T("expression not recognized"); }
            else tr.State = c.Value ? "ok" : "fail";
            Tests.Add(tr);
            return true;
        }

        bool RunIf(string s, TestCtx t)
        {
            int open = s.IndexOf('(');
            int close = MatchClose(s, open);
            if (open < 0 || close < 0) return false;
            bool? c = Cond(s.Substring(open + 1, close - open - 1));
            string rest = s.Substring(close + 1).Trim();
            string thenPart, elsePart = null;
            if (rest.StartsWith("{"))
            {
                int e = MatchClose(rest, 0);
                if (e < 0) return false;
                thenPart = rest.Substring(1, e - 1);
                string after = rest.Substring(e + 1).Trim();
                if (after.StartsWith("else")) elsePart = after.Substring(4).Trim();
            }
            else
            {
                thenPart = rest;
            }
            if (!c.HasValue)
            {
                Log.Add("⚠ " + L.T("condition not evaluated, if block skipped: ") + Short(s.Substring(0, close + 1)));
                return false;
            }
            string branch = c.Value ? thenPart : elsePart;
            if (branch == null) return true;
            if (branch.StartsWith("{") && branch.EndsWith("}")) branch = branch.Substring(1, branch.Length - 2);
            bool all = true;
            if (branch.TrimStart().StartsWith("if")) return Exec(branch, t);
            foreach (string st in Split(branch)) all &= Exec(st, t);
            return all;
        }

        // ---------- assertions ----------

        string lastAssertDetail;

        bool? Assert(string s, TestCtx t)
        {
            if (s.StartsWith("pm.response.to."))
            {
                var words = SplitTop(s.Substring("pm.response.to.".Length), '.');
                bool neg = words.Contains("not");
                string last = words[words.Count - 1];
                string verb = last, arg = null;
                int p = last.IndexOf('(');
                if (p >= 0) { verb = last.Substring(0, p); int c = MatchClose(last, p); arg = c > p ? last.Substring(p + 1, c - p - 1) : ""; }
                bool? r = null;
                int code = Response == null ? 0 : Response.Status;
                switch (verb)
                {
                    case "status":
                        {
                            object v = Eval(arg ?? "");
                            if (v == Unknown) return null;
                            if (v is JNum) r = code == (int)((JNum)v).Value;
                            else r = string.Equals(Text(v), Response == null ? "" : Response.StatusText, StringComparison.OrdinalIgnoreCase);
                            lastAssertDetail = L.T("expected status ") + Text(v) + L.T(", got ") + code;
                            break;
                        }
                    case "ok": r = code >= 200 && code < 300; lastAssertDetail = "status " + code; break;
                    case "success": r = code >= 200 && code < 300; lastAssertDetail = "status " + code; break;
                    case "error": r = code >= 400; lastAssertDetail = "status " + code; break;
                    case "clientError": r = code >= 400 && code < 500; lastAssertDetail = "status " + code; break;
                    case "serverError": r = code >= 500; lastAssertDetail = "status " + code; break;
                    case "json": r = RespJson() != Unknown; lastAssertDetail = L.T("body is not JSON"); break;
                    case "header":
                        {
                            var ha = SplitTop(arg ?? "", ',');
                            object hn = ha.Count > 0 ? Eval(ha[0]) : Unknown;
                            if (hn == Unknown || Response == null) return null;
                            string hv = Response.Header(Text(hn));
                            if (ha.Count > 1) { object ev = Eval(ha[1]); if (ev == Unknown) return null; r = hv == Text(ev); }
                            else r = hv != null;
                            lastAssertDetail = L.T("header ") + Text(hn) + " = " + (hv ?? "(missing)");
                            break;
                        }
                    default: return null;
                }
                if (neg) r = !r.Value;
                return r;
            }

            if (s.StartsWith("pm.expect("))
            {
                int close = MatchClose(s, "pm.expect".Length);
                if (close < 0) return null;
                var ea = SplitTop(s.Substring(10, close - 10), ',');
                object actual = ea.Count > 0 ? Eval(ea[0]) : Unknown;
                if (actual == Unknown) return null;
                string chain = s.Substring(close + 1).TrimStart('.');
                var words = SplitTop(chain, '.');
                if (words.Count == 0) return null;
                bool neg = words.Contains("not");
                string last = words[words.Count - 1];
                string verb = last, arg = null;
                int p = last.IndexOf('(');
                if (p >= 0) { verb = last.Substring(0, p); int c = MatchClose(last, p); arg = c > p ? last.Substring(p + 1, c - p - 1) : ""; }
                // "at.least(5)", "to.have.lengthOf(3)" etc.: the verb is the last word
                bool? r = Check(verb, actual, arg, words);
                if (!r.HasValue) return null;
                if (neg) r = !r.Value;
                if (!r.Value && lastAssertDetail == null) lastAssertDetail = Short(s);
                return r;
            }
            return null;
        }

        bool? Check(string verb, object actual, string arg, List<string> words)
        {
            object expected = arg == null ? null : Eval(SplitTop(arg, ',').Count > 0 ? SplitTop(arg, ',')[0] : "");
            if (arg != null && expected == Unknown) return null;
            lastAssertDetail = L.T("value: ") + Short(Text(actual)) + (arg != null ? L.T(", expected: ") + Short(Text(expected)) : "");
            double a, b;
            switch (verb)
            {
                case "equal": case "equals": case "eq": case "eql": case "eqls":
                    return Same(actual, expected);
                case "above": case "gt": case "greaterThan":
                    return Num(actual, out a) && Num(expected, out b) ? a > b : (bool?)null;
                case "below": case "lt": case "lessThan":
                    return Num(actual, out a) && Num(expected, out b) ? a < b : (bool?)null;
                case "least": case "gte":
                    return Num(actual, out a) && Num(expected, out b) ? a >= b : (bool?)null;
                case "most": case "lte":
                    return Num(actual, out a) && Num(expected, out b) ? a <= b : (bool?)null;
                case "include": case "includes": case "contain": case "contains":
                    {
                        var list = actual as List<object>;
                        if (list != null) { foreach (object x in list) if (Same(x, expected)) return true; return false; }
                        var o = actual as JObj;
                        if (o != null && expected is JObj) { foreach (string k in ((JObj)expected).Keys) if (!Same(o[k], ((JObj)expected)[k])) return false; return true; }
                        return Text(actual).Contains(Text(expected));
                    }
                case "property":
                    {
                        var o = actual as JObj;
                        if (o == null) return false;
                        var pa = SplitTop(arg ?? "", ',');
                        string key = Text(expected);
                        if (!o.Has(key)) return false;
                        if (pa.Count > 1) { object pv = Eval(pa[1]); if (pv == Unknown) return null; return Same(o[key], pv); }
                        return true;
                    }
                case "lengthOf": case "length":
                    {
                        if (arg == null) return null;
                        int len = actual is List<object> ? ((List<object>)actual).Count : Text(actual).Length;
                        return Num(expected, out b) && len == (int)b;
                    }
                case "a": case "an":
                    return TypeName(actual) == Text(expected).ToLowerInvariant();
                case "oneOf":
                    {
                        var list = expected as List<object>;
                        if (list == null) return null;
                        foreach (object x in list) if (Same(actual, x)) return true;
                        return false;
                    }
                case "ok": return Truthy(actual);
                case "true": return actual is bool && (bool)actual;
                case "false": return actual is bool && !(bool)actual;
                case "null": return actual == null;
                case "undefined": return actual == null;
                case "exist": return actual != null;
                case "empty":
                    {
                        if (actual is List<object>) return ((List<object>)actual).Count == 0;
                        if (actual is JObj) return ((JObj)actual).Keys.Count == 0;
                        return Text(actual).Length == 0;
                    }
                default: return null;
            }
        }

        static string TypeName(object v)
        {
            if (v == null) return "null";
            if (v is string) return "string";
            if (v is JNum) return "number";
            if (v is bool) return "boolean";
            if (v is List<object>) return "array";
            if (v is JObj) return "object";
            return "object";
        }

        bool? Cond(string e)
        {
            e = StripParens(e.Trim());
            int i;
            string op = FindCmp(e, out i);
            if (op == "&&" || op == "||")
            {
                bool? l = Cond(e.Substring(0, i)), r = Cond(e.Substring(i + 2));
                if (!l.HasValue || !r.HasValue) return null;
                return op == "&&" ? l.Value && r.Value : l.Value || r.Value;
            }
            if (op != null)
            {
                object a = Eval(e.Substring(0, i)), b = Eval(e.Substring(i + op.Length));
                if (a == Unknown || b == Unknown) return null;
                double x, y;
                switch (op)
                {
                    case "===": case "==": return Same(a, b) || (op == "==" && Text(a) == Text(b));
                    case "!==": case "!=": return !(Same(a, b) || (op == "!=" && Text(a) == Text(b)));
                    case ">=": return Num(a, out x) && Num(b, out y) ? x >= y : (bool?)null;
                    case "<=": return Num(a, out x) && Num(b, out y) ? x <= y : (bool?)null;
                    case ">": return Num(a, out x) && Num(b, out y) ? x > y : (bool?)null;
                    case "<": return Num(a, out x) && Num(b, out y) ? x < y : (bool?)null;
                }
            }
            if (e.StartsWith("!")) { bool? n = Cond(e.Substring(1)); return n.HasValue ? !n.Value : (bool?)null; }
            object v = Eval(e);
            if (v == Unknown) return null;
            return Truthy(v);
        }

        static string FindCmp(string s, out int idx)
        {
            // look for && and || first, then comparisons, always outside quotes and parentheses
            foreach (var group in new[] { new[] { "||" }, new[] { "&&" }, new[] { "===", "!==", "==", "!=", ">=", "<=", ">", "<" } })
            {
                int depth = 0; char q = '\0';
                for (int i = 0; i < s.Length; i++)
                {
                    char c = s[i];
                    if (q != '\0') { if (c == '\\') i++; else if (c == q) q = '\0'; continue; }
                    if (c == '\'' || c == '"' || c == '`') { q = c; continue; }
                    if ("([{".IndexOf(c) >= 0) depth++;
                    else if (")]}".IndexOf(c) >= 0) depth--;
                    else if (depth == 0)
                        foreach (string op in group)
                            if (string.CompareOrdinal(s, i, op, 0, op.Length) == 0)
                            {
                                if (op == ">" && i > 0 && s[i - 1] == '=') continue;
                                idx = i;
                                return op;
                            }
                }
            }
            idx = -1;
            return null;
        }

        // ---------- expression evaluation ----------

        object RespJson()
        {
            if (respJson == Unknown && Response != null)
            {
                object v;
                if (Json.TryParse(Response.Text, out v)) respJson = v;
            }
            return respJson;
        }

        object Eval(string e)
        {
            e = StripParens((e ?? "").Trim());
            if (e.Length == 0) return Unknown;

            var plus = SplitTop(e, '+');
            if (plus.Count > 1 && !plus.Exists(x => x.Trim().Length == 0))
            {
                var vals = new List<object>();
                foreach (string part in plus) { object v = Eval(part); if (v == Unknown) return Unknown; vals.Add(v); }
                bool allNum = vals.TrueForAll(v => v is JNum);
                if (allNum)
                {
                    double sum = 0;
                    foreach (object v in vals) sum += ((JNum)v).Value;
                    return new JNum(sum.ToString(CultureInfo.InvariantCulture));
                }
                var sb = new StringBuilder();
                foreach (object v in vals) sb.Append(Text(v));
                return sb.ToString();
            }

            char c0 = e[0];
            if ((c0 == '\'' || c0 == '"' || c0 == '`'))
            {
                int end = StringEnd(e, 0);
                if (end == e.Length - 1) return Unquote(e);
                if (end > 0) return Access(Unquote(e.Substring(0, end + 1)), e.Substring(end + 1));
            }
            double num;
            if (double.TryParse(e, NumberStyles.Float, CultureInfo.InvariantCulture, out num)) return new JNum(e);
            if (e == "true") return true;
            if (e == "false") return false;
            if (e == "null" || e == "undefined") return null;
            if (e.StartsWith("[") && e.EndsWith("]") && MatchClose(e, 0) == e.Length - 1)
            {
                var list = new List<object>();
                foreach (string part in SplitTop(e.Substring(1, e.Length - 2), ','))
                {
                    if (part.Trim().Length == 0) continue;
                    object v = Eval(part);
                    if (v == Unknown) return Unknown;
                    list.Add(v);
                }
                return list;
            }

            object lit = EvalLiteral(e);
            if (lit != Unknown) return lit;

            string rest;
            object b = Base(e, out rest);
            if (b == Unknown) return Unknown;
            return Access(b, rest);
        }

        object Base(string e, out string rest)
        {
            rest = "";
            string args;
            string[,] simple = {
                { "pm.response.json()", "json" }, { "JSON.parse(responseBody)", "json" }, { "JSON.parse(pm.response.text())", "json" },
                { "pm.response.text()", "text" }, { "responseBody", "text" },
                { "pm.response.code", "code" }, { "responseCode.code", "code" }, { "pm.response.status", "status" },
                { "pm.response.responseTime", "time" }, { "responseTime", "time" }, { "pm.response.responseSize", "size" },
                { "Date.now()", "now" }, { "new Date().getTime()", "now" }, { "new Date().toISOString()", "iso" },
                { "pm.info.requestName", "reqname" }, { "pm.environment.name", "envname" },
            };
            for (int i = 0; i < simple.GetLength(0); i++)
            {
                string p = simple[i, 0];
                if (!e.StartsWith(p)) continue;
                string tail = e.Substring(p.Length);
                if (tail.Length > 0 && (char.IsLetterOrDigit(tail[0]) || tail[0] == '_')) continue;
                rest = tail;
                switch (simple[i, 1])
                {
                    case "json": return RespJson();
                    case "text": return Response == null ? Unknown : (object)Response.Text;
                    case "code": return Response == null ? Unknown : new JNum(Response.Status.ToString(CultureInfo.InvariantCulture));
                    case "status": return Response == null ? Unknown : (object)Response.StatusText;
                    case "time": return Response == null ? Unknown : new JNum(Response.Ms.ToString(CultureInfo.InvariantCulture));
                    case "size": return Response == null ? Unknown : new JNum(Response.Body.Length.ToString(CultureInfo.InvariantCulture));
                    case "now": return new JNum(((long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds).ToString(CultureInfo.InvariantCulture));
                    case "iso": return DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
                    case "reqname": return Unknown;
                    case "envname": return Env == null ? null : Env.Name;
                }
            }

            string after;
            if (CallPrefix(e, "pm.response.headers.get(", out args, out after) || CallPrefix(e, "postman.getResponseHeader(", out args, out after))
            {
                rest = after;
                object n = Eval(args);
                if (n == Unknown || Response == null) return Unknown;
                return Response.Header(Text(n));
            }
            foreach (string sc in new[] { "environment", "collectionVariables", "globals", "variables" })
            {
                if (CallPrefix(e, "pm." + sc + ".get(", out args, out after))
                {
                    rest = after;
                    object n = Eval(args);
                    if (n == Unknown) return Unknown;
                    return GetVar(sc, Text(n));
                }
                if (CallPrefix(e, "pm." + sc + ".has(", out args, out after))
                {
                    rest = after;
                    object n = Eval(args);
                    if (n == Unknown) return Unknown;
                    return GetVar(sc, Text(n)) != null;
                }
            }
            if (CallPrefix(e, "postman.getEnvironmentVariable(", out args, out after)) { rest = after; object n = Eval(args); return n == Unknown ? Unknown : GetVar("environment", Text(n)); }
            if (CallPrefix(e, "postman.getGlobalVariable(", out args, out after)) { rest = after; object n = Eval(args); return n == Unknown ? Unknown : GetVar("globals", Text(n)); }
            if (CallPrefix(e, "pm.variables.replaceIn(", out args, out after)) { rest = after; object n = Eval(args); return n == Unknown ? Unknown : Vars.Resolve(Text(n)); }
            if (CallPrefix(e, "JSON.parse(", out args, out after))
            {
                rest = after;
                object n = Eval(args);
                object parsed;
                if (n == Unknown || !Json.TryParse(Text(n), out parsed)) return Unknown;
                return parsed;
            }
            if (CallPrefix(e, "JSON.stringify(", out args, out after))
            {
                rest = after;
                var a = SplitTop(args, ',');
                object n = Eval(a[0]);
                return n == Unknown ? Unknown : Json.Write(n, a.Count > 2 ? "  " : null);
            }
            if (CallPrefix(e, "String(", out args, out after)) { rest = after; object n = Eval(args); return n == Unknown ? Unknown : Text(n); }
            if (CallPrefix(e, "Number(", out args, out after) || CallPrefix(e, "parseInt(", out args, out after) || CallPrefix(e, "parseFloat(", out args, out after))
            {
                rest = after;
                object n = Eval(SplitTop(args, ',')[0]);
                double d;
                if (n == Unknown || !double.TryParse(Text(n), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return Unknown;
                if (e.StartsWith("parseInt")) d = Math.Truncate(d);
                return new JNum(d.ToString(CultureInfo.InvariantCulture));
            }
            if (CallPrefix(e, "encodeURIComponent(", out args, out after)) { rest = after; object n = Eval(args); return n == Unknown ? Unknown : Uri.EscapeDataString(Text(n)); }
            if (CallPrefix(e, "btoa(", out args, out after)) { rest = after; object n = Eval(args); return n == Unknown ? Unknown : Convert.ToBase64String(Encoding.UTF8.GetBytes(Text(n))); }
            if (CallPrefix(e, "atob(", out args, out after))
            {
                rest = after;
                object n = Eval(args);
                try { return n == Unknown ? Unknown : Encoding.UTF8.GetString(Convert.FromBase64String(Text(n))); }
                catch { return Unknown; }
            }

            string extraRest;
            object ext = BaseExtra(e, out extraRest);
            if (ext != Unknown) { rest = extraRest; return ext; }

            // local identifier (var jsonData = pm.response.json())
            int k = 0;
            while (k < e.Length && (char.IsLetterOrDigit(e[k]) || e[k] == '_' || e[k] == '$')) k++;
            if (k > 0)
            {
                string id = e.Substring(0, k);
                object v;
                if (aliases.TryGetValue(id, out v)) { rest = e.Substring(k); return v; }
            }
            return Unknown;
        }

        object GetVar(string scope, string name)
        {
            string v;
            switch (scope)
            {
                case "environment": if (Env != null && VarList.TryGet(Env.Values, name, out v)) return v; return null;
                case "collectionVariables": if (Collection != null && VarList.TryGet(Collection.Vars, name, out v)) return v; return null;
                case "globals": if (Store != null && VarList.TryGet(Store.Globals.Values, name, out v)) return v; return null;
                default: if (Vars.TryLookup(name, out v)) return v; return null;
            }
        }

        object Access(object cur, string chain)
        {
            string s = chain.Trim();
            while (s.Length > 0)
            {
                if (cur == Unknown) return Unknown;
                if (s.StartsWith("?.")) s = s.Substring(1);
                if (s[0] == '.')
                {
                    int k = 1;
                    while (k < s.Length && (char.IsLetterOrDigit(s[k]) || s[k] == '_' || s[k] == '$')) k++;
                    string id = s.Substring(1, k - 1);
                    s = s.Substring(k);
                    if (s.StartsWith("("))
                    {
                        int c = MatchClose(s, 0);
                        if (c < 0) return Unknown;
                        string a = s.Substring(1, c - 1);
                        s = s.Substring(c + 1);
                        cur = Method(cur, id, a);
                        continue;
                    }
                    object pv;
                    if (TryProp(cur, id, out pv)) { cur = pv; continue; }
                    if (id == "length" && !(cur is JObj))
                    {
                        if (cur is List<object>) cur = new JNum(((List<object>)cur).Count.ToString(CultureInfo.InvariantCulture));
                        else if (cur is string) cur = new JNum(((string)cur).Length.ToString(CultureInfo.InvariantCulture));
                        else return Unknown;
                        continue;
                    }
                    var o = cur as JObj;
                    if (o == null) return cur == null ? Unknown : Unknown;
                    cur = o[id];
                    continue;
                }
                if (s[0] == '[')
                {
                    int c = MatchClose(s, 0);
                    if (c < 0) return Unknown;
                    object idx = Eval(s.Substring(1, c - 1));
                    s = s.Substring(c + 1);
                    if (idx == Unknown) return Unknown;
                    var list = cur as List<object>;
                    if (list != null && idx is JNum)
                    {
                        int i = (int)((JNum)idx).Value;
                        cur = i >= 0 && i < list.Count ? list[i] : null;
                        continue;
                    }
                    var o = cur as JObj;
                    if (o != null) { cur = o[Text(idx)]; continue; }
                    return Unknown;
                }
                return Unknown;
            }
            return cur;
        }

        object Method(object cur, string name, string args)
        {
            object special;
            if (TryMethod(cur, name, args, out special)) return special;
            switch (name)
            {
                case "toString": return Text(cur);
                case "trim": return Text(cur).Trim();
                case "toLowerCase": return Text(cur).ToLowerInvariant();
                case "toUpperCase": return Text(cur).ToUpperInvariant();
                case "json":
                    {
                        object v;
                        return Json.TryParse(Text(cur), out v) ? v : Unknown;
                    }
                case "includes":
                    {
                        object a = Eval(args);
                        if (a == Unknown) return Unknown;
                        var list = cur as List<object>;
                        if (list != null) { foreach (object x in list) if (Same(x, a)) return true; return false; }
                        return Text(cur).Contains(Text(a));
                    }
                case "split":
                    {
                        object a = Eval(args);
                        if (a == Unknown) return Unknown;
                        var list = new List<object>();
                        foreach (string part in Text(cur).Split(new[] { Text(a) }, StringSplitOptions.None)) list.Add(part);
                        return list;
                    }
                case "replace":
                    {
                        var a = SplitTop(args, ',');
                        if (a.Count != 2) return Unknown;
                        object x = Eval(a[0]), y = Eval(a[1]);
                        if (x == Unknown || y == Unknown) return Unknown;
                        string str = Text(cur), find = Text(x);
                        int i = str.IndexOf(find, StringComparison.Ordinal);
                        return i < 0 ? str : str.Substring(0, i) + Text(y) + str.Substring(i + find.Length);
                    }
                case "substring":
                case "slice":
                    {
                        var a = SplitTop(args, ',');
                        string str = Text(cur);
                        double st, en = str.Length;
                        if (a.Count < 1 || !Num(Eval(a[0]), out st)) return Unknown;
                        if (a.Count > 1 && !Num(Eval(a[1]), out en)) return Unknown;
                        int s0 = Math.Max(0, Math.Min(str.Length, (int)st)), e0 = Math.Max(s0, Math.Min(str.Length, (int)en));
                        return str.Substring(s0, e0 - s0);
                    }
                default: return Unknown;
            }
        }

        // ---------- helpers ----------

        static bool Truthy(object v)
        {
            if (v == null || v == Unknown) return false;
            if (v is bool) return (bool)v;
            if (v is JNum) return ((JNum)v).Value != 0;
            if (v is string) return ((string)v).Length > 0;
            return true;
        }

        static bool Num(object v, out double d)
        {
            d = 0;
            if (v is JNum) { d = ((JNum)v).Value; return true; }
            if (v is string) return double.TryParse((string)v, NumberStyles.Float, CultureInfo.InvariantCulture, out d);
            return false;
        }

        static bool Same(object a, object b)
        {
            if (a == null || b == null) return a == null && b == null;
            double x, y;
            if (a is JNum && b is JNum && Num(a, out x) && Num(b, out y)) return x == y;
            if (a.GetType() != b.GetType()) return false;
            return Json.Write(a, null) == Json.Write(b, null);
        }

        public static string Text(object v)
        {
            string st = SpecialText(v);
            if (st != null) return st;
            if (v == null) return "";
            if (v == Unknown) return "?";
            return Json.AsString(v);
        }

        static string Short(string s)
        {
            s = (s ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            return s.Length > 90 ? s.Substring(0, 87) + "..." : s;
        }

        static bool IsIdent(string s)
        {
            if (s.Length == 0 || char.IsDigit(s[0])) return false;
            foreach (char c in s) if (!(char.IsLetterOrDigit(c) || c == '_' || c == '$')) return false;
            return true;
        }

        static string StripParens(string e)
        {
            while (e.StartsWith("(") && MatchClose(e, 0) == e.Length - 1) e = e.Substring(1, e.Length - 2).Trim();
            return e;
        }

        static bool TryCall(string s, string prefix, out string args)
        {
            string after;
            if (CallPrefix(s, prefix, out args, out after) && after.Trim().Length == 0) return true;
            args = null;
            return false;
        }

        static bool CallPrefix(string s, string prefix, out string args, out string after)
        {
            args = null; after = null;
            if (!s.StartsWith(prefix)) return false;
            int open = prefix.Length - 1;
            int close = MatchClose(s, open);
            if (close < 0) return false;
            args = s.Substring(open + 1, close - open - 1);
            after = s.Substring(close + 1);
            return true;
        }

        static int StringEnd(string s, int start)
        {
            char q = s[start];
            for (int i = start + 1; i < s.Length; i++)
            {
                if (s[i] == '\\') { i++; continue; }
                if (s[i] == q) return i;
            }
            return -1;
        }

        string Unquote(string lit)
        {
            char q = lit[0];
            string body = lit.Substring(1, lit.Length - 2);
            var sb = new StringBuilder();
            for (int i = 0; i < body.Length; i++)
            {
                char c = body[i];
                if (c == '\\' && i + 1 < body.Length)
                {
                    char n = body[++i];
                    switch (n)
                    {
                        case 'n': sb.Append('\n'); break;
                        case 't': sb.Append('\t'); break;
                        case 'r': sb.Append('\r'); break;
                        default: sb.Append(n); break;
                    }
                    continue;
                }
                if (q == '`' && c == '$' && i + 1 < body.Length && body[i + 1] == '{')
                {
                    int close = MatchClose(body, i + 1);
                    if (close > 0)
                    {
                        object v = Eval(body.Substring(i + 2, close - i - 2));
                        sb.Append(v == Unknown ? "?" : Text(v));
                        i = close;
                        continue;
                    }
                }
                sb.Append(c);
            }
            return sb.ToString();
        }

        /// <summary>Index of the bracket that closes s[open]: ( [ {.</summary>
        static int MatchClose(string s, int open)
        {
            if (open < 0 || open >= s.Length) return -1;
            int depth = 0; char q = '\0';
            for (int i = open; i < s.Length; i++)
            {
                char c = s[i];
                if (q != '\0') { if (c == '\\') i++; else if (c == q) q = '\0'; continue; }
                if (c == '\'' || c == '"' || c == '`') { q = c; continue; }
                if (c == '(' || c == '[' || c == '{') depth++;
                else if (c == ')' || c == ']' || c == '}') { depth--; if (depth == 0) return i; }
            }
            return -1;
        }

        static int TopIndexOf(string s, char target)
        {
            int depth = 0; char q = '\0';
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (q != '\0') { if (c == '\\') i++; else if (c == q) q = '\0'; continue; }
                if (c == '\'' || c == '"' || c == '`') { q = c; continue; }
                if (c == '(' || c == '[' || c == '{') depth++;
                else if (c == ')' || c == ']' || c == '}') depth--;
                else if (depth == 0 && c == target) return i;
            }
            return -1;
        }

        static int TopIndexOfStr(string s, string target)
        {
            int depth = 0; char q = '\0';
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (q != '\0') { if (c == '\\') i++; else if (c == q) q = '\0'; continue; }
                if (c == '\'' || c == '"' || c == '`') { q = c; continue; }
                if (c == '(' || c == '[' || c == '{') depth++;
                else if (c == ')' || c == ']' || c == '}') depth--;
                else if (depth == 0 && string.CompareOrdinal(s, i, target, 0, target.Length) == 0) return i;
            }
            return -1;
        }

        public static List<string> SplitTop(string s, char sep)
        {
            var list = new List<string>();
            int depth = 0, start = 0; char q = '\0';
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (q != '\0') { if (c == '\\') i++; else if (c == q) q = '\0'; continue; }
                if (c == '\'' || c == '"' || c == '`') { q = c; continue; }
                if (c == '(' || c == '[' || c == '{') depth++;
                else if (c == ')' || c == ']' || c == '}') depth--;
                else if (depth == 0 && c == sep)
                {
                    if (sep == '+' && ((i + 1 < s.Length && s[i + 1] == '+') || (i > 0 && s[i - 1] == '+'))) continue;
                    list.Add(s.Substring(start, i - start));
                    start = i + 1;
                }
            }
            list.Add(s.Substring(start));
            return list;
        }

        /// <summary>Splits into statements on ; or newline outside blocks (a whole pm.test(...) becomes one).</summary>
        static List<string> Split(string code)
        {
            var list = new List<string>();
            int depth = 0, start = 0; char q = '\0';
            for (int i = 0; i < code.Length; i++)
            {
                char c = code[i];
                if (q != '\0') { if (c == '\\') i++; else if (c == q) q = '\0'; continue; }
                if (c == '\'' || c == '"' || c == '`') { q = c; continue; }
                if (c == '(' || c == '[' || c == '{') depth++;
                else if (c == ')' || c == ']' || c == '}')
                {
                    depth--;
                    // "if (...) { ... }" followed by "else" stays in the same statement
                    if (depth == 0 && c == '}')
                    {
                        int j = i + 1;
                        while (j < code.Length && char.IsWhiteSpace(code[j])) j++;
                        if (string.CompareOrdinal(code, j, "else", 0, 4) == 0) continue;
                        if (j < code.Length && (code[j] == ')' || code[j] == ';' || code[j] == '.')) continue;
                        if (IsBlockStatement(code.Substring(start, i - start + 1)))
                        {
                            list.Add(code.Substring(start, i + 1 - start));
                            start = i + 1;
                        }
                    }
                }
                else if (depth == 0 && (c == ';' || c == '\n'))
                {
                    string piece = code.Substring(start, i - start);
                    // continue when the line ends with an operator, dot or comma (wrapped expression)
                    string t = piece.TrimEnd();
                    if (c == '\n' && t.Length > 0 && ("+-*/&|=,.(?:".IndexOf(t[t.Length - 1]) >= 0)) continue;
                    if (c == '\n')
                    {
                        int j = i + 1;
                        while (j < code.Length && (code[j] == ' ' || code[j] == '\t' || code[j] == '\r' || code[j] == '\n')) j++;
                        if (j < code.Length && (code[j] == '.' || code[j] == '?' || code[j] == ':' || code[j] == '+')) continue;
                    }
                    list.Add(piece);
                    start = i + 1;
                }
            }
            if (start < code.Length) list.Add(code.Substring(start));
            list.RemoveAll(x => x.Trim().Length == 0);
            return list;
        }

        static bool IsBlockStatement(string s)
        {
            s = s.TrimStart();
            return s.StartsWith("if") || s.StartsWith("else");
        }

        static string StripComments(string code)
        {
            var sb = new StringBuilder();
            char q = '\0';
            for (int i = 0; i < code.Length; i++)
            {
                char c = code[i];
                if (q != '\0')
                {
                    sb.Append(c);
                    if (c == '\\' && i + 1 < code.Length) { sb.Append(code[++i]); continue; }
                    if (c == q) q = '\0';
                    continue;
                }
                if (c == '\'' || c == '"' || c == '`') { q = c; sb.Append(c); continue; }
                if (c == '/' && i + 1 < code.Length && code[i + 1] == '/')
                {
                    while (i < code.Length && code[i] != '\n') i++;
                    sb.Append('\n');
                    continue;
                }
                if (c == '/' && i + 1 < code.Length && code[i + 1] == '*')
                {
                    int e = code.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    i = e < 0 ? code.Length : e + 1;
                    continue;
                }
                if (c == '\r') continue;
                sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
