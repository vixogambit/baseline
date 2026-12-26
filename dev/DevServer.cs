// Test harness: the real engine and bridge on Linux, with a pretend Windows behind them.
// The registry is Mono's file-based one, so backup, write and undo run for real.
using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Net; using System.Text; using System.Text.RegularExpressions; using System.Threading; using Microsoft.Win32;
namespace Baseline {
  class FakeSys : Sys {
    public List<string> Ran = new List<string>(); public HashSet<string> Gone = new HashSet<string>(), Off = new HashSet<string>(); public string Plan = "381b4222-f694-41f0-9685-ff5bb260df2e"; public bool FailRestore, Slow, FailApps; public string Base;
    public FakeSys(string dir) { Base = dir; DataDir = dir + "/data"; UserProfile = dir + "/user"; }
    public override RegistryKey Root(string h) { return Registry.CurrentUser.CreateSubKey(@"Software\BaselineTest\" + h); }
    public override string WinDir { get { return Base + "/win"; } }
    public override string LongPath(string s) { return s.Replace("%ProgramFiles%", Base + "/pf").Replace("%ProgramData%", Base + "/pd"); }
    public override bool FileExists(string p) { return p.Contains("OneDrive"); }
    public static string[][] Apps = { new[]{"Microsoft.Copilot","148"},new[]{"Microsoft.BingNews","21"},new[]{"Microsoft.BingWeather","34"},new[]{"Microsoft.MicrosoftOfficeHub","64"},new[]{"Microsoft.MicrosoftSolitaireCollection","212"},new[]{"Clipchamp.Clipchamp","388"},new[]{"MicrosoftWindows.Client.WebExperience","96"},new[]{"Microsoft.YourPhone","176"},new[]{"MSTeams","304"},new[]{"Microsoft.OutlookForWindows","18"},new[]{"Microsoft.GamingApp","289"},new[]{"Microsoft.XboxGamingOverlay","41"},new[]{"king.com.CandyCrushSaga","240"},new[]{"king.com.CandyCrushSodaSaga","260"},new[]{"7EE7776C.LinkedInforWindows","12"},new[]{"Microsoft.WindowsStore","90"},new[]{"Microsoft.Paint","30"} };
    public override ExecResult Exec(string f, string a, int t) { lock (Ran) Ran.Add(Path.GetFileName(f.Replace('\\','/')) + " " + a); if (Slow) Thread.Sleep(60);
      if (f == "powercfg.exe") { if (a == "/getactivescheme") return new ExecResult { Out = "Power Scheme GUID: " + Plan + "  (x)" }; if (a.StartsWith("/setactive")) { var g = a.Substring(11); if (g.StartsWith("8c5e") ) return new ExecResult { Code = 1, Out = "Invalid" }; Plan = g; } }
      if (f == "schtasks.exe") { var n = Regex.Match(a, "\"(.*)\"").Groups[1].Value; if (a.Contains("/Disable")) Off.Add(n); else Off.Remove(n); }
      if (f == "sc.exe" && a.StartsWith("config")) { var m = Regex.Match(a, "config \"(.*)\" start= (.*)"); if (m.Groups[1].Value == "Fax") return new ExecResult { Code = 5, Out = "\n[SC] OpenService FAILED 5:\n\nAccess is denied." }; using (var k = Root("HKLM").CreateSubKey(@"SYSTEM\CurrentControlSet\Services\" + m.Groups[1].Value)) k.SetValue("Start", m.Groups[2].Value == "disabled" ? 4 : m.Groups[2].Value == "demand" ? 3 : 2); }
      return new ExecResult(); }
    public override ExecResult PowerShell(string s, int t) { lock (Ran) Ran.Add("PS " + s); if (Slow) Thread.Sleep(150);
      if (s.Contains("Checkpoint")) return FailRestore ? new ExecResult { Code = 1, Out = "The service cannot be started because it is disabled." } : new ExecResult();
      if (s.Contains("ConvertTo-Json") && FailApps) return new ExecResult { Code = 1, Out = "The Appx module could not be loaded." };
      if (s.Contains("ConvertTo-Json")) { var tasks = new[] { @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser", @"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator" };
        return new ExecResult { Out = new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new Dictionary<string, object> { { "a", s.Contains("Get-AppxPackage") ? Apps.Where(x => !Gone.Contains(x[0])).Select(x => new Dictionary<string, object> { { "Name", x[0] }, { "PackageFullName", x[0] + "_1.0_x64__abc" }, { "PackageFamilyName", x[0] + "_abc" }, { "InstallLocation", Base + "/apps/" + x[0] } }).ToArray() : new object[0] }, { "t", tasks.Select(x => new Dictionary<string, object> { { "p", x }, { "off", Off.Contains(x) } }).ToArray() } }) }; }
      var r = Regex.Match(s, "Remove-AppxPackage -Package '(.*?)_1.0"); if (r.Success) Gone.Add(r.Groups[1].Value); return new ExecResult(); }
    public override void Launch(string e, string a, Func<bool> w) { lock (Ran) Ran.Add("LAUNCH " + e + " | " + a); if (e.EndsWith("x.exe")) return; var k = a.Contains("/x {") ? a.Substring(3) : e.Contains("McAfee") ? "mcafee" : "obs"; Root("HKLM").DeleteSubKeyTree(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + k); }
    public override int Build { get { return 26200; } }
    public override bool OnLaptop { get { return Laptop; } } public bool Laptop = false;
    public override Dictionary<string, object> Metrics() { return new Dictionary<string, object> { { "processes", 214 - Gone.Count * 3 }, { "ramUsed", 7623456789L }, { "ramTotal", 34276458496L }, { "free", 126500000000L } }; }
    public override Dictionary<string, object> Info() { var d = Metrics(); d["windows"] = "Windows 11 Pro 25H2"; d["cpu"] = "AMD Ryzen 7 7800X3D 8-Core Processor"; d["gpu"] = "NVIDIA GeForce RTX 4070"; d["laptop"] = false; d["managed"] = false; return d; }
    public override void ApplyMouse(int a, int b, int c) { Ran.Add("MOUSE " + a + b + c); } public override void SettingsChanged() { } public override long RecycleBinSize() { return 1300000000; } public override bool EmptyRecycleBin() { return true; } public override void OpenLink(string u) { Ran.Add("OPEN " + u); }
    public void Seed() {
      try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\BaselineTest"); } catch { }
      Action<string, string, string, object, RegistryValueKind> S = (h, p, n, v, k) => { using (var r = Root(h).CreateSubKey(p)) r.SetValue(n, v, k); }; var D = RegistryValueKind.DWord; var Z = RegistryValueKind.String;
      S("HKCU", @"Control Panel\Mouse", "MouseSpeed", "1", Z); S("HKCU", @"Control Panel\Mouse", "MouseThreshold1", "6", Z); S("HKCU", @"Control Panel\Mouse", "MouseThreshold2", "10", Z);
      S("HKCU", @"Control Panel\Accessibility\StickyKeys", "Flags", "511", Z); S("HKLM", @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 1, D);
      S("HKCU", @"Software\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings", "VRROptimizeEnable=1;SwapEffectUpgradeEnable=0;", Z);
      S("HKLM", @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0, D); S("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt", 1, D);
      foreach (var x in new[] { "DiagTrack:2", "dmwappushservice:3", "MapsBroker:2", "Fax:3", "Spooler:2", "WSearch:2", "RetailDemo:4" }) S("HKLM", @"SYSTEM\CurrentControlSet\Services\" + x.Split(':')[0], "Start", int.Parse(x.Split(':')[1]), D);
      S("HKLM", @"SYSTEM\CurrentControlSet\Services\MapsBroker", "DelayedAutostart", 1, D);
      var run = @"Software\Microsoft\Windows\CurrentVersion\Run"; S("HKCU", run, "Discord", @"C:\Users\me\AppData\Local\Discord\Update.exe --processStart Discord.exe", Z); S("HKCU", run, "Steam", "\"C:\\Program Files (x86)\\Steam\\steam.exe\" -silent", Z); S("HKLM", run, "SecurityHealth", @"%windir%\system32\SecurityHealthSystray.exe", Z); S("HKCU", run, "MicrosoftEdgeAutoLaunch_5EF", "\"C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe\" --no-startup-window --win-session-start", Z); S("HKLM", run, "RtkAudUService", @"C:\Windows\System32\DriverStore\RtkAudUService64.exe -background", Z);
      S("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", "Steam", new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
      var un = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\"; Action<string, string, string, string, int> P = (k, n, pub, u, kb) => { S("HKLM", un + k, "DisplayName", n, Z); S("HKLM", un + k, "Publisher", pub, Z); S("HKLM", un + k, "UninstallString", u, Z); S("HKLM", un + k, "EstimatedSize", kb, D); };
      P("mcafee", "McAfee LiveSafe", "McAfee, LLC", "\"C:\\Program Files\\McAfee\\mcuihost.exe\" /body:misp /id:uninstall", 820000); P("{11111111-2222-3333-4444-555555555555}", "WinZip 28", "Corel", "MsiExec.exe /I{11111111-2222-3333-4444-555555555555}", 210000); P("obs", "OBS Studio", "OBS Project", @"C:\Program Files\obs-studio\uninstall.exe", 410000); P("nv", "NVIDIA Graphics Driver 600.1", "NVIDIA", "x.exe", 1); P("xss", "<img src=x onerror=alert(1)>", "Test", "C:\\x.exe /u", 1);
      S("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders", "Desktop", @"%USERPROFILE%\Desktop", Z);
      foreach (var a in Apps) { Directory.CreateDirectory(Base + "/apps/" + a[0]); using (var f = File.Create(Base + "/apps/" + a[0] + "/x")) f.SetLength(int.Parse(a[1]) * 1048576L); }
      var tmp = UserProfile + "/AppData/Local/Temp"; Directory.CreateDirectory(tmp + "/old"); using (var f = File.Create(tmp + "/old/a.tmp")) f.SetLength(900 << 20); File.SetLastWriteTimeUtc(tmp + "/old/a.tmp", DateTime.UtcNow.AddDays(-5)); File.WriteAllText(tmp + "/new.tmp", "in use");
      Directory.CreateDirectory(WinDir + "/SoftwareDistribution/Download"); using (var f = File.Create(WinDir + "/SoftwareDistribution/Download/u.cab")) f.SetLength(1600L << 20);
    }
  }
  static class Dev {
    static string Dump(string h) { return string.Join("\n", Dump0(h).Split('\n').Where(x => !x.ToLower().Contains("uninstall"))); } static string Dump0(string h) { var sb = new StringBuilder(); Action<RegistryKey, string> w = null; w = (k, p) => { sb.AppendLine(p); foreach (var n in k.GetValueNames().OrderBy(x => x, StringComparer.Ordinal)) { var v = k.GetValue(n, null, RegistryValueOptions.DoNotExpandEnvironmentNames); sb.AppendLine(p + "|" + n + "|" + k.GetValueKind(n) + "|" + (v is byte[] ? BitConverter.ToString((byte[])v) : v)); } foreach (var s in k.GetSubKeyNames().OrderBy(x => x, StringComparer.Ordinal)) using (var c = k.OpenSubKey(s)) w(c, p + "\\" + s); }; using (var r = Registry.CurrentUser.OpenSubKey(@"Software\BaselineTest\" + h)) if (r != null) w(r, h); return sb.ToString(); }
    static int bad; static void Ok(bool c, string n) { Console.WriteLine((c ? "ok   " : "FAIL ") + n); if (!c) bad++; }
    static int Tests(string dir) {
      var s = new FakeSys(dir); s.Seed(); var log = new List<string>(); var e = new Engine(s, (n, d) => { if (n == "log") log.Add("" + d); }); var before = Dump("HKCU") + Dump("HKLM");
      var none = e.Scan(new string[0]); Ok(none.Count == 0 && s.Ran.Count == 0, "no permission: nothing read, nothing run");
      var only = e.Scan(new[] { "startup" }); Ok(only.Count == 5 && only.All(i => (string)i["section"] == "startup") && s.Ran.Count == 0, "startup permission shows startup only");
      e.Apply(new List<string> { "ads-id", "svc:DiagTrack" }, false); Ok(Dump("HKCU") + Dump("HKLM") == before, "items outside allowed areas are refused");
      var all = new[] { "apps", "settings", "services", "startup", "power", "files" }; var l = e.Scan(all); Func<string, Dictionary<string, object>> I = id => l.FirstOrDefault(x => (string)x["id"] == id);
      Ok(Dump("HKCU") + Dump("HKLM") == before, "scan changes nothing");
      Ok(I("app:Microsoft.WindowsStore") == null && I("app:Microsoft.Paint") == null, "Store and Paint are never offered"); Ok(l.Count(x => ((string)x["id"]).StartsWith("app:king")) == 2, "wildcard apps each listed"); Ok(!l.Any(x => ((string)x["title"]).StartsWith("NVIDIA")), "drivers left out");
      Ok((bool)I("tel-level")["done"], "stricter telemetry value is not loosened"); Ok((bool)I("game-mode")["done"], "Game Mode default counts as on"); Ok((bool)l.First(x => ((string)x["id"]).EndsWith("SecurityHealth"))["blocked"], "Windows Security startup is locked");
      Ok(l.Where(x => x["caution"] != null && (string)x["id"] != "recall").All(x => (string)x["presets"] == ""), "nothing with a warning is preselected");
      Ok(l.Select(x => x["id"]).Distinct().Count() == l.Count, "ids are unique");
      s.FailApps = true; var part = e.Scan(all); Ok(part.Count > 40 && e.Skipped.Count == 1, "app list failing leaves the rest of the scan usable (" + part.Count + " items)"); s.FailApps = false; l = e.Scan(all); Ok(e.Skipped.Count == 0, "normal scan skips nothing");
      s.FailRestore = true; var rf = e.Apply(l.Select(x => (string)x["id"]).ToList(), true); var mid = Dump("HKCU") + Dump("HKLM"); if (mid != before) { File.WriteAllText("/tmp/b.txt", before); File.WriteAllText("/tmp/m.txt", mid); } Ok(rf.ContainsKey("restoreFailed") && Dump("HKCU") + Dump("HKLM") == before && !File.Exists(dir + "/data/changes.json"), "failed restore point stops everything"); s.FailRestore = false;
      var a = e.Apply(l.Select(x => (string)x["id"]).ToList(), true); var fails = (List<object>)a["failed"];
      Ok(fails.Count == 2 && log.Contains("! Fax: Access is denied.") && log.Any(x => x.Contains("still installed")), "a refused service and a cancelled uninstall are reported, the rest go on (" + a["ok"] + " ok)");
      var now = Dump("HKCU"); Ok(now.Contains("VRROptimizeEnable=1;SwapEffectUpgradeEnable=1;"), "other DirectX settings kept"); Ok(now.ToLower().Contains("stickykeys|flags|string|507"), "Sticky Keys itself stays on"); Ok(s.Plan.StartsWith("ba5e11fe"), "power plan falls back to a copy");
      Ok(s.Ran.Any(x => x.StartsWith("LAUNCH") && x.Contains("/x {1111")) && s.Ran.Any(x => x == @"LAUNCH C:\Program Files\obs-studio\uninstall.exe | "), "uninstall commands parsed");
      Ok(!File.Exists(dir + "/user/AppData/Local/Temp/old/a.tmp") && File.Exists(dir + "/user/AppData/Local/Temp/new.tmp"), "old temp deleted, fresh temp kept");
      var l2 = e.Scan(all); Ok(l2.Where(x => (string)x["section"] != "programs" && !(bool)x["done"] && !(bool)x["blocked"]).All(x => new[] { "onedrive", "clean:bin", "svc:Fax" }.Contains((string)x["id"])), "rescan sees everything as set");
      var h = (List<Dictionary<string, object>>)e.History()["entries"]; var u = e.Undo(h.Select(x => (string)x["id"]).ToList()); Ok(((List<object>)u["failed"]).Count == 0 && !h.Any(x => (string)x["title"] == "Fax"), "failed change is not listed, everything else undoes (" + u["ok"] + " ok)");
      var after = Dump("HKCU") + Dump("HKLM"); Ok(after == before, "undo puts every registry value and key back exactly");
      if (after != before) { File.WriteAllText("/tmp/b.txt", before); File.WriteAllText("/tmp/a.txt", after); }
      Ok(s.Plan.StartsWith("381b") && s.Off.Count == 0 && s.Ran.Any(x => x.Contains("\"MapsBroker\" start= delayed-auto")), "power, tasks and service modes back"); Ok(s.Ran.Contains("MOUSE 6101"), "mouse restored live");
      Console.WriteLine(bad == 0 ? "ALL PASSED" : bad + " FAILED"); return bad; }
    static int Main(string[] a) { var dir = a[1]; if (a[0] == "test") return Tests(dir);
      var s = new FakeSys(dir); s.Seed(); s.Slow = true; s.FailRestore = a.Contains("norestore"); StreamWriter cur = null; var b = new Bridge(s, m => { lock (s) { cur.WriteLine(m); cur.Flush(); } });
      var h = new HttpListener(); h.Prefixes.Add("http://127.0.0.1:8123/"); h.Start();
      while (true) { var c = h.GetContext(); try { if (c.Request.HttpMethod == "GET") { var x = File.ReadAllBytes("src/ui.html"); c.Response.ContentType = "text/html; charset=utf-8"; c.Response.OutputStream.Write(x, 0, x.Length); c.Response.Close(); continue; }
        var body = new StreamReader(c.Request.InputStream).ReadToEnd(); c.Response.SendChunked = true; cur = new StreamWriter(c.Response.OutputStream, new UTF8Encoding(false)); b.Handle(body); cur.Dispose(); c.Response.Close(); } catch (Exception e) { Console.WriteLine(e); } } }
  }
}
