using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;

// Windows libraries load from System32 only, never from the folder the .exe happens to sit in.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
[assembly: AssemblyTitle("Baseline")]
[assembly: AssemblyProduct("Baseline")]
[assembly: AssemblyDescription("Clean up and tune Windows for gaming")]
[assembly: AssemblyVersion("1.0.2.0")]
[assembly: AssemblyFileVersion("1.0.2.0")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace Baseline
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            // This runs as administrator, and .NET would prefer a library lying next to the .exe over the built-in one.
            var planted = Planted(AppDomain.CurrentDomain.BaseDirectory);
            if (planted != null) { MessageBox.Show("Baseline did not start, because this file is next to it:\n\n" + planted + "\n\nBaseline never needs it, and it could be harmful. Move Baseline.exe to its own empty folder.", "Baseline", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

            // The two WebView2 libraries travel inside the .exe.
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
            {
                var b = Resource(new AssemblyName(e.Name).Name + ".dll"); return b == null ? null : Assembly.Load(b);
            };
            bool first;
            using (new Mutex(true, "Baseline.SingleInstance", out first))
            {
                if (!first) { MessageBox.Show("Baseline is already open.", "Baseline"); return; }
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                Start();
            }
        }

        static string Planted(string folder)
        {
            foreach (var name in new[] { "Microsoft.Web.WebView2.Core", "Microsoft.Web.WebView2.WinForms" })
                foreach (var file in new[] { name + ".dll", name + ".exe", Path.Combine(name, name + ".dll"), Path.Combine(name, name + ".exe") })
                    if (File.Exists(Path.Combine(folder, file))) return file;
            return null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Start()
        {
            try
            {
                var sys = new Sys(); sys.FindSignedInUser(); sys.SecureDataDir();
                Application.Run(new Window(sys));
            }
            catch (Exception e) { MessageBox.Show("Baseline could not start.\n\n" + e.Message, "Baseline", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }

        public static byte[] Resource(string name)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if (s == null) return null;
                using (var m = new MemoryStream()) { s.CopyTo(m); return m.ToArray(); }
            }
        }
    }

    sealed class Window : Form
    {
        readonly Sys sys; readonly WebView2 view = new WebView2 { Dock = DockStyle.Fill }; Bridge bridge; bool loaded; volatile bool busy;

        public Window(Sys sys)
        {
            this.sys = sys; Text = "Baseline"; StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None; // the page scales itself; only the window needs sizing
            float k; using (var g = Graphics.FromHwnd(IntPtr.Zero)) k = g.DpiX / 96f;
            var room = Screen.PrimaryScreen.WorkingArea.Size;
            Size = new Size(Math.Min((int)(1096 * k), room.Width), Math.Min((int)(780 * k), room.Height));
            MinimumSize = new Size(Math.Min((int)(880 * k), room.Width), Math.Min((int)(560 * k), room.Height));
            using (var i = new MemoryStream(Program.Resource("app.ico"))) Icon = new Icon(i);
            var dark = Dark(); BackColor = dark ? Color.FromArgb(0x1F, 0x21, 0x22) : Color.White; view.DefaultBackgroundColor = BackColor;
            Controls.Add(view); Load += async (s, e) => await Open();
            FormClosing += (s, e) =>
            {
                if (busy && MessageBox.Show("Changes are still being made. Close anyway? Finished changes stay in Undo.", "Baseline", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) e.Cancel = true;
            };
        }

        static bool Dark()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")) return k != null && Convert.ToString(k.GetValue("AppsUseLightTheme")) == "0";
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            var dark = Dark(); int on = dark ? 1 : 0, side = dark ? 0x1C1B19 : 0xF5F5F4; // title bar in the sidebar color (BGR)
            DwmSetWindowAttribute(Handle, 20, ref on, 4); DwmSetWindowAttribute(Handle, 35, ref side, 4);
        }

        async Task Open()
        {
            try
            {
                var loader = Path.Combine(sys.DataDir, "WebView2Loader.dll"); var bytes = Program.Resource("WebView2Loader.dll");
                if (!File.Exists(loader) || new FileInfo(loader).Length != bytes.Length) File.WriteAllBytes(loader, bytes);
                CoreWebView2Environment.SetLoaderDllFolderPath(sys.DataDir);
                var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Baseline", "View"));
                await view.EnsureCoreWebView2Async(env);
                var c = view.CoreWebView2; var st = c.Settings;
                st.AreDevToolsEnabled = false; st.AreDefaultContextMenusEnabled = false; st.IsStatusBarEnabled = false; st.IsZoomControlEnabled = true; st.AreBrowserAcceleratorKeysEnabled = false;
                // The page is built in. Nothing else may ever load in this window.
                c.NavigationStarting += (s, e) => { if (loaded) e.Cancel = true; };
                c.NavigationCompleted += (s, e) => loaded = true;
                c.NewWindowRequested += (s, e) => e.Handled = true;
                bridge = new Bridge(sys, m => { try { BeginInvoke((Action)(() => { if (!IsDisposed && view.CoreWebView2 != null) view.CoreWebView2.PostWebMessageAsJson(m); })); } catch (InvalidOperationException) { } });
                c.WebMessageReceived += (s, e) =>
                {
                    var m = e.WebMessageAsJson; var work = m.Contains("\"op\":\"apply\"") || m.Contains("\"op\":\"undo\"");
                    Task.Run(() => { if (work) busy = true; try { bridge.Handle(m); } finally { if (work) busy = false; } });
                };
                view.NavigateToString(System.Text.Encoding.UTF8.GetString(Program.Resource("ui.html")));
            }
            catch (WebView2RuntimeNotFoundException)
            {
                if (MessageBox.Show("Baseline needs Microsoft Edge WebView2, which this PC doesn't have. Open Microsoft's download page?", "Baseline", MessageBoxButtons.YesNo) == DialogResult.Yes) sys.OpenLink("https://developer.microsoft.com/microsoft-edge/webview2/");
                Close();
            }
            catch (Exception e) { MessageBox.Show("The window could not load.\n\n" + e.Message, "Baseline", MessageBoxButtons.OK, MessageBoxIcon.Error); Close(); }
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
    }
}
