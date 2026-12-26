using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;

namespace Baseline
{
    // Turns messages from the interface into engine calls. Only the calls listed here exist.
    public sealed class Bridge
    {
        readonly Sys sys; readonly Engine engine; readonly Action<string> send;
        readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        readonly object gate = new object();

        public Bridge(Sys sys, Action<string> send)
        {
            this.sys = sys; this.send = send;
            engine = new Engine(sys, (name, data) => send(json.Serialize(new Dictionary<string, object> { { "event", name }, { "data", data } })));
        }

        public void Handle(string message)
        {
            var m = json.Deserialize<Dictionary<string, object>>(message);
            var reply = new Dictionary<string, object> { { "id", m["id"] } };
            try
            {
                var op = (string)m["op"]; object o; var args = m.TryGetValue("args", out o) ? o as Dictionary<string, object> : null;
                if (op == "stop") { engine.Stop = true; reply["result"] = true; }
                else lock (gate) reply["result"] = Call(op, args);
            }
            catch (Exception e) { reply["error"] = e.Message; }
            send(json.Serialize(reply));
        }

        static List<string> Strings(object o) { return ((System.Collections.IEnumerable)o).Cast<object>().Select(x => (string)x).ToList(); }

        object Call(string op, Dictionary<string, object> a)
        {
            switch (op)
            {
                case "info": return sys.Info();
                case "scan": return new Dictionary<string, object> { { "items", engine.Scan(Strings(a["areas"])) }, { "skipped", engine.Skipped } };
                case "apply": return engine.Apply(Strings(a["ids"]), (bool)a["restorePoint"]);
                case "history": return engine.History();
                case "undo": return engine.Undo(Strings(a["ids"]));
                case "restart": return sys.Exec("shutdown.exe", "/r /t 5", 20).Ok;
                case "store":
                    var family = (string)a["family"];
                    if (!System.Text.RegularExpressions.Regex.IsMatch(family, @"^[\w.\-]+$")) throw new Exception("Not a Store app.");
                    sys.OpenLink("ms-windows-store://pdp/?PFN=" + family); return true;
            }
            throw new Exception("Unknown request.");
        }
    }
}
