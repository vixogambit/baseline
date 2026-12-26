using System.Collections.Generic;
using Microsoft.Win32;

namespace Baseline
{
    public enum Kind { Reg, Service, Task, App, Program, Startup, Clean, Power, OneDrive }

    public sealed class RegSet
    {
        public string Hive, Path, Name; public RegistryValueKind Type; public object Value;
        // When set, only this "Key=Value;" pair inside the string is changed.
        public string Pair;
        public bool AtMost;     // a lower number is stricter and already counts as set
        public int ClearBit;    // only this bit is switched off, the rest of the number is kept
        public RegSet(string hive, string path, string name, object value)
        {
            Hive = hive; Path = path; Name = name; Value = value;
            Type = value is int ? RegistryValueKind.DWord : RegistryValueKind.String;
        }
    }

    public sealed class Item
    {
        public string Id, Section, Area, Title, Detail, Caution, Before = "On", After = "Off", Presets = "";
        public Kind Kind;
        public List<RegSet> Regs = new List<RegSet>();
        public string Match;              // app package name, * allowed
        public string Target;             // service name, task path or clean-up id
        public int MinBuild, MaxBuild = int.MaxValue;
        public bool AbsentMeansDone;      // Windows already behaves this way when nothing is set
        public bool NeedsExisting;        // only offer when the value is already there (driver supports it)

        // Filled in by the scan
        public bool Done, Blocked;
        public string BlockedWhy, Full, Family, Command;
        public long Bytes = -1;
        public byte[] Raw;
    }

    // Presets: l = Light, g = Gaming, f = Full. No letter means it is only ever picked by hand.
    public static class Catalog
    {
        const string CU = "HKCU", LM = "HKLM";
        const string Adv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        const string Cdm = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
        const string Pol = @"SOFTWARE\Policies\Microsoft\Windows\";

        static Item App(string match, string title, string presets, string detail = "", string caution = null)
        {
            return new Item { Id = "app:" + match, Section = "apps", Area = "apps", Kind = Kind.App, Match = match, Title = title,
                Detail = detail, Caution = caution, Presets = presets, Before = "Installed", After = "Removed" };
        }

        static Item Set(string id, string section, string title, string presets, string detail, params RegSet[] regs)
        {
            var i = new Item { Id = id, Section = section, Area = section == "background" ? "services" : "settings", Kind = Kind.Reg, Title = title, Detail = detail, Presets = presets };
            i.Regs.AddRange(regs); return i;
        }

        static RegSet R(string h, string p, string n, object v) { return new RegSet(h, p, n, v); }
        static Item Words(this Item i, string before, string after) { i.Before = before; i.After = after; return i; }
        static Item Warn(this Item i, string c) { i.Caution = c; return i; }
        static Item Win11(this Item i) { i.MinBuild = 22000; return i; }
        static Item Win10(this Item i) { i.MaxBuild = 21999; return i; }

        public static List<Item> Build()
        {
            var l = new List<Item>();

            // ---- Preinstalled apps -------------------------------------------------
            l.Add(App("Microsoft.Copilot", "Copilot", "lgf"));
            l.Add(App("Microsoft.MicrosoftOfficeHub", "Microsoft 365 Copilot", "lgf", "The launcher and advert. Word, Excel and the rest stay."));
            l.Add(App("Microsoft.BingNews", "News", "lgf"));
            l.Add(App("Microsoft.BingSearch", "Bing web search", "lgf", "Puts web results into Start search."));
            l.Add(App("Microsoft.BingWeather", "Weather", "gf"));
            l.Add(App("Microsoft.BingFinance", "Money", "lgf"));
            l.Add(App("Microsoft.BingSports", "Sports", "lgf"));
            l.Add(App("Microsoft.StartExperiencesApp", "Widgets feed", "gf"));
            l.Add(App("MicrosoftWindows.Client.WebExperience", "Widgets", "gf", "The news and weather panel on the taskbar."));
            l.Add(App("Microsoft.MicrosoftSolitaireCollection", "Solitaire Collection", "lgf"));
            l.Add(App("Clipchamp.Clipchamp", "Clipchamp", "lgf", "Video editor."));
            l.Add(App("Microsoft.Getstarted", "Tips", "lgf"));
            l.Add(App("Microsoft.WindowsFeedbackHub", "Feedback Hub", "lgf"));
            l.Add(App("Microsoft.PowerAutomateDesktop", "Power Automate", "lgf"));
            l.Add(App("Microsoft.Windows.DevHome", "Dev Home", "lgf"));
            l.Add(App("Microsoft.549981C3F5F10", "Cortana", "lgf"));
            l.Add(App("Microsoft.SkypeApp", "Skype", "lgf", "Skype shut down in 2025."));
            l.Add(App("MicrosoftTeams", "Teams chat (old version)", "lgf"));
            l.Add(App("Microsoft.People", "People", "lgf"));
            l.Add(App("Microsoft.Messaging", "Messaging", "lgf"));
            l.Add(App("Microsoft.OneConnect", "Mobile Plans", "lgf"));
            l.Add(App("Microsoft.Wallet", "Wallet", "lgf"));
            l.Add(App("Microsoft.MixedReality.Portal", "Mixed Reality Portal", "lgf"));
            l.Add(App("Microsoft.Microsoft3DViewer", "3D Viewer", "lgf"));
            l.Add(App("Microsoft.Print3D", "Print 3D", "lgf"));
            l.Add(App("Microsoft.MSPaint", "Paint 3D", "lgf", "The normal Paint stays."));
            l.Add(App("Microsoft.ZuneVideo", "Films & TV", "lgf"));
            l.Add(App("Microsoft.WindowsMaps", "Maps", "gf"));
            l.Add(App("microsoft.windowscommunicationsapps", "Mail and Calendar (old)", "gf", "Retired by Microsoft."));
            l.Add(App("Microsoft.YourPhone", "Phone Link", "f"));
            l.Add(App("MicrosoftWindows.CrossDevice", "Cross-device features", "f", "Phone files and camera in Windows."));
            l.Add(App("MicrosoftCorporationII.QuickAssist", "Quick Assist", "f", "Remote help tool, often used by phone scammers."));
            l.Add(App("Microsoft.Todos", "To Do", "", "", "Leave it if you keep lists here."));
            l.Add(App("Microsoft.MicrosoftStickyNotes", "Sticky Notes", "", "", "Unsynced notes are deleted with the app."));
            l.Add(App("Microsoft.Office.OneNote", "OneNote for Windows 10", "", "", "Sync your notebooks first."));
            l.Add(App("Microsoft.OutlookForWindows", "Outlook (new)", "", "", "Leave it if this is your mail app."));
            l.Add(App("MSTeams", "Teams", "", "", "Leave it if you use Teams for work or school."));
            l.Add(App("MicrosoftCorporationII.MicrosoftFamily", "Family Safety", "", "", "Leave it if the PC has parental controls."));
            l.Add(App("Microsoft.GetHelp", "Get Help", "", "", "Some Windows troubleshooters need it."));
            l.Add(App("Microsoft.ZuneMusic", "Media Player", "", "", "Leave it unless you have another player."));
            l.Add(App("Microsoft.WindowsSoundRecorder", "Sound Recorder", ""));
            l.Add(App("Microsoft.WindowsAlarms", "Clock", ""));
            l.Add(App("Microsoft.GamingApp", "Xbox app", "", "", "Game Pass and some PC games need it."));
            l.Add(App("Microsoft.XboxGamingOverlay", "Xbox Game Bar", "", "", "Some games need it, and it helps scheduling on some Ryzen X3D chips."));

            // Store stubs and PC-maker extras
            l.Add(App("king.com.*", "Candy Crush and other King games", "lgf"));
            l.Add(App("*BOOKING*", "Booking.com", "lgf"));
            l.Add(App("*WildTangent*", "WildTangent Games", "lgf"));
            l.Add(App("*HiddenCity*", "Hidden City", "lgf"));
            l.Add(App("*MarchofEmpires*", "March of Empires", "lgf"));
            l.Add(App("*Asphalt8*", "Asphalt 8", "lgf"));
            l.Add(App("*FarmVille*", "FarmVille", "lgf"));
            l.Add(App("*LinkedIn*", "LinkedIn", "gf"));
            l.Add(App("*Facebook*", "Facebook", "f"));
            l.Add(App("*Instagram*", "Instagram", "f"));
            l.Add(App("*TikTok*", "TikTok", "f"));
            l.Add(App("Amazon.com.Amazon", "Amazon", "gf"));
            l.Add(App("*PrimeVideo*", "Prime Video", "", "", "Leave it if you watch here."));
            l.Add(App("*Netflix*", "Netflix", "", "", "Leave it if you watch here."));
            l.Add(App("*Disney*", "Disney+", "", "", "Leave it if you watch here."));
            l.Add(App("SpotifyAB.SpotifyMusic", "Spotify", "", "", "Leave it if you listen here."));
            l.Add(App("*ExpressVPN*", "ExpressVPN trial", "gf"));
            l.Add(App("AD2F1837.HPJumpStarts", "HP JumpStart", "lgf"));
            l.Add(App("AD2F1837.HPWelcome", "HP Welcome", "lgf"));
            l.Add(App("AD2F1837.HPRegistration", "HP Registration", "lgf"));
            l.Add(App("AD2F1837.HPConnectedMusic", "HP Connected Music", "lgf"));
            l.Add(new Item { Id = "onedrive", Section = "apps", Area = "apps", Kind = Kind.OneDrive, Title = "OneDrive", Detail = "Runs Microsoft's own uninstaller.",
                Caution = "Files that exist only online stay at onedrive.com, not on this PC.", Before = "Installed", After = "Removed" });

            // ---- Ads and tracking --------------------------------------------------
            l.Add(Set("ads-start", "privacy", "Suggested apps in Start", "lgf", "Also stops Windows installing promoted apps by itself.",
                R(CU, Cdm, "SubscribedContent-338388Enabled", 0), R(CU, Cdm, "SystemPaneSuggestionsEnabled", 0), R(CU, Cdm, "SilentInstalledAppsEnabled", 0),
                R(CU, Cdm, "PreInstalledAppsEnabled", 0), R(CU, Cdm, "OemPreInstalledAppsEnabled", 0), R(CU, Adv, "Start_IrisRecommendations", 0)));
            l.Add(Set("ads-tips", "privacy", "Tips and suggestions pop-ups", "lgf", "Includes the welcome screens after updates.",
                R(CU, Cdm, "SubscribedContent-338389Enabled", 0), R(CU, Cdm, "SubscribedContent-310093Enabled", 0), R(CU, Cdm, "SoftLandingEnabled", 0)));
            l.Add(Set("ads-settings", "privacy", "Suggestions inside Settings", "lgf", "",
                R(CU, Cdm, "SubscribedContent-338393Enabled", 0), R(CU, Cdm, "SubscribedContent-353694Enabled", 0), R(CU, Cdm, "SubscribedContent-353696Enabled", 0)));
            l.Add(Set("ads-lock", "privacy", "Facts and tips on the lock screen", "lgf", "",
                R(CU, Cdm, "RotatingLockScreenOverlayEnabled", 0), R(CU, Cdm, "SubscribedContent-338387Enabled", 0)));
            l.Add(Set("ads-explorer", "privacy", "Ads in File Explorer", "lgf", "", R(CU, Adv, "ShowSyncProviderNotifications", 0)));
            l.Add(Set("ads-setup", "privacy", "\"Finish setting up your PC\" screen", "lgf", "", R(CU, @"Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement", "ScoobeSystemSettingEnabled", 0)));
            l.Add(Set("ads-bing", "privacy", "Web results in Start search", "lgf", "Search finds your files and apps only.", R(CU, @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1)));
            l.Add(Set("ads-id", "privacy", "Advertising ID", "lgf", "", R(CU, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0)));
            l.Add(Set("ads-tailored", "privacy", "Offers based on your diagnostic data", "lgf", "", R(CU, @"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0)));
            l.Add(Set("tel-level", "privacy", "Diagnostic data sent to Microsoft", "lgf", "Settings will say this is managed by your organization. That is normal.", R(LM, Pol + "DataCollection", "AllowTelemetry", 1)).Words("Default", "Minimum"));
            l[l.Count - 1].Regs[0].AtMost = true;
            l.Add(Set("tel-activity", "privacy", "Activity history", "lgf", "", R(LM, Pol + "System", "PublishUserActivities", 0), R(LM, Pol + "System", "UploadUserActivities", 0)));
            l.Add(Set("tel-typing", "privacy", "Learning from your typing", "gf", "Handwriting and typing suggestions get less personal.",
                R(CU, @"Software\Microsoft\InputPersonalization", "RestrictImplicitTextCollection", 1), R(CU, @"Software\Microsoft\InputPersonalization", "RestrictImplicitInkCollection", 1)));
            l.Add(Set("tel-feedback", "privacy", "Feedback requests", "lgf", "", R(CU, @"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0)));
            l.Add(Set("recall", "privacy", "Recall screenshots", "lgf", "", R(LM, Pol + "WindowsAI", "DisableAIDataAnalysis", 1), R(LM, Pol + "WindowsAI", "AllowRecallEnablement", 0)).Words("Allowed", "Blocked").Warn("Deletes any snapshots Recall has already saved."));
            l[l.Count - 1].MinBuild = 26100;

            // ---- Gaming ------------------------------------------------------------
            l.Add(Set("game-mode", "gaming", "Game Mode", "gf", "Holds back updates and background work while you play.", R(CU, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1)).Words("Off", "On"));
            l[l.Count - 1].AbsentMeansDone = true;
            l.Add(Set("game-dvr", "gaming", "Background recording", "gf", "Frees the video encoder. You can still record by hand.",
                R(CU, @"System\GameConfigStore", "GameDVR_Enabled", 0), R(CU, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0), R(CU, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "HistoricalCaptureEnabled", 0)));
            var hags = Set("game-hags", "gaming", "Hardware GPU scheduling", "gf", "Needed for DLSS frame generation. Starts after a restart.", R(LM, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2)).Words("Off", "On");
            hags.NeedsExisting = true; l.Add(hags);
            var win = Set("game-windowed", "gaming", "Windowed game optimizations", "gf", "Lower delay in borderless DirectX 10 and 11 games.", R(CU, @"Software\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings", "1")).Words("Off", "On").Win11();
            win.Regs[0].Pair = "SwapEffectUpgradeEnable"; l.Add(win);
            l.Add(Set("game-mouse", "gaming", "Mouse acceleration", "gf", "The same hand movement always turns you the same amount.",
                R(CU, @"Control Panel\Mouse", "MouseSpeed", "0"), R(CU, @"Control Panel\Mouse", "MouseThreshold1", "0"), R(CU, @"Control Panel\Mouse", "MouseThreshold2", "0")));
            l.Add(Set("game-sticky", "gaming", "Sticky Keys pop-up on Shift", "gf", "Pressing Shift five times no longer interrupts a game.", R(CU, @"Control Panel\Accessibility\StickyKeys", "Flags", "506")));
            l[l.Count - 1].Regs[0].ClearBit = 4; // people who use Sticky Keys keep it
            l.Add(new Item { Id = "power", Section = "gaming", Area = "power", Kind = Kind.Power, Title = "Power plan", Detail = "Keeps the processor at full speed. Uses more electricity.", Before = "Balanced", After = "High performance", Presets = "gf" });
            l.Add(Set("net-p2p", "gaming", "Uploading updates to other PCs", "lgf", "Stops Windows using your upload while you play.", R(LM, Pol + "DeliveryOptimization", "DODownloadMode", 0)));

            // ---- Desktop -----------------------------------------------------------
            l.Add(Set("desk-widgets", "desktop", "Widgets button", "gf", "", R(LM, @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0)).Words("Shown", "Hidden").Win11());
            l.Add(Set("desk-feeds", "desktop", "News and interests", "gf", "", R(LM, Pol + "Windows Feeds", "EnableFeeds", 0)).Words("Shown", "Hidden").Win10());
            l.Add(Set("desk-chat", "desktop", "Chat button", "lgf", "", R(CU, Adv, "TaskbarMn", 0)).Words("Shown", "Hidden").Win11());
            l[l.Count - 1].MaxBuild = 22630; // Microsoft removed the button in 23H2
            l.Add(Set("desk-taskview", "desktop", "Task view button", "gf", "Win + Tab still works.", R(CU, Adv, "ShowTaskViewButton", 0)).Words("Shown", "Hidden"));
            l.Add(Set("desk-search", "desktop", "Search on the taskbar", "gf", "", R(CU, @"Software\Microsoft\Windows\CurrentVersion\Search", "SearchboxTaskbarMode", 1)).Words("Box", "Icon"));
            l[l.Count - 1].Regs[0].AtMost = true;
            l.Add(Set("desk-ext", "desktop", "File name extensions", "gf", "Makes a fake photo.jpg.exe easy to spot.", R(CU, Adv, "HideFileExt", 0)).Words("Hidden", "Shown"));
            l.Add(Set("desk-thispc", "desktop", "File Explorer opens on", "f", "", R(CU, Adv, "LaunchTo", 1)).Words("Home", "This PC"));
            l.Add(Set("desk-menu", "desktop", "Right-click menu", "f", "Every option at once, without \"Show more options\".", R(CU, @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32", "", "")).Words("Short", "Full").Win11());
            l.Add(Set("desk-trans", "desktop", "Transparency", "gf", "", R(CU, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0)));
            l.Add(Set("desk-anim", "desktop", "Window and taskbar animations", "f", "", R(CU, @"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0"), R(CU, Adv, "TaskbarAnimations", 0)));
            l.Add(Set("desk-dark", "desktop", "Color mode", "", "", R(CU, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0), R(CU, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0)).Words("Light", "Dark"));
            l.Add(Set("desk-left", "desktop", "Taskbar icons", "", "", R(CU, Adv, "TaskbarAl", 0)).Words("Center", "Left").Win11());

            // ---- Background --------------------------------------------------------
            l.Add(Set("bg-edge", "background", "Edge running when closed", "lgf", "Edge itself still works.", R(LM, @"SOFTWARE\Policies\Microsoft\Edge", "StartupBoostEnabled", 0), R(LM, @"SOFTWARE\Policies\Microsoft\Edge", "BackgroundModeEnabled", 0)));
            l.Add(Set("bg-apps10", "background", "Store apps in the background", "gf", "", R(CU, @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1)).Win10());
            l.Add(Set("bg-apps11", "background", "Store apps in the background", "", "", R(LM, Pol + "AppPrivacy", "LetAppsRunInBackground", 2)).Win11().Warn("WhatsApp and similar Store apps stop notifying you when closed."));
            l.Add(Service("DiagTrack", "Telemetry service", "lgf", ""));
            l.Add(Service("dmwappushservice", "Telemetry message routing", "gf", ""));
            l.Add(Service("MapsBroker", "Offline maps updates", "gf", ""));
            l.Add(Service("RetailDemo", "Shop display mode", "lgf", ""));
            l.Add(Service("WMPNetworkSvc", "Media library sharing", "gf", ""));
            l.Add(Service("Fax", "Fax", "gf", ""));
            l.Add(Service("Spooler", "Printing", "", "", "You can't print or save as PDF while this is off."));
            l.Add(Service("WSearch", "Search indexing", "", "", "Finding files gets much slower, and Outlook search can break."));
            l.Add(TaskItem(@"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser", "Compatibility data collection", "lgf", "A common cause of random disk and processor spikes."));
            l.Add(TaskItem(@"\Microsoft\Windows\Application Experience\ProgramDataUpdater", "Program usage collection", "lgf", ""));
            l.Add(TaskItem(@"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator", "Customer experience reports", "lgf", ""));
            l.Add(TaskItem(@"\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip", "USB usage reports", "lgf", ""));

            // ---- Clean-up ----------------------------------------------------------
            l.Add(Clean("temp", "Temporary files", "lgf", "Only files older than a day that nothing is using."));
            l.Add(Clean("update", "Downloaded update files", "lgf", "Already installed updates stay installed."));
            l.Add(Clean("dumps", "Crash dumps", "lgf", ""));
            l.Add(Clean("bin", "Recycle Bin", "", "", "Everything in it is gone for good."));
            return l;
        }

        static Item Service(string name, string title, string presets, string detail, string caution = null)
        {
            return new Item { Id = "svc:" + name, Section = "background", Area = "services", Kind = Kind.Service, Target = name, Title = title, Detail = detail, Caution = caution, Presets = presets };
        }
        static Item TaskItem(string path, string title, string presets, string detail)
        {
            return new Item { Id = "task:" + path, Section = "background", Area = "services", Kind = Kind.Task, Target = path, Title = title, Detail = detail, Presets = presets };
        }
        static Item Clean(string id, string title, string presets, string detail, string caution = null)
        {
            return new Item { Id = "clean:" + id, Section = "cleanup", Area = "files", Kind = Kind.Clean, Target = id, Title = title, Detail = detail, Caution = caution, Presets = presets, After = "Empty" };
        }
    }
}
