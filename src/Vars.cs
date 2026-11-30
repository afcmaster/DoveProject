using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Dove
{
    /// <summary>Postman-style variable lists: [{ key, value, enabled|disabled }].</summary>
    public static class VarList
    {
        public static bool IsEnabled(JObj v)
        {
            if (v.Bool("disabled")) return false;
            object e = v["enabled"];
            if (e is bool && !(bool)e) return false;
            return true;
        }

        public static JObj Find(List<object> arr, string key)
        {
            if (arr == null) return null;
            foreach (object o in arr)
            {
                var v = o as JObj;
                if (v != null && v.Str("key") == key) return v;
            }
            return null;
        }

        public static bool TryGet(List<object> arr, string key, out string value)
        {
            value = null;
            if (arr == null) return false;
            foreach (object o in arr)
            {
                var v = o as JObj;
                if (v == null || v.Str("key") != key || !IsEnabled(v)) continue;
                value = v.Str("value") ?? "";
                return true;
            }
            return false;
        }

        public static void Set(List<object> arr, string key, string value)
        {
            var v = Find(arr, key);
            if (v == null)
            {
                v = new JObj();
                v["key"] = key;
                v["value"] = value;
                arr.Add(v);
            }
            else
            {
                v["value"] = value;
                if (v.Has("disabled")) v["disabled"] = false;
                if (v.Has("enabled")) v["enabled"] = true;
            }
        }

        public static bool Unset(List<object> arr, string key)
        {
            var v = Find(arr, key);
            if (v == null) return false;
            arr.Remove(v);
            return true;
        }
    }

    /// <summary>Resolves {{variables}} in Postman's order: session &gt; environment &gt; collection &gt; globals.</summary>
    public class Resolver
    {
        public Dictionary<string, string> Session;
        public List<object> Env, Collection, Globals;
        static readonly Random rnd = new Random();
        static readonly Regex VarRx = new Regex(@"\{\{([^{}]+?)\}\}", RegexOptions.Compiled);

        public bool TryLookup(string name, out string value)
        {
            if (Session != null && Session.TryGetValue(name, out value)) return true;
            if (VarList.TryGet(Env, name, out value)) return true;
            if (VarList.TryGet(Collection, name, out value)) return true;
            if (VarList.TryGet(Globals, name, out value)) return true;
            value = Dynamic(name);
            return value != null;
        }

        public string Resolve(string s)
        {
            if (string.IsNullOrEmpty(s) || s.IndexOf("{{", StringComparison.Ordinal) < 0) return s;
            for (int pass = 0; pass < 10; pass++)
            {
                bool changed = false;
                string r = VarRx.Replace(s, m =>
                {
                    string v;
                    if (TryLookup(m.Groups[1].Value.Trim(), out v)) { changed = true; return v; }
                    return m.Value;
                });
                s = r;
                if (s.Length > 5 * 1024 * 1024) break; // variables that expand into each other must not eat the memory
                if (!changed || s.IndexOf("{{", StringComparison.Ordinal) < 0) break;
            }
            return s;
        }

        public static List<string> Unresolved(string s)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(s)) return list;
            var seen = new HashSet<string>();
            foreach (Match m in VarRx.Matches(s))
                if (seen.Add(m.Groups[1].Value)) list.Add(m.Groups[1].Value);
            return list;
        }

        const string Alnum = "abcdefghijklmnopqrstuvwxyz0123456789";

        static string Dynamic(string name)
        {
            if (!name.StartsWith("$")) return null;
            switch (name)
            {
                case "$guid":
                case "$randomUUID":
                    return Guid.NewGuid().ToString();
                case "$timestamp":
                    return ((long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds).ToString(CultureInfo.InvariantCulture);
                case "$isoTimestamp":
                    return DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
                case "$randomInt":
                    lock (rnd) return rnd.Next(0, 1001).ToString(CultureInfo.InvariantCulture);
                case "$randomBoolean":
                    lock (rnd) return rnd.Next(2) == 0 ? "true" : "false";
                case "$randomAlphaNumeric":
                    lock (rnd) return Alnum[rnd.Next(Alnum.Length)].ToString();
                case "$randomEmail":
                    lock (rnd) return "user" + rnd.Next(100000, 999999) + "@example.com";
                case "$randomPhoneNumber":
                    lock (rnd) return rnd.Next(200, 999) + "-" + rnd.Next(200, 999) + "-" + rnd.Next(1000, 9999);
                default:
                    return null;
            }
        }
    }
}
