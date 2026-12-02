using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MD301Plus.Tests
{
    internal sealed class TestFailure : Exception
    {
        internal TestFailure(string message) : base(message) { }
    }

    internal sealed class BackgroundSettingsPreview : SettingsForm
    {
        internal BackgroundSettingsPreview(RingSettings settings, Action resume = null, bool paused = false,
            Action<RingSettings> save = null, Action pause = null, Action<string> openLink = null,
            StartupRegistration startupRegistration = null)
            : base(settings, save ?? delegate { }, delegate { }, pause, resume, paused, openLink, startupRegistration) { }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams parameters = base.CreateParams;
                parameters.ExStyle |= 0x08000000 | 0x00000080;
                return parameters;
            }
        }
    }

    internal sealed class BackgroundActionPreview : ActionEditorForm
    {
        internal BackgroundActionPreview(RingAction action) : base(action) { }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams parameters = base.CreateParams;
                parameters.ExStyle |= 0x08000000 | 0x00000080;
                return parameters;
            }
        }
    }

    internal static partial class TestRunner
    {
        private static int assertions;

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr window, int index);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetForegroundWindow(IntPtr window);

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length == 2 && args[0] == LaunchProcess.HelperArgument) return LaunchProcess.RunHelper(args[1]);
            if (args.Length == 2 && args[0] == "--instance-process-probe")
            {
                using (SettingsRequestWindow window = new SettingsRequestWindow(args[1], delegate
                {
                    Thread.Sleep(1250);
                    Application.ExitThread();
                }))
                    Application.Run();
                return 0;
            }
            if (args.Length == 2 && args[0] == "--ui-failure-probe")
            {
                AppLog.FilePath = args[1];
                Program.InstallFailureHandlers();
                bool main = PropagatesUiFailure(), worker = false;
                Thread thread = new Thread(delegate() { worker = PropagatesUiFailure(); });
                thread.IsBackground = true;
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
                return thread.Join(3000) && main && worker ? 0 : 1;
            }
            if (args.Length == 2 && args[0] == "--launch-process-probe")
            {
                if (!LaunchProcess.WaitForAuthorization()) return 1;
                string target = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(args[1]));
                string kind = Path.GetFileName(target);
                if (kind == "launch-no-result") return 3;
                if (kind == "launch-near-deadline") Thread.Sleep(900);
                if (kind == "launch-child")
                {
                    using (Process child = Process.Start(new ProcessStartInfo(typeof(TestRunner).Assembly.Location,
                        "--launch-descendant-probe " + args[1]) { UseShellExecute = false, CreateNoWindow = true }))
                        File.WriteAllText(target + ".child", child.Id.ToString());
                }
                else if (kind != "launch-success" && kind != "launch-near-deadline")
                {
                    File.WriteAllText(target + ".started", Process.GetCurrentProcess().Id.ToString());
                    while (!File.Exists(target + ".release")) Thread.Sleep(10);
                    File.WriteAllText(target + ".late", "unexpected late launch");
                }
                Console.WriteLine("OK");
                return 0;
            }
            if (args.Length == 2 && args[0] == "--launch-descendant-probe")
            {
                string target = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(args[1]));
                File.WriteAllText(target + ".alive", "alive");
                while (!File.Exists(target + ".release")) Thread.Sleep(10);
                File.WriteAllText(target + ".finished", "finished");
                return 0;
            }
            if (args.Length == 2 && args[0] == "--launch-parent-probe")
            {
                string target = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(args[1]));
                AppLog.FilePath = target + ".log";
                ActionLauncher launcher = new ActionLauncher(new LaunchProcess(30000, "--launch-process-probe"), delegate { });
                launcher.Open(target);
                Stopwatch wait = Stopwatch.StartNew();
                while (!File.Exists(target + ".started") && wait.ElapsedMilliseconds < 10000) Thread.Sleep(10);
                if (!File.Exists(target + ".started")) { launcher.Dispose(); return 2; }
                if (Path.GetFileName(target) == "launch-parent-crash") Environment.Exit(0);
                launcher.Dispose();
                return 0; // Actually end the parent process, without pumping or joining the launch worker.
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args.Length == 1 && args[0] == "--media-probe")
            {
                using (MediaProbeForm probe = new MediaProbeForm()) Application.Run(probe);
                return 0;
            }
            bool reliabilityOnly = args.Length == 1 && args[0] == "--reliability";
            if (args.Length != 0 && !reliabilityOnly)
            {
                Console.Error.WriteLine("Unknown test-runner arguments: " + string.Join(", ", args));
                return 2;
            }
            string directory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "test-data-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            AppLog.FilePath = Path.Combine(directory, "app.log");
            try
            {
                if (reliabilityOnly)
                {
                    TestStability(directory);
                    TestMouseBindings();
                    TestNativeMediaDelivery();
                    TestNativeWindows();
                    TestShellLauncher(directory);
                    TestApplicationSettings(directory);
                    TestWindowsShutdown(directory);
                    Console.WriteLine("PASS: " + assertions + " reliability assertions.");
                    return 0;
                }
                TestShortcuts();
                TestApplicationIcon();
                TestVersion();
                TestStartupRegistration();
                TestSettings(directory);
                TestDiagnosticLog();
                TestStability(directory);
                TestMouseBindings();
                TestMediaKeys();
                TestGeometry();
                TestBattery();
                TestInputLayout();
                TestVisualDesign();
                TestNativeMediaDelivery();
                TestRingDragDrop();
                TestEditorAndRendering();
                TestG305Setup(directory);
                TestActionDialogRendering();
                TestNativeWindows();
                TestShellLauncher(directory);
                TestApplicationSettings(directory);
                TestWindowsShutdown(directory);
                Console.WriteLine("PASS: " + assertions + " assertions, including native Windows hotkey and overlay smoke tests.");
                return 0;
            }
            catch (TestFailure ex)
            {
                Console.Error.WriteLine("FAIL: " + ex.Message);
                return 1;
            }
            catch (IOException ex)
            {
                Console.Error.WriteLine("FAIL: unexpected I/O error: " + ex);
                return 1;
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        private static void Check(bool value, string message)
        {
            assertions++;
            if (!value) throw new TestFailure(message);
        }

        private static void TestApplicationIcon()
        {
            using (Icon icon = RingApplication.CreateIcon())
            using (Bitmap bitmap = icon.ToBitmap())
            {
                Check(icon.Size == SystemInformation.SmallIconSize, "Tray icon uses the system small-icon size.");
                Check(bitmap.GetPixel(0, 0).A == 0, "Mouse icon has a transparent background.");
                Check(bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2).A > 0, "Mouse icon contains visible artwork.");
            }
            using (Icon executable = Icon.ExtractAssociatedIcon(Application.ExecutablePath))
            using (Bitmap bitmap = executable.ToBitmap())
                Check(bitmap.GetPixel(0, 0).A == 0, "Executable embeds the transparent mouse icon.");
            foreach (int size in new[] { 16, 20, 24, 32, 48, 64, 128 })
            using (Stream stream = typeof(RingApplication).Assembly.GetManifestResourceStream("MD301Plus.AppIcon"))
            using (Icon frame = new Icon(stream, new Size(size, size)))
            using (Bitmap bitmap = frame.ToBitmap())
            {
                Check(frame.Size == new Size(size, size) && bitmap.GetPixel(0, 0).A == 0,
                    "D2 icon has a usable transparent native frame at " + size + " pixels");
                int brass = 0, left = size, right = -1, top = size, bottom = -1;
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        Color pixel = bitmap.GetPixel(x, y);
                        if (pixel.A < 96) continue;
                        left = Math.Min(left, x); right = Math.Max(right, x);
                        top = Math.Min(top, y); bottom = Math.Max(bottom, y);
                        if (pixel.R > pixel.G && pixel.G > pixel.B && pixel.R - pixel.B > 35) brass++;
                    }
                Check(brass > 0 && right - left > bottom - top,
                    "D2 keeps its brass accent and angled mouse silhouette at " + size + " pixels");
            }
            using (Bitmap preview = new Bitmap(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "icon-preview.png")))
                Check(preview.Size == new Size(256, 256) && preview.GetPixel(0, 0).A == 0,
                    "The full-size D2 installer preview preserves transparent edges");
        }

        private static void TestVersion()
        {
            Assembly assembly = typeof(AppInfo).Assembly;
            string version = AppInfo.Version;
            Check(Regex.IsMatch(version, @"^\d+\.\d+\.\d+$"), "The app shows a major.minor.patch version: " + version);
            AssemblyFileVersionAttribute file = (AssemblyFileVersionAttribute)Attribute.GetCustomAttribute(
                assembly, typeof(AssemblyFileVersionAttribute));
            Check(file != null && file.Version == version + ".0",
                "The Store package (file) version matches the version shown in the app plus .0");
            Check(assembly.GetName().Version.ToString() == version + ".0", "The assembly version matches the version shown in the app");
            Check(!ShellLauncher.IsPackaged && AppInfo.DisplayVersion == "Version " + version,
                "A copy outside the Store shows its version without a Store label");
            Check(AppInfo.FormatVersion(true) == "Version " + version + " (Microsoft Store)", "The Store copy says it came from the Store");
            Check(AppInfo.TrayText("Middle button") == "MD301 Plus " + version + " - Middle button", "The tray tooltip shows the version");
            string shortened = AppInfo.TrayText("Keyboard: " + new string('X', 80));
            Check(shortened.Length == AppInfo.MaxTrayTextLength && shortened.StartsWith("MD301 Plus " + version + " - ") &&
                shortened.EndsWith("..."), "A long tray tooltip is shortened to the Windows limit and keeps the version");
            Console.WriteLine("PASS: version " + version + " matches the assembly, Store package, Settings and tray text");
        }

        private static void CheckHeaderFits(TableLayoutPanel header)
        {
            Control options = header.GetControlFromPosition(0, 1);
            Label subtitle = (Label)options.Controls["SettingsSubtitle"];
            CheckBox sideways = (CheckBox)options.Controls["HorizontalScroll"];
            TableLayoutPanel titleRow = (TableLayoutPanel)header.GetControlFromPosition(0, 0);
            CheckBox keepOnTop = (CheckBox)titleRow.Controls["KeepRingOnTop"];
            Label heading = (Label)titleRow.GetControlFromPosition(0, 0);
            Label version = (Label)header.GetControlFromPosition(1, 1);
            Check(version.Name == "AppVersion" && version.Visible && version.Text == AppInfo.DisplayVersion,
                "Settings shows the app version");
            foreach (string text in new[] { AppInfo.FormatVersion(true), AppInfo.DisplayVersion })
            {
                version.Text = text;
                header.PerformLayout();
                Check(subtitle.PreferredWidth <= subtitle.Width && options.ClientRectangle.Contains(subtitle.Bounds),
                    "The settings subtitle fits beside " + text);
                Check(options.ClientRectangle.Contains(sideways.Bounds), "The horizontal scrolling checkbox fits beside " + text);
                Check(keepOnTop.Visible && titleRow.ClientRectangle.Contains(keepOnTop.Bounds) &&
                    keepOnTop.Width >= keepOnTop.PreferredSize.Width, "The gaming option fits beside " + text);
                Check(heading.PreferredWidth <= heading.Width, "The title still fits beside the gaming option and " + text);
                Check(header.ClientRectangle.Contains(version.Bounds) && version.Width >= version.PreferredWidth &&
                    version.Left >= options.Right, text + " is fully visible beside the settings options (bounds " + version.Bounds + ")");
            }
        }

        private static void Throws<T>(Action action, string message) where T : Exception
        {
            assertions++;
            try { action(); }
            catch (T) { return; }
            throw new TestFailure(message);
        }

        private static void TestShortcuts()
        {
            KeyboardShortcut chord = KeyboardShortcut.Parse(" alt + Control + f8 ", true);
            Check(chord.Display == "Ctrl+Alt+F8", "Shortcut normalization");
            Check(chord.Key == 0x77 && chord.Modifiers == 3, "Native F8 and modifier values");
            Check(chord.SameAs(KeyboardShortcut.Parse("F8+Ctrl+Alt", true)), "Equivalent chord comparison");
            Check(KeyboardShortcut.Parse("F8", true).Modifiers == 0, "Gear Link trigger needs only one device-side key");
            Check(KeyboardShortcut.Parse("F24", true).Key == 0x87, "F24 trigger support");
            Check(KeyboardShortcut.Parse("Ctrl+Plus", false).Key == 0xBB, "Named Plus support");
            Check(KeyboardShortcut.Parse("Escape", false).Key == 0x1B, "Named key support");
            Check(KeyboardShortcut.Parse("9", false).Key == 0x39, "Digit support");
            foreach (string invalid in new[] { "", "Ctrl", "Ctrl+Ctrl+C", "Ctrl++", "Ctrl+C+V", "F25", "Ctrl+Unknown", "Ctrl+Alt+Delete" })
            {
                string value = invalid;
                Throws<SettingsException>(delegate { KeyboardShortcut.Parse(value, false); }, "Reject invalid chord: " + value);
            }
            Throws<SettingsException>(delegate { KeyboardShortcut.Parse("A", true); }, "Do not globally steal a plain letter");
            Throws<SettingsException>(delegate { KeyboardShortcut.Parse("Escape", true); }, "Do not globally steal Escape");
            Throws<SettingsException>(delegate { KeyboardShortcut.Parse(null, false); }, "Reject null shortcut");

            List<KeyStroke> strokes = KeyboardShortcut.Parse("Ctrl+Alt+Shift+Win+F24", false).GetKeyStrokes();
            ushort[] order = { 0x11, 0x12, 0x10, 0x5B, 0x87, 0x87, 0x5B, 0x10, 0x12, 0x11 };
            Check(strokes.Count == order.Length, "Every shortcut has balanced down/up events");
            for (int i = 0; i < order.Length; i++)
                Check(strokes[i].Key == order[i] && strokes[i].IsUp == (i >= 5), "Modifier ordering at event " + i);
            Check(strokes[3].IsExtended && strokes[6].IsExtended, "Windows key is extended in both directions");
            Check(KeyboardShortcut.Parse("Ctrl+Left", false).GetKeyStrokes()[1].IsExtended, "Arrow key is extended");
            KeyboardShortcut numericTrigger = KeyboardShortcut.Parse("Ctrl+1", true);
            Check(MenuInputCapture.IsTriggerEvent(numericTrigger, 0x31, KeyboardShortcut.Control),
                "A number-key trigger must toggle the menu rather than selecting its slot");
            Check(!MenuInputCapture.IsTriggerEvent(numericTrigger, 0x31, 0),
                "The unmodified number remains available for selecting a slot");
            Check(!MenuInputCapture.IsTriggerEvent(chord, chord.Key, 0),
                "A bare trigger key is an unrelated key when its modifiers are absent");
            Check(!MenuInputCapture.IsTriggerEvent(null, 0x31, 0), "Direct mouse mode does not hide number-key selections");
            Console.WriteLine("PASS: shortcut parser and balanced key sequences");
        }

        private static void TestSettings(string directory)
        {
            RingSettings defaults = RingSettings.CreateDefault();
            defaults.Validate();
            Check(defaults.Actions.Count == 8, "Exactly eight default actions");
            Check(defaults.Trigger == "None", "Do not take over a mouse button before explicit assignment");
            RingSettings copy = defaults.Copy();
            copy.Actions[0].Label = "Changed";
            Check(defaults.Actions[0].Label == "Copy", "Deep settings copy");

            foreach (int count in new[] { 0, 7, 9 })
            {
                RingSettings invalid = defaults.Copy();
                invalid.Actions.Clear();
                for (int i = 0; i < count; i++) invalid.Actions.Add(defaults.Actions[0].Copy());
                Throws<SettingsException>(invalid.Validate, "Reject " + count + " actions");
            }
            RingSettings bad = defaults.Copy();
            bad.Actions[0] = null;
            Throws<SettingsException>(bad.Validate, "Reject missing action");
            bad = defaults.Copy();
            bad.Trigger = "F8";
            bad.Actions[0].Command = "f8";
            Throws<SettingsException>(bad.Validate, "Prevent self-trigger loops");
            bad = defaults.Copy();
            bad.Actions[0].Kind = "shell";
            Throws<SettingsException>(bad.Validate, "Reject unknown action kinds");
            bad = defaults.Copy();
            bad.Actions[0].Icon = "unknown";
            Throws<SettingsException>(bad.Validate, "Reject unknown icons");
            bad = defaults.Copy();
            bad.Actions[0].Label = new String('x', 25);
            Throws<SettingsException>(bad.Validate, "Reject overflowing labels");
            bad = defaults.Copy();
            bad.Version = 2;
            Throws<SettingsException>(bad.Validate, "Reject unsupported settings versions");

            foreach (string valid in new[] { @"C:\Windows\notepad.exe", @"C:\Program Files\Creative App\app.exe",
                @"\\server\share\file.txt", "https://example.com/page?q=hello", "http://localhost:8000/", "spotify:", "SPOTIFY:" })
                RingAction.ValidateLaunchTarget(valid);
            foreach (string invalid in new[] { "", "notepad.exe", @"C:relative.exe", @"\relative.exe",
                "cmd.exe /c echo test", "javascript:alert(1)", "file:///C:/Windows/notepad.exe",
                "spotify:arbitrary-command", "spotify://other", "unknown:" })
            {
                string value = invalid;
                Throws<SettingsException>(delegate { RingAction.ValidateLaunchTarget(value); }, "Reject unsafe/relative launch target: " + value);
            }

            string path = Path.Combine(directory, "settings.json");
            SettingsStore store = new SettingsStore(path);
            Check(store.Load().Actions.Count == 8 && !File.Exists(path), "Missing settings return defaults without writing");
            store.Save(defaults);
            RingSettings loaded = store.Load();
            Check(loaded.Actions.Count == 8 && loaded.Actions[7].Command == "Win+Shift+S", "JSON round trip");
            Check(!loaded.HorizontalScroll, "Existing settings leave horizontal scrolling off");
            Check(!loaded.KeepRingOnTop, "Existing settings leave gaming visibility recovery off");
            loaded.HorizontalScroll = true;
            loaded.KeepRingOnTop = true;
            loaded.Trigger = "Ctrl+Shift+F9";
            loaded.Actions[1] = new RingAction { Label = "Website", Kind = "launch", Command = "https://example.com", Icon = "launch" };
            store.Save(loaded);
            Check(store.Load().Actions[1].Kind == "launch", "Atomic replacement stores launcher");
            Check(store.Load().Copy().HorizontalScroll, "Horizontal scrolling survives save, load and copy");
            Check(store.Load().Copy().KeepRingOnTop, "Gaming visibility recovery survives save, load and copy");
            loaded.KeepRingOnTop = false;
            loaded.Actions[2] = RingAction.OpenSettings();
            store.Save(loaded);
            Check(!store.Load().KeepRingOnTop, "Disabling gaming visibility recovery persists");
            Check(store.Load().Actions[2].Kind == "settings" && store.Load().Actions[2].Command == "",
                "The built-in Settings shortcut persists without an installation-specific path");
            RingSettings media = defaults.Copy();
            media.Actions = RingSettings.Preset("Media");
            media.Actions[2] = new RingAction { Label = "Media app", Kind = "shortcut", Command = "MediaSelect", Icon = "launch" };
            media.Actions[4] = media.Actions[2].Copy();
            media.Actions[4].Label = "My default player";
            store.Save(media);
            string legacyJson = File.ReadAllText(path);
            RingSettings upgraded = store.Load();
            Check(upgraded.Actions[2].Kind == "launch" && upgraded.Actions[2].Command == "spotify:" &&
                upgraded.Actions[2].Label == "Spotify", "The old Media app preset opens Spotify in its saved ring position");
            Check(upgraded.Actions[4].Kind == "shortcut" && upgraded.Actions[4].Command == "MediaSelect",
                "Custom default-player shortcuts are not changed");
            Check(File.ReadAllText(path) == legacyJson, "Loading the upgraded preset does not rewrite settings");
            store.Save(upgraded);
            Check(store.Load().Actions[2].Command == "spotify:", "The Spotify launcher persists after saving");
            RingAction invalidSettings = RingAction.OpenSettings();
            invalidSettings.Command = "unexpected";
            Throws<SettingsException>(delegate { invalidSettings.Validate(0); }, "Settings action rejects arbitrary commands");
            RingSettings dpi = defaults.Copy();
            dpi.Trigger = "F8";
            dpi.Button = "dpi";
            dpi.Validate();
            Check(dpi.Copy().Button == "dpi", "Copy retains the physical DPI-button choice");
            store.Save(dpi);
            Check(store.Load().Button == "dpi" && store.Load().Trigger == "F8", "Persist explicit DPI assignment metadata");
            RingSettings g305 = dpi.Copy();
            g305.MouseModel = RingSettings.G305X;
            store.Save(g305);
            Check(store.Load().MouseModel == RingSettings.G305X && store.Load().Copy().Button == "dpi" &&
                store.Load().Trigger == "F8", "G305 selection and DPI mapping survive copy and persistence");
            RingSettings invalidModel = g305.Copy();
            invalidModel.MouseModel = "other";
            Throws<SettingsException>(invalidModel.Validate, "Unknown mouse models are not silently treated as MD301");
            store.Save(dpi);
            RingSettings invalidDpi = dpi.Copy();
            invalidDpi.Trigger = "Ctrl+Alt+F8";
            Throws<SettingsException>(invalidDpi.Validate, "DPI setup uses one firmware-side function key");
            invalidDpi.Trigger = "Mouse4";
            Throws<SettingsException>(invalidDpi.Validate, "DPI metadata cannot pretend to be a native side button");
            invalidDpi.Trigger = "F12";
            Throws<SettingsException>(invalidDpi.Validate, "Do not suggest the debugger-reserved F12 for DPI setup");
            string before = File.ReadAllText(path);
            loaded.Actions.RemoveAt(0);
            Throws<SettingsException>(delegate { store.Save(loaded); }, "Validate before saving");
            Check(File.ReadAllText(path) == before, "Failed validation preserves the original settings");
            Check(Directory.GetFiles(directory, "*.tmp").Length == 0, "No temporary save files remain");
            File.WriteAllText(path, "{broken");
            Throws<SettingsException>(delegate { store.Load(); }, "Malformed JSON is not silently reset");
            Check(File.ReadAllText(path) == "{broken", "Malformed JSON is preserved");
            File.WriteAllText(path, "null");
            Throws<SettingsException>(delegate { store.Load(); }, "Reject null settings object");
            File.WriteAllText(path, new String(' ', 131073));
            Throws<SettingsException>(delegate { store.Load(); }, "Reject oversized settings");
            Console.WriteLine("PASS: eight-slot validation, launch validation and persistent settings");
        }

        private static void TestMouseBindings()
        {
            Check(!TriggerBinding.Parse("None").IsAssigned, "Explicit disabled state owns no input");
            Check(TriggerBinding.Parse(" mouse4 ").MouseButton == MouseButtonTrigger.Back, "Parse Back binding");
            Check(TriggerBinding.Parse("Mouse5").MouseButton == MouseButtonTrigger.Forward, "Parse Forward binding");
            Check(TriggerBinding.Parse("MiddleMouse").MouseButton == MouseButtonTrigger.Middle, "Parse middle binding");
            Check(TriggerBinding.Parse("alt+ctrl+f8").Display == "Ctrl+Alt+F8", "Existing keyboard configurations remain compatible");
            Check(TriggerBinding.Parse("Mouse4").SameAs(TriggerBinding.Mouse(MouseButtonTrigger.Back)), "Canonical mouse binding comparison");
            Check(!TriggerBinding.Parse("Mouse4").SameAs(TriggerBinding.Parse("Mouse5")), "Distinct mouse bindings");
            Throws<SettingsException>(delegate { TriggerBinding.Parse("Mouse1"); }, "Do not replace primary click");
            Throws<SettingsException>(delegate { TriggerBinding.Parse("Mouse2"); }, "Do not replace secondary click");
            Throws<ArgumentOutOfRangeException>(delegate { TriggerBinding.Mouse(MouseButtonTrigger.None); }, "Reject an invalid mouse assignment");
            Check(Native.TriggerButton(0x020B, 1u << 16) == MouseButtonTrigger.Back, "Decode Windows XBUTTON1");
            Check(Native.TriggerButton(0x020C, 2u << 16) == MouseButtonTrigger.Forward, "Decode Windows XBUTTON2");
            Check(Native.TriggerButton(0x0207, 0) == MouseButtonTrigger.Middle, "Decode middle click");
            Check(Native.TriggerButton(0x0201, 0) == MouseButtonTrigger.None, "Primary click is not assignable");

            foreach (MouseButtonTrigger button in new[] { MouseButtonTrigger.Back, MouseButtonTrigger.Forward, MouseButtonTrigger.Middle })
            {
                int count = 0;
                using (MouseButtonListener listener = new MouseButtonListener(button, delegate { count++; }))
                {
                    listener.Start();
                    int down = button == MouseButtonTrigger.Middle ? 0x0207 : 0x020B;
                    int up = button == MouseButtonTrigger.Middle ? 0x0208 : 0x020C;
                    uint data = button == MouseButtonTrigger.Middle ? 0 : (button == MouseButtonTrigger.Back ? 1u : 2u) << 16;
                    Check(!listener.ProcessMouseEvent(0x0201, 0) && !listener.ProcessMouseEvent(0x0204, 0),
                        "Direct assignment leaves primary and secondary clicks untouched");
                    uint other = button == MouseButtonTrigger.Back ? 2u << 16 : 1u << 16;
                    Check(!listener.ProcessMouseEvent(0x020B, other), "Direct assignment passes unrelated mouse buttons through");
                    listener.ProcessMouseEvent(up, data);
                    Application.DoEvents();
                    Check(count == 0, "An orphan button release never opens the ring");
                    Check(listener.ProcessMouseEvent(down, data), "Consume assigned button down");
                    Check(count == 0, "Open on a completed click, not button down");
                    Check(listener.ProcessMouseEvent(up, data), "Consume assigned button up");
                    PumpUntil(delegate { return count == 1; }, "Mouse click dispatches once");
                    listener.ProcessMouseEvent(up, data);
                    Application.DoEvents();
                    Check(count == 1, "Duplicate button up does not toggle the ring");
                    listener.ProcessMouseEvent(down, data);
                    listener.ProcessMouseEvent(up, data);
                    listener.Dispose();
                    Application.DoEvents();
                    Check(count == 1, "Disposing a binding drops queued trigger messages");
                }
            }
            List<MouseButtonTrigger> captured = new List<MouseButtonTrigger>();
            using (MouseButtonListener capture = new MouseButtonListener(MouseButtonTrigger.None, delegate(MouseButtonTrigger button) { captured.Add(button); }))
            {
                capture.Start();
                capture.ProcessMouseEvent(0x020B, 1u << 16);
                capture.ProcessMouseEvent(0x020C, 1u << 16);
                capture.ProcessMouseEvent(0x020B, 2u << 16);
                capture.ProcessMouseEvent(0x020C, 2u << 16);
                capture.ProcessMouseEvent(0x0207, 0);
                capture.ProcessMouseEvent(0x0208, 0);
                PumpUntil(delegate { return captured.Count == 3; }, "Capture accepts all three assignable mouse buttons");
                Check(captured[0] == MouseButtonTrigger.Back && captured[1] == MouseButtonTrigger.Forward &&
                    captured[2] == MouseButtonTrigger.Middle, "Capture reports the actual logical button");
                Check(!capture.ProcessMouseEvent(0x0201, 0), "Capture never consumes primary click");
            }
            int finished = -2;
            TriggerBinding f22 = TriggerBinding.Parse("F22");
            using (MenuInputCapture whole = new MenuInputCapture(delegate { return 4; }, delegate { }, delegate(int i) { finished = i; }, f22))
            {
                Check(whole.Mouse(0x0201, Point.Empty, 0, true) && whole.Mouse(0x0202, Point.Empty, 0, true) && finished == 4 && !whole.Bypassed,
                    "A ring click seen by the mouse listener is swallowed whole and selects its action");
            }
            finished = -2;
            using (MenuInputCapture split = new MenuInputCapture(delegate { return 4; }, delegate { }, delegate(int i) { finished = i; }, f22))
            {
                split.WindowMouse(0x0201, Point.Empty);
                Check(!split.Mouse(0x0202, Point.Empty, 0, true) && finished == 4 && split.Bypassed,
                    "A release whose press bypassed the listener still selects, and reaches Windows so the button is not left held down");
            }
            finished = -2;
            using (MenuInputCapture late = new MenuInputCapture(delegate { return 4; }, delegate { }, delegate(int i) { finished = i; }, f22))
            {
                Check(late.Mouse(0x0201, Point.Empty, 0, true), "The listener swallows the press");
                late.WindowMouse(0x0202, Point.Empty);
                Check(finished == 4, "A release that bypassed the listener completes the click");
            }
            Console.WriteLine("PASS: direct Back/Forward/middle assignment, capture, consumption, pass-through, split ring clicks and cleanup");
            TestHorizontalScroll();
            TestHorizontalScrollBacklog();
            TestHorizontalScrollTargetChange();
            TestHorizontalScrollSessionChange();
            TestNativeHorizontalScroll();
        }

        private static void TestHorizontalScrollBacklog()
        {
            const uint back = 1u << 16, forward = 2u << 16;
            var sent = new System.Collections.Concurrent.ConcurrentQueue<Native.MouseInput>();
            using (ManualResetEventSlim started = new ManualResetEventSlim())
            using (ManualResetEventSlim release = new ManualResetEventSlim())
            using (MouseButtonListener listener = new MouseButtonListener(MouseButtonTrigger.None, delegate { }, false,
                delegate(uint count, Native.Input[] inputs, int size)
                {
                    if (!started.IsSet)
                    {
                        started.Set();
                        if (!release.Wait(5000)) return 0;
                    }
                    foreach (Native.Input input in inputs) sent.Enqueue(input.Data.Mouse);
                    return count;
                }, delegate { return default(MouseButtonListener.MouseInputTarget); }))
            {
                listener.HorizontalScroll = true;
                listener.ProcessMouseEvent(0x020B, back);
                try
                {
                    Check(listener.ProcessMouseEvent(0x020A, 120u << 16) && started.Wait(1500),
                        "A single scroll starts delivery without waiting for more ticks");
                    bool consumed = true;
                    for (int i = 0; i < 100; i++)
                        consumed &= listener.ProcessMouseEvent(0x020A, 30u << 16);
                    Check(consumed, "A pending burst does not leak vertical scrolls");
                    listener.ProcessMouseEvent(0x020A, unchecked((uint)(-120 << 16)));
                    listener.ProcessMouseEvent(0x020C, back);
                    listener.ProcessMouseEvent(0x020B, forward);
                    listener.ProcessMouseEvent(0x020C, forward);
                    listener.ProcessMouseEvent(0x020B, back);
                    listener.ProcessMouseEvent(0x020A, unchecked((uint)(-30 << 16)));
                    listener.ProcessMouseEvent(0x020C, back);
                }
                finally { release.Set(); }
                PumpUntil(delegate { return sent.Count >= 6; }, "The wheel backlog and replayed click drain");
                Native.MouseInput[] events = sent.ToArray();
                Check(events.Length == 6 && events[0].MouseData == 120 && events[1].MouseData == 3000 &&
                    unchecked((int)events[2].MouseData) == -120 && events[3].Flags == 0x0080 &&
                    events[4].Flags == 0x0100 && unchecked((int)events[5].MouseData) == -30,
                    "Pending ticks preserve their total delta without crossing a direction change or replayed click");
            }
        }

        private static void TestHorizontalScrollTargetChange()
        {
            const uint back = 1u << 16, forward = 2u << 16;
            var sent = new System.Collections.Concurrent.ConcurrentQueue<Native.MouseInput>();
            int pointerWindow = 1;
            using (ManualResetEventSlim started = new ManualResetEventSlim())
            using (ManualResetEventSlim release = new ManualResetEventSlim())
            using (MouseButtonListener listener = new MouseButtonListener(MouseButtonTrigger.None, delegate { }, false,
                delegate(uint count, Native.Input[] inputs, int size)
                {
                    if (!started.IsSet)
                    {
                        started.Set();
                        if (!release.Wait(5000)) return 0;
                    }
                    foreach (Native.Input input in inputs) sent.Enqueue(input.Data.Mouse);
                    return count;
                }, delegate { return new MouseButtonListener.MouseInputTarget(new IntPtr(1), new IntPtr(Volatile.Read(ref pointerWindow))); }))
            {
                listener.HorizontalScroll = true;
                listener.ProcessMouseEvent(0x020B, back);
                try
                {
                    listener.ProcessMouseEvent(0x020A, 120u << 16);
                    Check(started.Wait(1500), "The test sender holds the first wheel event");
                    listener.ProcessMouseEvent(0x020B, forward);
                    listener.ProcessMouseEvent(0x020C, forward);
                    listener.ProcessMouseEvent(0x020A, 30u << 16);
                    Volatile.Write(ref pointerWindow, 2);
                    listener.ProcessMouseEvent(0x020A, 60u << 16);
                    listener.ProcessMouseEvent(0x020C, back);
                }
                finally { release.Set(); }
                PumpUntil(delegate { return sent.Count >= 2; }, "Input for the new pointer window is delivered");
                Native.MouseInput[] events = sent.ToArray();
                Check(events.Length == 2 && events[0].Flags == 0x1000 && events[0].MouseData == 120 &&
                    events[1].Flags == 0x1000 && events[1].MouseData == 60,
                    "Queued scroll and navigation for the old window are discarded, not redirected or merged");
            }
        }

        private static void TestHorizontalScrollSessionChange()
        {
            int owner = Thread.CurrentThread.ManagedThreadId;
            var sent = new System.Collections.Concurrent.ConcurrentQueue<uint>();
            using (ManualResetEventSlim invalidated = new ManualResetEventSlim())
            {
                MouseButtonListener active = null;
                using (MouseButtonListener listener = new MouseButtonListener(MouseButtonTrigger.None, delegate { }, false,
                    delegate(uint count, Native.Input[] inputs, int size)
                    {
                        foreach (Native.Input input in inputs) sent.Enqueue(input.Data.Mouse.MouseData);
                        return count;
                    }, delegate
                    {
                        if (Thread.CurrentThread.ManagedThreadId != owner && !invalidated.IsSet)
                        {
                            active.InvalidateGestures();
                            invalidated.Set();
                        }
                        return default(MouseButtonListener.MouseInputTarget);
                    }))
                {
                    active = listener;
                    listener.HorizontalScroll = true;
                    const uint back = 1u << 16;
                    listener.ProcessMouseEvent(0x020B, back);
                    listener.ProcessMouseEvent(0x020A, 120u << 16);
                    Check(invalidated.Wait(1500), "Session changes while the sender resolves the target window");
                    listener.ProcessMouseEvent(0x020B, back);
                    listener.ProcessMouseEvent(0x020A, 60u << 16);
                    PumpUntil(delegate { return sent.Contains(60u); }, "Input after the session change is delivered");
                    Check(sent.ToArray().SequenceEqual(new uint[] { 60 }), "Input from before the session change is not sent");
                }
            }
        }

        private static void TestHorizontalScroll()
        {
            const int down = 0x020B, up = 0x020C, wheel = 0x020A;
            const uint back = 1u << 16, forward = 2u << 16;
            const uint wheelDown = unchecked((uint)(-120 << 16)), wheelUp = 60u << 16;
            System.Collections.Concurrent.ConcurrentQueue<Native.MouseInput> sent =
                new System.Collections.Concurrent.ConcurrentQueue<Native.MouseInput>();
            bool blocked = false;
            int triggers = 0;
            int callerThread = Thread.CurrentThread.ManagedThreadId;
            int senderThread = 0;
            using (MouseButtonListener listener = new MouseButtonListener(MouseButtonTrigger.Back, delegate { triggers++; },
                false, delegate(uint count, Native.Input[] inputs, int size)
                {
                    Volatile.Write(ref senderThread, Thread.CurrentThread.ManagedThreadId);
                    foreach (Native.Input input in inputs) sent.Enqueue(input.Data.Mouse);
                    return blocked ? 0 : count;
                }, delegate { return default(MouseButtonListener.MouseInputTarget); }))
            {
                Action<int> waitForInput = delegate(int count)
                {
                    PumpUntil(delegate { return sent.Count >= count; }, "Queued mouse input reaches the sender");
                };
                Action clearInput = delegate
                {
                    Native.MouseInput ignored;
                    while (sent.TryDequeue(out ignored)) { }
                };
                Check(!listener.ProcessMouseEvent(down, forward) && !listener.ProcessMouseEvent(wheel, wheelUp),
                    "Disabled conversion leaves the non-trigger button and vertical wheel untouched");
                listener.HorizontalScroll = true;
                Check(!listener.ProcessMouseEvent(wheel, wheelUp), "Wheel alone stays vertical");
                Check(listener.ProcessMouseEvent(down, back) && listener.ProcessMouseEvent(wheel, wheelDown) &&
                    listener.ProcessMouseEvent(up, back), "Back plus wheel down consumes the full gesture");
                waitForInput(1);
                Native.MouseInput[] delivered = sent.ToArray();
                Check(Volatile.Read(ref senderThread) != callerThread,
                    "Mouse injection runs off the input callback thread");
                Check(triggers == 0 && delivered.Length == 1 && delivered[0].Flags == 0x1000 &&
                    unchecked((int)delivered[0].MouseData) == -120, "Down scrolls left without opening the assigned ring");
                clearInput();
                Check(listener.ProcessMouseEvent(down, forward) && listener.ProcessMouseEvent(wheel, wheelUp) &&
                    listener.ProcessMouseEvent(up, forward), "Forward plus wheel up consumes the full gesture");
                waitForInput(1);
                delivered = sent.ToArray();
                Check(delivered.Length == 1 && delivered[0].Flags == 0x1000 && delivered[0].MouseData == 60 &&
                    !listener.ProcessMouseEvent(wheel, wheelUp), "Up scrolls right, preserves partial deltas and stops on release");
                clearInput();
                listener.ProcessMouseEvent(down, forward);
                Check(sent.Count == 0, "Plain navigation waits for release so it cannot accompany scrolling");
                listener.ProcessMouseEvent(up, forward);
                waitForInput(2);
                delivered = sent.ToArray();
                Check(delivered.Length == 2 && delivered[0].Flags == 0x80 && delivered[1].Flags == 0x100 &&
                    delivered[0].MouseData == 2 && delivered[1].MouseData == 2, "Plain Forward still sends one complete click");
                listener.ProcessMouseEvent(down, back);
                listener.ProcessMouseEvent(up, back);
                PumpUntil(delegate { return triggers == 1; }, "A plain assigned side click still opens the ring");
                clearInput();
                listener.ProcessMouseEvent(down, back);
                listener.ProcessMouseEvent(down, forward);
                listener.ProcessMouseEvent(wheel, wheelUp);
                listener.ProcessMouseEvent(up, back);
                listener.ProcessMouseEvent(wheel, wheelDown);
                listener.ProcessMouseEvent(up, forward);
                waitForInput(2);
                Check(sent.Count == 2 && triggers == 1, "Overlapping holds convert until the last release without replaying either click");
                clearInput();
                blocked = true;
                listener.ProcessMouseEvent(down, forward);
                Check(listener.ProcessMouseEvent(wheel, wheelUp) && listener.ProcessMouseEvent(up, forward),
                    "The gesture remains consumed when horizontal delivery is blocked");
                waitForInput(2);
                delivered = sent.ToArray();
                Check(delivered.Length == 2 && delivered[0].Flags == 0x1000 && delivered[1].Flags == 0x0800 &&
                    delivered[1].MouseData == 60, "Blocked horizontal delivery retries the original vertical delta once");
            }
            Console.WriteLine("PASS: opt-in side-button horizontal scrolling, click preservation and trigger coexistence");
        }

        private static void TestNativeHorizontalScroll()
        {
            UIntPtr tag = new UIntPtr(0x4D443302);
            IntPtr hook = IntPtr.Zero;
            int horizontal = 0, vertical = 0, clicks = 0;
            int triggerCount = 0;
            Native.HookCallback observer = delegate(int code, IntPtr message, IntPtr data)
            {
                if (code >= 0)
                {
                    int kind = message.ToInt32();
                    Native.MouseHookData input = (Native.MouseHookData)Marshal.PtrToStructure(data, typeof(Native.MouseHookData));
                    if ((input.Flags & 1) != 0 && kind == 0x020E && unchecked((short)(input.MouseData >> 16)) == -120)
                    {
                        Interlocked.Increment(ref horizontal);
                        return new IntPtr(1);
                    }
                    if (input.ExtraInfo.Equals(tag))
                    {
                        if (Native.CallNextHookEx(hook, code, message, data) == IntPtr.Zero)
                        {
                            if (kind == 0x020A) Interlocked.Increment(ref vertical);
                            if (kind == 0x020B || kind == 0x020C) Interlocked.Increment(ref clicks);
                        }
                        return new IntPtr(1);
                    }
                }
                return Native.CallNextHookEx(hook, code, message, data);
            };
            using (MouseButtonListener listener = new MouseButtonListener(MouseButtonTrigger.Back, delegate { triggerCount++; }))
            {
                listener.HorizontalScroll = true;
                listener.Start();
                using (HookThread probe = new HookThread(delegate
                {
                    hook = Native.SetWindowsHookEx(14, observer, Native.GetModuleHandle(null), 0);
                    if (hook == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
                }, delegate { if (hook != IntPtr.Zero) Native.UnhookWindowsHookEx(hook); }))
                {
                    int size = Marshal.SizeOf(typeof(Native.Input));
                    Action<uint, uint> send = delegate(uint flags, uint data)
                    {
                        Native.Input[] input = new Native.Input[1];
                        input[0].Data.Mouse = new Native.MouseInput { Flags = flags, MouseData = data, ExtraInfo = tag };
                        Check(Native.SendInput(1, input, size) == 1, "Windows accepted a native test mouse event");
                    };
                    send(0x80, 1);
                    try
                    {
                        send(0x800, unchecked((uint)-120));
                        PumpUntil(delegate { return Volatile.Read(ref horizontal) >= 1; }, "Windows delivers horizontal input through a later hook");
                    }
                    finally { send(0x100, 1); }
                    send(0x800, 120);
                    PumpUntil(delegate { return Volatile.Read(ref vertical) == 1; }, "The next standalone wheel stays vertical");
                    Check(Volatile.Read(ref horizontal) == 1 && Volatile.Read(ref clicks) == 0 && triggerCount == 0,
                        "The native gesture does not leak side clicks or open the ring");
                }
            }
            GC.KeepAlive(observer);
        }

        private static void TestMediaKeys()
        {
            Dictionary<string, ushort> keys = new Dictionary<string, ushort>
            {
                { "VolumeMute", 0xAD }, { "VolumeDown", 0xAE }, { "VolumeUp", 0xAF },
                { "MediaNextTrack", 0xB0 }, { "MediaPreviousTrack", 0xB1 },
                { "MediaStop", 0xB2 }, { "MediaPlayPause", 0xB3 }, { "MediaSelect", 0xB5 },
                { "BrowserBack", 0xA6 }, { "BrowserForward", 0xA7 }, { "BrowserRefresh", 0xA8 },
                { "LaunchMail", 0xB4 }
            };
            foreach (KeyValuePair<string, ushort> key in keys)
            {
                KeyboardShortcut shortcut = KeyboardShortcut.Parse(key.Key, false);
                Check(shortcut.Key == key.Value && shortcut.Modifiers == 0, "Native Windows VK code: " + key.Key);
                Native.Input[] inputs = ShortcutSender.BuildInputs(shortcut);
                Check(inputs.Length == 2 && inputs[0].Data.Keyboard.VirtualKey == key.Value &&
                    inputs[1].Data.Keyboard.VirtualKey == key.Value, "One native key press/release: " + key.Key);
                Check(inputs[0].Data.Keyboard.Flags == Native.ExtendedKey &&
                    inputs[1].Data.Keyboard.Flags == (Native.ExtendedKey | Native.KeyUp), "Extended media/browser key flags: " + key.Key);
            }
            Check(KeyboardShortcut.Parse("PlayPause", false).Display == "MediaPlayPause", "Play/pause alias");
            foreach (KeyValuePair<string, ushort> key in keys)
                Check(KeyboardShortcut.Parse(key.Key, false).IsMediaKey == ((key.Value >= 0xAD && key.Value <= 0xB3) || key.Value == 0xB5),
                    "Only volume and media keys are sent regardless of the app in front: " + key.Key);
            Check(!KeyboardShortcut.Parse("Ctrl+C", false).IsMediaKey && !KeyboardShortcut.Parse("PrintScreen", false).IsMediaKey,
                "App shortcuts still require their original app in front");
            Check(KeyboardShortcut.Parse("Mute", false).Key == 0xAD, "Mute alias");
            Check(KeyboardShortcut.Parse("NextTrack", false).Key == 0xB0, "Next-track alias");
            Check(KeyboardShortcut.Parse("PreviousTrack", false).Key == 0xB1, "Previous-track alias");
            Check(KeyboardShortcut.Parse("PrintScreen", false).Key == 0x2C, "Native Print Screen key");
            Check(ActionIcons.Glyph("volume-up") != ActionIcons.Glyph("volume-down"), "Volume directions have distinct icons");
            foreach (string name in new[] { "Productivity", "Media", "Windows" })
            {
                RingSettings settings = RingSettings.CreateDefault();
                settings.Actions = RingSettings.Preset(name);
                settings.Validate();
                Check(settings.Actions.Count == 8, "Exactly eight actions in " + name + " preset");
            }
            RingAction spotify = RingSettings.Preset("Media")[7];
            Check(spotify.Label == "Spotify" && spotify.Kind == "launch" && spotify.Command == "spotify:",
                "The Media palette launches Spotify rather than Windows' default media player");
            Throws<SettingsException>(delegate { RingSettings.Preset("unknown"); }, "Unknown presets are rejected");
            Console.WriteLine("PASS: native Windows/media VK codes, aliases, balanced events and three eight-slot presets");
        }

        private static void TestGeometry()
        {
            Rectangle[] areas =
            {
                new Rectangle(0, 0, 1920, 1080), new Rectangle(-1920, 0, 1920, 1080),
                new Rectangle(0, -1440, 2560, 1440), new Rectangle(10, 20, 180, 120)
            };
            foreach (Rectangle area in areas)
            foreach (float scale in new[] { 1f, 1.25f, 1.5f, 2f, 3f })
            foreach (Point pointer in new[] { area.Location, new Point(area.Right - 1, area.Bottom - 1),
                new Point(area.Left + area.Width / 2, area.Top + area.Height / 2) })
            {
                RingGeometry geometry = new RingGeometry(pointer, area, scale);
                Check(area.Contains(geometry.Bounds), "Ring remains inside the monitor work area");
                Check(geometry.HitTest(Point.Round(new PointF(
                    geometry.Bounds.Left + geometry.Center.X, geometry.Bounds.Top + geometry.Center.Y))) == -1, "Center cancels, never activates");
                for (int i = 0; i < 8; i++)
                {
                    RectangleF bubble = geometry.Bubble(i);
                    Point center = Point.Round(new PointF(geometry.Bounds.Left + bubble.X + bubble.Width / 2,
                        geometry.Bounds.Top + bubble.Y + bubble.Height / 2));
                    Check(geometry.HitTest(center) == i, "Correct clockwise action at DPI " + scale + ", slot " + i);
                    Check(bubble.Left >= 0 && bubble.Top >= 0 &&
                        bubble.Right <= geometry.Bounds.Width && bubble.Bottom <= geometry.Bounds.Height, "Bubble stays visible");
                    RectangleF next = geometry.Bubble((i + 1) % 8);
                    double dx = bubble.X - next.X, dy = bubble.Y - next.Y;
                    Check(Math.Sqrt(dx * dx + dy * dy) > bubble.Width, "Adjacent bubbles do not overlap");
                }
                Check(geometry.HitTest(new Point(area.Right + 100, area.Bottom + 100)) == -1, "Outside click is not an action");
                float spoke = 154 * geometry.Scale, hub = RingGeometry.HubRadius * geometry.Scale;
                for (int i = 0; i < 8; i++)
                {
                    Check(geometry.HitTest(Spot(geometry, i * 45 - 15, spoke)) == i && geometry.HitTest(Spot(geometry, i * 45 + 15, spoke)) == i,
                        "A click beside bubble " + i + " still selects it at DPI " + scale);
                    Check(geometry.HitTest(Spot(geometry, i * 45 + 30, spoke)) == (i + 1) % 8,
                        "A click between bubbles selects the nearer action at DPI " + scale);
                    Check(geometry.HitTest(Spot(geometry, i * 45, hub + 2)) == i, "Just outside the hub selects slot " + i);
                    Check(geometry.HitTest(Spot(geometry, i * 45, hub - 2)) == -1, "The hub cancels in direction " + i);
                    Check(geometry.HitTest(Spot(geometry, i * 45, geometry.Bounds.Width / 2f + 2)) == -1, "Beyond the ring edge cancels");
                }
            }
            Throws<ArgumentOutOfRangeException>(delegate { new RingGeometry(Point.Empty, Rectangle.Empty, 1); }, "Reject empty monitor");
            Throws<ArgumentOutOfRangeException>(delegate { new RingGeometry(Point.Empty, areas[0], Single.NaN); }, "Reject invalid DPI");
            RingGeometry sample = new RingGeometry(new Point(960, 540), areas[0], 1);
            Throws<ArgumentOutOfRangeException>(delegate { sample.Bubble(8); }, "Reject ninth action");
            Check(sample.Bubble(0).Y < sample.Center.Y && sample.Bubble(2).X > sample.Center.X, "Start at top and advance clockwise");
            Console.WriteLine("PASS: eight pie-slice hit targets, hub cancel, screen edges, negative monitor origins and 100-300% DPI");
        }

        private static Point Spot(RingGeometry geometry, double degreesFromTop, double radius)
        {
            double angle = (degreesFromTop - 90) * Math.PI / 180;
            return Point.Round(new PointF(geometry.Bounds.Left + geometry.Center.X + (float)(Math.Cos(angle) * radius),
                geometry.Bounds.Top + geometry.Center.Y + (float)(Math.Sin(angle) * radius)));
        }

        private static void TestStartupRegistration()
        {
            string path = @"Software\MD301Plus.Tests\Startup-" + Guid.NewGuid().ToString("N");
            string runPath = path + @"\Run", approvalPath = path + @"\Approval";
            string executable = @"C:\Apps With Spaces\MD301Plus.exe";
            StartupRegistration registration = new StartupRegistration(executable, runPath, approvalPath);
            try
            {
                Check(!registration.IsEnabled(), "Missing startup registration is unchecked");
                registration.SetEnabled(true);
                using (RegistryKey run = Registry.CurrentUser.OpenSubKey(runPath))
                    Check((string)run.GetValue(AppInfo.Name) == "\"" + executable + "\" --startup",
                        "Startup quotes the executable and launches quietly");
                using (BackgroundSettingsPreview form = new BackgroundSettingsPreview(
                    RingSettings.CreateDefault(), startupRegistration: registration))
                {
                    CheckBox checkbox = (CheckBox)form.Controls.Find("StartWithWindows", true)[0];
                    Check(checkbox.Checked, "The startup checkbox reflects existing installer registration");
                    checkbox.Checked = false;
                    Check(!registration.IsEnabled(), "Unchecking startup applies without saving the ring");
                    checkbox.Checked = true;
                    Check(registration.IsEnabled(), "Checking startup applies without saving the ring");
                }
                using (RegistryKey approval = Registry.CurrentUser.CreateSubKey(approvalPath))
                    approval.SetValue(AppInfo.Name, new byte[] { 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 },
                        RegistryValueKind.Binary);
                Check(!registration.IsEnabled(), "Windows' disabled override is reflected in startup state");
                Throws<InvalidOperationException>(delegate { registration.SetEnabled(true); },
                    "Enabling cannot bypass Windows' Startup Apps permission");
                registration.SetEnabled(false);
                registration.SetEnabled(false);
                using (RegistryKey run = Registry.CurrentUser.OpenSubKey(runPath))
                    Check(run.GetValue(AppInfo.Name) == null, "Disabling removes the Run entry and is idempotent");
                using (RegistryKey approval = Registry.CurrentUser.OpenSubKey(approvalPath))
                    Check(((byte[])approval.GetValue(AppInfo.Name))[0] == 3, "Startup permission remains untouched");
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(path, false); }
            Console.WriteLine("PASS: startup checkbox, quiet command, immediate persistence and Windows permission");
        }

        private static void TestDiagnosticLog()
        {
            File.WriteAllText(AppLog.FilePath, new string('x', 600 * 1024));
            AppLog.Note("rotation probe");
            Check(File.Exists(AppLog.FilePath + ".old") && new FileInfo(AppLog.FilePath).Length < 1024 &&
                File.ReadAllText(AppLog.FilePath).Contains("rotation probe"), "The diagnostic log is capped and keeps one older file");
            File.Delete(AppLog.FilePath + ".old");
            File.Delete(AppLog.FilePath);
            Console.WriteLine("PASS: size-capped diagnostic log");
        }

        private static IntPtr ClientPoint(Point point)
        {
            return new IntPtr((point.Y << 16) | (point.X & 0xFFFF));
        }

        // SendMessage delivers window input directly, without passing through low-level hooks.
        private static void ClickWithoutHook(Form window, Point client)
        {
            SendMessage(window.Handle, 0x0201, new IntPtr(1), ClientPoint(client));
            SendMessage(window.Handle, 0x0202, IntPtr.Zero, ClientPoint(client));
        }

        private static void TestBattery()
        {
            byte[] request = MouseBatteryReader.BuildRequest();
            Check(request.Length == 65 && request[0] == 0 && request[1] == 0x12 && request[2] == 0x07,
                "The battery query is the ASUS read-only command 0x0712");
            bool parameterFree = true;
            for (int i = 3; i < request.Length; i++) if (request[i] != 0) parameterFree = false;
            Check(parameterFree, "The battery query carries no parameters that could change the mouse");

            byte[] reply = new byte[65];
            byte[] captured = { 0x00, 0x12, 0x07, 0x00, 0x00, 0x61, 0x02, 0x14, 0x29, 0x28, 0x00, 0x01 };
            Array.Copy(captured, reply, captured.Length);
            Check(MouseBatteryReader.ParseResponse(reply) == 97, "Parse the battery reply captured from a real MD301 receiver");
            reply[5] = 100;
            Check(MouseBatteryReader.ParseResponse(reply) == 100, "Full battery");
            reply[5] = 3;
            Check(MouseBatteryReader.ParseResponse(reply) == 3, "Nearly empty battery");
            reply[5] = 101;
            Check(MouseBatteryReader.ParseResponse(reply) == MouseBattery.Unknown, "Reject impossible percentages");
            byte[] empty = new byte[65];
            empty[1] = 0x12;
            empty[2] = 0x07;
            Check(MouseBatteryReader.ParseResponse(empty) == MouseBattery.Unknown, "An empty frame from a sleeping mouse is not 0%");
            byte[] asleep = new byte[65];
            asleep[1] = 0xFF;
            asleep[2] = 0xAA;
            Check(MouseBatteryReader.IsUnavailable(asleep) && MouseBatteryReader.ParseResponse(asleep) == MouseBattery.Unknown,
                "The ASUS unavailable status means unknown");
            byte[] other = (byte[])reply.Clone();
            other[2] = 0x04;
            Check(!MouseBatteryReader.IsBatteryEcho(other) && MouseBatteryReader.ParseResponse(other) == MouseBattery.Unknown,
                "Replies to other commands are ignored");
            Check(MouseBatteryReader.ParseResponse(null) == MouseBattery.Unknown &&
                MouseBatteryReader.ParseResponse(new byte[4]) == MouseBattery.Unknown, "Short reports are rejected");

            BatteryRead state = BatteryRead.Ok;
            int reading = 64;
            using (MouseBattery monitor = new MouseBattery(delegate(out int percent) { percent = reading; return state; }, false))
            {
                int changes = 0;
                int uiThread = Thread.CurrentThread.ManagedThreadId;
                bool changedOnUi = true;
                monitor.Changed += delegate
                {
                    changes++;
                    changedOnUi &= Thread.CurrentThread.ManagedThreadId == uiThread;
                };
                Check(monitor.Percent == MouseBattery.Unknown, "The battery starts unknown");
                monitor.Poll();
                PumpUntil(delegate { return changes == 1; }, "A battery change is reported on the UI thread");
                Check(monitor.Percent == 64, "The monitor keeps the latest reading");
                state = BatteryRead.Asleep;
                reading = MouseBattery.Unknown;
                monitor.Poll();
                Pump(50);
                Check(monitor.Percent == 64 && changes == 2, "A sleeping mouse keeps its last reading and reports its state");
                state = BatteryRead.Missing;
                monitor.Poll();
                PumpUntil(delegate { return changes == 3; }, "Unplugging the receiver is reported");
                Check(monitor.Percent == MouseBattery.Unknown, "Unplugging the receiver clears the reading");
                state = BatteryRead.Ok;
                reading = 50;
                monitor.Refresh();
                PumpUntil(delegate { return changes == 4 && monitor.Percent == 50; }, "Opening the ring refreshes the battery in the background");
                reading = 10;
                monitor.Refresh();
                Pump(100);
                Check(monitor.Percent == 50, "Back-to-back refreshes are throttled");
                Check(changedOnUi, "Every battery notification runs on its owning UI thread");
            }

            float full = 360 - 2 * RingPainter.BatteryGapDegrees;
            Check(RingPainter.BatterySweep(MouseBattery.Unknown) == 0 && RingPainter.BatterySweep(0) == 0, "No fill when empty or unknown");
            Check(Math.Abs(RingPainter.BatterySweep(100) - full) < 0.01 && Math.Abs(RingPainter.BatterySweep(50) - full / 2) < 0.01 &&
                RingPainter.BatterySweep(250) == RingPainter.BatterySweep(100), "The gauge fill is proportional and capped");
            Check(RingPainter.BatteryColor(80) != RingPainter.BatteryColor(15) &&
                RingPainter.BatteryColor(15) != RingPainter.BatteryColor(5), "Low battery changes the gauge color");
            Check(RingPainter.BatteryDescription(42) == "Mouse battery 42%." &&
                RingPainter.BatteryDescription(MouseBattery.Unknown) == "Mouse battery level unavailable.", "Accessible battery text");
            Check(RingGeometry.GaugeRadius - RingGeometry.GaugeWidth / 2 - (154 + 104 / 2) >= 8, "The gauge clears the action bubbles");
            Check(RingGeometry.GaugeRadius + 10 < RingGeometry.BaseSize / 2 - 4, "The gauge and readout stay inside the ring border");

            int size = RingGeometry.BaseSize;
            RingGeometry geometry = new RingGeometry(new Point(size / 2, size / 2), new Rectangle(0, 0, size, size), 1);
            float start = -90 + RingPainter.BatteryGapDegrees;
            using (Bitmap image = new Bitmap(size, size))
            {
                foreach (int level in new[] { 50, 15, MouseBattery.Unknown })
                {
                    using (Graphics graphics = Graphics.FromImage(image))
                        RingPainter.Draw(graphics, geometry, RingSettings.CreateDefault().Actions, -1, false, false, level);
                    Color filled = GaugePixel(image, geometry, start + full * 0.05f);
                    Color remaining = GaugePixel(image, geometry, start + full * 0.8f);
                    Check(filled.ToArgb() == (level > 0 ? RingPainter.BatteryColor(level) : RingPainter.BatteryTrack).ToArgb(),
                        "The gauge fills clockwise from the top at " + level + "%");
                    Check(remaining.ToArgb() == RingPainter.BatteryTrack.ToArgb(), "The rest of the gauge shows the track at " + level + "%");
                    bool readout = false;
                    for (int x = size / 2 - 20; x <= size / 2 + 20 && !readout; x++)
                        for (int y = size / 2 - 228; y <= size / 2 - 214 && !readout; y++)
                            if (image.GetPixel(x, y).ToArgb() != Theme.Background.ToArgb()) readout = true;
                    Check(readout, "The battery readout is always drawn at the top of the ring");
                    image.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                        "battery-ring-" + (level < 0 ? "unknown" : level.ToString()) + "-preview.png"), ImageFormat.Png);
                }
            }

            Console.WriteLine("PASS: read-only MD301 battery protocol, background monitor and circular gauge");
        }

        private static Color GaugePixel(Bitmap image, RingGeometry geometry, float degrees)
        {
            double angle = degrees * Math.PI / 180;
            float radius = RingGeometry.GaugeRadius * geometry.Scale;
            return image.GetPixel((int)Math.Round(geometry.Center.X + radius * Math.Cos(angle)),
                (int)Math.Round(geometry.Center.Y + radius * Math.Sin(angle)));
        }

        private static void TestInputLayout()
        {
            Check(Marshal.SizeOf(typeof(Native.Input)) == (IntPtr.Size == 8 ? 40 : 28), "INPUT matches the Windows native ABI");
            Check(Marshal.OffsetOf(typeof(Native.Input), "Data").ToInt32() == (IntPtr.Size == 8 ? 8 : 4), "INPUT union alignment");
            Native.Input[] inputs = ShortcutSender.BuildInputs(KeyboardShortcut.Parse("Win+Shift+S", false));
            Check(inputs.Length == 6, "Screenshot sends exactly six key events");
            Check(inputs[0].Data.Keyboard.VirtualKey == 0x10 && inputs[1].Data.Keyboard.VirtualKey == 0x5B,
                "Stable modifier press ordering");
            Check(inputs[2].Data.Keyboard.VirtualKey == 'S' && inputs[2].Data.Keyboard.Flags == 0, "Main key down");
            Check(inputs[3].Data.Keyboard.Flags == Native.KeyUp, "Main key up");
            Check(inputs[1].Data.Keyboard.Flags == Native.ExtendedKey &&
                inputs[4].Data.Keyboard.Flags == (Native.ExtendedKey | Native.KeyUp), "Extended Windows key flags");
            foreach (Native.Input input in inputs)
                Check(input.Type == 1 && input.Data.Keyboard.ExtraInfo == UIntPtr.Zero, "Native keyboard input fields");
            Console.WriteLine("PASS: native input layout and SendInput event construction");
        }

        private static void TestEditorAndRendering()
        {
            RingSettings settings = RingSettings.CreateDefault();
            using (BackgroundSettingsPreview form = new BackgroundSettingsPreview(settings))
            {
                IntPtr foreground = Native.GetForegroundWindow();
                form.ShowInTaskbar = false;
                form.Show();
                Application.DoEvents();
                Check(Native.GetForegroundWindow() == foreground, "Editor rendering is non-activating");
                Check(form.Font.SizeInPoints >= 11, "The editor uses an easier-to-read base text size");
                TableLayoutPanel layout = (TableLayoutPanel)form.Controls[0];
                TableLayoutPanel header = (TableLayoutPanel)layout.GetControlFromPosition(0, 0);
                TableLayoutPanel titleRow = (TableLayoutPanel)header.GetControlFromPosition(0, 0);
                Label heading = (Label)titleRow.GetControlFromPosition(0, 0);
                Check(heading.Height >= heading.Font.Height, "The settings heading fits at the current display DPI");
                CheckHeaderFits(header);
                foreach (Control control in layout.Controls)
                {
                    Label text = control as Label;
                    if (text != null && text.Text.Length > 0)
                    {
                        int preferredHeight = text.GetPreferredSize(new Size(text.Width, Int32.MaxValue)).Height;
                        Check(text.Height >= preferredHeight, "Settings text fits: " + text.Text.Split('\r')[0] +
                            " (height " + text.Height + ", preferred " + preferredHeight + ")");
                    }
                }
                RingEditorControl ring = form.RingEditor;
                Check(ring.CopyActions().Count == 8 && ring.AllowDrop, "The ring is an eight-position drop target");
                Check(ring.Visible && ring.Width > 300 && ring.Height > 300, "The ring is the primary visible editing surface");
                Check(!ContainsGrid(form), "The confusing settings table has been removed");
                Check(form.ReadSettings().Trigger == "None", "Editor starts without taking over a button");
                form.SelectMouseButton(MouseButtonTrigger.Back);
                Check(form.ReadSettings().Trigger == "Mouse4", "Captured Back button persists as a direct binding");
                form.SelectMouseButton(MouseButtonTrigger.Forward);
                Check(form.ReadSettings().Trigger == "Mouse5", "Captured Forward button persists as a direct binding");
                form.SelectMouseButton(MouseButtonTrigger.Middle);
                Check(form.ReadSettings().Trigger == "MiddleMouse", "Captured middle button persists as a direct binding");
                form.ChooseButton(EditorButton.Unassigned);
                Check(form.ReadSettings().Trigger == "None", "The assignment can be disabled without losing the actions");
                RingAction undo = ring.ActionAt(3);
                undo.Label = "Custom undo";
                ring.Assign(3, undo);
                form.ChooseButton(EditorButton.Keyboard);
                ((TextBox)form.Controls.Find("Trigger", true)[0]).Text = "alt+ctrl+f9";
                RingSettings edited = form.ReadSettings();
                Check(edited.Trigger == "Ctrl+Alt+F9" && edited.Actions[3].Label == "Custom undo", "Real editor controls produce the edited settings");
                Check(settings.Actions[3].Label == "Undo", "Unsaved editor changes do not mutate live settings");
                form.LoadPreset("Media");
                Check(form.ReadSettings().Actions[0].Command == "MediaPlayPause", "Editor loads Media preset");
                Check(settings.Actions[0].Command == "Ctrl+C", "Preset changes are not saved implicitly");
                form.LoadPreset("Windows");
                Check(form.ReadSettings().Actions[2].Command == "Win+E", "Editor loads Windows preset");
                form.LoadPreset("Productivity");
                form.ChooseButton(EditorButton.Dpi);
                ((TextBox)form.Controls.Find("DpiKey", true)[0]).Text = "F9";
                Check(form.ReadSettings().Button == "dpi" && form.ReadSettings().Trigger == "F9",
                    "The below-scroll DPI button is an explicit, persistent assignment");
                Label instructions = (Label)form.Controls.Find("ButtonInstructions", true)[0];
                Check(instructions.Text.Contains("below") && instructions.Text.Contains("Gear Link") && instructions.Text.Contains("F9"),
                    "DPI setup explains its location and the exact device-side mapping");
                ((TextBox)form.Controls.Find("DpiKey", true)[0]).Text = "F8";
                form.LoadPreset("Media");
                form.SelectCategory("Productivity");
                form.Controls.Find("CategoryMedia", true)[0].AccessibilityObject.DoDefaultAction();
                Application.DoEvents();
                ActionPalette palette = (ActionPalette)form.Controls.Find("ActionPalette", true)[0];
                Check(palette.Items[0].ToString() == "Play / pause", "Palette items expose human-readable accessible names");
                Check(palette.Items.Count == 9 && palette.AccessibilityObject.GetChildCount() == 9,
                    "Every palette exposes the extra MD301 Plus settings action to accessibility");
                palette.AccessibilityObject.GetChild(8).DoDefaultAction();
                Application.DoEvents();
                Check(form.ReadSettings().Actions[ring.SelectedSlot].Kind == "settings",
                    "The MD301 Plus settings palette option assigns the built-in action");
                form.Controls.Find("ButtonBack", true)[0].AccessibilityObject.DoDefaultAction();
                Application.DoEvents();
                Check(form.ReadSettings().Trigger == "Mouse4", "Accessible button choices update the actual saved assignment");
                form.Controls.Find("ButtonDpi", true)[0].AccessibilityObject.DoDefaultAction();
                Application.DoEvents();
                Check(form.ReadSettings().Button == "dpi", "Accessible DPI choice updates its managed workflow");
                Check(palette.Width <= palette.Parent.ClientSize.Width, "Palette stays within its column");
                Label selected = (Label)form.Controls.Find("SelectedAction", true)[0];
                Check(selected.Height <= selected.Parent.ClientSize.Height, "Selected-action summary stays within its row");
                CheckStartupFooter(form);
                FlowLayoutPanel assignment = (FlowLayoutPanel)form.Controls.Find("ButtonAssignment", true)[0];
                // DeviceDpi can retain 96 while WinForms has already scaled controls to the system DPI.
                float displayScale = form.CurrentAutoScaleDimensions.Width / 96f;
                // Size the layout directly: Windows caps native windows on small CI screens.
                layout.Dock = DockStyle.None;
                layout.Size = new Size((int)(1240 * displayScale), (int)(880 * displayScale));
                Application.DoEvents();
                Check(!assignment.VerticalScroll.Visible, "Moving startup out of the button group removes its default-size scrollbar");
                CheckBox sideways = (CheckBox)form.Controls.Find("HorizontalScroll", true)[0];
                Check(sideways.Visible && sideways.Parent.ClientRectangle.Contains(sideways.Bounds) && !sideways.Checked,
                    "Horizontal scrolling is visible and off in Settings by default");
                sideways.Checked = true;
                Check(form.ReadSettings().HorizontalScroll, "The checkbox updates the settings draft");
                CheckBox keepOnTop = (CheckBox)form.Controls.Find("KeepRingOnTop", true)[0];
                Check(!keepOnTop.Checked, "The gaming option is off by default in Settings");
                keepOnTop.Checked = true;
                Check(form.ReadSettings().KeepRingOnTop, "Checking the gaming option updates the draft");
                sideways.Checked = false;
                CheckStartupFooter(form);
                using (Bitmap image = new Bitmap(layout.Width, layout.Height))
                {
                    layout.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
                    image.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings-preview.png"), ImageFormat.Png);
                }
                layout.Dock = DockStyle.Fill;
                form.Size = new Size((int)(1040 * displayScale), (int)(720 * displayScale));
                Application.DoEvents();
                Rectangle editorBounds = ring.RectangleToScreen(ring.ClientRectangle);
                for (int i = 0; i < 9; i++)
                    Check(editorBounds.Contains(ring.AccessibilityObject.GetChild(i).Bounds),
                        "A compact window keeps ring target " + (i + 1) + " visible");
                foreach (string name in new[] { "CategoryProductivity", "CategoryMedia", "CategoryWindows", "ButtonDpi", "ButtonBack", "ButtonForward" })
                {
                    Control choice = form.Controls.Find(name, true)[0];
                    Check(choice.Parent.ClientRectangle.Contains(choice.Bounds), "The compact layout keeps " + name + " inside its group");
                }
                CheckHeaderFits(header);
                CheckStartupFooter(form);
                Control gearLink = form.Controls.Find("OpenGearLink", true)[0];
                assignment.ScrollControlIntoView(gearLink);
                Application.DoEvents();
                Check(assignment.ClientRectangle.Contains(gearLink.Bounds),
                    "The compact layout can scroll to the DPI setup button");
                Check(!assignment.HorizontalScroll.Visible,
                    "The compact button assignment panel does not need horizontal scrolling");
                using (Bitmap image = new Bitmap(form.ClientSize.Width, form.ClientSize.Height))
                {
                    form.Controls[0].DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
                    image.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings-compact-preview.png"), ImageFormat.Png);
                }
                form.Hide();
            }
            int resumed = 0;
            RingSettings dpiSettings = settings.Copy();
            dpiSettings.Trigger = "F8";
            dpiSettings.Button = "dpi";
            using (BackgroundSettingsPreview paused = new BackgroundSettingsPreview(dpiSettings, delegate { resumed++; }, true))
            {
                paused.ShowInTaskbar = false;
                paused.Show();
                Application.DoEvents();
                Check(paused.IsSetupPaused, "A reopened editor clearly retains its paused setup state");
                Check(paused.Controls.Find("PausedSetupNotice", true)[0].Visible, "The paused setup banner is visible");
                FlowLayoutPanel assignment = (FlowLayoutPanel)paused.Controls.Find("ButtonAssignment", true)[0];
                Check(!assignment.HorizontalScroll.Visible, "The paused DPI setup does not force horizontal scrolling");
                paused.Close();
                Check(resumed == 1, "Closing a clean setup editor resumes the saved ring");
            }
            int ringSize = RingGeometry.BaseSize;
            RingGeometry geometry = new RingGeometry(new Point(ringSize / 2, ringSize / 2), new Rectangle(0, 0, ringSize, ringSize), 1);
            using (Bitmap image = new Bitmap(ringSize, ringSize))
            {
                using (Graphics graphics = Graphics.FromImage(image))
                    RingPainter.Draw(graphics, geometry, settings.Actions, 2, false, false, 82);
                for (int i = 0; i < 8; i++)
                {
                    RectangleF bubble = geometry.Bubble(i);
                    Color pixel = image.GetPixel((int)(bubble.X + bubble.Width / 2 + 38), (int)(bubble.Y + 45));
                    Check(pixel.ToArgb() == (i == 2 ? Theme.Accent : Theme.Surface).ToArgb(), "Visible bubble " + (i + 1));
                }
                image.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ring-preview.png"), ImageFormat.Png);
                using (Graphics graphics = Graphics.FromImage(image))
                    RingPainter.Draw(graphics, geometry, RingSettings.Preset("Media"), 3, false);
                image.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "media-ring-preview.png"), ImageFormat.Png);
            }
            Console.WriteLine("PASS: editable settings and eight-bubble rendering (previews saved to bin)");
        }

        private static void TestNativeMediaDelivery()
        {
            using (MediaProbeForm monitor = new MediaProbeForm())
            using (RingForm ring = new RingForm())
            {
                monitor.StartMonitoring();
                foreach (string command in new[]
                {
                    "VolumeUp", "VolumeDown", "VolumeMute", "MediaPlayPause",
                    "MediaNextTrack", "MediaPreviousTrack", "MediaStop", "MediaSelect"
                })
                {
                    int before = monitor.EventCount;
                    ShortcutSender.Send(KeyboardShortcut.Parse(command, false));
                    PumpUntil(delegate { return monitor.EventCount == before + 2; }, "Windows receives the native " + command + " down/up pair");
                    Check(monitor.LastEvent.EndsWith(" UP", StringComparison.Ordinal), "Release the native " + command + " key");
                }
                int selections = 0;
                bool wasPreview = false;
                ring.ActionChosen += delegate(RingAction action, IntPtr target, bool preview)
                {
                    selections++;
                    wasPreview = preview;
                    if (!preview && action.Kind == "shortcut") ShortcutSender.Send(KeyboardShortcut.Parse(action.Command, false));
                };
                RingSettings media = RingSettings.CreateDefault();
                media.Actions = RingSettings.Preset("Media");
                IntPtr foreground = Native.GetForegroundWindow();
                foreach (int slot in new[] { 0, 1, 2, 6 })
                {
                    int before = monitor.EventCount, chosenBefore = selections;
                    ring.ShowMenu(media, foreground, true, null, true);
                    ring.CompleteSelection(slot);
                    PumpUntil(delegate { return selections == chosenBefore + 1 && monitor.EventCount == before + 2; },
                        "Settings-focused trigger delivers " + media.Actions[slot].Command);
                    Check(!wasPreview, "Settings-focused media selection is executable");
                    before = monitor.EventCount;
                    chosenBefore = selections;
                    ring.ShowMenu(media, foreground, true);
                    ring.CompleteSelection(slot);
                    PumpUntil(delegate { return selections == chosenBefore + 1; }, "Explicit preview dispatches the selected media action");
                    Check(wasPreview && monitor.EventCount == before, "Explicit media previews stay inert and reset the previous mode");
                }
                for (int mode = 0; mode < 2; mode++)
                {
                    bool fromTrigger = mode == 0;
                    int chosenBefore = selections;
                    ring.ShowMenu(media, foreground, true, null, fromTrigger);
                    ring.CompleteSelection(7);
                    PumpUntil(delegate { return selections == chosenBefore + 1; }, "Spotify selection reaches the ring handler");
                    Check(wasPreview != fromTrigger, "Spotify launches from the saved trigger but not from Preview ring");
                }
                int lastSelection = selections, events = monitor.EventCount;
                ring.ShowMenu(RingSettings.CreateDefault(), foreground, true, null, true);
                ring.CompleteSelection(0);
                PumpUntil(delegate { return selections == lastSelection + 1; }, "Settings-focused regular shortcut is selected");
                Check(wasPreview && monitor.EventCount == events, "Settings-focused non-media shortcuts stay safely preview-only");
            }
            Console.WriteLine("PASS: real media delivery, Settings-focused media execution and inert explicit previews");
        }

        private static void CheckStartupFooter(SettingsForm form)
        {
            FlowLayoutPanel preferences = (FlowLayoutPanel)form.Controls.Find("StartupPreferences", true)[0];
            Check(preferences.Parent.Name == "SettingsFooter", "Startup is outside the scrolling button assignment panel");
            foreach (Control control in preferences.Controls)
            {
                Check(control.Visible && preferences.ClientRectangle.Contains(control.Bounds),
                    "Startup control stays completely visible: " + control.Name);
                Check(control.Width >= control.PreferredSize.Width && control.Height >= control.PreferredSize.Height,
                    "Startup control text is not clipped: " + control.Name);
            }
        }

        private static void TestActionDialogRendering()
        {
            using (BackgroundActionPreview dialog = new BackgroundActionPreview(RingSettings.Preset("Media")[0]))
            {
                IntPtr foreground = Native.GetForegroundWindow();
                dialog.ShowInTaskbar = false;
                dialog.Show();
                Application.DoEvents();
                Check(Native.GetForegroundWindow() == foreground, "Dialog rendering does not interrupt the active application");
                Check(dialog.Font.SizeInPoints >= 11, "The action dialog uses the same readable text size");
                CheckDialogFields(dialog);
                using (Bitmap image = new Bitmap(dialog.ClientSize.Width, dialog.ClientSize.Height))
                {
                    dialog.Controls[0].DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
                    image.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "action-dialog-preview.png"), ImageFormat.Png);
                }
                dialog.Close();
            }
            using (BackgroundActionPreview dialog = new BackgroundActionPreview(RingAction.OpenSettings()))
            {
                dialog.Show();
                Application.DoEvents();
                Check(((ComboBox)dialog.Controls.Find("ActionKind", true)[0]).SelectedIndex == 2 &&
                    !dialog.Controls.Find("ActionCommand", true)[0].Enabled,
                    "Editing a Settings action preserves its kind and needs no command");
                ((Button)dialog.AcceptButton).PerformClick();
                Check(dialog.ResultAction != null && dialog.ResultAction.Kind == "settings" && dialog.ResultAction.Command == "",
                    "The custom action editor saves the Settings action without converting it to a keyboard shortcut");
            }
            Console.WriteLine("PASS: refined action dialog layout and native editable fields");
        }

        private static void CheckDialogFields(Control root)
        {
            foreach (Control child in root.Controls)
            {
                TextBox input = child as TextBox;
                if (input != null)
                {
                    Check(input.Parent is RoundedField, "Editable action fields use a rounded surface");
                    Check(input.Parent.ClientRectangle.Contains(input.Bounds), "Text remains inside the rounded action field");
                    Check(input.Height >= input.PreferredHeight, "The editable text height is not clipped");
                }
                CheckDialogFields(child);
            }
        }

        private static bool ContainsGrid(Control root)
        {
            if (root is DataGridView) return true;
            foreach (Control child in root.Controls) if (ContainsGrid(child)) return true;
            return false;
        }

        private static void TestRingDragDrop()
        {
            RingSettings original = RingSettings.CreateDefault();
            ActionDragSession drag = new ActionDragSession();
            using (RingEditorControl editor = new RingEditorControl(drag, original.Actions))
            {
                editor.Size = new Size(440, 440);
                RingAction media = RingSettings.Preset("Media")[0];
                DataObject payload = drag.Begin(media, -1);
                Rectangle bubble = editor.AccessibilityObject.GetChild(2).Bounds;
                DragEventArgs hover = new DragEventArgs(payload, 0, bubble.Left + bubble.Width / 2,
                    bubble.Top + bubble.Height / 2, DragDropEffects.Copy, DragDropEffects.None);
                int invalidations = 0;
                editor.Invalidated += delegate { invalidations++; };
                MethodInfo dragOver = typeof(RingEditorControl).GetMethod("OnDragOver", BindingFlags.Instance | BindingFlags.NonPublic);
                dragOver.Invoke(editor, new object[] { hover });
                dragOver.Invoke(editor, new object[] { hover });
                Check(hover.Effect == DragDropEffects.Copy && invalidations == 1,
                    "Repeated drag-over events over the same target invalidate the ring only once");
                Check(editor.DropOnSlot(2, payload), "Drop an action from the palette onto a chosen ring position");
                Check(editor.ActionAt(2).Command == "MediaPlayPause" && editor.CopyActions().Count == 8,
                    "A drop replaces only the target and preserves eight positions");
                Check(original.Actions[2].Command == "Ctrl+X", "Editing does not mutate live settings");
                drag.End();
                Check(!editor.DropOnSlot(1, payload), "Expired drag tokens cannot change the ring");
                DataObject external = new DataObject();
                external.SetData(DataFormats.UnicodeText, "untrusted external text");
                Check(!editor.DropOnSlot(1, external), "Only this editor's action drags are accepted");
                payload = drag.Begin(editor.ActionAt(0), 0);
                Check(editor.DropOnSlot(4, payload), "Rearrange ring positions by dragging");
                Check(editor.ActionAt(4).Command == "Ctrl+C" && editor.ActionAt(0).Command == "Ctrl+Y",
                    "Rearrangement swaps positions rather than dropping an action");
                drag.End();
                Throws<ArgumentOutOfRangeException>(delegate { editor.DropOnSlot(8, payload); }, "Reject a ninth drop target");
                RingAction invalid = media.Copy();
                invalid.Label = "";
                Throws<SettingsException>(delegate { editor.Assign(0, invalid); }, "Validate custom actions before replacing a slot");
                Check(editor.ActionAt(0).Command == "Ctrl+Y", "An invalid action leaves the ring unchanged");
                List<RingAction> incomplete = original.Copy().Actions;
                incomplete[3] = null;
                Throws<SettingsException>(delegate { editor.SetActions(incomplete); }, "Reject incomplete action sets");
                Check(editor.CopyActions().Count == 8, "An invalid replacement does not damage the editor");
                editor.SelectSlot(0);
                string moved = editor.ActionAt(0).Command;
                editor.MoveSelected(1);
                Check(editor.SelectedSlot == 1 && editor.ActionAt(1).Command == moved, "Keyboard reordering moves a selected action clockwise");
                editor.MoveSelected(-1);
                Check(editor.SelectedSlot == 0 && editor.ActionAt(0).Command == moved, "Keyboard reordering can move it back");
                Check(editor.AccessibilityObject.GetChildCount() == 9, "Expose eight ring positions and the edit hub to accessibility");
                int edits = 0;
                editor.EditRequested += delegate { edits++; };
                editor.AccessibilityObject.GetChild(8).DoDefaultAction();
                Application.DoEvents();
                Check(edits == 1, "The center edit affordance performs the advertised action");
                editor.AccessibilityObject.GetChild(4).DoDefaultAction();
                Application.DoEvents();
                Check(editor.SelectedSlot == 4, "Accessible ring positions are selectable without pointer injection");
            }
            using (MouseButtonGuide guide = new MouseButtonGuide())
            {
                foreach (Size size in new[] { new Size(224, 266), new Size(228, 200), new Size(448, 532), new Size(160, 220), new Size(360, 240) })
                {
                    guide.Size = size;
                    foreach (EditorButton button in new[] { EditorButton.Dpi, EditorButton.Middle, EditorButton.Back, EditorButton.Forward })
                    {
                        Rectangle target = guide.ButtonBounds(button);
                        Check(guide.ClientRectangle.Contains(target), "The mouse button hotspot remains inside the illustration");
                        Check(guide.ButtonAt(new Point(target.Left + target.Width / 2, target.Top + target.Height / 2)) == button,
                            "The illustrated " + button + " button matches its hit target at " + size);
                    }
                    Check(guide.ButtonBounds(EditorButton.Dpi).Left > guide.ButtonBounds(EditorButton.Middle).Left &&
                        guide.ButtonBounds(EditorButton.Dpi).Bottom < guide.ButtonBounds(EditorButton.Middle).Bottom,
                        "The angled guide places the DPI switch behind the main wheel toward the palm");
                    Check(guide.ButtonBounds(EditorButton.Back).Left > guide.ButtonBounds(EditorButton.Forward).Left &&
                        guide.ButtonBounds(EditorButton.Back).Top < guide.ButtonBounds(EditorButton.Forward).Top,
                        "The angled side buttons retain their physical front-to-back order");
                    Rectangle dpi = guide.ButtonBounds(EditorButton.Dpi);
                    Check(guide.ButtonAt(new Point(dpi.Left, dpi.Top)) == EditorButton.Unassigned,
                        "The DPI bounding-box corner outside its angled shape is not clickable");
                }
            }
            Console.WriteLine("PASS: ring-first drag/drop, position swaps, isolated drafts and physical button guide");
        }

        private static void TestVisualDesign()
        {
            Check(Contrast(Theme.Text, Theme.Surface) >= 7, "Primary text has strong contrast on action cards");
            Check(Contrast(Theme.Muted, Theme.Surface) >= 4.5, "Secondary text meets normal-text contrast guidance");
            Check(Contrast(Theme.Background, Theme.Accent) >= 7, "Selected controls have readable dark-on-gold text");
            using (System.Drawing.Drawing2D.GraphicsPath shape = Theme.RoundedRectangle(new RectangleF(0, 0, 100, 40), 10))
            {
                Check(!shape.IsVisible(1, 1) && shape.IsVisible(50, 20), "Rounded surfaces soften corners without losing their center");
            }
            using (Bitmap bitmap = new Bitmap(400, 400))
            using (Graphics graphics = Graphics.FromImage(bitmap))
            {
                foreach (float scale in new[] { 1f, 1.5f, 2f })
                using (Font font = new Font("Segoe UI Semibold", 14 * scale, FontStyle.Regular, GraphicsUnit.Pixel))
                using (StringFormat format = new StringFormat { FormatFlags = StringFormatFlags.LineLimit })
                {
                    foreach (string set in new[] { "Productivity", "Media", "Windows" })
                    foreach (RingAction action in RingSettings.Preset(set))
                    {
                        int characters, lines;
                        graphics.MeasureString(action.Label, font, new SizeF(96 * scale, 38 * scale), format, out characters, out lines);
                        Check(characters == action.Label.Length && lines <= 2,
                            "Larger ring text displays the full " + action.Label + " label at scale " + scale);
                    }
                }
            }
            using (Panel parent = new Panel { BackColor = Theme.Background })
            using (RoundedButton button = new RoundedButton
            {
                Size = new Size(200, 80), Text = "Save changes", BackColor = Theme.Accent, Font = new Font("Segoe UI", 11)
            })
            {
                parent.Controls.Add(button);
                using (Bitmap image = new Bitmap(button.Width, button.Height))
                {
                    button.DrawToBitmap(image, button.ClientRectangle);
                    Check(image.GetPixel(0, 0).ToArgb() == Theme.Background.ToArgb(), "A rounded button has no square filled corner");
                    Check(image.GetPixel(button.Width / 2, 8).ToArgb() == Theme.Accent.ToArgb(), "The primary button keeps its gold action surface");
                }
                bool clicked = false;
                button.Click += delegate { clicked = true; };
                button.PerformClick();
                Check(clicked, "Rounded styling preserves normal button activation");
            }
            using (TextBox input = new TextBox { Text = "F8", Font = new Font("Segoe UI", 11) })
            using (RoundedField field = new RoundedField(input) { Size = new Size(200, 60) })
            {
                field.CreateControl();
                field.PerformLayout();
                Check(field.ClientRectangle.Contains(input.Bounds), "The rounded field keeps its real editable text inside its bounds");
                Check(input.BorderStyle == BorderStyle.None && input.Text == "F8", "Rounded input retains a standard editable text provider");
            }
            using (MouseButtonGuide guide = new MouseButtonGuide { Size = new Size(448, 532), SelectedButton = EditorButton.Dpi })
            using (Bitmap image = new Bitmap(448, 532))
            {
                guide.DrawToBitmap(image, guide.ClientRectangle);
                image.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "mouse-guide-preview.png"), ImageFormat.Png);
            }
            Console.WriteLine("PASS: readable contrast, larger type, rounded controls and MD301-shaped guide");
        }

        private static double Contrast(Color a, Color b)
        {
            double left = Luminance(a), right = Luminance(b);
            return (Math.Max(left, right) + 0.05) / (Math.Min(left, right) + 0.05);
        }

        private static double Luminance(Color color)
        {
            double[] channels = { color.R / 255.0, color.G / 255.0, color.B / 255.0 };
            for (int i = 0; i < channels.Length; i++)
                channels[i] = channels[i] <= 0.04045 ? channels[i] / 12.92 : Math.Pow((channels[i] + 0.055) / 1.055, 2.4);
            return channels[0] * 0.2126 + channels[1] * 0.7152 + channels[2] * 0.0722;
        }

        private static void TestNativeWindows()
        {
            KeyboardShortcut shortcut = KeyboardShortcut.Parse("Ctrl+Alt+Shift+F24", true);
            using (HotkeyWindow first = new HotkeyWindow())
            using (HotkeyWindow second = new HotkeyWindow())
            {
                int firstId = first.Register(shortcut);
                Throws<Win32Exception>(delegate { second.Register(shortcut); }, "Report real global hotkey conflicts");
                first.Unregister(firstId);
                int secondId = second.Register(shortcut);
                bool fired = false;
                second.Triggered += delegate { fired = true; };
                Check(Native.PostMessage(second.Handle, Native.HotkeyMessage, new IntPtr(secondId), IntPtr.Zero), "Post native hotkey message");
                PumpUntil(delegate { return fired; }, "Dispatch Windows hotkey messages");
            }
            using (HotkeyWindow afterDispose = new HotkeyWindow())
                afterDispose.Register(shortcut);

            using (RingForm ring = new RingForm())
            {
                IntPtr foreground = Native.GetForegroundWindow();
                RingAction chosen = null;
                IntPtr destination = IntPtr.Zero;
                bool wasPreview = false;
                ring.ActionChosen += delegate(RingAction action, IntPtr target, bool preview)
                {
                    Check(!ring.Visible, "Hide the overlay before dispatching an action");
                    chosen = action; destination = target; wasPreview = preview;
                };
                ring.ShowMenu(RingSettings.CreateDefault(), foreground, true);
                Check(ring.Visible, "Native overlay opens");
                Check(Native.GetForegroundWindow() == foreground, "Opening the ring does not steal focus");
                Check(!ring.ContainsFocus, "Opening the ring never takes keyboard focus, even from the app's own windows");
                Check((GetWindowLong(ring.Handle, -20) & 0x00000008) != 0, "The ring stays above other windows");
                Check(!ring.Region.IsVisible(0, 0), "Overlay has a circular window region");
                ring.CompleteSelection(7);
                PumpUntil(delegate { return chosen != null; }, "Dispatch the eighth action");
                Check(chosen.Label == "Screenshot" && destination == foreground && wasPreview, "Preserve action, destination and inert preview mode");
                Check(Native.GetForegroundWindow() == foreground, "Closing the ring does not steal focus");
                chosen = null;
                ring.ShowMenu(RingSettings.CreateDefault(), foreground, true);
                ring.CompleteSelection(-1);
                PumpUntil(delegate { return !ring.Visible; }, "Cancel native overlay");
                Check(chosen == null, "Cancel never executes an action");
                ring.ShowMenu(RingSettings.CreateDefault(), foreground, true);
                ring.CompleteSelection(0);
                ring.CloseMenu();
                ring.ShowMenu(RingSettings.CreateDefault(), foreground, true);
                Application.DoEvents();
                Check(chosen == null && ring.Visible, "A queued selection from a closed ring cannot affect a newly opened ring");
                ring.CloseMenu();
                RingSettings defaults = RingSettings.CreateDefault();
                ring.ShowMenu(defaults, foreground, true);
                float scale = ring.Width / (float)RingGeometry.BaseSize;
                Point bubble3 = Point.Round(new PointF(ring.Width / 2f + (float)Math.Cos(Math.PI / 4) * 154 * scale,
                    ring.Height / 2f + (float)Math.Sin(Math.PI / 4) * 154 * scale));
                ClickWithoutHook(ring, bubble3);
                PumpUntil(delegate { return chosen != null; }, "A click that bypasses the mouse listener still selects an action");
                Check(chosen.Label == defaults.Actions[3].Label && !ring.Visible, "The ring window handles a bypassed click on the right bubble");
                Check(File.ReadAllText(AppLog.FilePath).Contains("bypassed the mouse listener"), "A bypassed click is recorded in the log");
                chosen = null;
                ring.ShowMenu(defaults, foreground, true);
                ClickWithoutHook(ring, new Point(ring.Width / 2, ring.Height / 2));
                PumpUntil(delegate { return !ring.Visible; }, "A bypassed click on the hub closes the ring");
                Check(chosen == null, "A bypassed click on the hub never executes an action");
                defaults.MouseModel = RingSettings.G305X;
                ring.ShowMenu(defaults, IntPtr.Zero, false);
                Check(ring.AccessibilityObject.GetChildCount() == RingGeometry.ActionCount,
                    "The live G305 ring exposes only the eight configured actions");
                ClickWithoutHook(ring, new Point(ring.Width / 2, ring.Height / 2));
                PumpUntil(delegate { return !ring.Visible; }, "Clicking the live G305 ring center dismisses it");
                Check(chosen == null, "The G305 ring center does not execute an action");
                using (HotkeyWindow background = new HotkeyWindow())
                {
                    ring.ShowMenu(RingSettings.CreateDefault(), background.Handle, true);
                    Pump(300);
                    Check(ring.Visible, "A preview stays open when the window that opened it is not in front");
                    ring.CloseMenu();
                    ring.ShowMenu(RingSettings.CreateDefault(), background.Handle, false);
                    PumpUntil(delegate { return !ring.Visible; }, "A live ring closes when its target application is not in front");
                }
            }
            Console.WriteLine("PASS: native hotkeys, conflicts, cleanup, non-activating overlay, selection and cancellation");
            TestRingVisibilityRecovery();
        }

        private static void TestRingVisibilityRecovery()
        {
            IntPtr previousForeground = Native.GetForegroundWindow();
            Rectangle screen = Screen.FromPoint(Cursor.Position).Bounds;
            bool blockRaise = false;
            IntPtr coveringWindow = IntPtr.Zero;
            using (Form target = new Form { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual, Bounds = screen })
            using (Form cover = new Form { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false })
            using (RingForm ring = new RingForm(delegate(Point point)
            {
                return blockRaise ? coveringWindow : Native.TopLevelWindowAt(point);
            }))
            {
                target.Show();
                SetForegroundWindow(target.Handle);
                PumpUntil(delegate { return Native.GetForegroundWindow() == target.Handle; },
                    "The borderless fullscreen test window is the foreground target");
                Check(target.Bounds == screen, "The test window fills the pointer's monitor");
                coveringWindow = target.Handle;
                var timer = (System.Windows.Forms.Timer)typeof(RingForm)
                    .GetField("focusTimer", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(ring);
                RingSettings settings = RingSettings.CreateDefault();
                foreach (int attempt in new[] { 0, 1, 2 })
                {
                    bool expectRecovery = attempt == 1;
                    if (attempt != 0) settings.KeepRingOnTop = expectRecovery;
                    ring.ShowMenu(settings, target.Handle, false);
                    Rectangle bounds = ring.Bounds;
                    Point center = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
                    Native.BringToTopmost(target.Handle);
                    Check(Native.TopLevelWindowAt(center) == target.Handle, "The foreground fullscreen window covers the open ring");
                    if (expectRecovery)
                        PumpUntil(delegate { return Native.TopLevelWindowAt(center) == ring.Handle; },
                            "Gaming visibility recovery raises the covered ring again");
                    else
                    {
                        Stopwatch covered = Stopwatch.StartNew();
                        bool checkedWhileCovered = false;
                        EventHandler watchTick = delegate { if (covered.ElapsedMilliseconds >= 350) checkedWhileCovered = true; };
                        timer.Tick += watchTick;
                        try { PumpUntil(delegate { return checkedWhileCovered; }, "The ring timer ticks after the recovery deadline"); }
                        finally { timer.Tick -= watchTick; }
                        Check(Native.TopLevelWindowAt(center) == target.Handle, "With recovery off the ring is not raised again");
                    }
                    Check(ring.Visible && !ring.ContainsFocus && Native.GetForegroundWindow() == target.Handle,
                        "Visibility recovery does not activate the ring");
                    ring.CloseMenu();
                }

                settings.KeepRingOnTop = true;
                ring.ShowMenu(settings, target.Handle, false);
                Rectangle ringBounds = ring.Bounds;
                Point hub = new Point(ringBounds.Left + ringBounds.Width / 2, ringBounds.Top + ringBounds.Height / 2);
                Rectangle bubble = ring.AccessibilityObject.GetChild(0).Bounds;
                Point action = new Point(bubble.Left + bubble.Width / 2, bubble.Top + bubble.Height / 2);
                Check(Native.SetWindowPos(cover.Handle, new IntPtr(-1), action.X - 15, action.Y - 15, 30, 30,
                    0x0040 | 0x0010), "Cover one action without activating another window");
                Check(Native.TopLevelWindowAt(hub) == ring.Handle && Native.TopLevelWindowAt(action) == cover.Handle,
                    "The action is covered even though the hub is visible");
                PumpUntil(delegate { return Native.TopLevelWindowAt(action) == ring.Handle; }, "Recover above a partially covered action");

                Exception failure = null;
                ring.OverlayFailed += delegate(Exception error) { failure = error; };
                blockRaise = true;
                PumpUntil(delegate { return failure != null; }, "Report that the ring cannot rise above a covering surface");
                Check(!ring.Visible && !ring.HasCapture, "An unrecoverable cover dismisses the ring and releases capture");
                blockRaise = false;

                failure = null;
                int raised = 0;
                ring.ShowMenu(settings, target.Handle, false);
                Native.BringToTopmost(target.Handle);
                EventHandler coverAgain = delegate
                {
                    if (ring.Visible && Native.TopLevelWindowAt(hub) == ring.Handle)
                    {
                        raised++;
                        Native.BringToTopmost(target.Handle);
                    }
                };
                timer.Tick += coverAgain;
                try { PumpUntil(delegate { return failure != null; }, "Repeated fullscreen occlusion stops the z-order contest"); }
                finally { timer.Tick -= coverAgain; }
                Check(raised > 0 && !ring.Visible && !ring.HasCapture, "A repeatedly covered ring releases input after initially recovering");

                ring.ShowMenu(settings, target.Handle, false);
                Pump(250);
                Check(ring.Visible && Native.GetForegroundWindow() == target.Handle, "The ring remains open while its target stays in front");
                SetForegroundWindow(cover.Handle);
                PumpUntil(delegate { return Native.GetForegroundWindow() == cover.Handle && !ring.Visible; },
                    "Switching to another app dismisses the ring without stealing focus");
                Check(!ring.HasCapture, "Changing the foreground releases capture");
                if (previousForeground != IntPtr.Zero && Native.IsWindow(previousForeground)) SetForegroundWindow(previousForeground);
            }
            Console.WriteLine("PASS: live ring keeps default z-order behavior or recovers above a borderless fullscreen window without activation");
        }

        private static void TestG305Setup(string directory)
        {
            RingSettings original = RingSettings.CreateDefault();
            original.Trigger = "F8";
            original.Button = "dpi";
            BatteryReading md301 = new BatteryReading(78, BatteryRead.Ok, DateTime.UtcNow, delegate { return DateTime.UtcNow; });
            BatteryReading g305 = new BatteryReading(61, BatteryRead.Ok, DateTime.UtcNow, delegate { return DateTime.UtcNow; });
            Check(BatteryReading.ForMouse(null, md301, g305) == md301 &&
                BatteryReading.ForMouse(RingSettings.G305X, md301, g305) == g305,
                "Each model uses only its own battery source");
            BatteryReading missing = new BatteryReading(MouseBattery.Unknown, BatteryRead.Missing, null, delegate { return DateTime.UtcNow; });
            Check(RingApplication.DetectMouse(RingSettings.MD301, missing, g305) == RingSettings.G305X &&
                RingApplication.DetectMouse(RingSettings.G305X, md301, g305) == RingSettings.MD301,
                "Automatic selection switches to the G305 and back when the MD301 reconnects");
            BatteryReading asleep = new BatteryReading(MouseBattery.Unknown, BatteryRead.Asleep, null, delegate { return DateTime.UtcNow; });
            Check(RingApplication.DetectMouse(RingSettings.G305X, missing, asleep) == RingSettings.G305X &&
                RingApplication.DetectMouse(RingSettings.G305X, asleep, g305) == RingSettings.MD301,
                "Automatic selection retains the last model when uncertain and recognizes an asleep MD301");
            Check(RingApplication.DetectMouse(RingSettings.MD301, missing, asleep) == RingSettings.MD301,
                "An unidentified Logitech receiver alone does not select G305");
            Check(LogitechBatteryReader.IsG305Name("G305 X SUPERLIGHT") &&
                !LogitechBatteryReader.IsG305Name("G305") && !LogitechBatteryReader.IsG305Name(null),
                "Only the identified G305 X SUPERLIGHT can supply a G305 battery");
            Check(LogitechBatteryReader.ReceiverProduct(@"\\?\hid#vid_046d&pid_c53f#") == 0xC53F &&
                LogitechBatteryReader.ReceiverProduct(@"\\?\hid#vid_046d&pid_c547#") == 0xC547 &&
                LogitechBatteryReader.ReceiverProduct(@"\\?\hid#vid_046d&pid_c548#") == 0,
                "Both known G305 receiver IDs are eligible without admitting unrelated products");
            int receiverPercent;
            bool identifiedReceiver;
            LogitechReceiverQuery receiverQuery = delegate(string path, out int value, out bool identified)
            {
                value = MouseBattery.Unknown;
                identified = path == "g305" || path == "second-g305";
                if (path == "denied") throw new Win32Exception(5);
                if (path == "unknown") return BatteryRead.Asleep;
                if (!identified) return BatteryRead.Missing;
                value = path == "g305" ? 61 : 75;
                return BatteryRead.Ok;
            };
            Check(LogitechBatteryReader.ReadReceivers(new[] { "other", "g305" }, receiverQuery, out receiverPercent, out identifiedReceiver) == BatteryRead.Ok &&
                identifiedReceiver && receiverPercent == 61, "An unrelated receiver does not hide the identified G305");
            Check(LogitechBatteryReader.ReadReceivers(new[] { "g305", "unknown" }, receiverQuery, out receiverPercent, out identifiedReceiver) == BatteryRead.Asleep &&
                !identifiedReceiver && receiverPercent == MouseBattery.Unknown, "An unresponsive receiver cannot cause a different G305 battery to be attributed");
            Throws<IOException>(delegate
            {
                LogitechBatteryReader.ReadReceivers(new[] { "g305", "second-g305" }, receiverQuery, out receiverPercent, out identifiedReceiver);
            }, "Two identified G305 mice are not conflated");
            Check(!identifiedReceiver && receiverPercent == MouseBattery.Unknown,
                "Ambiguous receivers expose neither an identity nor a percentage");
            Throws<Win32Exception>(delegate
            {
                LogitechBatteryReader.ReadReceivers(new[] { "g305", "denied" }, receiverQuery, out receiverPercent, out identifiedReceiver);
            }, "A failed receiver is not silently treated as a different mouse");
            foreach (bool fail in new[] { false, true })
            {
                using (MouseBattery identified = new MouseBattery(delegate(out int value, out bool named)
                {
                    return LogitechBatteryReader.ReadReceivers(new[] { "g305" }, delegate(string path, out int percent, out bool matches)
                    {
                        percent = MouseBattery.Unknown;
                        matches = true;
                        if (fail) throw new IOException("Battery query failed after identification.");
                        return BatteryRead.Unsupported;
                    }, out value, out named);
                }, false))
                {
                    identified.Poll();
                    Check(identified.Reading.State == (fail ? BatteryRead.Failed : BatteryRead.Unsupported) &&
                        identified.Percent == MouseBattery.Unknown &&
                        RingApplication.DetectMouse(RingSettings.MD301, missing, identified.Reading) == RingSettings.G305X,
                        "A uniquely identified G305 is selected even without a battery reading");
                }
            }
            bool exactNameKnown = false;
            using (MouseBattery monitor = new MouseBattery(delegate(out int value, out bool named)
            {
                value = MouseBattery.Unknown;
                named = exactNameKnown;
                return BatteryRead.Asleep;
            }, false))
            {
                int updates = 0;
                monitor.Changed += delegate { updates++; };
                monitor.Poll();
                PumpUntil(delegate { return updates == 1; }, "The first asleep reading is published");
                exactNameKnown = true;
                monitor.Poll();
                PumpUntil(delegate { return updates == 2; }, "A change in identity alone notifies Automatic detection");
                Check(monitor.Reading.State == BatteryRead.Asleep && monitor.Percent == MouseBattery.Unknown &&
                    RingApplication.DetectMouse(RingSettings.MD301, missing, monitor.Reading) == RingSettings.G305X,
                    "Automatic detection uses the confirmed identity even when the battery state has not changed");
            }
            byte[] request = LogitechBatteryReader.Request(8, 1, 0, 0);
            byte[] response = (byte[])request.Clone();
            response[4] = 61;
            response[5] = 4;
            response[6] = 0;
            byte[] capabilities = new byte[20];
            capabilities[5] = 2;
            Check(LogitechBatteryReader.Matches(response, request) &&
                LogitechBatteryReader.ParsePercent(capabilities, response) == 61,
                "G305 unified battery percentage is decoded when supported");
            response[1] = 2;
            Check(!LogitechBatteryReader.Matches(response, request), "Other receiver slots cannot satisfy the query");
            response[1] = 1;
            response[3] ^= 0x10;
            Check(!LogitechBatteryReader.Matches(response, request), "Unrelated HID++ functions cannot satisfy the query");
            response[3] = request[3];
            response[0] = 0x10;
            Check(!LogitechBatteryReader.Matches(response, request), "Different HID report IDs are ignored");
            byte[] receiverError = new byte[20] { 0x10, 1, 0x8F, request[2], request[3], 8, 0, 0, 0, 0,
                0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
            Check(LogitechBatteryReader.Matches(receiverError, request) &&
                LogitechBatteryReader.ClassifyReply(receiverError) == BatteryRead.Asleep,
                "A matching short receiver error for an unavailable device is not a battery failure");
            receiverError[4] ^= 1;
            Check(!LogitechBatteryReader.Matches(receiverError, request), "Receiver errors for another client are ignored");
            receiverError[4] = request[3];
            receiverError[0] = 0x11;
            receiverError[2] = 0xFF;
            Check(LogitechBatteryReader.Matches(receiverError, request) &&
                LogitechBatteryReader.ClassifyReply(receiverError) == BatteryRead.Asleep,
                "A matching long busy reply is not a battery failure");
            receiverError[5] = 4;
            Throws<IOException>(delegate { LogitechBatteryReader.ClassifyReply(receiverError); },
                "HID++ hardware errors remain visible");
            response[0] = 0x11;
            capabilities[5] = 0;
            Check(LogitechBatteryReader.ParsePercent(capabilities, response) == MouseBattery.Unknown,
                "A coarse-only battery cannot be presented as a percentage");
            capabilities[5] = 2;
            response[4] = 101;
            Check(LogitechBatteryReader.ParsePercent(capabilities, response) == MouseBattery.Unknown,
                "Invalid G305 percentages are rejected");
            response[4] = 61;
            response[6] = 5;
            Check(LogitechBatteryReader.ParsePercent(capabilities, response) == MouseBattery.Unknown,
                "G305 battery error states are rejected");
            BatteryRead sourceState = BatteryRead.Ok;
            using (MouseBattery monitor = new MouseBattery(delegate(out int value)
            {
                value = sourceState == BatteryRead.Ok ? 61 : MouseBattery.Unknown;
                return sourceState;
            }, false, retainStale: false, device: "G305 X SUPERLIGHT"))
            {
                monitor.Poll();
                sourceState = BatteryRead.Asleep;
                monitor.Poll();
                Check(monitor.Percent == MouseBattery.Unknown && monitor.Reading.State == BatteryRead.Asleep,
                    "A disconnected or sleeping G305 never retains a potentially different mouse's reading");
            }
            using (BackgroundSettingsPreview detection = new BackgroundSettingsPreview(original))
            {
                detection.SetBatteryReading(md301, g305);
                Check(detection.SelectDetectedMouse(RingSettings.G305X) && detection.RingEditor.MouseModel == RingSettings.G305X &&
                    detection.ReadSettings().MouseModel == null,
                    "An unmodified settings editor reflects the detected mouse");
                Check(detection.SelectDetectedMouse(RingSettings.MD301) && detection.ReadSettings().MouseModel == null &&
                    detection.SelectDetectedMouse(RingSettings.G305X),
                    "Automatic mouse changes remain automatic instead of being silently saved");
                ComboBox detectionModels = (ComboBox)detection.Controls.Find("MouseModel", true)[0];
                detectionModels.SelectedIndex = 0;
                Check(detection.SelectDetectedMouse(RingSettings.G305X) && detection.RingEditor.MouseModel != RingSettings.G305X,
                    "Automatic detection does not overwrite an explicit model selection");
                Check(detection.ReadSettings().MouseModel == RingSettings.MD301,
                    "An explicit MD301 selection remains distinguishable from legacy automatic detection");
                detectionModels.SelectedIndex = 2;
                Check(detection.ReadSettings().MouseModel == null && detection.RingEditor.MouseModel == RingSettings.G305X,
                    "An explicitly selected model can be changed back to automatic");
                TextBox detectedKey = (TextBox)detection.Controls.Find("DpiKey", true)[0];
                detectedKey.Text = "F12";
                string validationMessage = null;
                try { detection.ReadSettings(); }
                catch (SettingsException error) { validationMessage = error.Message; }
                Check(validationMessage != null && validationMessage.Contains("G HUB"),
                    "Automatic G305 selection uses G HUB in DPI validation errors");
            }
            RingSettings saved = null;
            int pauses = 0, resumes = 0, launches = 0;
            using (BackgroundSettingsPreview form = new BackgroundSettingsPreview(original,
                resume: delegate { resumes++; }, save: delegate(RingSettings next) { saved = next.Copy(); },
                pause: delegate { pauses++; }, openLink: delegate { launches++; }))
            {
                form.ShowInTaskbar = false;
                form.Show();
                Application.DoEvents();
                form.SetBatteryReading(md301, g305);
                ComboBox models = (ComboBox)form.Controls.Find("MouseModel", true)[0];
                Check(models.SelectedIndex == 2 && form.RingEditor.BatteryStatus.Percent == 78,
                    "Legacy settings select automatic detection and retain the MD301 battery until detection");
                models.SelectedIndex = 1;
                Application.DoEvents();
                Check(form.ReadSettings().MouseModel == RingSettings.G305X && original.MouseModel == null,
                    "Selecting the G305 changes only the unsaved draft");
                Check(!form.Controls.Find("MouseButtonGuide", true)[0].Visible &&
                    form.Controls.Find("MouseModelGuide", true)[0].Visible,
                    "The ASUS illustration is not presented as the Logitech mouse");
                PictureBox illustration = (PictureBox)form.Controls.Find("G305XIllustration", true)[0];
                Check(illustration.Visible && illustration.Image != null && illustration.SizeMode == PictureBoxSizeMode.Zoom &&
                    illustration.AccessibleName.Contains("G305") && illustration.AccessibleDescription.Contains("DPI button"),
                    "The G305 guide shows its illustration with an accessible description");
                Check(((Bitmap)illustration.Image).GetPixel(0, 0).A == 0,
                    "The G305 illustration has a transparent background");
                Check(form.RingEditor.BatteryStatus == g305 && form.RingEditor.MouseModel == RingSettings.G305X,
                    "Selecting the G305 displays its own battery and model label");
                Label instructions = (Label)form.Controls.Find("ButtonInstructions", true)[0];
                Check(instructions.Text.Contains("G HUB") && instructions.Text.Contains("F8") &&
                    instructions.Text.Contains("globally") && instructions.Text.Contains("replaces DPI"),
                    "G305 setup describes the mapping and its global side effects");
                Button setup = (Button)form.Controls.Find("OpenGearLink", true)[0];
                FlowLayoutPanel assignment = (FlowLayoutPanel)form.Controls.Find("ButtonAssignment", true)[0];
                float scale = form.CurrentAutoScaleDimensions.Width / 96f;
                form.Size = new Size((int)(1040 * scale), (int)(720 * scale));
                Application.DoEvents();
                assignment.ScrollControlIntoView(setup);
                Application.DoEvents();
                Check(assignment.ClientRectangle.Contains(setup.Bounds) && !assignment.HorizontalScroll.Visible,
                    "Compact G305 setup remains reachable without horizontal scrolling: panel=" +
                    assignment.ClientRectangle + ", setup=" + setup.Bounds + ", horizontal=" + assignment.HorizontalScroll.Visible);
                Check(models.Parent.ClientRectangle.Contains(models.Bounds),
                    "The mouse model selector remains visible at compact window size");
                Check(TextRenderer.MeasureText(models.Text, models.Font).Width + SystemInformation.VerticalScrollBarWidth <= models.ClientSize.Width,
                    "The selected G305 model name is not clipped");
                setup.PerformClick();
                Check(pauses == 1 && form.IsSetupPaused && launches == 0,
                    "G HUB setup pauses the saved trigger without opening an unrelated ASUS website");
                ((Button)form.AcceptButton).PerformClick();
                Check(saved != null && saved.MouseModel == RingSettings.G305X && saved.Button == "dpi" &&
                    saved.Trigger == "F8" && !form.IsSetupPaused,
                    "Saving retains the G305 DPI selection and resumes setup");
                models.SelectedIndex = 0;
                Check(form.RingEditor.BatteryStatus == md301 && !illustration.Visible,
                    "Switching back restores the MD301 battery reading and hides the G305 illustration");
                form.Hide();
            }
            Check(resumes == 0, "Saving setup does not separately resume an obsolete binding");
            SettingsStore store = new SettingsStore(Path.Combine(directory, "g305.json"));
            store.Save(saved);
            using (BackgroundSettingsPreview reopened = new BackgroundSettingsPreview(store.Load()))
            {
                reopened.ShowInTaskbar = false;
                reopened.Show();
                Application.DoEvents();
                Check(((ComboBox)reopened.Controls.Find("MouseModel", true)[0]).SelectedIndex == 1 &&
                    reopened.ReadSettings().Trigger == "F8" && reopened.ReadSettings().Button == "dpi",
                    "Reopening settings restores the G305 and its DPI trigger");
                reopened.Hide();
            }
            Console.WriteLine("PASS: G305 X setup, saved selection, pause workflow and battery isolation");
        }

        private static void TestApplicationSettings(string directory)
        {
            SettingsStore store = new SettingsStore(Path.Combine(directory, "application.json"));
            RingSettings original = RingSettings.CreateDefault();
            original.Trigger = "Ctrl+Alt+Shift+F24";
            store.Save(original);
            KeyboardShortcut oldTrigger = KeyboardShortcut.Parse(original.Trigger, true);
            KeyboardShortcut nextTrigger = KeyboardShortcut.Parse("Ctrl+Alt+Shift+F22", true);
            KeyboardShortcut failedTrigger = KeyboardShortcut.Parse("Ctrl+Alt+Shift+F21", true);
            string requestName = "MD301Plus.SettingsRequest.Test." + Guid.NewGuid().ToString("N");
            using (RingApplication application = new RingApplication(false, false, store, requestName))
            using (HotkeyWindow probe = new HotkeyWindow())
            {
                Application.DoEvents();
                Check(!application.IsSettingsOpen, "A normal tray start keeps Settings closed");
                ToolStripItem versionItem = application.TrayMenu.Items[0];
                Check(versionItem.Text == AppInfo.DisplayVersion && !versionItem.Enabled &&
                    application.TrayMenu.Items[1] is ToolStripSeparator, "The tray menu shows the app version first");
                Check(application.TrayToolTip == AppInfo.TrayText(TriggerBinding.Parse(original.Trigger).Description),
                    "The tray tooltip shows the version and the active trigger");
                if (Native.GetForegroundWindow() != IntPtr.Zero)
                {
                    application.ToggleRing();
                    Check(application.IsRingOpen, "The trigger opens the action ring");
                    application.ToggleRing();
                    Check(application.IsRingOpen, "A bounced trigger right after opening does not close the ring");
                    // This checks the trigger debounce, not automatic dismissal on a foreground change.
                    Thread.Sleep(RingApplication.RepeatTriggerMilliseconds + 50);
                    application.ToggleRing();
                    Check(!application.IsRingOpen, "A later trigger closes the ring");
                    Check(File.ReadAllText(AppLog.FilePath).Contains("Ignored a repeated trigger"), "A bounced trigger is recorded in the log");
                }
                Throws<Win32Exception>(delegate { probe.Register(oldTrigger); }, "Tray application owns its configured trigger");
                RingSettings scroll = original.Copy();
                scroll.HorizontalScroll = true;
                application.ApplySettings(scroll);
                const System.Reflection.BindingFlags privateInstance =
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                TriggerRegistration registration = (TriggerRegistration)typeof(RingApplication)
                    .GetField("registration", privateInstance).GetValue(application);
                MouseButtonListener stoppedMouse = (MouseButtonListener)typeof(TriggerRegistration)
                    .GetField("mouse", privateInstance).GetValue(registration);
                stoppedMouse.Dispose();
                Check(!registration.IsActive, "Stopping just the mouse listener leaves the combined registration unhealthy");
                application.ApplySettings(scroll);
                Check(registration.IsActive && store.Load().HorizontalScroll,
                    "Saving the same keyboard binding repairs the mouse listener without registering the hotkey again");
                FieldInfo mouseField = typeof(TriggerRegistration).GetField("mouse", privateInstance);
                MouseButtonListener stillRunning = (MouseButtonListener)mouseField.GetValue(registration);
                FieldInfo hookField = typeof(MouseButtonListener).GetField("hook", privateInstance);
                FieldInfo rearmingField = typeof(MouseButtonListener).GetField("rearming", privateInstance);
                IntPtr hook = (IntPtr)hookField.GetValue(stillRunning);
                application.ApplySettings(scroll);
                PumpUntil(delegate { return !(bool)rearmingField.GetValue(stillRunning) && (IntPtr)hookField.GetValue(stillRunning) != hook; },
                    "Saving also reinstalls the hook of a live mouse listener");
                IntPtr lifetime = Native.FindWindowEx(IntPtr.Zero, IntPtr.Zero, null, requestName + ".Lifetime");
                foreach (int resume in new[] { LifetimeWindow.AutomaticResume, LifetimeWindow.InteractiveResume })
                {
                    hook = (IntPtr)hookField.GetValue(stillRunning);
                    SendMessage(lifetime, LifetimeWindow.PowerMessage, new IntPtr(resume), IntPtr.Zero);
                    PumpUntil(delegate { return !(bool)rearmingField.GetValue(stillRunning) && (IntPtr)hookField.GetValue(stillRunning) != hook; },
                        "Windows wake reinstalls the hook for power notification " + resume);
                }
                hook = (IntPtr)hookField.GetValue(stillRunning);
                SendMessage(lifetime, LifetimeWindow.SessionMessage, new IntPtr(LifetimeWindow.SessionLock), IntPtr.Zero);
                Application.DoEvents();
                Check(!(bool)rearmingField.GetValue(stillRunning) && (IntPtr)hookField.GetValue(stillRunning) == hook,
                    "Locking Windows does not rearm the hook");
                foreach (int session in new[] { LifetimeWindow.SessionUnlock, LifetimeWindow.ConsoleConnect, LifetimeWindow.RemoteConnect })
                {
                    hook = (IntPtr)hookField.GetValue(stillRunning);
                    SendMessage(lifetime, LifetimeWindow.SessionMessage, new IntPtr(session), IntPtr.Zero);
                    PumpUntil(delegate { return !(bool)rearmingField.GetValue(stillRunning) && (IntPtr)hookField.GetValue(stillRunning) != hook; },
                        "Windows reinstalls the hook for session notification " + session);
                }
                RingForm overlay = (RingForm)typeof(RingApplication).GetField("ring", privateInstance).GetValue(application);
                application.TrayMenu.Items.Cast<ToolStripItem>().Single(item => item.Text == "Preview ring").PerformClick();
                Check(overlay.Visible, "The preview holds an active menu capture");
                hook = (IntPtr)hookField.GetValue(stillRunning);
                SendMessage(lifetime, LifetimeWindow.SessionMessage, new IntPtr(LifetimeWindow.SessionUnlock), IntPtr.Zero);
                Application.DoEvents();
                Check(!(bool)rearmingField.GetValue(stillRunning) && (IntPtr)hookField.GetValue(stillRunning) == hook,
                    "Session recovery does not displace an open menu's hook");
                overlay.CloseMenu();
                PumpUntil(delegate { return !(bool)rearmingField.GetValue(stillRunning) && (IntPtr)hookField.GetValue(stillRunning) != hook; },
                    "Closing the menu completes the deferred mouse rearm");
                application.TrayMenu.Items.Cast<ToolStripItem>().Single(item => item.Text == "Settings...").PerformClick();
                SettingsForm inputEditor = Application.OpenForms.OfType<SettingsForm>().Single();
                hook = (IntPtr)hookField.GetValue(stillRunning);
                bool captureKeptPriority = false;
                using (System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 20 })
                {
                    timer.Tick += delegate
                    {
                        ButtonCaptureForm detecting = Application.OpenForms.OfType<ButtonCaptureForm>().FirstOrDefault();
                        if (detecting == null) return;
                        timer.Stop();
                        SendMessage(lifetime, LifetimeWindow.SessionMessage, new IntPtr(LifetimeWindow.SessionUnlock), IntPtr.Zero);
                        captureKeptPriority = !(bool)rearmingField.GetValue(stillRunning) && (IntPtr)hookField.GetValue(stillRunning) == hook;
                        detecting.Close();
                    };
                    timer.Start();
                    inputEditor.CaptureButton();
                }
                Check(captureKeptPriority, "Session recovery leaves the button-detection dialog ahead of the persistent hook");
                PumpUntil(delegate { return !(bool)rearmingField.GetValue(stillRunning) && (IntPtr)hookField.GetValue(stillRunning) != hook; },
                    "Closing button detection completes the deferred mouse rearm");
                inputEditor.Close();
                Check(mouseField.GetValue(registration) == stillRunning && registration.IsActive,
                    "Rearming the native hook keeps the same listener and an active registration");
                Throws<Win32Exception>(delegate { probe.Register(oldTrigger); }, "Hotkey remains registered after mouse recovery");
                ((MouseButtonListener)typeof(TriggerRegistration).GetField("mouse", privateInstance)
                    .GetValue(registration)).Dispose();
                application.ApplySettings(original);
                Check(registration.IsActive && !store.Load().HorizontalScroll,
                    "Disabling scrolling with a stopped listener leaves the keyboard binding active");
                application.PauseTriggerForSetup();
                Check(application.ActiveBinding == null, "Pause the trigger while recording the DPI key in Gear Link");
                Check(application.TrayToolTip == AppInfo.TrayText("paused for button setup"), "The paused tray tooltip keeps the version");
                int pausedId = probe.Register(oldTrigger);
                probe.Unregister(pausedId);
                application.ResumeSavedTrigger();
                Throws<Win32Exception>(delegate { probe.Register(oldTrigger); }, "Resume the saved trigger after Gear Link setup");
                int conflictId = probe.Register(KeyboardShortcut.Parse("Ctrl+Alt+Shift+F23", true));
                RingSettings draft = original.Copy();
                draft.Trigger = "Ctrl+Alt+Shift+F23";
                string before = File.ReadAllText(store.FilePath);
                Throws<Win32Exception>(delegate { application.ApplySettings(draft); }, "Conflicting trigger is reported before saving");
                Check(File.ReadAllText(store.FilePath) == before, "Hotkey conflict preserves persisted settings");
                Throws<Win32Exception>(delegate { probe.Register(oldTrigger); }, "Hotkey conflict preserves the previous binding");
                probe.Unregister(conflictId);

                draft.Trigger = nextTrigger.Display;
                application.ApplySettings(draft);
                Check(store.Load().Trigger == nextTrigger.Display, "Live settings persist the new trigger");
                int oldId = probe.Register(oldTrigger);
                probe.Unregister(oldId);
                Throws<Win32Exception>(delegate { probe.Register(nextTrigger); }, "New live trigger is registered");

                draft.Trigger = failedTrigger.Display;
                before = File.ReadAllText(store.FilePath);
                using (FileStream locked = new FileStream(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
                    Throws<IOException>(delegate { application.ApplySettings(draft); }, "A failed disk save is reported");
                Check(File.ReadAllText(store.FilePath) == before, "Failed disk save preserves persisted settings");
                Throws<Win32Exception>(delegate { probe.Register(nextTrigger); }, "Failed disk save preserves the current binding");
                int releasedId = probe.Register(failedTrigger);
                probe.Unregister(releasedId);
                Check(Directory.GetFiles(directory, "*.tmp").Length == 0, "Failed atomic save cleans up its temporary file");

                draft.Trigger = "Mouse5";
                application.ApplySettings(draft);
                Check(store.Load().Trigger == "Mouse5" && application.ActiveBinding.MouseButton == MouseButtonTrigger.Forward,
                    "Saving switches from a keyboard trigger to a live native mouse binding");
                Check(application.TrayToolTip == AppInfo.TrayText(TriggerBinding.Parse("Mouse5").Description),
                    "The tray tooltip follows the saved trigger and keeps the version");
                int freedKeyboard = probe.Register(nextTrigger);
                probe.Unregister(freedKeyboard);
                draft.Trigger = failedTrigger.Display;
                before = File.ReadAllText(store.FilePath);
                using (FileStream locked = new FileStream(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
                    Throws<IOException>(delegate { application.ApplySettings(draft); }, "Cross-type assignment save failure is reported");
                Check(application.ActiveBinding.MouseButton == MouseButtonTrigger.Forward &&
                    File.ReadAllText(store.FilePath) == before, "Failed save preserves the active mouse binding and settings");
                int failedKeyboard = probe.Register(failedTrigger);
                probe.Unregister(failedKeyboard);

                draft.Trigger = "None";
                application.ApplySettings(draft);
                Check(store.Load().Trigger == "None" && !application.ActiveBinding.IsAssigned,
                    "Disabling assignment releases the mouse binding and persists the disabled state");
                 draft.HorizontalScroll = true;
                 application.ApplySettings(draft);
                 Check(store.Load().HorizontalScroll && !application.ActiveBinding.IsAssigned,
                    "Horizontal scrolling can be enabled without assigning a ring trigger");
                 draft.HorizontalScroll = false;
                 application.ApplySettings(draft);
                Check(SettingsRequestWindow.Send(requestName), "Starting the app again reaches the running instance");
                PumpUntil(delegate { return application.IsSettingsOpen; },
                    "Starting the app again opens Settings in the running instance");
                application.Dispose();
                Check(!SettingsRequestWindow.Send(requestName), "Shutdown removes the running-instance request window");
                application.Dispose();
            }
            using (HotkeyWindow afterDispose = new HotkeyWindow())
                afterDispose.Register(nextTrigger);
            RingSettings withSettingsShortcut = store.Load();
            withSettingsShortcut.Actions[0] = RingAction.OpenSettings();
            store.Save(withSettingsShortcut);
            using (RingApplication unassigned = new RingApplication(false, false, store, requestName))
            {
                Check(!unassigned.ActiveBinding.IsAssigned, "Starting without an assignment claims no button or hotkey");
                Check(!unassigned.IsSettingsOpen, "Settings stays closed until its ring shortcut is chosen");
                unassigned.ToggleRing();
                RingForm openRing = null;
                foreach (Form form in Application.OpenForms)
                    if (form is RingForm && form.Visible) openRing = (RingForm)form;
                Check(openRing != null, "The live ring contains the saved Settings shortcut");
                openRing.CompleteSelection(0);
                PumpUntil(delegate { return unassigned.IsSettingsOpen; }, "Choosing the MD301 Plus settings shortcut opens the existing app's editor");
            }
            Console.WriteLine("PASS: tray lifecycle, second-launch Settings handoff, keyboard/mouse/disabled transitions, binding rollback and idempotent shutdown");
        }

        private static void TestWindowsShutdown(string directory)
        {
            SettingsStore store = new SettingsStore(Path.Combine(directory, "shutdown.json"));
            RingSettings settings = RingSettings.CreateDefault();
            settings.Trigger = "Ctrl+Alt+Shift+F24";
            store.Save(settings);
            TestTriggerStartupRecovery(store);
            foreach (int endMessage in new[] { 0x0016, 0x0010 })
            {
                string name = "MD301Plus.Shutdown.Test." + Guid.NewGuid().ToString("N");
                using (RingApplication application = new RingApplication(false, false, store, name))
                {
                    int exits = 0;
                    application.ThreadExit += delegate { exits++; };
                    IntPtr window = Native.FindWindowEx(IntPtr.Zero, IntPtr.Zero, null, name + ".Lifetime");
                    Check(window != IntPtr.Zero, "Tray-only app has a top-level Windows shutdown receiver");
                    Check((GetWindowLong(window, -16) & 0x10000000) == 0, "The lifetime window stays invisible");
                    Check(SendMessage(window, 0x0011, IntPtr.Zero, new IntPtr(1)) == new IntPtr(1) && exits == 0,
                        "Consent to Restart Manager shutdown without exiting during its query");
                    SendMessage(window, 0x0016, IntPtr.Zero, new IntPtr(1));
                    Check(exits == 0, "A canceled shutdown leaves the app running");
                    SendMessage(window, endMessage, new IntPtr(1), new IntPtr(1));
                    Check(exits == 1, "Confirmed Windows shutdown requests exit the application context");
                    string runningIdentity;
                    Check(!SettingsRequestWindow.Send(name, 250, out runningIdentity) && !application.IsSettingsOpen,
                        "A closing instance rejects another launch until its mutex can be acquired");
                    SendMessage(window, endMessage, new IntPtr(1), new IntPtr(1));
                    Check(exits == 1, "Repeated shutdown notifications are idempotent");
                }
                Check(Native.FindWindowEx(IntPtr.Zero, IntPtr.Zero, null, name + ".Lifetime") == IntPtr.Zero,
                    "Disposing the app removes its shutdown receiver");
            }
            string closeName = "MD301Plus.Close.Test." + Guid.NewGuid().ToString("N");
            using (RingApplication application = new RingApplication(true, false, store, closeName))
            {
                application.PauseTriggerForSetup();
                int exits = 0;
                application.ThreadExit += delegate { exits++; };
                SettingsForm form = Application.OpenForms.OfType<SettingsForm>().Single();
                ToolStripItem exit = application.TrayMenu.Items.Cast<ToolStripItem>().Single(item => item.Text == "Exit");
                ToolStripItem preview = application.TrayMenu.Items.Cast<ToolStripItem>().Single(item => item.Text == "Preview ring");
                bool previewOpened = false;
                using (Form dialog = new Form())
                {
                    dialog.Shown += delegate
                    {
                        preview.PerformClick();
                        previewOpened = application.IsRingOpen;
                        exit.PerformClick();
                        dialog.Close();
                    };
                    dialog.ShowDialog(form);
                }
                Check(exits == 0 && application.IsSettingsOpen && form.IsSetupPaused,
                    "Tray Exit does not close Settings under a modal editor");
                Check(!previewOpened, "Tray Preview does not take input from a modal editor");
                FormClosingEventHandler cancel = delegate(object sender, FormClosingEventArgs e) { e.Cancel = true; };
                form.FormClosing += cancel;
                exit.PerformClick();
                Check(exits == 0 && application.IsSettingsOpen && form.IsSetupPaused && application.ActiveBinding == null,
                    "A canceled form close leaves Settings open and the ring paused");
                form.FormClosing -= cancel;
                exit.PerformClick();
                exit.PerformClick();
                Check(exits == 1 && !application.IsSettingsOpen && application.ActiveBinding == null,
                    "An accepted close exits once without resuming the paused ring");
            }
            int resumes = 0;
            using (BackgroundSettingsPreview form = new BackgroundSettingsPreview(settings, delegate { resumes++; }, true))
            {
                form.Show();
                form.LoadPreset("Media");
                IntPtr consent = SendMessage(form.Handle, 0x0011, IntPtr.Zero, new IntPtr(1));
                Check(consent == new IntPtr(1) && resumes == 0 && form.Visible,
                    "Dirty, paused Settings does not block the shutdown query or resume input hooks");
            }
            Console.WriteLine("PASS: tray-only Windows shutdown, canceled shutdown and cleanup");
        }

        private static void TestTriggerStartupRecovery(SettingsStore store)
        {
            string name = "MD301Plus.Retry.Test." + Guid.NewGuid().ToString("N");
            using (HotkeyWindow conflict = new HotkeyWindow())
            {
                conflict.Register(KeyboardShortcut.Parse(store.Load().Trigger, true));
                using (RingApplication application = new RingApplication(false, false, store, name))
                {
                    ToolStripItem resume = application.TrayMenu.Items.Cast<ToolStripItem>()
                        .Single(item => item.Text == "Resume saved ring");
                    SettingsForm form = Application.OpenForms.OfType<SettingsForm>().Single();
                    Check(application.ActiveBinding == null && application.IsSettingsOpen && resume.Enabled && !form.IsSetupPaused,
                        "A startup conflict opens Settings without entering button setup mode");
                    form.Close();
                    Check(!application.IsSettingsOpen && application.ActiveBinding == null && resume.Enabled,
                        "Settings can close while the startup conflict persists without dropping the retry option");
                    conflict.Dispose();
                    application.TrayMenu.Items.Cast<ToolStripItem>().Single(item => item.Text == "Settings...").PerformClick();
                    resume.PerformClick();
                    Check(application.ActiveBinding != null && !resume.Enabled,
                        "The saved trigger can be restored after the conflict clears");
                    form = Application.OpenForms.OfType<SettingsForm>().Single();
                    Check(form.Controls.Find("EditorStatus", true)[0].Text == "Saved ring resumed.",
                        "Resuming the trigger updates the open Settings status");
                    application.PauseTriggerForSetup();
                    using (HotkeyWindow setupConflict = new HotkeyWindow())
                    {
                        setupConflict.Register(KeyboardShortcut.Parse(store.Load().Trigger, true));
                        form.Close();
                        Check(!application.IsSettingsOpen && application.ActiveBinding == null && resume.Enabled,
                            "Settings also closes if a conflict appears during an explicit setup pause");
                    }
                }
            }
        }

        private static void TestShellLauncher(string directory)
        {
            Check(!ShellLauncher.IsPackaged, "Unit tests run without Store package identity");
            string script = Path.Combine(directory, "desktop launch.cmd");
            string marker = Path.Combine(directory, "desktop-launch.txt");
            File.WriteAllText(script, "@echo launched> \"%~dp0desktop-launch.txt\"\r\n");
            ShellLauncher.OpenThroughDesktop(script, 0);
            Stopwatch timeout = Stopwatch.StartNew();
            string text = null;
            while (text == null && timeout.ElapsedMilliseconds < 15000)
            {
                Thread.Sleep(50);
                try { if (File.Exists(marker)) text = File.ReadAllText(marker).Trim(); }
                catch (IOException) { }
            }
            Check(text == "launched", "Explorer opens a launch target for the Store version");
            Console.WriteLine("PASS: Explorer opens launch targets outside the app");
        }

        private static void Pump(int milliseconds)
        {
            Stopwatch elapsed = Stopwatch.StartNew();
            while (elapsed.ElapsedMilliseconds < milliseconds)
            {
                Application.DoEvents();
                Thread.Sleep(1);
            }
        }

        private static void PumpUntil(Func<bool> done, string message, int timeoutMs = 1500)
        {
            Stopwatch timeout = Stopwatch.StartNew();
            while (!done() && timeout.ElapsedMilliseconds < timeoutMs)
            {
                Application.DoEvents();
                Thread.Sleep(1);
            }
            Check(done(), message);
        }
    }
}
