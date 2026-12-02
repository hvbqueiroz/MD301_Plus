using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace MD301Plus
{
    internal static class AppLog
    {
        private const long MaxBytes = 512 * 1024;
        private static readonly object writeLock = new object();
        internal static readonly string DirectoryPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MD301Plus");
        // Tests redirect this so they never write to the user's log.
        internal static string FilePath = Path.Combine(DirectoryPath, "app.log");

        internal static string Error(string operation, Exception error)
        {
            return Write(DateTime.UtcNow.ToString("O") + " " + operation + Environment.NewLine + error + Environment.NewLine);
        }

        // Records events that otherwise leave no trace, such as a ring closed by another window or a canceled shortcut.
        internal static void Note(string message)
        {
            Write(DateTime.UtcNow.ToString("O") + " " + message + Environment.NewLine);
        }

        private static string Write(string entry)
        {
            lock (writeLock) return WriteLocked(entry);
        }

        private static string WriteLocked(string entry)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                FileInfo existing = new FileInfo(FilePath);
                if (existing.Exists && existing.Length > MaxBytes)
                {
                    File.Delete(FilePath + ".old");
                    File.Move(FilePath, FilePath + ".old");
                }
                File.AppendAllText(FilePath, entry);
                return "Details: " + FilePath;
            }
            catch (IOException logError)
            {
                Trace.TraceError(entry + "Log write failed: " + logError);
                return "Could not write the diagnostic log: " + logError.Message;
            }
            catch (UnauthorizedAccessException logError)
            {
                Trace.TraceError(entry + "Log write failed: " + logError);
                return "Could not write the diagnostic log: " + logError.Message;
            }
        }

        internal static void ShowError(IWin32Window owner, string operation, Exception error)
        {
            MessageBox.Show(owner, error.Message + Environment.NewLine + Environment.NewLine + Error(operation, error),
                "MD301 Plus - " + operation, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    internal sealed class RingApplication : ApplicationContext
    {
        private readonly SettingsStore store;
        private readonly RingForm ring;
        private readonly NotifyIcon tray;
        private readonly Icon icon;
        private readonly ContextMenuStrip trayMenu;
        private readonly ToolStripMenuItem resumeMenu;
        private readonly System.Windows.Forms.Timer executionTimer;
        private readonly SettingsRequestWindow settingsRequests;
        private readonly LifetimeWindow lifetime;
        private readonly MouseBattery battery;
        private readonly MouseBattery logitechBattery;
        private readonly ActionLauncher launcher;
        private readonly Stopwatch wait = new Stopwatch();
        private readonly Stopwatch sinceOpened = new Stopwatch();
        internal const int RepeatTriggerMilliseconds = 250;
        private RingSettings settings;
        private RingSettings batteryDisplaySettings;
        private string detectedMouse = RingSettings.MD301;
        private volatile SettingsForm editor;
        private TriggerRegistration registration;
        private RingAction pendingAction;
        private IntPtr pendingTarget;
        private bool disposed;
        private bool exiting, exitRequested;
        private bool pausedForSetup;
        private bool mouseRearmDeferred;
        internal TriggerBinding ActiveBinding { get { return registration == null ? null : registration.Binding; } }
        internal bool IsSettingsOpen { get { return editor != null && !editor.IsDisposed && editor.Visible; } }
        internal string TrayToolTip { get { return tray.Text; } }
        internal ContextMenuStrip TrayMenu { get { return trayMenu; } }

        internal RingApplication(bool openSettings, bool openPreview)
            : this(openSettings, openPreview, new SettingsStore(Path.Combine(AppLog.DirectoryPath, "settings.json")),
                SettingsRequestWindow.DefaultName)
        {
        }

        internal RingApplication(bool openSettings, bool openPreview, SettingsStore store, string settingsRequestName,
            RingSettings loadedSettings = null, bool firstRun = false)
        {
            this.store = store;
            settings = loadedSettings ?? store.Load(out firstRun);
            if (firstRun) store.Save(settings);
            launcher = new ActionLauncher(delegate(Exception error)
            {
                if (error != null) ReportActionError("Action failed", error);
            });
            Exception registrationError = null;
            try { registration = new TriggerRegistration(TriggerBinding.Parse(settings.Trigger), ToggleRing, settings.HorizontalScroll); }
            catch (ExternalException ex) { registrationError = ex; }
            catch (InvalidOperationException ex) { registrationError = ex; }
            icon = CreateIcon();
            ring = new RingForm { Icon = icon };
            ring.ActionChosen += ChooseAction;
            ring.OverlayFailed += delegate(Exception error) { ReportActionError("Cannot keep the action ring visible", error); };
            ring.CaptureClosed += FinishDeferredMouseRearm;
            battery = new MouseBattery();
            battery.Changed += ShowBattery;
            logitechBattery = new MouseBattery(LogitechBatteryReader.Read, true, retainStale: false, device: "G305 X SUPERLIGHT");
            logitechBattery.Changed += ShowBattery;
            executionTimer = new System.Windows.Forms.Timer { Interval = 20 };
            executionTimer.Tick += ExecutePending;
            trayMenu = new ContextMenuStrip();
            trayMenu.Items.Add(new ToolStripMenuItem(AppInfo.DisplayVersion) { Name = "AppVersion", Enabled = false });
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add("Settings...", null, delegate { ShowSettings(); });
            trayMenu.Items.Add("Preview ring", null, delegate { ShowPreview(settings); });
            resumeMenu = new ToolStripMenuItem("Resume saved ring") { Enabled = registrationError != null };
            resumeMenu.Click += delegate
            {
                try { ResumeSavedTrigger(); }
                catch (ExternalException ex) { ReportActionError("Cannot resume trigger", ex); }
                catch (InvalidOperationException ex) { ReportActionError("Cannot resume trigger", ex); }
            };
            trayMenu.Items.Add(resumeMenu);
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add("Exit", null, delegate { RequestExit(); });
            tray = new NotifyIcon
            {
                Icon = icon, Text = AppInfo.TrayText(registration == null ? "trigger unavailable" :
                    TriggerBinding.Parse(settings.Trigger).Description),
                ContextMenuStrip = trayMenu, Visible = true
            };
            tray.DoubleClick += delegate { ShowSettings(); };
            settingsRequests = new SettingsRequestWindow(settingsRequestName, ShowSettings, accepting: CanOpenSettings);
            lifetime = new LifetimeWindow(settingsRequestName + ".Lifetime", BeginExit, RestoreMouseAfterTransition, InvalidateMouseGestures);
            if (firstRun || openSettings || registrationError != null) ShowSettings();
            if (registrationError != null)
            {
                editor.ShowTriggerUnavailable(registrationError);
                ReportActionError("Trigger unavailable", registrationError);
            }
            if (openPreview) ShowPreview(settings);
        }

        internal bool IsRingOpen { get { return ring.Visible; } }

        private void RequestExit()
        {
            if (exiting || exitRequested) return;
            exiting = true;
            try
            {
                if (editor != null && editor.HasActiveDialog)
                {
                    Notify("Settings dialog open", "Close the dialog, then choose Exit again.", ToolTipIcon.Info);
                    return;
                }
                if (editor != null && !editor.IsDisposed && !editor.CloseForExit()) return;
                BeginExit();
            }
            finally { exiting = false; }
        }

        private void BeginExit()
        {
            if (exitRequested) return;
            exitRequested = true;
            ExitThread();
        }

        private bool CanOpenSettings()
        {
            return !disposed && !exitRequested && !exiting;
        }

        internal void ToggleRing()
        {
            if (SettingsInputBusy()) return;
            if (ring.Visible)
            {
                // A second trigger right after opening is a bounced or repeated press, not a request to close.
                if (sinceOpened.IsRunning && sinceOpened.ElapsedMilliseconds < RepeatTriggerMilliseconds)
                {
                    AppLog.Note("Ignored a repeated trigger " + sinceOpened.ElapsedMilliseconds + " ms after the action ring opened.");
                    return;
                }
                ring.CloseMenu();
                return;
            }
            CancelPending();
            IntPtr target = Native.GetForegroundWindow();
            if (target == IntPtr.Zero)
            {
                AppLog.Note("Trigger received while no application was active; the action ring stayed closed.");
                Notify("No active application", "Open a normal desktop application before opening the action ring.", ToolTipIcon.Warning);
                return;
            }
            bool editorFocused = editor != null && editor.ContainsFocus;
            if (editorFocused) editor.NotifyTriggerReceived();
            battery.Refresh();
            logitechBattery.Refresh();
            RingSettings active = EffectiveSettings();
            ShowBattery(active);
            try
            {
                ring.ShowMenu(active, target, editorFocused, null, editorFocused);
                sinceOpened.Restart();
            }
            catch (ExternalException ex) { ReportActionError("Cannot open the action ring", ex); }
            catch (InvalidOperationException ex) { ReportActionError("Cannot open the action ring", ex); }
        }

        private void ShowBattery()
        {
            detectedMouse = DetectMouse(detectedMouse, battery.Reading, logitechBattery.Reading);
            if (editor != null && !editor.IsDisposed)
                editor.SelectDetectedMouse(detectedMouse);
            ShowBattery(ring.Visible && batteryDisplaySettings != null ? batteryDisplaySettings : EffectiveSettings());
        }

        internal static string DetectMouse(string previous, BatteryReading md301, BatteryReading g305)
        {
            if (md301.State == BatteryRead.Ok || md301.State == BatteryRead.Asleep) return RingSettings.MD301;
            if (md301.State == BatteryRead.Missing && (g305.Identified || g305.IsCurrent)) return RingSettings.G305X;
            return previous;
        }

        private RingSettings EffectiveSettings()
        {
            if (settings.MouseModel != null) return settings;
            RingSettings active = settings.Copy();
            active.MouseModel = detectedMouse;
            return active;
        }

        private void ShowBattery(RingSettings active)
        {
            batteryDisplaySettings = active;
            ring.BatteryStatus = BatteryReading.ForMouse(active.MouseModel, battery.Reading, logitechBattery.Reading);
            if (editor != null && !editor.IsDisposed) editor.SetBatteryReading(battery.Reading, logitechBattery.Reading);
        }

        private void ShowPreview(RingSettings draft)
        {
            if (SettingsInputBusy()) return;
            CancelPending();
            battery.Refresh();
            logitechBattery.Refresh();
            if (draft.MouseModel == null)
            {
                draft = draft.Copy();
                draft.MouseModel = detectedMouse;
            }
            ShowBattery(draft);
            sinceOpened.Reset();
            try { ring.ShowMenu(draft, Native.GetForegroundWindow(), true,
                registration == null ? TriggerBinding.Parse(settings.Trigger) : registration.Binding); }
            catch (ExternalException ex) { ReportActionError("Cannot show preview", ex); }
            catch (InvalidOperationException ex) { ReportActionError("Cannot show preview", ex); }
        }

        private bool SettingsInputBusy()
        {
            return editor != null && !editor.IsDisposed && (editor.HasActiveDialog || editor.IsDragging);
        }

        private void ShowSettings()
        {
            if (!CanOpenSettings()) return;
            CancelPending();
            ring.CloseMenu();
            if (editor == null || editor.IsDisposed)
            {
                editor = new SettingsForm(settings, ApplySettings, ShowPreview, PauseTriggerForSetup, ResumeSavedTrigger, pausedForSetup);
                editor.ButtonCaptureClosed += FinishDeferredMouseRearm;
                editor.ResumeOnCloseFailed += delegate(Exception error) { ReportActionError("Cannot resume the saved ring", error); };
                editor.Icon = icon;
                editor.SetBatteryReading(battery.Reading, logitechBattery.Reading);
                editor.SelectDetectedMouse(detectedMouse);
                editor.FormClosed += delegate { editor = null; ring.CloseMenu(); ShowBattery(); };
                editor.Show();
                battery.Refresh();
                logitechBattery.Refresh();
            }
            else
            {
                if (editor.WindowState == FormWindowState.Minimized) editor.WindowState = FormWindowState.Normal;
                editor.Activate();
            }
        }

        internal void ShowRecoveryNotice(string preservedFile)
        {
            ShowSettings();
            editor.ShowRecoveryNotice(preservedFile);
        }

        internal void ApplySettings(RingSettings next)
        {
            next.Validate();
            TriggerBinding newTrigger = TriggerBinding.Parse(next.Trigger);
            bool changed = registration == null || !newTrigger.SameAs(registration.Binding);
            TriggerRegistration candidate = changed ? new TriggerRegistration(newTrigger, ToggleRing, next.HorizontalScroll) : registration;
            bool preparedMouse = !changed && (newTrigger.MouseButton != MouseButtonTrigger.None || next.HorizontalScroll) &&
                candidate.PrepareMouse();
            bool saved = false;
            try
            {
                store.Save(next);
                saved = true;
            }
            finally
            {
                if (!saved && changed) candidate.Dispose();
                if (!saved && preparedMouse && !candidate.HorizontalScroll) candidate.SetHorizontalScroll(false);
            }
            if (!changed) candidate.SetHorizontalScroll(next.HorizontalScroll);
            TriggerRegistration previous = registration;
            settings = next.Copy();
            ShowBattery();
            registration = candidate;
            pausedForSetup = false;
            resumeMenu.Enabled = false;
            if (editor != null) editor.SetSetupPaused(false);
            tray.Text = AppInfo.TrayText(newTrigger.Description);
            if (changed && previous != null) previous.Dispose();
            if (!changed && !preparedMouse) RearmSavedMouse();
        }

        internal void PauseTriggerForSetup()
        {
            CancelPending();
            ring.CloseMenu();
            if (registration != null) registration.Dispose();
            registration = null;
            pausedForSetup = true;
            resumeMenu.Enabled = true;
            if (editor != null) editor.SetSetupPaused(true);
            tray.Text = AppInfo.TrayText("paused for button setup");
        }

        internal void ResumeSavedTrigger()
        {
            if (registration != null)
            {
                if (!registration.UsesMouse) return;
                if (registration.HasRunningMouse)
                {
                    RearmSavedMouse();
                    return;
                }
                registration.PrepareMouse();
            }
            else registration = new TriggerRegistration(TriggerBinding.Parse(settings.Trigger), ToggleRing, settings.HorizontalScroll);
            pausedForSetup = false;
            resumeMenu.Enabled = false;
            if (editor != null) editor.NotifyTriggerResumed();
            tray.Text = AppInfo.TrayText(registration.Binding.Description);
        }

        private void RearmSavedMouse()
        {
            mouseRearmDeferred = false;
            if (disposed || exitRequested || registration == null || !registration.UsesMouse) return;
            if (HasPriorityMouseCapture()) { mouseRearmDeferred = true; return; }
            TriggerRegistration current = registration;
            Action<Exception, bool> completed = delegate(Exception error, bool deferred)
            {
                if (disposed || exitRequested || registration != current) return;
                if (deferred)
                {
                    if (HasPriorityMouseCapture()) mouseRearmDeferred = true;
                    else RearmSavedMouse();
                    return;
                }
                resumeMenu.Enabled = error != null;
                if (error != null) ReportActionError("Cannot refresh mouse input", error);
            };
            try
            {
                current.RearmMouse(completed, HasPriorityMouseCapture);
            }
            catch (ExternalException error) { completed(error, false); }
            catch (InvalidOperationException error) { completed(error, false); }
            catch (InvalidAsynchronousStateException error) { completed(error, false); }
        }

        private bool HasPriorityMouseCapture()
        {
            SettingsForm current = editor;
            return ring.HasCapture || (current != null && current.IsCapturingButton);
        }

        private void FinishDeferredMouseRearm()
        {
            if (mouseRearmDeferred) RearmSavedMouse();
        }

        private void InvalidateMouseGestures()
        {
            if (!disposed && !exitRequested && registration != null) registration.InvalidateMouseGestures();
        }

        private void RestoreMouseAfterTransition()
        {
            InvalidateMouseGestures();
            RearmSavedMouse();
        }

        private void ChooseAction(RingAction action, IntPtr target, bool preview)
        {
            if (preview)
            {
                Notify("Preview: " + action.Label, (action.Kind == "settings" ? "Open MD301 Plus settings" : action.Command) +
                    "\r\nNo action was executed.", ToolTipIcon.Info);
                return;
            }
            pendingAction = action;
            pendingTarget = target;
            wait.Restart();
            executionTimer.Start();
        }

        private void ExecutePending(object sender, EventArgs args)
        {
            if (pendingAction == null) { CancelPending(); return; }
            // Media keys are global, so they still work when another window took the foreground.
            IntPtr foreground = Native.GetForegroundWindow();
            if (pendingAction.Kind == "shortcut" && !KeyboardShortcut.Parse(pendingAction.Command, false).IsMediaKey &&
                (!Native.IsWindow(pendingTarget) || foreground != pendingTarget))
            {
                AppLog.Note("Canceled \"" + pendingAction.Label + "\": " + Native.Describe(foreground) + " replaced " +
                    Native.Describe(pendingTarget) + " in front.");
                CancelPending();
                Notify("Shortcut canceled", "The active application changed. Nothing was sent.", ToolTipIcon.Info);
                return;
            }
            List<string> held = Native.HeldInputs(TriggerBinding.Parse(settings.Trigger));
            if (held.Count > 0)
            {
                if (wait.ElapsedMilliseconds >= 2000)
                {
                    AppLog.Note("Canceled \"" + pendingAction.Label + "\": still held after 2 seconds: " + string.Join(", ", held.ToArray()) + ".");
                    CancelPending();
                    Notify("Shortcut canceled", "Release the mouse button and keyboard modifiers, then try again.", ToolTipIcon.Warning);
                }
                return;
            }
            RingAction action = pendingAction;
            CancelPending();
            try
            {
                if (action.Kind == "shortcut")
                {
                    ShortcutSender.Send(KeyboardShortcut.Parse(action.Command, false));
                }
                else if (action.Kind == "settings")
                {
                    ShowSettings();
                }
                else
                {
                    launcher.Open(action.Command);
                }
            }
            catch (Win32Exception ex) { ReportActionError("Action failed", ex); }
            catch (IOException ex) { ReportActionError("Action failed", ex); }
            catch (UnauthorizedAccessException ex) { ReportActionError("Action failed", ex); }
            catch (InvalidOperationException ex) { ReportActionError("Action failed", ex); }
            catch (SettingsException ex) { ReportActionError("Action failed", ex); }
        }

        private void CancelPending()
        {
            executionTimer.Stop();
            pendingAction = null;
            pendingTarget = IntPtr.Zero;
            wait.Reset();
        }

        private void ReportActionError(string operation, Exception error)
        {
            string diagnostic = AppLog.Error(operation, error);
            Notify(operation, error.Message + "\r\n" + diagnostic, ToolTipIcon.Error);
        }

        private void Notify(string title, string message, ToolTipIcon type)
        {
            tray.ShowBalloonTip(7000, title.Length > 60 ? title.Substring(0, 60) : title,
                message.Length > 250 ? message.Substring(0, 247) + "..." : message, type);
        }

        internal static Icon CreateIcon()
        {
            using (Stream stream = typeof(RingApplication).Assembly.GetManifestResourceStream("MD301Plus.AppIcon"))
            {
                if (stream == null) throw new IOException("The embedded application icon is missing.");
                using (Icon embedded = new Icon(stream, SystemInformation.SmallIconSize))
                    return (Icon)embedded.Clone();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !disposed)
            {
                disposed = true;
                launcher.Dispose();
                battery.Dispose();
                logitechBattery.Dispose();
                lifetime.Dispose();
                settingsRequests.Dispose();
                executionTimer.Dispose();
                if (editor != null) editor.Dispose();
                ring.Dispose();
                if (registration != null) registration.Dispose();
                tray.Visible = false;
                tray.Dispose();
                trayMenu.Dispose();
                icon.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length == 2 && args[0] == LaunchProcess.HelperArgument) return LaunchProcess.RunHelper(args[1]);
            InstallFailureHandlers();
            bool openSettings = false, openPreview = false, startup = false;
            foreach (string arg in args)
            {
                if (arg == "--settings") openSettings = true;
                else if (arg == "--preview") openPreview = true;
                else if (arg == "--startup") startup = true;
                else
                {
                    MessageBox.Show("Usage: MD301Plus.exe [--settings] [--preview] [--startup]", "MD301 Plus");
                    return 2;
                }
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool created;
            Mutex instance;
            try { instance = new Mutex(true, @"Local\MD301Plus", out created); }
            catch (UnauthorizedAccessException error)
            {
                AppLog.ShowError(null, "Cannot open the application lock", new InvalidOperationException(
                    "Another copy may be running as administrator. Exit it from the notification area and try again.", error));
                return 1;
            }
            using (Mutex mutex = instance)
            {
                if (!created)
                {
                    // A sign-in launch must not open Settings over an already running copy.
                    if (startup)
                    {
                        if (!TryAcquireMutex(mutex)) return 0;
                    }
                    else
                    {
                        string runningIdentity;
                        bool acquired;
                        bool requested = RequestSettingsOrAcquire(mutex, SettingsRequestWindow.DefaultName, out acquired, out runningIdentity);
                        if (!acquired)
                        {
                            if (!requested)
                                MessageBox.Show("The running copy did not respond. Open Settings from the notification area or try again.",
                                    "MD301 Plus");
                            else if (!string.Equals(runningIdentity, AppInfo.InstanceIdentity, StringComparison.OrdinalIgnoreCase))
                                MessageBox.Show("Settings opened in the already-running copy, not the copy you just launched.\r\n\r\nRunning:\r\n" +
                                    (runningIdentity ?? "Version and build unavailable (older running copy).") + "\r\n\r\nRequested:\r\n" +
                                    AppInfo.InstanceIdentity + "\r\n\r\nTo switch copies, exit MD301 Plus from its tray menu, then open the intended installation.",
                                    "MD301 Plus - another copy is running", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            return 0;
                        }
                    }
                }
                string failureOperation = "Cannot start";
                try
                {
                    SettingsStore store = new SettingsStore(Path.Combine(AppLog.DirectoryPath, "settings.json"));
                    bool recovered = false;
                    string preservedFile = null;
                    RingSettings loaded;
                    bool firstRun;
                    while (true)
                    {
                        try { loaded = store.Load(out firstRun); break; }
                        catch (SettingsException error)
                        {
                            using (SettingsRecoveryForm recovery = new SettingsRecoveryForm(store, error))
                            using (SettingsRequestWindow requests = new SettingsRequestWindow(SettingsRequestWindow.DefaultName, delegate
                            {
                                if (recovery.WindowState == FormWindowState.Minimized) recovery.WindowState = FormWindowState.Normal;
                                recovery.Activate();
                            }))
                            {
                                if (recovery.ShowDialog() != DialogResult.OK) return 1;
                                recovered = true;
                                preservedFile = recovery.PreservedFile;
                            }
                            openSettings = true;
                        }
                        catch (IOException error)
                        {
                            if (!RetrySettingsRead(error)) return 1;
                        }
                        catch (UnauthorizedAccessException error)
                        {
                            if (!RetrySettingsRead(error)) return 1;
                        }
                    }
                    using (RingApplication context = new RingApplication(openSettings, openPreview, store,
                        SettingsRequestWindow.DefaultName, loaded, firstRun))
                    {
                        if (recovered) context.ShowRecoveryNotice(preservedFile);
                        failureOperation = "Unexpected application failure";
                        Application.Run(context);
                    }
                    return 0;
                }
                catch (SettingsException ex) { AppLog.ShowError(null, failureOperation, ex); return 1; }
                catch (IOException ex) { AppLog.ShowError(null, failureOperation, ex); return 1; }
                catch (UnauthorizedAccessException ex) { AppLog.ShowError(null, failureOperation, ex); return 1; }
                catch (ExternalException ex) { AppLog.ShowError(null, failureOperation, ex); return 1; }
                finally { mutex.ReleaseMutex(); }
            }
        }

        internal static void InstallFailureHandlers()
        {
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs error)
            {
                Exception failure = error.ExceptionObject as Exception;
                if (failure != null) AppLog.Error("Unexpected application failure", failure);
            };
            // Don't continue on any WinForms message loop after an unhandled callback failure.
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, false);
        }

        private static bool RetrySettingsRead(Exception error)
        {
            string diagnostic = AppLog.Error("Cannot read settings at startup", error);
            return MessageBox.Show(error.Message + "\r\n\r\n" + diagnostic, "MD301 Plus - Cannot read settings",
                MessageBoxButtons.RetryCancel, MessageBoxIcon.Error) == DialogResult.Retry;
        }

        private static bool TryAcquireMutex(Mutex mutex)
        {
            try { return mutex.WaitOne(0); }
            catch (AbandonedMutexException) { return true; }
        }

        internal static bool RequestSettingsOrAcquire(Mutex mutex, string requestName, out bool acquired, out string runningIdentity)
        {
            runningIdentity = null;
            Stopwatch wait = Stopwatch.StartNew();
            // A second launch may overlap either startup or shutdown.
            while (!(acquired = TryAcquireMutex(mutex)) && wait.ElapsedMilliseconds < 2000)
            {
                if (SettingsRequestWindow.Send(requestName, 250, out runningIdentity)) return true;
                Thread.Sleep(100);
            }
            return false;
        }
    }
}
