using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;

namespace Dove
{
    /// <summary>
    /// App-wide constants, display scaling and translations.
    /// English is built in and is the default. Language packs are plain-text ".lang" files:
    /// the ones in the repository's languages\ folder are embedded in the exe at build time, and any
    /// file in a languages\ folder next to Dove.exe is loaded too (it wins over an embedded pack with the same code).
    /// </summary>
    public static class L
    {
        /// <summary>0.6.&lt;build&gt;, stamped by build.cmd (the build number is the commit count).</summary>
        public static readonly string Version = ReadVersion();

        static string ReadVersion()
        {
            try
            {
                var a = (AssemblyInformationalVersionAttribute[])Assembly.GetExecutingAssembly().GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), false);
                if (a.Length > 0 && !string.IsNullOrEmpty(a[0].InformationalVersion)) return a[0].InformationalVersion;
            }
            catch { }
            return "0.6.0";
        }

        /// <summary>Display scale (1 = 96 DPI). Fixed sizes go through S() so they do not shrink at 125%/150%.</summary>
        public static float Scale = 1f;
        public static int S(int px) { return (int)Math.Round(px * Scale); }

        public sealed class Pack
        {
            public string Code;
            public string Name;
            public string Source;
            public string Text;
        }

        public static string Code = "en";
        static Dictionary<string, string> map;

        /// <summary>Translates an English UI text with the active pack. Missing entries stay in English.</summary>
        public static string T(string en)
        {
            string v;
            return map != null && en != null && map.TryGetValue(en, out v) ? v : en;
        }

        public static string LanguagesDir
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "languages"); }
        }

        /// <summary>Every pack available: embedded ones first, then files next to the exe (same code replaces).</summary>
        public static List<Pack> Available()
        {
            var byCode = new Dictionary<string, Pack>(StringComparer.OrdinalIgnoreCase);
            var asm = Assembly.GetExecutingAssembly();
            foreach (string res in asm.GetManifestResourceNames())
            {
                if (!res.StartsWith("lang.", StringComparison.OrdinalIgnoreCase) || !res.EndsWith(".lang", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    using (var s = asm.GetManifestResourceStream(res))
                    using (var r = new StreamReader(s, Encoding.UTF8))
                    {
                        var p = Header(r.ReadToEnd(), "built-in");
                        if (p != null) byCode[p.Code] = p;
                    }
                }
                catch { }
            }
            try
            {
                if (Directory.Exists(LanguagesDir))
                    foreach (string f in Directory.GetFiles(LanguagesDir, "*.lang"))
                    {
                        try
                        {
                            var p = Header(File.ReadAllText(f, Encoding.UTF8), f);
                            if (p != null) byCode[p.Code] = p;
                        }
                        catch (Exception ex) { Log.Warn("language pack not read: " + f + " (" + ex.Message + ")"); }
                    }
            }
            catch { }
            var list = new List<Pack>(byCode.Values);
            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            return list;
        }

        static Pack Header(string text, string source)
        {
            var p = new Pack { Text = text, Source = source };
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (!line.StartsWith("@")) continue;
                int i = line.IndexOf(" = ", StringComparison.Ordinal);
                if (i < 0) continue;
                string k = line.Substring(1, i - 1).Trim(), v = line.Substring(i + 3).Trim();
                if (k == "code") p.Code = v;
                else if (k == "name") p.Name = v;
            }
            if (string.IsNullOrEmpty(p.Code)) return null;
            if (string.IsNullOrEmpty(p.Name)) p.Name = p.Code;
            return p;
        }

        /// <summary>Activates a pack by code ("en" or empty = built-in English).</summary>
        // The pack that matches the Windows display language (exact tag first, then the same language from
        // another country, e.g. pt-PT -> pt-BR), or null for English. Used until the user picks a language.
        public static string SystemCode()
        {
            try
            {
                var ui = System.Globalization.CultureInfo.CurrentUICulture;
                string tag = ui.Name, two = ui.TwoLetterISOLanguageName;
                if (string.IsNullOrEmpty(tag) || two == "en" || two == "iv") return null;
                var packs = Available();
                foreach (var p in packs) if (p.Code.Equals(tag, StringComparison.OrdinalIgnoreCase)) return p.Code;
                foreach (var p in packs)
                {
                    string c = p.Code;
                    int dash = c.IndexOf('-');
                    if ((dash > 0 ? c.Substring(0, dash) : c).Equals(two, StringComparison.OrdinalIgnoreCase)) return c;
                }
            }
            catch { }
            return null;
        }

        public static void Load(string code)
        {
            map = null;
            Code = "en";
            if (string.IsNullOrEmpty(code) || code.Equals("en", StringComparison.OrdinalIgnoreCase)) return;
            foreach (var p in Available())
            {
                if (!p.Code.Equals(code, StringComparison.OrdinalIgnoreCase)) continue;
                map = Parse(p.Text);
                Code = p.Code;
                Log.Info("language pack: " + p.Code + " (" + p.Name + "), " + map.Count + " entries, from " + p.Source);
                return;
            }
            Log.Warn("language pack '" + code + "' not found, using English");
        }

        static Dictionary<string, string> Parse(string text)
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.Length == 0 || line[0] == '#' || line[0] == '@') continue;
                int i = line.IndexOf(" = ", StringComparison.Ordinal);
                if (i <= 0) continue;
                string k = Unescape(line.Substring(0, i)), v = Unescape(line.Substring(i + 3));
                if (k.Length > 0) d[k] = v;
            }
            return d;
        }

        static string Unescape(string s)
        {
            if (s.IndexOf('\\') < 0) return s;
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\\' && i + 1 < s.Length)
                {
                    char n = s[++i];
                    switch (n)
                    {
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 's': sb.Append(' '); break;
                        default: sb.Append(n); break;
                    }
                    continue;
                }
                sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
