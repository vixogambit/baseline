using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace Baseline
{
    public sealed class ExecResult { public int Code; public string Out = ""; public bool Ok { get { return Code == 0; } } }

    // Everything that talks to Windows outside the registry goes through here, so it can be swapped out in tests.
    public class Sys
    {
        public string UserSid;           // set when the signed-in user is not the account that approved the admin prompt
        public string UserProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        public string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Baseline");

        static string System32 { get { return Environment.SystemDirectory; } }
        static string Windows { get { return Environment.GetFolderPath(Environment.SpecialFolder.Windows); } }

        public virtual RegistryKey Root(string hive)
        {
            if (hive == "HKLM") return RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            if (UserSid == null) return RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            var k = RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Registry64).OpenSubKey(UserSid, true);
            if (k == null) throw new Exception("Can't open the settings of the signed-in user.");
            return k;
        }

        public virtual ExecResult Exec(string file, string args, int timeoutSec)
        {
            var path = file.Contains("\\") ? file : Path.Combine(System32, file);
            var psi = new ProcessStartInfo(path, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = System32 };
            if (file.EndsWith("powershell.exe")) { psi.StandardOutputEncoding = Encoding.UTF8; psi.StandardErrorEncoding = Encoding.UTF8; }
            var sb = new StringBuilder();
            using (var p = new Process { StartInfo = psi })
            {
                DataReceivedEventHandler h = (s, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                p.OutputDataReceived += h; p.ErrorDataReceived += h;
                p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
                if (!p.WaitForExit(timeoutSec * 1000)) { try { p.Kill(); } catch { } return new ExecResult { Code = -1, Out = "Timed out after " + timeoutSec + " seconds." }; }
                p.WaitForExit();
                lock (sb) return new ExecResult { Code = p.ExitCode, Out = sb.ToString().Trim() };
            }
        }

        // Scripts use single quotes only, so they pass through the command line unchanged.
        public virtual ExecResult PowerShell(string script, int timeoutSec)
        {
            var full = "[Console]::OutputEncoding=[Text.Encoding]::UTF8; $ProgressPreference='SilentlyContinue'; $ErrorActionPreference='Stop'; try { " + script + " } catch { $_.Exception.Message; exit 1 }";
            return Exec(Path.Combine(System32, @"WindowsPowerShell\v1.0\powershell.exe"), "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"" + full + "\"", timeoutSec);
        }

        // Opens another program's own window (its uninstaller) and waits for it.
        // Many uninstallers hand over to a second process, so the caller decides when it is finished.
        public virtual void Launch(string exe, string args, Func<bool> waiting)
        {
            using (var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false }))
                while (waiting()) { if (p.HasExited && p.ExitCode != 0) return; System.Threading.Thread.Sleep(500); }
        }

        public virtual bool FileExists(string p) { return File.Exists(p); }
        public virtual string LongPath(string s) { return Environment.ExpandEnvironmentVariables(s); }
        public virtual string WinDir { get { return Windows; } }

        // ---- Facts about the PC ----------------------------------------------------
        public virtual int Build
        {
            get { using (var k = Root("HKLM").OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion")) { int b; int.TryParse(Convert.ToString(k.GetValue("CurrentBuildNumber")), out b); return b; } }
        }

        public virtual Dictionary<string, object> Info()
        {
            var d = new Dictionary<string, object>();
            using (var k = Root("HKLM").OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
            {
                var name = Convert.ToString(k.GetValue("ProductName"));
                if (Build >= 22000) name = name.Replace("Windows 10", "Windows 11");
                d["windows"] = name + " " + Convert.ToString(k.GetValue("DisplayVersion") ?? k.GetValue("ReleaseId"));
            }
            using (var k = Root("HKLM").OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0")) d["cpu"] = k == null ? "" : Convert.ToString(k.GetValue("ProcessorNameString")).Trim();
            d["gpu"] = Gpu();
            d["laptop"] = OnLaptop;
            d["managed"] = Managed();
            foreach (var m in Metrics()) d[m.Key] = m.Value;
            return d;
        }

        string Gpu()
        {
            var best = "";
            using (var k = Root("HKLM").OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                if (k != null) foreach (var n in k.GetSubKeyNames())
                {
                    if (n.Length != 4) continue;
                    try
                    {
                        using (var s = k.OpenSubKey(n))
                        {
                            var name = Convert.ToString(s.GetValue("DriverDesc"));
                            if (name == "" || name.StartsWith("Microsoft")) continue;
                            if (best == "" || name.Contains("NVIDIA") || name.Contains("RX ")) best = name;
                        }
                    }
                    catch { }
                }
            return best;
        }

        public virtual Dictionary<string, object> Metrics()
        {
            var m = new MEMORYSTATUSEX(); m.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)); GlobalMemoryStatusEx(ref m);
            var drive = new DriveInfo(Path.GetPathRoot(Windows));
            var procs = Process.GetProcesses(); var count = procs.Length; foreach (var p in procs) p.Dispose();
            return new Dictionary<string, object> { { "processes", count }, { "ramUsed", (long)(m.ullTotalPhys - m.ullAvailPhys) }, { "ramTotal", (long)m.ullTotalPhys }, { "free", drive.AvailableFreeSpace } };
        }

        public virtual bool OnLaptop
        {
            get { SYSTEM_POWER_STATUS s; return GetSystemPowerStatus(out s) && s.BatteryFlag != 255 && (s.BatteryFlag & 128) == 0; }
        }

        bool Managed()
        {
            IntPtr name; int status;
            if (NetGetJoinInformation(null, out name, out status) != 0) return false;
            NetApiBufferFree(name); return status == 3; // joined to a domain
        }

        // Explorer opens it, so the Store does not start with admin rights.
        public virtual void OpenLink(string uri) { using (Process.Start(new ProcessStartInfo(Path.Combine(Windows, "explorer.exe"), "\"" + uri + "\"") { UseShellExecute = false })) { } }

        // ---- Live effects ----------------------------------------------------------
        public virtual void ApplyMouse(int threshold1, int threshold2, int speed)
        {
            if (UserSid != null) return; // another account's settings load when they next sign in
            SystemParametersInfo(0x0004, 0, new[] { threshold1, threshold2, speed }, 2);
        }

        public virtual void SettingsChanged()
        {
            IntPtr r; SendMessageTimeout((IntPtr)0xffff, 0x001A, IntPtr.Zero, "ImmersiveColorSet", 2, 2000, out r);
        }

        public virtual long RecycleBinSize()
        {
            var q = new SHQUERYRBINFO(); q.cbSize = Marshal.SizeOf(typeof(SHQUERYRBINFO));
            return SHQueryRecycleBin(null, ref q) == 0 ? q.i64Size : 0;
        }
        public virtual bool EmptyRecycleBin() { return SHEmptyRecycleBin(IntPtr.Zero, null, 7) == 0; }

        // ---- Accounts --------------------------------------------------------------
        // If a standard user typed in another account's admin password, this process runs as that other account.
        // Find who is really signed in, so their settings get changed and not the administrator's.
        public void FindSignedInUser()
        {
            var me = WindowsIdentity.GetCurrent().User;
            var session = Process.GetCurrentProcess().SessionId;
            foreach (var p in Process.GetProcessesByName("explorer"))
            {
                IntPtr h = IntPtr.Zero, tok = IntPtr.Zero;
                try
                {
                    if (p.SessionId != session) continue;
                    h = OpenProcess(0x1000, false, p.Id);
                    if (h == IntPtr.Zero || !OpenProcessToken(h, 8, out tok)) continue;
                    using (var id = new WindowsIdentity(tok))
                    {
                        if (id.User == me) return;
                        UserSid = id.User.Value;
                        using (var k = Root("HKLM").OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\" + UserSid))
                            if (k != null) UserProfile = Convert.ToString(k.GetValue("ProfileImagePath"));
                        return;
                    }
                }
                finally { if (tok != IntPtr.Zero) CloseHandle(tok); if (h != IntPtr.Zero) CloseHandle(h); p.Dispose(); }
            }
        }

        // The undo record is replayed with admin rights, so only administrators may write to its folder.
        public virtual void SecureDataDir()
        {
            var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
            var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
            if (Directory.Exists(DataDir))
            {
                var owner = Directory.GetAccessControl(DataDir).GetOwner(typeof(SecurityIdentifier));
                var linked = (File.GetAttributes(DataDir) & FileAttributes.ReparsePoint) != 0;
                if (!linked && (owner.Equals(admins) || owner.Equals(system))) return;
                Directory.Move(DataDir, DataDir + ".untrusted-" + DateTime.Now.Ticks);
            }
            var acl = new DirectorySecurity();
            acl.SetAccessRuleProtection(true, false);
            acl.SetOwner(admins);
            var inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            acl.AddAccessRule(new FileSystemAccessRule(admins, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
            acl.AddAccessRule(new FileSystemAccessRule(system, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
            Directory.CreateDirectory(DataDir, acl);
        }

        // ---- Win32 -----------------------------------------------------------------
        [StructLayout(LayoutKind.Sequential)] struct MEMORYSTATUSEX { public uint dwLength, dwMemoryLoad; public ulong ullTotalPhys, ullAvailPhys, a, b, c, d, e; }
        [StructLayout(LayoutKind.Sequential)] struct SYSTEM_POWER_STATUS { public byte ACLineStatus, BatteryFlag, BatteryLifePercent, Reserved; public int a, b; }
        [StructLayout(LayoutKind.Sequential)] struct SHQUERYRBINFO { public int cbSize; public long i64Size, i64NumItems; }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
        [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr p, int access, out IntPtr tok);
        [DllImport("user32.dll", SetLastError = true)] static extern bool SystemParametersInfo(int action, int param, int[] v, int flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr h, int msg, IntPtr w, string l, int flags, int timeout, out IntPtr result);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBin(string root, ref SHQUERYRBINFO q);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBin(IntPtr h, string root, int flags);
        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)] static extern int NetGetJoinInformation(string server, out IntPtr name, out int status);
        [DllImport("netapi32.dll")] static extern int NetApiBufferFree(IntPtr p);
    }
}
