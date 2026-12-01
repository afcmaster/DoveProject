using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace Dove
{
    static class Program
    {
        [DllImport("kernel32.dll")]
        static extern bool AttachConsole(int pid);

        [STAThread]
        static int Main(string[] args)
        {
            Log.Init();
            Runner.InitNetwork();
            try
            {
                string cfg = Path.Combine(Store.DefaultDir(), "config.json");
                var c = File.Exists(cfg) ? Json.Parse(File.ReadAllText(cfg, Encoding.UTF8)) as JObj : null;
                string lang = c == null ? null : c.Str("lang");
                if (string.IsNullOrEmpty(lang))
                {
                    lang = L.SystemCode();
                    Log.Info("language: none chosen, Windows display language " + System.Globalization.CultureInfo.CurrentUICulture.Name + " -> " + (lang ?? "en"));
                }
                L.Load(lang);
            }
            catch (Exception ex) { Log.Error("language setup", ex); }
            if (args.Length > 0 && (args[0] == "run" || args[0] == "--help" || args[0] == "-h" || args[0] == "/?"))
            {
                AttachConsole(-1);
                Log.Info("command line: " + string.Join(" ", args));
                try { Log.Environment0(Store.DefaultDir()); } catch (Exception ex) { Log.Error("environment check", ex); }
                Console.OutputEncoding = new UTF8Encoding(false);
                return Cli(args);
            }

            try { using (var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) L.Scale = Math.Max(1f, g.DpiX / 96f); } catch { }
            try { Log.Environment0(Store.DefaultDir()); } catch (Exception ex) { Log.Error("environment check", ex); }
            Updater.CleanUp();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => ShowError(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => ShowError(e.ExceptionObject as Exception);
            Application.Run(new MainForm(args));
            return 0;
        }

        static void ShowError(Exception ex)
        {
            if (ex == null) return;
            Log.Error("unhandled exception", ex);
            MessageBox.Show(ex.Message, "AFCMaster Dove", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        static int Cli(string[] args)
        {
            if (args[0] != "run" || args.Length < 2)
            {
                Console.WriteLine("AFCMaster Dove " + L.Version);
                Console.WriteLine(L.T("Usage:") + " Dove.exe run <collection.json> [-e environment.json] [-g globals.json] [-r \"Folder/Request\"] [-k] [--timeout ms]");
                Console.WriteLine("  -k  " + L.T("do not verify SSL certificate"));
                Console.WriteLine("  --allow-script-requests  " + L.T("let collection scripts send requests (pm.sendRequest); blocked by default"));
                Console.WriteLine("  --max-response-mb N      " + L.T("largest response to read, in MB (default 100)"));
                Console.WriteLine("  --show-secrets           " + L.T("print query string values (hidden by default: they often hold API keys)"));
                return 2;
            }
            string colPath = args[1], envPath = null, globPath = null, only = null;
            var opt = new SendOptions();
            bool showSecrets = false;
            try
            {
                string cfgPath = Path.Combine(Store.DefaultDir(), "config.json");
                if (File.Exists(cfgPath)) opt.Certificates = ClientCerts.FromConfig(Json.Parse(File.ReadAllText(cfgPath, Encoding.UTF8)) as JObj);
            }
            catch (Exception ex) { Log.Error("client certificates not loaded", ex); }
            for (int i = 2; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "-e": envPath = args[++i]; break;
                    case "-g": globPath = args[++i]; break;
                    case "-r": only = args[++i]; break;
                    case "-k": opt.VerifySsl = false; break;
                    case "--allow-script-requests": opt.ScriptRequests = "allow"; break;
                    case "--show-secrets": showSecrets = true; break;
                    case "--max-response-mb": opt.MaxResponseBytes = long.Parse(args[++i]) * 1024L * 1024L; break;
                    case "--timeout": opt.TimeoutMs = int.Parse(args[++i]); break;
                }
            }
            try
            {
                var store = new Store();
                var col = new CollectionDoc { Path = colPath, Root = (JObj)Json.Parse(File.ReadAllText(colPath, Encoding.UTF8)) };
                EnvDoc env = envPath == null ? null : new EnvDoc { Path = envPath, Root = (JObj)Json.Parse(File.ReadAllText(envPath, Encoding.UTF8)) };
                var g = new JObj();
                g["values"] = new List<object>();
                store.Globals = new EnvDoc { Root = globPath == null ? g : (JObj)Json.Parse(File.ReadAllText(globPath, Encoding.UTF8)) };
                var session = new Dictionary<string, string>();
                var root = new ItemRef(col, col.Root, null);
                int fails = 0, total = 0;
                foreach (var r in root.AllRequests())
                {
                    if (only != null && !string.Equals(r.PathName, only, StringComparison.OrdinalIgnoreCase) && !string.Equals(r.Name, only, StringComparison.OrdinalIgnoreCase)) continue;
                    total++;
                    var o = Exec.Run(r, store, env, session, opt, null);
                    var res = o.Result;
                    Console.WriteLine();
                    Console.WriteLine("→ " + r.PathName);
                    Console.WriteLine("  " + (res.Request != null ? res.Request.Method + " " + (showSecrets ? res.Request.Url : Log.MaskQuery(res.Request.Url)) : ""));
                    if (res.Error != null) { Console.WriteLine("  " + L.T("ERROR: ") + res.Error); fails++; }
                    else Console.WriteLine("  " + res.Status + " " + res.StatusText + "  " + res.Ms + " ms  " + res.Body.Length + " B");
                    foreach (string l in o.Log) Console.WriteLine("  " + l);
                    foreach (var t in o.Tests)
                    {
                        string mark = t.State == "ok" ? "✔" : t.State == "fail" ? "✘" : "–";
                        Console.WriteLine("  " + mark + " " + t.Name + (t.Detail != null ? "  (" + t.Detail + ")" : ""));
                        if (t.State == "fail") fails++;
                    }
                }
                Console.WriteLine();
                Console.WriteLine(total + L.T(" request(s), ") + fails + L.T(" failure(s)"));
                if (env != null && env.Dirty) Store.WriteFile(envPath, env.Root);
                return fails > 0 ? 1 : 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine(L.T("ERROR: ") + ex.Message);
                return 2;
            }
        }
    }
}
