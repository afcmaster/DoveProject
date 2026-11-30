using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Dove
{
    public abstract class Doc
    {
        public string Path;
        public JObj Root;
        public bool Dirty;
        public abstract string Name { get; }
    }

    public class CollectionDoc : Doc
    {
        public override string Name
        {
            get
            {
                var info = Root.Obj("info");
                string n = info == null ? null : info.Str("name");
                return string.IsNullOrEmpty(n) ? "(unnamed)" : n;
            }
        }

        public void Rename(string name) { Pm.EnsureObj(Root, "info")["name"] = name; }
        public List<object> Vars { get { return Pm.EnsureArr(Root, "variable"); } }
    }

    public class EnvDoc : Doc
    {
        public override string Name
        {
            get { string n = Root.Str("name"); return string.IsNullOrEmpty(n) ? "(unnamed)" : n; }
        }
        public List<object> Values { get { return Pm.EnsureArr(Root, "values"); } }
    }

    /// <summary>Keeps everything in Postman files next to the exe (portable mode).</summary>
    public class Store
    {
        public string Dir;
        public readonly List<CollectionDoc> Collections = new List<CollectionDoc>();
        public readonly List<EnvDoc> Envs = new List<EnvDoc>();
        public EnvDoc Globals;
        public JObj Config = new JObj();
        public readonly List<string> LoadErrors = new List<string>();

        string ColDir { get { return System.IO.Path.Combine(Dir, "collections"); } }
        string EnvDir { get { return System.IO.Path.Combine(Dir, "environments"); } }
        string ConfigPath { get { return System.IO.Path.Combine(Dir, "config.json"); } }

        public static string DefaultDir()
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            string portable = System.IO.Path.Combine(exeDir, "dove-data");
            if (CanWrite(exeDir, portable)) return portable;
            return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AFCMasterDove");
        }

        static bool CanWrite(string exeDir, string target)
        {
            try
            {
                Directory.CreateDirectory(target);
                string probe = System.IO.Path.Combine(target, ".write-test");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }

        public void Load()
        {
            Directory.CreateDirectory(ColDir);
            Directory.CreateDirectory(EnvDir);
            foreach (string f in Directory.GetFiles(ColDir, "*.json"))
            {
                var root = ReadObj(f);
                if (root != null) Collections.Add(new CollectionDoc { Path = f, Root = root });
            }
            Collections.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            foreach (string f in Directory.GetFiles(EnvDir, "*.json"))
            {
                var root = ReadObj(f);
                if (root != null) Envs.Add(new EnvDoc { Path = f, Root = root });
            }
            SortEnvs();
            string gp = System.IO.Path.Combine(Dir, "globals.postman_globals.json");
            var g = File.Exists(gp) ? ReadObj(gp) : null;
            if (g == null)
            {
                g = new JObj();
                g["id"] = Guid.NewGuid().ToString();
                g["name"] = "Globals";
                g["values"] = new List<object>();
                g["_postman_variable_scope"] = "globals";
            }
            Globals = new EnvDoc { Path = gp, Root = g };
            if (File.Exists(ConfigPath)) Config = ReadObj(ConfigPath) ?? new JObj();
        }

        public void SortEnvs()
        {
            Envs.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        }

        JObj ReadObj(string f)
        {
            try { return Json.Parse(File.ReadAllText(f, Encoding.UTF8)) as JObj; }
            catch (Exception ex) { LoadErrors.Add(System.IO.Path.GetFileName(f) + ": " + ex.Message); Log.Error("could not read " + f, ex); return null; }
        }

        public static void WriteFile(string path, JObj root)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, Json.Write(root, "\t"), new UTF8Encoding(false));
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        public void Save(Doc d)
        {
            WriteFile(d.Path, d.Root);
            d.Dirty = false;
        }

        public IEnumerable<Doc> AllDocs()
        {
            foreach (var c in Collections) yield return c;
            foreach (var e in Envs) yield return e;
            yield return Globals;
        }

        public bool AnyDirty()
        {
            foreach (var d in AllDocs()) if (d.Dirty) return true;
            return false;
        }

        public void SaveAll()
        {
            foreach (var d in AllDocs()) if (d.Dirty) Save(d);
        }

        public void SaveConfig()
        {
            try { WriteFile(ConfigPath, Config); } catch { }
        }

        public static string SafeName(string name)
        {
            var sb = new StringBuilder();
            char[] invalid = System.IO.Path.GetInvalidFileNameChars();
            foreach (char c in name ?? "")
                sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
            string s = sb.ToString().Trim();
            if (s.Length == 0) s = "unnamed";
            if (s.Length > 80) s = s.Substring(0, 80);
            return s;
        }

        static string UniquePath(string folder, string name, string ext)
        {
            string p = System.IO.Path.Combine(folder, name + ext);
            for (int i = 2; File.Exists(p); i++) p = System.IO.Path.Combine(folder, name + " (" + i + ")" + ext);
            return p;
        }

        public CollectionDoc NewCollection(string name)
        {
            var root = new JObj();
            var info = new JObj();
            info["_postman_id"] = Guid.NewGuid().ToString();
            info["name"] = name;
            info["schema"] = Pm.Schema21;
            root["info"] = info;
            root["item"] = new List<object>();
            return AddCollection(root);
        }

        public CollectionDoc AddCollection(JObj root)
        {
            var d = new CollectionDoc { Root = root };
            d.Path = UniquePath(ColDir, SafeName(d.Name), ".postman_collection.json");
            Save(d);
            Collections.Add(d);
            return d;
        }

        public EnvDoc NewEnv(string name)
        {
            var root = new JObj();
            root["id"] = Guid.NewGuid().ToString();
            root["name"] = name;
            root["values"] = new List<object>();
            root["_postman_variable_scope"] = "environment";
            return AddEnv(root);
        }

        public EnvDoc AddEnv(JObj root)
        {
            var d = new EnvDoc { Root = root };
            d.Path = UniquePath(EnvDir, SafeName(d.Name), ".postman_environment.json");
            Save(d);
            Envs.Add(d);
            SortEnvs();
            return d;
        }

        public void Delete(Doc d)
        {
            if (File.Exists(d.Path)) File.Delete(d.Path);
            var c = d as CollectionDoc;
            if (c != null) Collections.Remove(c);
            var e = d as EnvDoc;
            if (e != null) Envs.Remove(e);
        }

        /// <summary>Replaces an existing collection with a new import.</summary>
        public void Replace(CollectionDoc existing, JObj root)
        {
            existing.Root = root;
            Save(existing);
        }

        public enum Kind { Unknown, Collection, Environment, Globals, Dump }

        public static Kind Detect(JObj root)
        {
            if (root == null) return Kind.Unknown;
            if (root.Obj("info") != null && root.Arr("item") != null) return Kind.Collection;
            if (root.Arr("collections") != null || root.Arr("environments") != null) return Kind.Dump;
            if (root.Arr("values") != null)
                return root.Str("_postman_variable_scope") == "globals" ? Kind.Globals : Kind.Environment;
            return Kind.Unknown;
        }
    }
}
