using System;
using System.Collections.Generic;
using System.Net;

namespace Dove
{
    public class RunOutcome
    {
        public HttpResult Result;
        public readonly List<string> Log = new List<string>();
        public readonly List<TestResult> Tests = new List<TestResult>();
    }

    /// <summary>Full request cycle: pre-request scripts, build, send, test scripts.</summary>
    public static class Exec
    {
        public static Resolver MakeResolver(Store store, EnvDoc env, CollectionDoc col, Dictionary<string, string> session)
        {
            return new Resolver
            {
                Session = session,
                Env = env == null ? null : env.Values,
                Collection = col == null ? null : col.Vars,
                Globals = store == null || store.Globals == null ? null : store.Globals.Values
            };
        }

        public static RunOutcome Run(ItemRef item, Store store, EnvDoc env, Dictionary<string, string> session, SendOptions opt, Action<HttpWebRequest> onCreated)
        {
            var o = new RunOutcome();
            var vars = MakeResolver(store, env, item.Doc, session);
            var chain = item.Chain();

            var pre = new ScriptEngine { Vars = vars, Store = store, Env = env, Collection = item.Doc, Options = opt, Item = item };
            foreach (var x in chain) pre.Run(Pm.Script(x.Item, "prerequest"), L.T("pre-request of ") + x.Name);
            o.Log.AddRange(pre.Log);
            o.Tests.AddRange(pre.Tests);

            OAuth.EnsureToken(item, vars, opt, o.Log);

            Prepared p;
            try
            {
                p = Runner.Prepare(item, vars, o.Log);
                foreach (var op in pre.HeaderOps)
                {
                    string k = vars.Resolve(op.Key);
                    if (op.Op != "add") p.Headers.RemoveAll(h => string.Equals(h.Key, k, StringComparison.OrdinalIgnoreCase));
                    if (op.Op != "remove") p.Headers.Add(new KeyValuePair<string, string>(k, vars.Resolve(op.Value ?? "")));
                }
            }
            catch (Exception ex)
            {
                o.Result = new HttpResult { Error = ex.Message };
                return o;
            }
            o.Result = Runner.Send(p, opt, onCreated, o.Log);
            if (o.Result.Error != null) return o;

            var post = new ScriptEngine { Vars = vars, Store = store, Env = env, Collection = item.Doc, Response = o.Result, Options = opt, Item = item };
            foreach (var x in chain) post.Run(Pm.Script(x.Item, "test"), L.T("tests of ") + x.Name);
            o.Log.AddRange(post.Log);
            o.Tests.AddRange(post.Tests);
            return o;
        }
    }
}
