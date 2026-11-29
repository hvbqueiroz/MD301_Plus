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
using System.Threading;
using System.Windows.Forms;

namespace MD301Plus.Tests
{
    internal sealed class BackgroundRecoveryPreview : SettingsRecoveryForm
    {
        internal BackgroundRecoveryPreview(SettingsStore store, SettingsException failure) : base(store, failure) { }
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
        private static void TestStability(string directory)
        {
            TestConcurrentLogging();
            TestSettingsRecovery(directory);
            TestPaletteEnter();
            TestUiFailureMode(directory);
            TestHookThread();
            TestMouseRearmDeadline();
            TestMouseRearm();
            TestMenuThreadDispatch();
            TestMenuKeyboardOwnership();
            TestLaunchWorker(directory);
            TestLaunchProcess(directory);
            TestInstanceIdentity();
            TestGearLinkLaunchState();
            TestStartupSettingsLaunch();
            TestStoreLaunchPolicy();
            TestPartialInputDelivery();
            TestBatteryFreshness();
            TestBatteryFailuresAndRollover();
        }

        private static void TestConcurrentLogging()
        {
            const int workers = 8, entries = 32;
            string oversized = new string('x', 600 * 1024);
            File.WriteAllText(AppLog.FilePath, oversized);
            using (ManualResetEvent start = new ManualResetEvent(false))
            {
                Thread[] threads = new Thread[workers];
                for (int i = 0; i < threads.Length; i++)
                {
                    int writer = i;
                    threads[i] = new Thread(delegate()
                    {
                        start.WaitOne();
                        for (int entry = 0; entry < entries; entry++)
                            AppLog.Note("parallel-log-" + writer + "-" + entry);
                    });
                    threads[i].Start();
                }
                start.Set();
                foreach (Thread thread in threads)
                    Check(thread.Join(10000), "Concurrent diagnostic writers finish");
            }
            string[] lines = File.ReadAllLines(AppLog.FilePath);
            Check(lines.Length == workers * entries, "Concurrent diagnostic writes lose no entries");
            Check(File.ReadAllText(AppLog.FilePath + ".old") == oversized, "Concurrent writers rotate the old log exactly once");
            for (int writer = 0; writer < workers; writer++)
                for (int entry = 0; entry < entries; entry++)
                    Check(Array.Exists(lines, delegate(string line) { return line.EndsWith("parallel-log-" + writer + "-" + entry); }),
                        "Keep diagnostic entry " + writer + "-" + entry);
            File.Delete(AppLog.FilePath);
            File.Delete(AppLog.FilePath + ".old");
            Console.WriteLine("PASS: serialized concurrent diagnostic writes");
        }

        private static void TestSettingsRecovery(string directory)
        {
            SettingsStore store = new SettingsStore(Path.Combine(directory, "recovery.json"));
            Throws<FileNotFoundException>(delegate { store.LoadBackup(); }, "A missing backup must not look like a default configuration");
            RingSettings previous = RingSettings.CreateDefault();
            previous.Trigger = "F8";
            previous.Button = "dpi";
            previous.Actions[0].Label = "Previous copy";
            store.Save(previous);
            RingSettings next = previous.Copy();
            next.Actions[0].Label = "Latest copy";
            store.Save(next);
            Check(store.LoadBackup().Actions[0].Label == "Previous copy", "Saving keeps the previous validated settings");
            string backupBytes = File.ReadAllText(store.BackupPath);
            string currentBytes = File.ReadAllText(store.FilePath);
            foreach (System.Text.Encoding encoding in new[] {
                new System.Text.UTF8Encoding(true), System.Text.Encoding.Unicode, System.Text.Encoding.BigEndianUnicode,
                System.Text.Encoding.UTF32, new System.Text.UnicodeEncoding(false, false),
                new System.Text.UnicodeEncoding(true, false)
            })
            {
                File.WriteAllText(store.FilePath, currentBytes.Replace("Latest copy", "Caf\u00e9"), encoding);
                File.WriteAllText(store.BackupPath, backupBytes.Replace("Previous copy", "Pr\u00e9vious"), encoding);
                Check(store.Load().Actions[0].Label == "Caf\u00e9" && store.LoadBackup().Actions[0].Label == "Pr\u00e9vious",
                    "Settings and backup accept non-ASCII " + encoding.WebName +
                    (encoding.GetPreamble().Length == 0 ? " without a BOM" : " with a BOM"));
            }
            File.WriteAllText(store.FilePath, currentBytes);
            File.WriteAllText(store.BackupPath, backupBytes);
            using (FileStream held = new FileStream(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Thread releaseFile = new Thread(delegate() { Thread.Sleep(70); held.Dispose(); });
                releaseFile.IsBackground = true;
                releaseFile.Start();
                try { Check(store.Load().Actions[0].Label == "Latest copy", "Load retries a temporary sharing violation"); }
                finally { Check(releaseFile.Join(1500), "The temporary settings lock is released"); }
            }
            using (FileStream held = new FileStream(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                held.Lock(0, 64);
                Thread releaseRange = new Thread(delegate() { Thread.Sleep(70); held.Unlock(0, 64); });
                releaseRange.IsBackground = true;
                releaseRange.Start();
                try { Check(store.Load().Actions[0].Label == "Latest copy", "Load retries a temporary lock on bytes within the file"); }
                finally { Check(releaseRange.Join(1500), "The temporary byte-range lock is released"); }
            }
            using (FileStream locked = new FileStream(store.BackupPath, FileMode.Open, FileAccess.Read, FileShare.None))
                Throws<IOException>(delegate { store.Save(previous); }, "A locked backup reports the failed save");
            Check(File.ReadAllText(store.FilePath) == currentBytes && File.ReadAllText(store.BackupPath) == backupBytes,
                "A failed backup replacement preserves both the current settings and backup");

            File.WriteAllText(store.FilePath, "{damaged settings");
            using (BackgroundRecoveryPreview recovery = new BackgroundRecoveryPreview(store, new SettingsException("The saved settings are unreadable.")))
            {
                IntPtr foreground = Native.GetForegroundWindow();
                recovery.ShowInTaskbar = false;
                recovery.Show();
                Application.DoEvents();
                Check(recovery.Controls.Find("RestoreSettingsBackup", true)[0].Enabled, "Recovery offers a valid backup");
                Check(recovery.AcceptButton == recovery.CancelButton, "Enter does not select a destructive recovery action by default");
                Check(Native.GetForegroundWindow() == foreground, "Recovery rendering does not interrupt the active application");
                using (Bitmap image = new Bitmap(recovery.ClientSize.Width, recovery.ClientSize.Height))
                {
                    recovery.Controls[0].DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
                    image.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings-recovery-preview.png"), ImageFormat.Png);
                }
                recovery.Hide();
            }
            Check(File.ReadAllText(store.FilePath) == "{damaged settings", "Opening or canceling recovery never changes the original file");
            using (FileStream locked = new FileStream(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
                Throws<IOException>(delegate { store.Recover(previous); }, "A locked original prevents recovery from overwriting it");
            Check(File.ReadAllText(store.FilePath) == "{damaged settings", "Failed recovery leaves the original intact");
            string preserved = store.Recover(store.LoadBackup());
            Check(preserved != null && File.ReadAllText(preserved) == "{damaged settings", "Recovery preserves the exact damaged bytes");
            RingSettings restored = store.Load();
            Check(restored.Trigger == "None" && restored.Button == null && restored.Actions[0].Label == "Previous copy",
                "Recovery restores actions but claims no mouse button or keyboard trigger");
            Check(previous.Trigger == "F8" && previous.Button == "dpi", "Recovery never mutates its input configuration");
            Check(File.ReadAllText(store.BackupPath) == backupBytes, "Recovery does not replace the good backup with damaged settings");
            Check(Directory.GetFiles(directory, "*.tmp").Length == 0, "Settings failures clean up temporary files");

            File.WriteAllText(store.BackupPath, "{damaged backup");
            using (SettingsRecoveryForm recovery = new SettingsRecoveryForm(store, new SettingsException("Bad backup probe")))
                Check(!recovery.Controls.Find("RestoreSettingsBackup", true)[0].Enabled, "An invalid backup cannot be restored");
            RingSettings invalid = restored.Copy();
            invalid.Actions.RemoveAt(0);
            currentBytes = File.ReadAllText(store.FilePath);
            Throws<SettingsException>(delegate { store.Recover(invalid); }, "Recovery validates actions before changing any file");
            Check(File.ReadAllText(store.FilePath) == currentBytes, "Invalid recovery input leaves the current settings untouched");
            byte[] invalidEncoding = new byte[4];
            File.WriteAllBytes(store.FilePath, invalidEncoding);
            File.WriteAllBytes(store.BackupPath, invalidEncoding);
            Throws<SettingsException>(delegate { store.Load(); }, "An invalidly encoded primary file goes through recovery");
            Throws<SettingsException>(delegate { store.LoadBackup(); }, "An invalidly encoded backup is rejected by recovery");
            using (SettingsRecoveryForm recovery = new SettingsRecoveryForm(store, new SettingsException("Invalid encoding probe")))
                Check(!recovery.Controls.Find("RestoreSettingsBackup", true)[0].Enabled &&
                    File.ReadAllBytes(store.FilePath).SequenceEqual(invalidEncoding),
                    "Recovery stays available and leaves the original bytes intact");
            Console.WriteLine("PASS: settings backup, explicit recovery, original preservation and disabled recovered triggers");
        }

        private static void TestPaletteEnter()
        {
            int saves = 0;
            using (BackgroundSettingsPreview form = new BackgroundSettingsPreview(RingSettings.CreateDefault(), null, false,
                delegate { saves++; }))
            {
                IntPtr foreground = Native.GetForegroundWindow();
                form.ShowInTaskbar = false;
                form.Show();
                Application.DoEvents();
                form.SelectCategory("Media");
                ActionPalette palette = (ActionPalette)form.Controls.Find("ActionPalette", true)[0];
                palette.SelectedIndex = 0;
                Message key = Message.Create(palette.Handle, 0x0100, new IntPtr((int)Keys.Enter), new IntPtr(0x001C0001));
                Check(palette.PreProcessMessage(ref key), "The shortcut palette consumes Enter before the default form button");
                Check(saves == 0 && form.RingEditor.ActionAt(0).Command == "MediaPlayPause",
                    "Enter assigns the highlighted action and never saves the draft");
                Check(Native.GetForegroundWindow() == foreground, "Keyboard regression coverage does not change the active application");
                form.Hide();
            }
            Console.WriteLine("PASS: palette Enter assigns without saving");
        }

        private static void TestHookThread()
        {
            int owner = Thread.CurrentThread.ManagedThreadId;
            int installed = 0, released = 0, callbackThread = 0, callbacks = 0;
            IntPtr hook = IntPtr.Zero;
            UIntPtr marker = new UIntPtr(0x4D443301);
            Native.HookCallback callback = delegate(int code, IntPtr message, IntPtr data)
            {
                if (code >= 0)
                {
                    Native.MouseHookData input = (Native.MouseHookData)Marshal.PtrToStructure(data, typeof(Native.MouseHookData));
                    if (input.ExtraInfo == marker)
                    {
                        callbackThread = Thread.CurrentThread.ManagedThreadId;
                        Interlocked.Increment(ref callbacks);
                    }
                }
                return Native.CallNextHookEx(hook, code, message, data);
            };
            using (HookThread worker = new HookThread(delegate
            {
                installed = Thread.CurrentThread.ManagedThreadId;
                hook = Native.SetWindowsHookEx(14, callback, Native.GetModuleHandle(null), 0);
                if (hook == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            }, delegate
            {
                released = Thread.CurrentThread.ManagedThreadId;
                if (hook != IntPtr.Zero && !Native.UnhookWindowsHookEx(hook))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
            }))
            {
                Check(installed != owner && worker.IsRunning, "Native hooks run on a separate message-loop thread");
                uint accepted = 0;
                Point pointer = Cursor.Position;
                int direction = pointer.X > Screen.FromPoint(pointer).Bounds.Left ? -1 : 1;
                Thread input = new Thread(delegate()
                {
                    Thread.Sleep(50);
                    Native.Input[] moves = { new Native.Input() };
                    moves[0].Data.Mouse.X = direction;
                    moves[0].Data.Mouse.Flags = 0x0001 | 0x2000;
                    moves[0].Data.Mouse.ExtraInfo = marker;
                    accepted = Native.SendInput(1, moves, Marshal.SizeOf(typeof(Native.Input)));
                    Thread.Sleep(200);
                    moves[0].Data.Mouse.X = -direction;
                    accepted += Native.SendInput(1, moves, Marshal.SizeOf(typeof(Native.Input)));
                });
                input.Start();
                // Paired one-pixel moves generate real packets without clicking or scrolling.
                Thread.Sleep(1400);
                bool finished = input.Join(1000);
                Check(finished && accepted == 2 && callbacks >= 2,
                    "Native input is processed while the UI is blocked for longer than the Windows hook timeout" +
                    " (sender finished=" + finished + ", accepted=" + accepted + ", callbacks=" + callbacks + ")");
                Check(callbackThread == installed, "Hook callbacks stay on their installing thread");
                worker.Dispose();
                WaitWithoutPumping(delegate { return worker.IsStopped; }, "The input thread releases its hooks asynchronously");
                Check(!worker.IsRunning && released == installed, "Disposal releases hooks on their own thread");
            }
            GC.KeepAlive(callback);
            bool cleaned = false;
            Throws<Win32Exception>(delegate
            {
                new HookThread(delegate { throw new Win32Exception(5, "Hook installation probe"); }, delegate { cleaned = true; });
            }, "Input-thread startup errors reach the UI caller");
            Check(cleaned, "A failed hook installation still releases partially installed resources");
            bool reentered = false;
            // Disposing this context would destroy WinForms' shared UI marshalling control.
            WindowsFormsSynchronizationContext ui = new WindowsFormsSynchronizationContext();
            ui.Post(delegate { reentered = true; }, null);
            using (HookThread worker = new HookThread(delegate { Thread.Sleep(50); }, delegate { Thread.Sleep(50); }))
            {
                Check(!reentered, "Starting an input thread does not pump queued UI actions");
                worker.Dispose();
                Check(!reentered, "Stopping an input thread cannot reenter ring creation or disposal");
                WaitWithoutPumping(delegate { return worker.IsStopped; }, "The input thread finishes without pumping UI messages");
            }
            PumpUntil(delegate { return reentered; }, "Queued UI work resumes after input-thread cleanup");
            using (ManualResetEvent entered = new ManualResetEvent(false))
            using (ManualResetEvent finishInstall = new ManualResetEvent(false))
            using (ManualResetEvent cleanedUp = new ManualResetEvent(false))
            {
                Stopwatch clock = Stopwatch.StartNew();
                try
                {
                    Throws<Win32Exception>(delegate
                    {
                        new HookThread(delegate
                        {
                            entered.Set();
                            finishInstall.WaitOne();
                        }, delegate { cleanedUp.Set(); }, 200);
                    }, "Input startup has a bounded deadline");
                    Check(clock.ElapsedMilliseconds < 1500 && entered.WaitOne(500),
                        "A stuck installation cannot wait indefinitely on the UI");
                    bool duplicate = false;
                    Throws<Win32Exception>(delegate
                    {
                        new HookThread(delegate { duplicate = true; }, delegate { }, 50);
                    }, "A stalled listener cannot accumulate replacement threads");
                    Check(!duplicate, "Replacement hooks are not installed while partial cleanup is outstanding");
                }
                finally { finishInstall.Set(); }
                Check(cleanedUp.WaitOne(1500), "A late installation releases its resources rather than starting a message loop");
            }
            using (ManualResetEvent releasing = new ManualResetEvent(false))
            using (ManualResetEvent finishRelease = new ManualResetEvent(false))
            using (HookThread worker = new HookThread(delegate { }, delegate
            {
                releasing.Set();
                finishRelease.WaitOne();
            }))
            {
                try
                {
                    Stopwatch clock = Stopwatch.StartNew();
                    worker.Dispose();
                    Check(clock.ElapsedMilliseconds < 500 && releasing.WaitOne(1500),
                        "Slow native cleanup does not block Dispose on the UI");
                    Check(!worker.IsRunning && !worker.IsStopped, "A closing listener is immediately inactive but still owns its cleanup");
                    int cleanupCallbacks = 0;
                    bool stopped = true;
                    worker.WhenStopped(delegate(bool finished) { stopped = finished; cleanupCallbacks++; });
                    PumpUntil(delegate { return cleanupCallbacks == 1; }, "Cleanup completion has its own bounded deadline", 3000);
                    Check(!stopped && !worker.IsStopped, "Timed-out cleanup cannot report a ready-to-deliver action");
                }
                finally { finishRelease.Set(); }
                WaitWithoutPumping(delegate { return worker.IsStopped; }, "Slow cleanup eventually finishes");
            }
            Console.WriteLine("PASS: input-thread isolation through a UI stall, native callbacks and startup/shutdown cleanup");
        }

        private static void TestMouseRearmDeadline()
        {
            int calls = 0, timeouts = 0;
            Exception failure = null;
            bool complete = false, deferred = false;
            using (ManualResetEvent stalled = new ManualResetEvent(false))
            using (ManualResetEventSlim release = new ManualResetEventSlim())
            using (HookThread worker = new HookThread(delegate { }, delegate { }))
            using (MouseButtonListener listener = new MouseButtonListener(MouseButtonTrigger.Back, delegate { }))
            {
                // Exercise listener bookkeeping without stalling a registered global hook.
                typeof(MouseButtonListener).GetField("worker", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(listener, worker);
                Func<bool> priorityCapture = delegate { Interlocked.Increment(ref calls); return true; };
                Action<Exception, bool> completed = delegate(Exception error, bool waitingForCapture)
                {
                    if (error is TimeoutException) { timeouts++; return; }
                    failure = error;
                    deferred = waitingForCapture;
                    complete = true;
                };
                worker.RunAsync(delegate
                {
                    Stopwatch stall = Stopwatch.StartNew();
                    stalled.Set();
                    while (!release.IsSet && stall.ElapsedMilliseconds < 8000) Thread.Sleep(10);
                }, delegate { });
                try
                {
                    Check(stalled.WaitOne(1500), "The hook worker is not ready to process recovery");
                    Stopwatch clock = Stopwatch.StartNew();
                    listener.Rearm(completed, priorityCapture);
                    Check(!complete && clock.ElapsedMilliseconds < 1000, "Mouse rearm does not wait on a stalled hook worker");
                    PumpUntil(delegate { return timeouts == 1; }, "A stalled hook worker reports a bounded recovery timeout",
                        HookThread.StartupTimeoutMs + 2000);
                    Exception retry = null;
                    listener.Rearm(delegate(Exception error, bool waitingForCapture) { retry = error; }, priorityCapture);
                    Check(Thread.VolatileRead(ref calls) == 0 && !complete && retry is TimeoutException,
                        "A retry reports the pending timeout immediately without starting more work");
                }
                finally { release.Set(); }
                PumpUntil(delegate { return complete; }, "Recovery reports completion after the blocked worker resumes");
                Check(failure == null && deferred && timeouts == 1 && Thread.VolatileRead(ref calls) == 1,
                    "The timed-out operation completes exactly once");
                complete = false;
                listener.Rearm(completed, priorityCapture);
                bool staleTimeout = false;
                listener.Rearm(delegate { staleTimeout = true; }, priorityCapture);
                Check(!staleTimeout, "A retry during the next recovery does not report the previous timeout");
                PumpUntil(delegate { return complete; }, "Late completion clears the timeout and allows a new recovery request");
                Check(failure == null && timeouts == 1 && Thread.VolatileRead(ref calls) == 2,
                    "The next recovery is queued normally without a stale timeout");
            }
        }

        private static void TestMouseRearm()
        {
            const int down = 0x020B, up = 0x020C;
            const uint back = 1u << 16, forward = 2u << 16;
            int triggers = 0, taps = 0, duplicate = 0;
            Exception failure = null;
            bool complete = false;
            using (MouseButtonListener listener = new MouseButtonListener(MouseButtonTrigger.Back, delegate { triggers++; },
                send: delegate(uint count, Native.Input[] input, int size)
                {
                    if (count == 2 && input[0].Data.Mouse.MouseData == 2) Interlocked.Increment(ref taps);
                    return count;
                }, targetAt: delegate { return new MouseButtonListener.MouseInputTarget(IntPtr.Zero, IntPtr.Zero); }))
            {
                listener.Start();
                listener.HorizontalScroll = true;
                HookThread worker = (HookThread)typeof(MouseButtonListener).GetField("worker",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(listener);
                Check(listener.ProcessMouseEvent(down, back) && listener.ProcessMouseEvent(down, forward),
                    "The listener owns the trigger press and deferred navigation tap before rearm");
                listener.Rearm(delegate(Exception error, bool deferred) { failure = error; complete = true; });
                listener.Rearm(delegate { duplicate++; });
                PumpUntil(delegate { return complete; }, "The mouse hook rearm reports completion on the UI thread");
                Check(failure == null && listener.IsRunning, "The existing listener has a working replacement hook");
                Check(listener.ProcessMouseEvent(up, back) && listener.ProcessMouseEvent(up, forward),
                    "Rearming preserves ownership of both releases");
                PumpUntil(delegate { return triggers == 1 && Thread.VolatileRead(ref taps) == 1; },
                    "The held trigger and deferred navigation tap are both delivered once after rearm");
                Check(listener.ProcessMouseEvent(down, forward), "A side-button hold starts before the session changes");
                listener.InvalidateGestures();
                Check(!listener.ProcessMouseEvent(0x020A, 120u << 16),
                    "A missed side-button release on the lock screen cannot redirect later wheel input");
                Check(listener.ProcessMouseEvent(up, forward), "A release for a discarded press cannot navigate");
                Check(listener.ProcessMouseEvent(down, forward), "Capture a new hold before simulating silent hook removal");
                IntPtr handle = (IntPtr)typeof(MouseButtonListener).GetField("hook",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(listener);
                bool removed = false;
                worker.RunAsync(delegate
                {
                    if (!Native.UnhookWindowsHookEx(handle)) throw new Win32Exception(Marshal.GetLastWin32Error());
                }, delegate(Exception error) { failure = error; removed = true; });
                PumpUntil(delegate { return removed; }, "Simulate Windows silently removing the hook");
                Check(failure == null, "The old hook was removed without disposing the listener");
                complete = false;
                listener.Rearm(delegate(Exception error, bool deferred) { failure = error; complete = true; });
                PumpUntil(delegate { return complete; }, "Rearm after silent hook removal");
                Check(failure == null && !listener.ProcessMouseEvent(0x020A, 120u << 16),
                    "Replacing a missing hook discards the old side-button hold");
                Check(listener.ProcessMouseEvent(down, forward) && listener.ProcessMouseEvent(up, forward),
                    "A fresh press replaces a discarded gesture whose release was missed");
                PumpUntil(delegate { return Thread.VolatileRead(ref taps) == 2; }, "Only the fresh tap replays after recovery");
                Check(duplicate == 0, "Concurrent rearm requests coalesce");
            }
        }

        private static void TestMenuThreadDispatch()
        {
            int owner = Thread.CurrentThread.ManagedThreadId, hovered = -1, selected = -1, hoverThread = 0, selectionThread = 0;
            int produced = 0;
            bool swallowed = false;
            SynchronizationContext previous = SynchronizationContext.Current;
            MenuInputCapture created;
            try
            {
                SynchronizationContext.SetSynchronizationContext(new SynchronizationContext());
                created = new MenuInputCapture(delegate { return 4; },
                    delegate(int index) { hovered = index; hoverThread = Thread.CurrentThread.ManagedThreadId; },
                    delegate(int index) { selected = index; selectionThread = Thread.CurrentThread.ManagedThreadId; },
                    TriggerBinding.Parse("F22"));
            }
            finally { SynchronizationContext.SetSynchronizationContext(previous); }
            using (MenuInputCapture capture = created)
            {
                Thread producer = new Thread(delegate()
                {
                    capture.Mouse(0x0200, Point.Empty, 0, true);
                    swallowed = capture.Mouse(0x0201, Point.Empty, 0, true) &&
                        capture.Mouse(0x0202, Point.Empty, 0, true);
                    Interlocked.Exchange(ref produced, 1);
                });
                producer.Start();
                WaitWithoutPumping(delegate { return Thread.VolatileRead(ref produced) == 1; }, "Menu callbacks do not wait for the UI thread");
                Check(swallowed && hovered == -1 && selected == -1, "Input decisions stay immediate while UI callbacks are queued");
                PumpUntil(delegate { return hovered == 4 && selected == 4; }, "Menu hover and selection arrive on the UI");
                Check(hoverThread == owner && selectionThread == owner, "Menu callbacks never access controls from the hook thread");
                Check(producer.Join(1500), "The menu input producer exits");
            }
            int stale = 0;
            produced = 0;
            using (MenuInputCapture capture = new MenuInputCapture(delegate { return 0; }, delegate { stale++; },
                delegate { stale++; }, TriggerBinding.Parse("F22")))
            {
                Thread producer = new Thread(delegate()
                {
                    capture.Mouse(0x0200, Point.Empty, 0, true);
                    Interlocked.Exchange(ref produced, 1);
                });
                producer.Start();
                WaitWithoutPumping(delegate { return Thread.VolatileRead(ref produced) == 1; }, "A queued callback producer finishes");
                capture.Dispose();
                Check(producer.Join(1500), "The closed-menu producer exits");
                Pump(20);
                Check(stale == 0, "Closing a menu drops queued callbacks from that capture");
            }
            Console.WriteLine("PASS: thread-safe menu decisions, UI dispatch and late-callback cancellation");
        }

        private static void TestLaunchWorker(string directory)
        {
            int owner = Thread.CurrentThread.ManagedThreadId, launched = 0, completions = 0, callbackThread = 0;
            ApartmentState apartment = ApartmentState.Unknown;
            Exception failure = null;
            using (ManualResetEvent started = new ManualResetEvent(false))
            using (ManualResetEvent release = new ManualResetEvent(false))
            using (ActionLauncher launcher = new ActionLauncher(delegate
            {
                apartment = Thread.CurrentThread.GetApartmentState();
                launched++;
                started.Set();
                if (!release.WaitOne(5000)) throw new TimeoutException("Launch probe was not released.");
            }, delegate(Exception error)
            {
                completions++;
                callbackThread = Thread.CurrentThread.ManagedThreadId;
                failure = error;
            }))
            {
                launcher.Open("https://example.com/");
                try
                {
                    Check(started.WaitOne(1500) && launcher.IsBusy, "A slow launch runs independently of the UI");
                    Throws<InvalidOperationException>(delegate { launcher.Open("https://example.com/again"); },
                        "Slow launches cannot build an unbounded queue of delayed actions");
                    bool responsive = false;
                    WindowsFormsSynchronizationContext ui = new WindowsFormsSynchronizationContext();
                    ui.Post(delegate { responsive = Thread.CurrentThread.ManagedThreadId == owner; }, null);
                    PumpUntil(delegate { return responsive; }, "The UI keeps processing work during a slow launch");
                    Check(apartment == ApartmentState.STA && completions == 0, "Shell work uses an STA worker without premature success");
                }
                finally { release.Set(); }
                PumpUntil(delegate { return completions == 1; }, "Launch completion reaches the UI");
                Check(launched == 1 && failure == null && callbackThread == owner && !launcher.IsBusy,
                    "One successful launch reports completion on the UI thread");
                launcher.Open(Path.Combine(directory, "missing-launch-target.exe"));
                PumpUntil(delegate { return completions == 2; }, "Missing launch targets report a failure");
                Check(failure is FileNotFoundException && launched == 1, "An absent file is never passed to the shell");
                launcher.Open("cmd.exe /c invalid");
                PumpUntil(delegate { return completions == 3; }, "Invalid targets report a failure");
                Check(failure is SettingsException && launched == 1, "Invalid targets cannot reach the shell worker");
            }
            string spotifyTarget = null;
            Exception spotifyFailure = null;
            int spotifyCompletions = 0;
            using (ActionLauncher launcher = new ActionLauncher(delegate(string target) { spotifyTarget = target; },
                delegate(Exception error) { spotifyFailure = error; spotifyCompletions++; },
                delegate { throw new TestFailure("Spotify must not be checked as a filesystem path"); }))
            {
                launcher.Open("spotify:");
                PumpUntil(delegate { return spotifyCompletions == 1; }, "Spotify launch completes on the UI");
                Check(spotifyTarget == "spotify:" && spotifyFailure == null, "Spotify's URI reaches the shell launcher");
            }
            using (ActionLauncher launcher = new ActionLauncher(delegate { throw new Win32Exception(1155); },
                delegate(Exception error) { spotifyFailure = error; spotifyCompletions++; }))
            {
                launcher.Open("spotify:");
                PumpUntil(delegate { return spotifyCompletions == 2; }, "Missing Spotify handler reports completion");
                Check(spotifyFailure is Win32Exception, "Missing Spotify reports the launch error without opening another player");
            }
            int late = 0;
            using (ManualResetEvent started = new ManualResetEvent(false))
            using (ManualResetEvent release = new ManualResetEvent(false))
            using (ActionLauncher launcher = new ActionLauncher(delegate
            {
                started.Set();
                if (!release.WaitOne(5000)) throw new TimeoutException("Shutdown launch probe was not released.");
                throw new IOException("Launch failed after shutdown");
            }, delegate { late++; }))
            {
                launcher.Open("https://example.com/");
                try { Check(started.WaitOne(1500), "A shutdown probe starts"); }
                finally
                {
                    launcher.Dispose();
                    release.Set();
                }
                PumpUntil(delegate { return !launcher.IsBusy; }, "Shutdown does not block on a slow launch worker");
                Pump(20);
                Check(late == 0, "A disposed launcher never calls disposed UI controls");
                Throws<ObjectDisposedException>(delegate { launcher.Open("https://example.com/"); }, "A stopped launcher rejects new work");
            }
            int afterClose = 0;
            using (ManualResetEvent lookup = new ManualResetEvent(false))
            using (ManualResetEvent release = new ManualResetEvent(false))
            using (ActionLauncher launcher = new ActionLauncher(delegate { afterClose++; }, delegate { afterClose++; },
                delegate
                {
                    lookup.Set();
                    if (!release.WaitOne(5000)) throw new TimeoutException("Path lookup probe was not released.");
                    return true;
                }))
            {
                launcher.Open(Path.Combine(directory, "slow-network-like-target.exe"));
                try { Check(lookup.WaitOne(1500), "A slow path lookup runs off the UI"); }
                finally
                {
                    launcher.Dispose();
                    release.Set();
                }
                PumpUntil(delegate { return !launcher.IsBusy; }, "A canceled lookup completes in the background");
                Pump(20);
                Check(afterClose == 0, "Finishing a path lookup after shutdown cannot open a delayed application");
            }
            Console.WriteLine("PASS: asynchronous STA launches, bounded work, explicit failures and shutdown-safe callbacks");
        }

        private static void TestMenuKeyboardOwnership()
        {
            foreach (int key in new[] { 0x31, 0x38, 0x61, 0x68, 0x1B })
            {
                int selected = -2;
                using (MenuInputCapture capture = new MenuInputCapture(delegate { return -1; }, delegate { },
                    delegate(int index) { selected = index; }, TriggerBinding.Parse("F22")))
                {
                    Check(!capture.Keyboard(0x0101, key, 0) && !capture.Keyboard(0x0105, key, 0) && selected == -2,
                        "An orphan key release reaches its original application: " + key);
                    Check(capture.Keyboard(0x0100, key, 0) && capture.Keyboard(0x0100, key, 0),
                        "The captured press and its auto-repeat stay owned by the ring");
                    int other = key == 0x31 ? 0x32 : 0x31;
                    Check(!capture.Keyboard(0x0100, other, 0) && !capture.Keyboard(0x0101, other, 0),
                        "An overlapping selection key is passed through as a complete press/release pair");
                    Check(capture.Keyboard(0x0101, key, 0) && selected == (key == 0x1B ? -1 :
                        key >= 0x61 ? key - 0x61 : key - 0x31), "Only the matching owned release selects or cancels");
                }
            }
            int choices = 0;
            using (MenuInputCapture capture = new MenuInputCapture(delegate { return -1; }, delegate { },
                delegate { choices++; }, TriggerBinding.Parse("F22")))
            {
                capture.SnapshotHeldKeys(delegate(int key) { return key == 0x31; });
                Check(!capture.Keyboard(0x0100, 0x31, 0) && !capture.Keyboard(0x0101, 0x31, 0) && choices == 0,
                    "A key held before the ring opened keeps its repeats and release in the original app");
                Check(capture.Keyboard(0x0100, 0x31, 0) && capture.Keyboard(0x0101, 0x31, 0) && choices == 1,
                    "The same key can select on its next fresh press");
            }
            using (MenuInputCapture capture = new MenuInputCapture(delegate { return -1; }, delegate { },
                delegate { choices++; }, TriggerBinding.Parse("F22")))
            {
                capture.SnapshotHeldKeys(delegate(int key) { return key == 0x31; });
                capture.SnapshotHeldKeys(delegate { return false; });
                Check(capture.Keyboard(0x0100, 0x31, 0) && capture.Keyboard(0x0101, 0x31, 0),
                    "A key released before the post-install snapshot does not hide its next fresh press");
            }
            Console.WriteLine("PASS: keyboard release ownership, inherited keys, overlapping presses and repeats");
        }

        private static void TestLaunchProcess(string directory)
        {
            foreach (System.Text.Encoding encoding in new System.Text.Encoding[]
                { new System.Text.UTF8Encoding(false), new System.Text.UTF8Encoding(true), System.Text.Encoding.Unicode })
            {
                MemoryStream pipe = new MemoryStream();
                byte[] preamble = encoding.GetPreamble(), text = encoding.GetBytes("GO\r\n");
                pipe.Write(preamble, 0, preamble.Length);
                pipe.Write(text, 0, text.Length);
                pipe.Position = 0;
                Check(LaunchProcess.ReadAuthorization(pipe), "Helper authorization handles redirected encoding " + encoding.WebName +
                    " with preamble length " + preamble.Length);
            }
            Check(!LaunchProcess.ReadAuthorization(new MemoryStream()), "An owner exiting before authorization cannot permit a launch");
            string target = Path.Combine(directory, "launch-blocked");
            int completions = 0;
            Exception failure = null;
            using (ActionLauncher launcher = new ActionLauncher(new LaunchProcess(1200, "--launch-process-probe"),
                delegate(Exception error) { failure = error; completions++; }))
            {
                launcher.Open(target);
                PumpUntil(delegate { return completions == 1; }, "A permanently blocked helper reports its deadline", 3000);
                Check(failure is TimeoutException && !launcher.IsBusy,
                    "A stalled helper times out and releases the launch slot (failure: " + failure + ")");
                string started = target + ".started";
                Check(File.Exists(started), "The isolated timeout probe actually started");
                int processId = int.Parse(File.ReadAllText(started));
                bool exited;
                try { using (Process helper = Process.GetProcessById(processId)) exited = helper.HasExited; }
                catch (ArgumentException) { exited = true; }
                Check(exited, "The blocked helper is terminated, not abandoned on a background thread");
                File.WriteAllText(target + ".release", "release");
                launcher.Open(Path.Combine(directory, "launch-success"));
                PumpUntil(delegate { return completions == 2; }, "A fresh launch works after the timeout");
                Check(failure == null && !File.Exists(target + ".late"), "Recovery cannot resurrect the timed-out launch");
            }
            using (ActionLauncher launcher = new ActionLauncher(new LaunchProcess(5000, "--launch-process-probe"),
                delegate { completions++; }))
            {
                string canceled = Path.Combine(directory, "launch-canceled");
                launcher.Open(canceled);
                try
                {
                    PumpUntil(delegate { return File.Exists(canceled + ".started"); }, "The shutdown helper starts");
                }
                finally { launcher.Dispose(); }
                PumpUntil(delegate { return !launcher.IsBusy; }, "Shutdown terminates the helper without waiting on the UI");
                File.WriteAllText(canceled + ".release", "release");
                Pump(20);
                Check(completions == 2 && !File.Exists(canceled + ".late"), "Shutdown suppresses completion and delayed launches");
            }
            using (ActionLauncher launcher = new ActionLauncher(delegate(Exception error) { failure = error; completions++; }))
            {
                launcher.Open(Path.Combine(directory, "missing-\u00e9.exe"));
                PumpUntil(delegate { return completions == 3; }, "The real helper reports a missing Unicode path");
                Check(failure is FileNotFoundException && failure.Message.Contains("missing-\u00e9.exe"),
                    "Helper errors preserve their type and Unicode target without opening an application");
                string script = Path.Combine(directory, "isolated launch.cmd");
                string marker = Path.Combine(directory, "isolated-launch.txt");
                File.WriteAllText(script, "@echo helper> \"%~dp0isolated-launch.txt\"\r\n");
                launcher.Open(script);
                PumpUntil(delegate { return completions == 4 && File.Exists(marker); },
                    "The real helper opens a trusted target with spaces through the desktop shell", 3000);
                Check(failure == null && File.ReadAllText(marker).Trim() == "helper",
                    "Successful helper completion represents an actual shell launch");
            }
            using (LaunchProcess launcher = new LaunchProcess(8000, "--launch-process-probe"))
            {
                Stopwatch clock = Stopwatch.StartNew();
                Throws<InvalidOperationException>(delegate { launcher.Open(Path.Combine(directory, "launch-no-result")); },
                    "A child exiting without a response reports an explicit failure");
                Check(clock.ElapsedMilliseconds < 3000, "Stdout EOF reports a missing result without consuming the operation deadline");
            }
            using (LaunchProcess launcher = new LaunchProcess(1500, "--launch-process-probe"))
                launcher.Open(Path.Combine(directory, "launch-near-deadline"));
            foreach (string kind in new[] { "launch-parent-exit", "launch-parent-crash" })
            {
                string targetPath = Path.Combine(directory, kind);
                string encoded = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(targetPath));
                using (Process parent = Process.Start(new ProcessStartInfo(typeof(TestRunner).Assembly.Location,
                    "--launch-parent-probe " + encoded) { UseShellExecute = false, CreateNoWindow = true }))
                {
                    try
                    {
                        Check(parent.WaitForExit(12000) && parent.ExitCode == 0, "The launch owner actually exits: " + kind);
                        string marker = targetPath + ".started";
                        Check(File.Exists(marker), "The parent's blocked helper really started");
                        int id = int.Parse(File.ReadAllText(marker));
                        bool exited;
                        try { using (Process child = Process.GetProcessById(id)) exited = child.WaitForExit(1500); }
                        catch (ArgumentException) { exited = true; }
                        Check(exited, "The OS terminates the helper when its parent exits: " + kind);
                        File.WriteAllText(targetPath + ".release", "release");
                        Check(!File.Exists(targetPath + ".late"), "An exited parent cannot leave a delayed launch");
                    }
                    finally
                    {
                        if (!parent.HasExited) { parent.Kill(); parent.WaitForExit(1000); }
                    }
                }
            }
            string childTarget = Path.Combine(directory, "launch-child");
            using (LaunchProcess launcher = new LaunchProcess(5000, "--launch-process-probe")) launcher.Open(childTarget);
            int childId = int.Parse(File.ReadAllText(childTarget + ".child"));
            using (Process launched = Process.GetProcessById(childId))
            {
                try
                {
                    Check(!launched.HasExited, "An app launched by the helper escapes its lifetime job");
                    File.WriteAllText(childTarget + ".release", "release");
                    Check(launched.WaitForExit(1500) && File.Exists(childTarget + ".finished"),
                        "Closing the helper job does not terminate the app that was launched");
                }
                finally
                {
                    if (!launched.HasExited) { launched.Kill(); launched.WaitForExit(1000); }
                }
            }
            Console.WriteLine("PASS: launch process deadlines, termination, recovery, shutdown and helper error transport");
        }

        private static void TestInstanceIdentity()
        {
            string name = "MD301Plus.Identity.Test." + Guid.NewGuid().ToString("N");
            string running;
            int requests = 0;
            using (SettingsRequestWindow window = new SettingsRequestWindow(name, delegate { requests++; }))
            {
                Check(SettingsRequestWindow.Send(name, out running) && running == AppInfo.InstanceIdentity,
                    "A same-build second launch identifies its running installation");
                PumpUntil(delegate { return requests == 1; }, "Identity inspection preserves the Settings request");
            }
            string other = "Version 1.0.7 (Microsoft Store)\r\nBuild older\r\nC:\\Other\\MD301Plus.exe";
            using (SettingsRequestWindow window = new SettingsRequestWindow(name, delegate { requests++; }, other))
            {
                Check(SettingsRequestWindow.Send(name, out running) && running == other && running != AppInfo.InstanceIdentity,
                    "A different version/channel/path is reported instead of silently appearing upgraded");
                PumpUntil(delegate { return requests == 2; }, "A different copy still opens its Settings safely");
            }
            using (TestRequestWindow legacy = new TestRequestWindow(name))
                Check(SettingsRequestWindow.Send(name, 100, out running) && running == null,
                    "Older copies without an identity marker remain reachable but are explicitly unidentified");
            Check(!SettingsRequestWindow.Send(name, out running), "Identity and request windows are removed together");
            using (Process probe = Process.Start(new ProcessStartInfo(typeof(TestRunner).Assembly.Location,
                "--instance-process-probe " + name) { UseShellExecute = false, CreateNoWindow = true }))
            {
                try
                {
                    PumpUntil(delegate
                    {
                        IntPtr window = Native.FindWindowEx(new IntPtr(-3), IntPtr.Zero, null, name);
                        return window != IntPtr.Zero && Native.FindWindowEx(window, IntPtr.Zero, null, null) != IntPtr.Zero;
                    }, "A separate process exposes its running-copy marker", 3000);
                    Check(SettingsRequestWindow.Send(name, 1000, out running) && running == AppInfo.InstanceIdentity,
                        "A cross-process request acknowledges delivery before a slow Settings callback completes");
                    Check(probe.WaitForExit(3000), "The cross-process Settings request reaches its owner");
                }
                finally
                {
                    if (!probe.HasExited)
                    {
                        probe.Kill();
                        Check(probe.WaitForExit(1000), "A failed identity probe is stopped");
                    }
                }
            }
            using (Mutex instance = new Mutex())
            using (ManualResetEvent owned = new ManualResetEvent(false))
            using (ManualResetEvent rejected = new ManualResetEvent(false))
            using (SettingsRequestWindow exiting = new SettingsRequestWindow(name,
                delegate { throw new TestFailure("The exiting instance handled a rejected request."); },
                accepting: delegate { rejected.Set(); return false; }))
            {
                Thread owner = new Thread(delegate()
                {
                    instance.WaitOne();
                    owned.Set();
                    rejected.WaitOne(1500);
                    instance.ReleaseMutex();
                });
                owner.IsBackground = true;
                owner.Start();
                try
                {
                    Check(owned.WaitOne(1500), "The exiting instance still owns its mutex");
                    bool acquired;
                    Check(!Program.RequestSettingsOrAcquire(instance, name, out acquired, out running) && acquired,
                        "A rejected handoff lets the relaunch take ownership when the closing instance releases its mutex");
                    if (acquired) instance.ReleaseMutex();
                }
                finally { Check(owner.Join(1500), "The exiting test instance finishes"); }
            }
            Console.WriteLine("PASS: running-copy identity, mismatched installations and legacy handoff");
        }

        private static bool PropagatesUiFailure()
        {
            InvalidOperationException expected = new InvalidOperationException("UI dispatch failure probe");
            ThreadExceptionEventHandler unexpected = delegate { Application.ExitThread(); };
            Application.ThreadException += unexpected;
            try
            {
                using (Form form = new Form())
                {
                    if (form.Handle == IntPtr.Zero) return false;
                    form.BeginInvoke(new Action(delegate { throw expected; }));
                    try { Application.Run(); }
                    catch (TargetInvocationException failure) { return ReferenceEquals(failure.InnerException, expected); }
                }
                return false;
            }
            finally { Application.ThreadException -= unexpected; }
        }

        private static void TestUiFailureMode(string directory)
        {
            using (Process probe = Process.Start(new ProcessStartInfo(typeof(TestRunner).Assembly.Location,
                "--ui-failure-probe \"" + Path.Combine(directory, "ui-failure-probe.log") + "\"")
                { UseShellExecute = false, CreateNoWindow = true }))
            {
                try
                {
                    Check(probe.WaitForExit(5000) && probe.ExitCode == 0,
                        "Unhandled WinForms callbacks propagate to the process or worker boundary on every UI thread");
                }
                finally
                {
                    if (!probe.HasExited)
                    {
                        probe.Kill();
                        Check(probe.WaitForExit(1000), "The failed UI mode probe is stopped");
                    }
                }
            }
        }

        private sealed class TestRequestWindow : NativeWindow, IDisposable
        {
            internal TestRequestWindow(string name)
            {
                CreateHandle(new CreateParams { Caption = name, Parent = new IntPtr(-3) });
            }
            public void Dispose() { DestroyHandle(); }
        }

        private static void TestBatteryFailuresAndRollover()
        {
            string cached = "denied";
            int percent;
            int attempts = 0;
            BatteryQuery query = delegate(string path, out int value)
            {
                attempts++;
                value = 75;
                if (path == "denied") throw new Win32Exception(5, "battery access probe");
                return BatteryRead.Ok;
            };
            Check(MouseBatteryReader.ReadCollections(out percent, ref cached,
                delegate { return new List<string> { "denied", "working" }; }, query) == BatteryRead.Ok &&
                cached == "working" && percent == 75 && attempts == 2,
                "A denied cached collection is invalidated and another receiver can succeed");
            cached = null;
            Check(MouseBatteryReader.ReadCollections(out percent, ref cached,
                delegate { return new List<string> { "denied", "working" }; }, query) == BatteryRead.Ok && cached == "working",
                "A bad collection does not abort the remaining receiver candidates");
            cached = "denied";
            Throws<Win32Exception>(delegate
            {
                MouseBatteryReader.ReadCollections(out percent, ref cached,
                    delegate { return new List<string> { "denied" }; }, query);
            }, "The original battery error is reported when no collection works");
            Check(cached == null, "A failed cached collection is not retried forever");
            BatteryQuery switchedConnection = delegate(string path, out int value)
            {
                if (path == "denied") throw new Win32Exception(5, "battery access probe");
                value = path == "wired" ? 92 : MouseBattery.Unknown;
                return path == "wired" ? BatteryRead.Ok : BatteryRead.Asleep;
            };
            cached = "dongle";
            Check(MouseBatteryReader.ReadCollections(out percent, ref cached,
                delegate { return new List<string> { "dongle", "wired" }; }, switchedConnection) == BatteryRead.Ok &&
                cached == "wired" && percent == 92, "An asleep cached receiver does not hide an active wired mouse");
            cached = "dongle";
            Check(MouseBatteryReader.ReadCollections(out percent, ref cached,
                delegate { return new List<string> { "dongle", "denied" }; }, switchedConnection) == BatteryRead.Asleep &&
                cached == "dongle" && percent == MouseBattery.Unknown, "An asleep receiver is retained if an alternate fails");
            const string alternateError = "Checking alternate MD301 battery connections";
            int failureCount = RegexCount(File.ReadAllText(AppLog.FilePath), alternateError);
            MouseBatteryReader.ReadCollections(out percent, ref cached,
                delegate { return new List<string> { "dongle", "denied" }; }, switchedConnection);
            Check(failureCount > 0 && RegexCount(File.ReadAllText(AppLog.FilePath), alternateError) == failureCount,
                "An unchanged alternate-connection error is not logged on every read");
            MouseBatteryReader.ReadCollections(out percent, ref cached,
                delegate { return new List<string> { "dongle" }; }, switchedConnection);
            MouseBatteryReader.ReadCollections(out percent, ref cached,
                delegate { return new List<string> { "dongle", "denied" }; }, switchedConnection);
            Check(RegexCount(File.ReadAllText(AppLog.FilePath), alternateError) == failureCount + 1,
                "A recovered alternate-connection failure is reported if it returns");
            foreach (int error in new[] { 2, 3, 433, 1167 })
                Check(MouseBatteryReader.ClassifyFailure(error, false) == BatteryRead.Missing,
                    "Disconnected devices clear the cached path: " + error);
            Check(MouseBatteryReader.ClassifyFailure(995, true) == BatteryRead.Asleep &&
                MouseBatteryReader.ClassifyFailure(121, false) == BatteryRead.Asleep,
                "Device timeouts remain distinct from access and driver failures");
            int cancels = 0;
            using (BatteryTransferWatchdog watchdog = new BatteryTransferWatchdog(delegate { cancels++; }, 10000))
            {
                watchdog.Fire();
                watchdog.Fire();
                Check(watchdog.Stop() && cancels == 2, "A watchdog retries cancellation until its transfer finishes");
                watchdog.Fire();
                Check(cancels == 2, "A completed transfer cannot cancel a later transfer");
            }
            using (BatteryTransferWatchdog watchdog = new BatteryTransferWatchdog(delegate { cancels++; }, 10000))
                Check(!watchdog.Stop(), "A completed transfer is not classified as a watchdog timeout");
            using (ManualResetEvent started = new ManualResetEvent(false))
            using (ManualResetEvent release = new ManualResetEvent(false))
            using (ManualResetEvent stopped = new ManualResetEvent(false))
            using (BatteryTransferWatchdog watchdog = new BatteryTransferWatchdog(delegate
            {
                started.Set();
                release.WaitOne();
            }, 1))
            {
                try
                {
                    Check(started.WaitOne(3000), "The watchdog callback starts");
                    ThreadPool.QueueUserWorkItem(delegate { watchdog.Stop(); stopped.Set(); });
                    Check(!stopped.WaitOne(50), "Stopping waits for an in-flight cancellation");
                    release.Set();
                    Check(stopped.WaitOne(3000), "The transfer completes after the cancellation callback drains");
                }
                finally { release.Set(); }
            }
            foreach (int error in new[] { 5, 6, 31, 995 })
                Throws<Win32Exception>(delegate { MouseBatteryReader.ClassifyFailure(error, false); },
                    "Unexpected native failures are reported, not disguised as sleeping: " + error);
            int now = int.MinValue + 4999, reads = 0;
            using (MouseBattery battery = new MouseBattery(delegate(out int value)
            {
                value = Interlocked.Increment(ref reads);
                return BatteryRead.Ok;
            }, false, null, delegate { return now; }))
            {
                battery.Refresh();
                PumpUntil(delegate { return battery.Percent == 1; }, "The first refresh works at the signed uptime boundary");
                battery.Refresh();
                Pump(30);
                Check(reads == 1, "An immediate second refresh is throttled across signed rollover");
                now = unchecked(now + 5000);
                PumpUntil(delegate { battery.Refresh(); return battery.Percent == 2; },
                    "Refresh resumes after the interval at long uptime");
                now = unchecked((int)(now + 2592000000L));
                PumpUntil(delegate { battery.Refresh(); return battery.Percent == 3; },
                    "A refresh after a 30-day gap is not throttled");
            }
            Console.WriteLine("PASS: battery native error classification and wrap-safe refresh throttling");
        }

        private static void TestStoreLaunchPolicy()
        {
            bool direct = false, desktop = false;
            ShellLauncher.Open("spotify:", true, delegate(string target, int show)
            {
                desktop = target == "spotify:" && show == 1;
            }, delegate { direct = true; });
            Check(desktop && !direct, "Store Spotify launches use Explorer outside the private app profile");
            desktop = false;
            ShellLauncher.Open("https://example.com/", true, delegate(string target, int show)
            {
                desktop = target == "https://example.com/" && show == 1;
            }, delegate { direct = true; });
            Check(desktop && !direct, "Store launches go through Explorer only");
            foreach (Exception failure in new Exception[]
            {
                new COMException("Explorer unavailable"), new InvalidCastException("Desktop object unavailable"),
                new TargetInvocationException(new COMException("ShellExecute failed")), new MissingMemberException("Shell missing"),
                new UnauthorizedAccessException("Desktop denied"), new ArgumentException("Desktop argument rejected")
            })
            {
                Exception cause = failure;
                Throws<InvalidOperationException>(delegate
                {
                    ShellLauncher.Open("https://example.com/", true, delegate { throw cause; }, delegate { direct = true; });
                }, "Store launch failures are reported without changing the app-data environment");
                Check(!direct, "An Explorer failure never falls back to launching inside the Store environment");
            }
            desktop = false;
            ShellLauncher.Open("https://example.com/", false, delegate { desktop = true; }, delegate { direct = true; });
            Check(direct && !desktop, "Unpackaged launches preserve normal shell behavior");
            Console.WriteLine("PASS: Store launch isolation and explicit Explorer failure handling");
        }

        private static void TestGearLinkLaunchState()
        {
            RingSettings settings = RingSettings.CreateDefault();
            settings.Trigger = "F8";
            settings.Button = "dpi";
            int pauses = 0, resumes = 0, saves = 0;
            using (ManualResetEvent opened = new ManualResetEvent(false))
            using (ManualResetEvent release = new ManualResetEvent(false))
            using (BackgroundSettingsPreview form = new BackgroundSettingsPreview(settings,
                resume: delegate { resumes++; }, save: delegate { saves++; }, pause: delegate { pauses++; },
                openLink: delegate
                {
                    opened.Set();
                    if (!release.WaitOne(5000)) throw new TimeoutException("Gear Link probe was not released.");
                }))
            {
                form.ShowInTaskbar = false;
                form.Show();
                Application.DoEvents();
                Button button = (Button)form.Controls.Find("OpenGearLink", true)[0];
                button.PerformClick();
                try
                {
                    Check(opened.WaitOne(1500) && pauses == 1 && form.IsSetupPaused && !button.Enabled,
                        "Gear Link setup pauses before opening the browser and cannot launch twice");
                    ((Button)form.AcceptButton).PerformClick();
                    Check(saves == 1 && !form.IsSetupPaused, "A new saved assignment can resume the ring while the browser is opening");
                }
                finally { release.Set(); }
                PumpUntil(delegate { return button.Enabled; }, "Gear Link launch completion reaches the editor");
                Check(pauses == 1 && resumes == 0 && !form.IsSetupPaused,
                    "A late browser launch completion never pauses a newly saved assignment");
                form.Hide();
            }
            Console.WriteLine("PASS: Gear Link launch pause timing and protection against late setup-state changes");
        }

        private static void TestStartupSettingsLaunch()
        {
            string requested = null;
            using (ManualResetEvent opened = new ManualResetEvent(false))
            using (ManualResetEvent release = new ManualResetEvent(false))
            using (BackgroundSettingsPreview form = new BackgroundSettingsPreview(RingSettings.CreateDefault(), openLink: delegate(string target)
            {
                requested = target;
                opened.Set();
                if (!release.WaitOne(5000)) throw new TimeoutException("Startup settings probe was not released.");
            }))
            {
                LinkLabel link = (LinkLabel)form.Controls.Find("WindowsStartupSettings", true)[0];
                try
                {
                    typeof(LinkLabel).GetMethod("OnLinkClicked", BindingFlags.Instance | BindingFlags.NonPublic)
                        .Invoke(link, new object[] { new LinkLabelLinkClickedEventArgs(link.Links[0]) });
                    Check(opened.WaitOne(1500) && !link.Enabled && requested == LaunchProcess.StartupSettingsTarget,
                        "The Startup settings link returns while the shell request is still in progress");
                }
                finally { release.Set(); }
                PumpUntil(delegate { return link.Enabled; }, "Startup settings launch completion re-enables the link");
            }
            Throws<SettingsException>(delegate { RingAction.ValidateLaunchTarget(LaunchProcess.StartupSettingsTarget); },
                "The internal Settings link cannot be assigned as a user action");
            Throws<SettingsException>(delegate { LaunchProcess.ValidateTarget("ms-settings:windowsupdate", delegate { return true; }); },
                "The launch helper does not allow other Settings URLs");
        }

        private static void TestPartialInputDelivery()
        {
            int calls = 0;
            Native.Input[] cleanup = null;
            Throws<Win32Exception>(delegate
            {
                ShortcutSender.Send(KeyboardShortcut.Parse("Ctrl+Alt+F8", false),
                    delegate(uint count, Native.Input[] inputs, int size)
                    {
                        calls++;
                        if (calls == 1) return 2;
                        cleanup = inputs;
                        return count;
                    });
            }, "Partial SendInput delivery reports failure after cleanup");
            Check(calls == 2 && cleanup.Length == 2 &&
                cleanup[0].Data.Keyboard.VirtualKey == 0x12 && cleanup[1].Data.Keyboard.VirtualKey == 0x11 &&
                cleanup[0].Data.Keyboard.Flags == Native.KeyUp && cleanup[1].Data.Keyboard.Flags == Native.KeyUp,
                "Partial input releases only the accepted key-down events, in reverse order");
            calls = 0;
            try
            {
                ShortcutSender.Send(KeyboardShortcut.Parse("Ctrl+C", false), delegate
                {
                    calls++;
                    return calls == 1 ? 1u : 0u;
                });
                Check(false, "Cleanup rejection must report failure");
            }
            catch (Win32Exception error)
            {
                Check(error.Message.Contains("release Ctrl, Alt, Shift and Win manually"),
                    "Blocked modifier cleanup explicitly tells the user how to recover");
            }
            calls = 0;
            Throws<Win32Exception>(delegate
            {
                ShortcutSender.Send(KeyboardShortcut.Parse("Ctrl+C", false), delegate { calls++; return 0; });
            }, "Completely blocked input reports failure");
            Check(calls == 1, "Rejected input does not inject unnecessary release events");
            Console.WriteLine("PASS: partial and blocked input delivery, modifier cleanup and explicit failure messages");
        }

        private static void TestBatteryFreshness()
        {
            DateTime now = new DateTime(2026, 11, 15, 20, 0, 0, DateTimeKind.Utc);
            int level = 64;
            BatteryRead state = BatteryRead.Ok;
            bool fail = false;
            using (MouseBattery battery = new MouseBattery(delegate(out int value)
            {
                if (fail) throw new IOException("battery-failure-probe");
                value = level;
                return state;
            }, false, delegate { return now; }))
            {
                Check(battery.Reading.State == BatteryRead.Pending && battery.Reading.Readout == "--",
                    "An initial battery query is pending, not a made-up percentage");
                battery.Poll();
                Check(battery.Reading.IsCurrent && battery.Reading.UpdatedUtc == now && battery.Reading.Readout == "64%",
                    "A valid reading records its successful update time");
                DateTime successful = now;
                now = now.AddMinutes(10);
                Check(!battery.Reading.IsCurrent && battery.Reading.Readout == "64%*" &&
                    battery.Reading.Description.Contains("last known"), "A ten-minute-old reading is visibly stale even if a device read is stuck");
                state = BatteryRead.Asleep;
                battery.Poll();
                Check(battery.Percent == 64 && battery.Reading.UpdatedUtc == successful &&
                    battery.Reading.Description.Contains("asleep or not responding"), "Sleeping devices keep an honestly labeled last-known reading");
                fail = true;
                battery.Poll();
                battery.Poll();
                Check(battery.Percent == 64 && battery.Reading.State == BatteryRead.Failed &&
                    battery.Reading.Description.Contains("read failed"), "Read failures are distinct from a missing receiver and retain only stale data");
                Check(RegexCount(File.ReadAllText(AppLog.FilePath), "battery-failure-probe") == 1,
                    "Consecutive battery exceptions are logged once");
                fail = false;
                state = BatteryRead.Ok;
                level = 80;
                now = now.AddMinutes(1);
                battery.Poll();
                Check(battery.Reading.IsCurrent && battery.Percent == 80 && battery.Reading.UpdatedUtc == now,
                    "A reconnect or resumed device refreshes its reading and timestamp");
                fail = true;
                battery.Poll();
                Check(RegexCount(File.ReadAllText(AppLog.FilePath), "battery-failure-probe") == 2,
                    "A new failure after recovery is logged again");
                fail = false;
                state = BatteryRead.Missing;
                battery.Poll();
                Check(battery.Reading.UpdatedUtc == null && battery.Reading.Readout == "--" &&
                    battery.Reading.Description.Contains("No compatible MD301 USB connection"),
                    "Unplugging the receiver clears the percentage and explains the supported connection");
                state = BatteryRead.Ok;
                level = 101;
                battery.Poll();
                Check(battery.Reading.State == BatteryRead.Failed && battery.Percent == MouseBattery.Unknown,
                    "Impossible device values never become displayed percentages");
            }
            BatteryReading stale = new BatteryReading(50, BatteryRead.Asleep, now, delegate { return now; });
            RingGeometry geometry = new RingGeometry(new Point(240, 240), new Rectangle(0, 0, 480, 480), 1);
            using (Bitmap image = new Bitmap(480, 480))
            {
                using (Graphics graphics = Graphics.FromImage(image))
                    RingPainter.Draw(graphics, geometry, RingSettings.CreateDefault().Actions, -1, false, false, 50, stale);
                Check(GaugePixel(image, geometry, -90 + RingPainter.BatteryGapDegrees + 20).ToArgb() == Theme.Muted.ToArgb(),
                    "A cached battery gauge is muted rather than claiming a fresh green reading");
                image.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "battery-stale-preview.png"), ImageFormat.Png);
            }
            using (RingEditorControl editor = new RingEditorControl(new ActionDragSession(), RingSettings.CreateDefault().Actions))
            using (RingForm ring = new RingForm())
            {
                editor.BatteryStatus = stale;
                ring.BatteryStatus = stale;
                Check(editor.AccessibleDescription.Contains("last known") && ring.AccessibleDescription.Contains("last known"),
                    "Both ring surfaces expose battery freshness to accessibility");
                BatteryReading fresh = new BatteryReading(50, BatteryRead.Ok, now, delegate { return now; });
                editor.BatteryStatus = fresh;
                ring.BatteryStatus = fresh;
                now = now.AddMinutes(10);
                editor.RefreshBatteryStatus();
                ring.RefreshBatteryStatus();
                Check(editor.AccessibleDescription.Contains("last known") && ring.AccessibleDescription.Contains("last known"),
                    "Visible battery surfaces become stale without waiting for a stuck device query to return");
            }
            Pump(20);
            Console.WriteLine("PASS: battery freshness threshold, asleep/missing/failed states, reconnects and accessible stale rendering");
        }

        private static int RegexCount(string text, string value)
        {
            return System.Text.RegularExpressions.Regex.Matches(text, System.Text.RegularExpressions.Regex.Escape(value)).Count;
        }

        private static void WaitWithoutPumping(Func<bool> done, string message)
        {
            Stopwatch timeout = Stopwatch.StartNew();
            while (!done() && timeout.ElapsedMilliseconds < 1500) Thread.Sleep(1);
            Check(done(), message);
        }
    }
}
