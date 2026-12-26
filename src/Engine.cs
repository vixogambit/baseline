using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace Baseline
{
    // One value as it was before the change, so it can be put back exactly.
    public sealed class RegBackup
    {
        public string Hive { get; set; } public string Path { get; set; } public string Name { get; set; }
        public bool Existed { get; set; } public string Type { get; set; } public string Value { get; set; }
        public string CreatedKey { get; set; } // topmost key that did not exist before
    }

    public sealed class Entry
    {
        public string Id { get; set; } public string Item { get; set; } public string Title { get; set; } public string What { get; set; }
        public string When { get; set; } public string Kind { get; set; } public string Data { get; set; }
        public List<RegBackup> Regs { get; set; }
    }

    public sealed class Record
    {
        public List<Entry> Entries { get; set; } public Dictionary<string, object> Before { get; set; }
        public Record() { Entries = new List<Entry>(); }
    }

    public sealed class Engine
    {
        const string HighPerf = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", Ultimate = "e9a42b02-d5df-448d-aa00-03f14749eb61", OurPlan = "ba5e11fe-0000-4a96-9a85-a6e23a8c635c";
        readonly Sys sys; readonly Action<string, object> emit;
        readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        HashSet<string> areas = new HashSet<string>();
        List<Item> found = new List<Item>();
        public volatile bool Stop;
        public readonly List<string> Skipped = new List<string>(); // what the last scan could not read

        public Engine(Sys sys, Action<string, object> emit) { this.sys = sys; this.emit = emit; }

        void Log(string line) { emit("log", line); }

        // ==== Scan ==================================================================
        // Only looks at the areas the person allowed.
        public List<Dictionary<string, object>> Scan(IEnumerable<string> allowed)
        {
            areas = new HashSet<string>(allowed); Skipped.Clear();
            var build = sys.Build; var list = new List<Item>(); var all = Catalog.Build();
            bool wantApps = areas.Contains("apps"), wantSvc = areas.Contains("services");
            List<Dictionary<string, object>> apps = new List<Dictionary<string, object>>(); var tasks = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

            if (wantApps || wantSvc)
            {
                emit("status", "Reading apps and scheduled tasks");
                var q = "$a=@(); $t=@(); ";
                if (wantApps) q += "$a=@(Get-AppxPackage" + PsUser() + " | Where-Object { -not $_.IsFramework -and -not $_.NonRemovable } | Select-Object Name,PackageFullName,PackageFamilyName,InstallLocation); ";
                if (wantSvc) q += "$t=@(Get-ScheduledTask | Where-Object { $_.TaskPath -like '\\Microsoft\\Windows\\*' } | ForEach-Object { @{ p=($_.TaskPath+$_.TaskName); off=([int]$_.State -eq 1) } }); ";
                var r = sys.PowerShell(q + "ConvertTo-Json -InputObject @{ a=$a; t=$t } -Depth 3 -Compress", 120);
                try
                {
                    if (!r.Ok) throw new Exception(FirstLine(r.Out, r.Code));
                    var o = json.Deserialize<Dictionary<string, object>>(r.Out.Substring(r.Out.IndexOf("{\"", StringComparison.Ordinal)));
                    foreach (Dictionary<string, object> a in Seq(o["a"])) apps.Add(a);
                    foreach (Dictionary<string, object> t in Seq(o["t"])) tasks[(string)t["p"]] = (bool)t["off"];
                }
                catch (Exception e) { Skipped.Add("Preinstalled apps and scheduled tasks: " + e.Message); }
            }

            foreach (var i in all)
            {
                if (!areas.Contains(i.Area) || build < i.MinBuild || build > i.MaxBuild) continue;
                try { switch (i.Kind)
                {
                    case Kind.App:
                        var rx = new Regex("^" + Regex.Escape(i.Match).Replace("\\*", ".*") + "$", RegexOptions.IgnoreCase);
                        foreach (var a in apps.Where(a => rx.IsMatch((string)a["Name"])))
                        {
                            var hits = apps.Count(b => rx.IsMatch((string)b["Name"]));
                            var c = Copy(i); c.Full = (string)a["PackageFullName"]; c.Family = (string)a["PackageFamilyName"]; c.Match = (string)a["Name"]; c.Id = "app:" + c.Match;
                            if (hits > 1) c.Detail = Regex.Replace(c.Match.Substring(c.Match.LastIndexOf('.') + 1), "(?<=[a-z])(?=[A-Z])", " ");
                            c.Bytes = DirSize(a["InstallLocation"] as string, false); list.Add(c);
                        }
                        break;
                    case Kind.Reg:
                        if (i.NeedsExisting && i.Regs.Any(r => Read(r) == null)) break;
                        i.Done = i.Regs.All(r => IsSet(r) || (i.AbsentMeansDone && Read(r) == null)); list.Add(i); break;
                    case Kind.Service:
                        var start = ServiceStart(i.Target); if (start < 0) break;
                        i.Done = start == 4; list.Add(i); break;
                    case Kind.Task:
                        bool off; if (!tasks.TryGetValue(i.Target, out off)) break;
                        i.Done = off; list.Add(i); break;
                    case Kind.Power:
                        var now = ActivePlan(); i.Done = now == HighPerf || now == Ultimate || now == OurPlan;
                        if (sys.OnLaptop) { i.Caution = "Drains a laptop battery much faster."; i.Presets = ""; }
                        list.Add(i); break;
                    case Kind.OneDrive:
                        if (OneDriveSetup() == null) break;
                        if (FoldersInOneDrive()) { i.Blocked = true; i.BlockedWhy = "Your Desktop, Documents or Pictures are kept in OneDrive. Turn off folder backup in OneDrive first, or they will seem to vanish."; }
                        else if (sys.UserSid != null) { i.Blocked = true; i.BlockedWhy = "Sign in with an administrator account to remove it."; }
                        list.Add(i); break;
                    case Kind.Clean:
                        emit("status", "Measuring " + i.Title.ToLowerInvariant());
                        i.Bytes = CleanSize(i.Target); i.Done = i.Bytes <= 0; list.Add(i); break;
                } }
                catch (Exception e) { Skipped.Add(i.Title + ": " + e.Message); }
            }
            if (wantApps) { emit("status", "Reading desktop programs"); try { list.AddRange(Programs()); } catch (Exception e) { Skipped.Add("Other programs: " + e.Message); } }
            if (areas.Contains("startup")) { emit("status", "Reading startup"); try { list.AddRange(Startup()); } catch (Exception e) { Skipped.Add("Startup: " + e.Message); } }
            found = list;
            return list.Select(View).ToList();
        }

        static System.Collections.IEnumerable Seq(object o)
        {
            var l = o as System.Collections.ArrayList; if (l != null) return l;
            var a = o as object[]; if (a != null) return a;
            return o == null ? new object[0] : new[] { o };
        }

        static Item Copy(Item i) { return new Item { Id = i.Id, Section = i.Section, Area = i.Area, Title = i.Title, Detail = i.Detail, Caution = i.Caution, Before = i.Before, After = i.After, Presets = i.Presets, Kind = i.Kind, Match = i.Match, Target = i.Target }; }

        static Dictionary<string, object> View(Item i)
        {
            return new Dictionary<string, object> { { "id", i.Id }, { "section", i.Section }, { "title", i.Title }, { "detail", i.Blocked ? i.BlockedWhy : i.Detail }, { "caution", i.Caution }, { "before", i.Before }, { "after", i.After },
                { "presets", i.Presets }, { "done", i.Done }, { "blocked", i.Blocked }, { "bytes", i.Bytes }, { "undo", Undoable(i) } };
        }

        static bool Undoable(Item i) { return i.Kind == Kind.Reg || i.Kind == Kind.Service || i.Kind == Kind.Task || i.Kind == Kind.Startup || i.Kind == Kind.Power; }

        // ==== Registry ==============================================================
        object Read(RegSet r)
        {
            using (var root = sys.Root(r.Hive)) using (var k = root.OpenSubKey(r.Path)) return k == null ? null : k.GetValue(r.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        }
        bool IsSet(RegSet r)
        {
            var v = Read(r); if (v == null) return false;
            int num; var isNum = int.TryParse(Convert.ToString(v), out num);
            if (r.AtMost) return isNum && num <= (int)r.Value;
            if (r.ClearBit != 0) return isNum && (num & r.ClearBit) == 0;
            if (r.Pair != null) return ("" + v).Split(new[] { ';' }).Contains(r.Pair + "=" + r.Value);
            var b = r.Value as byte[]; if (b != null) return v is byte[] && ((byte[])v).SequenceEqual(b);
            return Convert.ToString(v) == Convert.ToString(r.Value);
        }

        RegBackup Backup(RegSet r)
        {
            var b = new RegBackup { Hive = r.Hive, Path = r.Path, Name = r.Name };
            using (var root = sys.Root(r.Hive))
            {
                using (var k = root.OpenSubKey(r.Path))
                {
                    var v = k == null ? null : k.GetValue(r.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    if (v != null) { b.Existed = true; b.Type = k.GetValueKind(r.Name).ToString(); b.Value = Encode(v); }
                    if (k == null)
                    {
                        var at = "";
                        foreach (var part in r.Path.Split(new[] { '\\' }))
                        {
                            at = at == "" ? part : at + "\\" + part;
                            using (var t = root.OpenSubKey(at)) if (t == null) { b.CreatedKey = at; break; }
                        }
                    }
                }
            }
            return b;
        }

        static string Encode(object v)
        {
            if (v is byte[]) return Convert.ToBase64String((byte[])v);
            if (v is string[]) return new JavaScriptSerializer().Serialize(v);
            return Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
        }
        static object Decode(string v, RegistryValueKind t)
        {
            switch (t)
            {
                case RegistryValueKind.DWord: return int.Parse(v);
                case RegistryValueKind.QWord: return long.Parse(v);
                case RegistryValueKind.Binary: return Convert.FromBase64String(v);
                case RegistryValueKind.MultiString: return new JavaScriptSerializer().Deserialize<string[]>(v);
                default: return v;
            }
        }

        void Write(RegSet r)
        {
            var value = r.Value;
            if (r.Pair != null)
            {
                var parts = ("" + Read(r)).Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Where(p => !p.StartsWith(r.Pair + "=")).ToList();
                parts.Add(r.Pair + "=" + r.Value); value = string.Join(";", parts) + ";";
            }
            int num; if (r.ClearBit != 0 && int.TryParse("" + Read(r), out num)) value = (num & ~r.ClearBit).ToString();
            var type = r.Type == RegistryValueKind.DWord ? "REG_DWORD" : r.Type == RegistryValueKind.Binary ? "REG_BINARY" : "REG_SZ";
            var shown = value is byte[] ? BitConverter.ToString((byte[])value).Replace("-", "") : Convert.ToString(value);
            Log("reg add \"" + r.Hive + "\\" + r.Path + "\" " + (r.Name == "" ? "/ve" : "/v \"" + r.Name + "\"") + " /t " + type + " /d \"" + shown + "\" /f");
            using (var root = sys.Root(r.Hive)) using (var k = root.CreateSubKey(r.Path)) k.SetValue(r.Name, value, r.Type);
        }

        void Restore(RegBackup b)
        {
            using (var root = sys.Root(b.Hive))
            {
                if (b.Existed)
                {
                    var t = (RegistryValueKind)Enum.Parse(typeof(RegistryValueKind), b.Type);
                    Log("reg add \"" + b.Hive + "\\" + b.Path + "\" /v \"" + b.Name + "\" /d \"" + b.Value + "\" /f");
                    using (var k = root.CreateSubKey(b.Path)) k.SetValue(b.Name, Decode(b.Value, t), t);
                    return;
                }
                Log("reg delete \"" + b.Hive + "\\" + b.Path + "\" /v \"" + b.Name + "\" /f");
                using (var k = root.OpenSubKey(b.Path, true)) if (k != null) k.DeleteValue(b.Name, false);
                if (b.CreatedKey == null) return;
                // Remove the keys this app created, but only while they are empty.
                var at = b.Path;
                while (at.Length >= b.CreatedKey.Length)
                {
                    using (var k = root.OpenSubKey(at)) if (k == null || k.ValueCount > 0 || k.SubKeyCount > 0) break;
                    root.DeleteSubKey(at, false);
                    var cut = at.LastIndexOf('\\'); if (cut < 0) break; at = at.Substring(0, cut);
                }
            }
        }

        // ==== Apply =================================================================
        public Dictionary<string, object> Apply(List<string> ids, bool restorePoint)
        {
            Stop = false;
            // Only items from the last scan can run, so nothing outside the allowed areas gets through.
            var todo = found.Where(i => ids.Contains(i.Id) && !i.Done && !i.Blocked && areas.Contains(i.Area)).OrderBy(i => i.Kind == Kind.Program ? 1 : 0).ToList();
            if (todo.Count == 0) return new Dictionary<string, object> { { "ok", 0 }, { "failed", new List<object>() }, { "freed", 0L }, { "done", new List<string>() }, { "stopped", false }, { "left", 0 } };
            if (restorePoint)
            {
                emit("status", "Creating a restore point");
                var why = RestorePoint();
                if (why != null) return new Dictionary<string, object> { { "restoreFailed", why } };
            }
            var rec = Load(); if (rec.Before == null) { rec.Before = sys.Metrics(); rec.Before["when"] = Now(); }
            Save(rec);
            int ok = 0, n = 0; long freed = 0; var failed = new List<object>(); var done = new List<string>();
            foreach (var i in todo)
            {
                if (Stop) break;
                emit("progress", new Dictionary<string, object> { { "n", n++ }, { "of", todo.Count }, { "title", i.Title } });
                var kept = rec.Entries.Count;
                try { freed += One(i, rec); i.Done = true; ok++; done.Add(i.Id); }
                catch (Exception e)
                {
                    // Put back whatever part of it was done, then forget it, so Undo only lists real changes.
                    try
                    {
                        foreach (var x in rec.Entries.Skip(kept).ToList()) { if (x.Regs != null) foreach (var b in Enumerable.Reverse(x.Regs)) Restore(b); rec.Entries.Remove(x); }
                        Save(rec);
                    }
                    catch (Exception y) { Log("! " + y.Message); }
                    Log("! " + i.Title + ": " + e.Message); failed.Add(new Dictionary<string, object> { { "title", i.Title }, { "why", e.Message } }); }
            }
            sys.SettingsChanged();
            emit("progress", new Dictionary<string, object> { { "n", todo.Count }, { "of", todo.Count }, { "title", "" } });
            return new Dictionary<string, object> { { "ok", ok }, { "failed", failed }, { "freed", freed }, { "done", done }, { "stopped", Stop }, { "left", todo.Count - ok - failed.Count } };
        }

        long One(Item i, Record rec)
        {
            switch (i.Kind)
            {
                case Kind.Reg:
                case Kind.Startup:
                    Keep(rec, i, null, i.Regs.Select(Backup).ToList());
                    foreach (var r in i.Regs) Write(r);
                    if (i.Id == "game-mouse") sys.ApplyMouse(0, 0, 0);
                    return 0;
                case Kind.Service:
                    var was = ServiceStart(i.Target); var delayed = ServiceDelayed(i.Target);
                    var word = was == 2 ? (delayed ? "delayed-auto" : "auto") : was == 3 ? "demand" : was == 4 ? "disabled" : null;
                    if (word == null) throw new Exception("This service starts with Windows itself, so it was left alone.");
                    Keep(rec, i, word, null);
                    Must(Run("sc.exe", "config \"" + i.Target + "\" start= disabled"));
                    Run("sc.exe", "stop \"" + i.Target + "\""); // fails harmlessly when it isn't running
                    return 0;
                case Kind.Task:
                    Keep(rec, i, null, null);
                    Must(Run("schtasks.exe", "/Change /TN \"" + i.Target + "\" /Disable")); return 0;
                case Kind.Power:
                    var plan = ActivePlan(); if (plan == null) throw new Exception("Windows did not report the current power plan.");
                    Keep(rec, i, plan, null);
                    if (!Run("powercfg.exe", "/setactive " + HighPerf).Ok)
                    {
                        // Some PCs hide the plan. Make a copy under our own ID.
                        Must(Run("powercfg.exe", "/duplicatescheme " + HighPerf + " " + OurPlan)); Must(Run("powercfg.exe", "/setactive " + OurPlan));
                    }
                    return 0;
                case Kind.App:
                    Log("Remove-AppxPackage " + i.Full);
                    Must(sys.PowerShell("Remove-AppxPackage -Package '" + Q(i.Full) + "'" + PsUser(), 180));
                    // Stops it coming back for new accounts or after a big update. Not every app has this part.
                    sys.PowerShell("Get-AppxProvisionedPackage -Online | Where-Object { $_.DisplayName -eq '" + Q(i.Match) + "' } | Remove-AppxProvisionedPackage -Online | Out-Null", 180);
                    Keep(rec, i, i.Family, null); return Math.Max(0, i.Bytes);
                case Kind.OneDrive:
                    var setup = OneDriveSetup(); Must(Run(setup, "/uninstall", 300)); Keep(rec, i, null, null); return 0;
                case Kind.Program:
                    string exe, args; Split(i.Command, out exe, out args);
                    Log(exe + " " + args); emit("status", "Finish in the " + i.Title + " window. If you closed it, press Stop.");
                    sys.Launch(exe, args, () => !Stop && HasKey(i.Target));
                    if (HasKey(i.Target)) throw new Exception("It is still installed. Its uninstaller was closed or didn't finish.");
                    return Math.Max(0, i.Bytes);
                case Kind.Clean: return CleanNow(i.Target);
            }
            return 0;
        }

        bool HasKey(string path) { using (var root = sys.Root("HKLM")) using (var k = root.OpenSubKey(path)) return k != null; }
        static string Q(string s) { return s.Replace("'", "''"); }
        string PsUser() { return sys.UserSid == null ? "" : " -User '" + sys.UserSid + "'"; }
        ExecResult Run(string f, string a, int t = 60) { Log(System.IO.Path.GetFileName(f) + " " + a); return sys.Exec(f, a, t); }
        static void Must(ExecResult r) { if (!r.Ok) throw new Exception(FirstLine(r.Out, r.Code)); }
        static string FirstLine(string s, int code) { var l = (s ?? "").Split(new[] { '\n' }).Select(x => x.Trim()).FirstOrDefault(x => x != ""); if (l != null && l.StartsWith("[SC]")) l = s.Split(new[] { '\n' }).Select(x => x.Trim()).Last(x => x != ""); return l ?? "Windows returned error " + code + "."; }

        string RestorePoint()
        {
            const string p = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore";
            var limit = new RegSet("HKLM", p, "SystemRestorePointCreationFrequency", 0);
            var old = Backup(limit);
            Log("Checkpoint-Computer -Description 'Before Baseline'");
            try
            {
                using (var root = sys.Root("HKLM")) using (var k = root.CreateSubKey(p)) k.SetValue(limit.Name, 0, RegistryValueKind.DWord); // Windows otherwise allows one a day
                var r = sys.PowerShell("$d=$env:SystemDrive+'\\'; Enable-ComputerRestore -Drive $d; $o=@(Get-ComputerRestorePoint)[-1]; $n=0; if ($o) { $n=$o.SequenceNumber }; Checkpoint-Computer -Description 'Before Baseline' -RestorePointType MODIFY_SETTINGS -WarningAction SilentlyContinue; $l=@(Get-ComputerRestorePoint)[-1]; if (-not $l -or $l.SequenceNumber -le $n) { throw 'Windows did not save the restore point.' }", 300);
                return r.Ok ? null : FirstLine(r.Out, r.Code);
            }
            catch (Exception e) { return e.Message; }
            finally { try { Restore(old); } catch { } }
        }

        // ==== Undo ==================================================================
        string File_ { get { return System.IO.Path.Combine(sys.DataDir, "changes.json"); } }
        static string Now() { return DateTime.Now.ToString("yyyy-MM-dd HH:mm"); }

        public Record Load()
        {
            if (!File.Exists(File_)) return new Record();
            try { return json.Deserialize<Record>(File.ReadAllText(File_)) ?? new Record(); }
            catch { File.Copy(File_, File_ + ".damaged-" + DateTime.Now.Ticks); return new Record(); }
        }
        void Save(Record r)
        {
            Directory.CreateDirectory(sys.DataDir);
            var tmp = File_ + ".tmp"; File.WriteAllText(tmp, json.Serialize(r));
            if (File.Exists(File_)) File.Replace(tmp, File_, null); else File.Move(tmp, File_);
        }
        // Written to disk before the change happens, so a crash half way can still be undone.
        void Keep(Record rec, Item i, string data, List<RegBackup> regs)
        {
            rec.Entries.Add(new Entry { Id = Guid.NewGuid().ToString("N"), Item = i.Id, Title = i.Title, What = i.Before + " to " + i.After, When = Now(), Kind = i.Kind.ToString(), Data = data, Regs = regs });
            Save(rec);
        }

        public Dictionary<string, object> History()
        {
            var r = Load();
            return new Dictionary<string, object> { { "before", r.Before }, { "now", sys.Metrics() },
                { "entries", Enumerable.Reverse(r.Entries).Select(e => new Dictionary<string, object> { { "id", e.Id }, { "item", e.Item }, { "title", e.Title }, { "when", e.When }, { "app", e.Kind == "App" || e.Kind == "OneDrive" }, { "family", e.Kind == "App" ? e.Data : null } }).ToList() } };
        }

        public Dictionary<string, object> Undo(List<string> ids)
        {
            var rec = Load(); int ok = 0; var failed = new List<object>();
            // Newest first, so a value changed twice ends up where it started.
            foreach (var e in Enumerable.Reverse(rec.Entries).Where(e => ids.Contains(e.Id) && e.Kind != "App" && e.Kind != "OneDrive").ToList())
            {
                try
                {
                    switch (e.Kind)
                    {
                        case "Reg": case "Startup":
                            foreach (var b in Enumerable.Reverse(e.Regs)) Restore(b);
                            if (e.Item == "game-mouse") sys.ApplyMouse(MouseWas(e, "MouseThreshold1", 6), MouseWas(e, "MouseThreshold2", 10), MouseWas(e, "MouseSpeed", 1));
                            break;
                        case "Service":
                            var svc = e.Item.Substring(4); Must(Run("sc.exe", "config \"" + svc + "\" start= " + e.Data));
                            if (e.Data.Contains("auto")) Run("sc.exe", "start \"" + svc + "\""); break;
                        case "Task": Must(Run("schtasks.exe", "/Change /TN \"" + e.Item.Substring(5) + "\" /Enable")); break;
                        case "Power":
                            Must(Run("powercfg.exe", "/setactive " + e.Data));
                            if (e.Data != OurPlan) sys.Exec("powercfg.exe", "/delete " + OurPlan, 30); break;
                    }
                    rec.Entries.Remove(e); Save(rec); ok++;
                    foreach (var i in found.Where(i => i.Id == e.Item)) i.Done = false;
                }
                catch (Exception x) { Log("! " + e.Title + ": " + x.Message); failed.Add(new Dictionary<string, object> { { "title", e.Title }, { "why", x.Message } }); }
            }
            sys.SettingsChanged();
            return new Dictionary<string, object> { { "ok", ok }, { "failed", failed } };
        }
        static int MouseWas(Entry e, string name, int def)
        {
            var b = e.Regs.FirstOrDefault(r => r.Name == name); int v; return b != null && b.Existed && int.TryParse(b.Value, out v) ? v : def;
        }

        // ==== Services, power, OneDrive =============================================
        int ServiceStart(string name)
        {
            using (var root = sys.Root("HKLM")) using (var k = root.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + name)) { var v = k == null ? null : k.GetValue("Start"); return v is int ? (int)v : -1; }
        }
        bool ServiceDelayed(string name)
        {
            using (var root = sys.Root("HKLM")) using (var k = root.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + name)) return k != null && Convert.ToString(k.GetValue("DelayedAutostart")) == "1";
        }
        string ActivePlan()
        {
            var m = Regex.Match(sys.Exec("powercfg.exe", "/getactivescheme", 20).Out, "[0-9a-fA-F]{8}(-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}");
            return m.Success ? m.Value.ToLowerInvariant() : null;
        }
        string OneDriveSetup()
        {
            var local = System.IO.Path.Combine(sys.UserProfile, @"AppData\Local\Microsoft\OneDrive\OneDrive.exe");
            if (!sys.FileExists(local) && !sys.FileExists(sys.LongPath(@"%ProgramFiles%\Microsoft OneDrive\OneDrive.exe"))) return null;
            return new[] { sys.WinDir + @"\System32\OneDriveSetup.exe", sys.WinDir + @"\SysWOW64\OneDriveSetup.exe" }.FirstOrDefault(sys.FileExists);
        }
        bool FoldersInOneDrive()
        {
            using (var root = sys.Root("HKCU")) using (var k = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders"))
                return k != null && k.GetValueNames().Any(n => ("" + k.GetValue(n, "", RegistryValueOptions.DoNotExpandEnvironmentNames)).IndexOf("OneDrive", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        // ==== Desktop programs ======================================================
        static readonly Regex Trial = new Regex("McAfee|Norton|WildTangent|ExpressVPN|Booking|Avast|AVG |WinZip|CyberLink|Dropbox.*Promotion|WebAdvisor|Opera Stable|Amazon Assistant|Driver Booster|CCleaner|Web Companion", RegexOptions.IgnoreCase);
        // Drivers and shared parts that games and other programs rely on.
        static readonly Regex Needed = new Regex(@"^(NVIDIA|AMD |Intel|Realtek|Microsoft Visual C\+\+|Microsoft \.NET|Microsoft Windows Desktop Runtime|Microsoft ASP|Microsoft Edge|WebView2|Vulkan|Windows |Update for|Synaptics|Qualcomm|MediaTek|Killer )", RegexOptions.IgnoreCase);

        // Machine-wide programs only. Per-user entries can be edited without admin rights, so they are not run from here.
        IEnumerable<Item> Programs()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var l = new List<Item>();
            foreach (var path in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
                using (var root = sys.Root("HKLM")) using (var k = root.OpenSubKey(path))
                {
                    if (k == null) continue;
                    foreach (var n in k.GetSubKeyNames()) try { using (var s = k.OpenSubKey(n))
                    {
                        if (s == null) continue;
                        var name = Convert.ToString(s.GetValue("DisplayName")).Trim(); var cmd = Convert.ToString(s.GetValue("UninstallString")).Trim();
                        if (name == "" || cmd == "" || Convert.ToString(s.GetValue("SystemComponent")) == "1" || s.GetValue("ParentKeyName") != null || Needed.IsMatch(name) || !seen.Add(name)) continue;
                        if (Regex.IsMatch(cmd, @"msiexec", RegexOptions.IgnoreCase)) { var g = Regex.Match(cmd, @"\{[0-9A-Fa-f-]{36}\}"); if (!g.Success) continue; cmd = "\"" + sys.WinDir + "\\System32\\msiexec.exe\" /x " + g.Value; }
                        var kb = s.GetValue("EstimatedSize"); var trial = Trial.IsMatch(name);
                        l.Add(new Item { Id = "prog:" + path.Contains("WOW").ToString()[0] + n, Section = "programs", Area = "apps", Kind = Kind.Program, Title = name, Detail = trial ? Regex.IsMatch(name, "McAfee|Norton|Avast|AVG ", RegexOptions.IgnoreCase) ? "Often a trial. Microsoft Defender takes over once it is gone." : "Often preinstalled as a trial." : Convert.ToString(s.GetValue("Publisher")),
                            Command = cmd, Target = path + "\\" + n, Before = "Installed", After = "Uninstalled", Bytes = kb is int ? (long)(int)kb * 1024 : -1, Presets = trial ? "f" : "" });
                    } }
                    catch (System.Security.SecurityException) { } // locked by its own installer
                }
            return l.OrderBy(i => i.Presets == "" ? 1 : 0).ThenBy(i => i.Title, StringComparer.OrdinalIgnoreCase);
        }

        public static void Split(string cmd, out string exe, out string args)
        {
            cmd = Environment.ExpandEnvironmentVariables(cmd.Trim());
            if (cmd.StartsWith("\"")) { var e = cmd.IndexOf('"', 1); if (e < 0) e = cmd.Length; exe = cmd.Substring(1, e - 1); args = e + 1 < cmd.Length ? cmd.Substring(e + 1).Trim() : ""; return; }
            var at = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (at > 0) { exe = cmd.Substring(0, at + 4); args = cmd.Substring(at + 4).Trim(); return; }
            throw new Exception("Its uninstall command isn't one this app can run. Use Installed apps in Settings.");
        }

        // ==== Startup ===============================================================
        static readonly Regex Known = new Regex("MicrosoftEdgeAutoLaunch|Spotify|Discord|Steam|EpicGames|Teams|Skype|Opera|CCleaner|Adobe|GoogleChromeAutoLaunch|Battle\\.net|EADM|EA ?App|Ubisoft|GogGalaxy|RiotClient|iTunesHelper|Zoom", RegexOptions.IgnoreCase);

        // Uses the same on/off list as Task Manager, so nothing is deleted.
        IEnumerable<Item> Startup()
        {
            const string run = @"Software\Microsoft\Windows\CurrentVersion\Run", ok = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
            var l = new List<Item>();
            foreach (var src in new[] { new[] { "HKCU", run, "Run" }, new[] { "HKLM", run, "Run" }, new[] { "HKLM", @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "Run32" } })
                using (var root = sys.Root(src[0])) using (var k = root.OpenSubKey(src[1]))
                    if (k != null) foreach (var n in k.GetValueNames()) if (n != "") l.Add(StartItem(src[0], ok + src[2], n, n, Convert.ToString(k.GetValue(n))));
            foreach (var f in new[] { new[] { "HKCU", System.IO.Path.Combine(sys.UserProfile, @"AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup") }, new[] { "HKLM", sys.LongPath(@"%ProgramData%\Microsoft\Windows\Start Menu\Programs\StartUp") } })
                if (Directory.Exists(f[1])) foreach (var p in Directory.GetFiles(f[1])) { var n = System.IO.Path.GetFileName(p); if (n != "desktop.ini") l.Add(StartItem(f[0], ok + "StartupFolder", n, System.IO.Path.GetFileNameWithoutExtension(n), p)); }
            return l.OrderBy(i => i.Done ? 1 : 0).ThenBy(i => i.Title, StringComparer.OrdinalIgnoreCase);
        }

        Item StartItem(string hive, string key, string name, string title, string cmd)
        {
            var off = new byte[12]; off[0] = 3; BitConverter.GetBytes(DateTime.Now.ToFileTime()).CopyTo(off, 4);
            var set = new RegSet(hive, key, name, off) { Type = RegistryValueKind.Binary }; var now = Read(set) as byte[];
            if (title.StartsWith("MicrosoftEdgeAutoLaunch")) title = "Microsoft Edge";
            if (title.StartsWith("GoogleChromeAutoLaunch")) title = "Google Chrome";
            if (title == "SecurityHealth") title = "Windows Security";
            var security = Regex.IsMatch(name, "SecurityHealth|Defender", RegexOptions.IgnoreCase);
            var i = new Item { Id = "start:" + hive + ":" + key.Substring(key.LastIndexOf('\\') + 1) + ":" + name, Section = "startup", Area = "startup", Kind = Kind.Startup, Title = title, Detail = cmd, Done = now != null && now.Length > 0 && (now[0] & 1) == 1, Presets = Known.IsMatch(name) ? "gf" : "" };
            if (security) { i.Blocked = true; i.BlockedWhy = "Shows Windows Security warnings. Left on."; }
            i.Regs.Add(set); return i;
        }

        // ==== Clean-up ==============================================================
        IEnumerable<string> CleanDirs(string id)
        {
            var w = sys.WinDir; var local = System.IO.Path.Combine(sys.UserProfile, "AppData", "Local");
            if (id == "temp") return new[] { System.IO.Path.Combine(local, "Temp"), System.IO.Path.Combine(w, "Temp") };
            if (id == "update") return new[] { System.IO.Path.Combine(w, "SoftwareDistribution", "Download") };
            return new[] { System.IO.Path.Combine(w, "Minidump"), System.IO.Path.Combine(local, "CrashDumps") };
        }
        static readonly TimeSpan Day = TimeSpan.FromDays(1);

        long CleanSize(string id)
        {
            if (id == "bin") return sys.RecycleBinSize();
            var t = CleanDirs(id).Sum(d => Math.Max(0, DirSize(d, id == "temp")));
            if (id == "dumps") { var f = new FileInfo(System.IO.Path.Combine(sys.WinDir, "MEMORY.DMP")); if (f.Exists) t += f.Length; }
            return t;
        }

        long CleanNow(string id)
        {
            var size = CleanSize(id);
            if (id == "bin") { Log("Clear-RecycleBin"); if (!sys.EmptyRecycleBin()) throw new Exception("Windows could not empty the Recycle Bin."); return size; }
            var stopped = false;
            if (id == "update") stopped = Run("sc.exe", "stop wuauserv").Ok;
            if (stopped) System.Threading.Thread.Sleep(3000);
            try
            {
                long freed = 0;
                foreach (var d in CleanDirs(id)) { Log("del " + d); freed += Empty(d, id == "temp", 0); }
                if (id == "dumps") freed += Delete(new FileInfo(System.IO.Path.Combine(sys.WinDir, "MEMORY.DMP")));
                return freed;
            }
            finally { if (stopped) Run("sc.exe", "start wuauserv"); }
        }

        static long Delete(FileInfo f) { try { if (!f.Exists) return 0; var n = f.Length; f.Attributes = FileAttributes.Normal; f.Delete(); return n; } catch { return 0; } } // in use: leave it

        // Never follows links, so nothing outside the folder can be deleted.
        static long Empty(string dir, bool oldOnly, int depth)
        {
            long freed = 0; DirectoryInfo d;
            try { d = new DirectoryInfo(dir); if (!d.Exists || (d.Attributes & FileAttributes.ReparsePoint) != 0) return 0; } catch { return 0; }
            FileSystemInfo[] items; try { items = d.GetFileSystemInfos(); } catch { return 0; }
            foreach (var x in items)
            {
                if ((x.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                var f = x as FileInfo;
                if (f != null) { if (!oldOnly || DateTime.UtcNow - f.LastWriteTimeUtc > Day) freed += Delete(f); }
                else
                {
                    freed += Empty(x.FullName, oldOnly, depth + 1);
                    try { if (!oldOnly || DateTime.UtcNow - x.LastWriteTimeUtc > Day) Directory.Delete(x.FullName, false); } catch { } // not empty: keep it
                }
            }
            return freed;
        }

        static long DirSize(string dir, bool oldOnly)
        {
            if (string.IsNullOrEmpty(dir)) return -1;
            try
            {
                var d = new DirectoryInfo(dir); if (!d.Exists || (d.Attributes & FileAttributes.ReparsePoint) != 0) return -1; long t = 0;
                foreach (var x in d.GetFileSystemInfos())
                {
                    if ((x.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    var f = x as FileInfo;
                    if (f != null) { if (!oldOnly || DateTime.UtcNow - f.LastWriteTimeUtc > Day) t += f.Length; }
                    else t += Math.Max(0, DirSize(x.FullName, oldOnly));
                }
                return t;
            }
            catch { return -1; }
        }
    }
}
