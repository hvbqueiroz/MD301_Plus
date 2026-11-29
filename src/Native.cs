using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace MD301Plus
{
    internal static class Native
    {
        internal const int HotkeyMessage = 0x0312;
        internal const uint NoRepeat = 0x4000;
        internal const uint KeyUp = 0x0002;
        internal const uint ExtendedKey = 0x0001;
        internal static readonly object MouseHookOrder = new object();

        [StructLayout(LayoutKind.Sequential)]
        internal struct NativePoint
        {
            public int X;
            public int Y;
            public NativePoint(Point point) { X = point.X; Y = point.Y; }
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct KeyboardInput
        {
            public ushort VirtualKey;
            public ushort ScanCode;
            public uint Flags;
            public uint Time;
            public UIntPtr ExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MouseInput
        {
            public int X;
            public int Y;
            public uint MouseData;
            public uint Flags;
            public uint Time;
            public UIntPtr ExtraInfo;
        }

        [StructLayout(LayoutKind.Explicit)]
        internal struct InputUnion
        {
            [FieldOffset(0)] public KeyboardInput Keyboard;
            [FieldOffset(0)] public MouseInput Mouse;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Input
        {
            public uint Type;
            public InputUnion Data;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MouseHookData
        {
            public NativePoint Point;
            public uint MouseData;
            public uint Flags;
            public uint Time;
            public UIntPtr ExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct KeyboardHookData
        {
            public uint VirtualKey;
            public uint ScanCode;
            public uint Flags;
            public uint Time;
            public UIntPtr ExtraInfo;
        }

        internal delegate IntPtr HookCallback(int code, IntPtr message, IntPtr data);
        internal delegate uint InputSender(uint count, Input[] inputs, int inputSize);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool UnregisterHotKey(IntPtr window, int id);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern IntPtr SetWindowsHookEx(int type, HookCallback callback, IntPtr module, uint thread);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool UnhookWindowsHookEx(IntPtr hook);

        [DllImport("user32.dll")]
        internal static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern IntPtr GetModuleHandle(string moduleName);

        [DllImport("user32.dll")]
        internal static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool IsWindow(IntPtr window);

        [DllImport("user32.dll")]
        internal static extern short GetAsyncKeyState(int key);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern uint SendInput(uint count, [In] Input[] inputs, int inputSize);

        [DllImport("user32.dll")]
        internal static extern IntPtr MonitorFromPoint(NativePoint point, uint flags);

        [DllImport("shcore.dll")]
        internal static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern IntPtr SendMessageTimeout(IntPtr window, int message, IntPtr wParam, IntPtr lParam,
            uint flags, uint timeout, out IntPtr result);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool ReplyMessage(IntPtr result);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool DestroyIcon(IntPtr icon);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string className, string windowName);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern int GetWindowText(IntPtr window, StringBuilder text, int capacity);

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool AllowSetForegroundWindow(uint processId);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

        // Showing a hidden window keeps its old z-order slot, so an always-on-top window raised since the
        // last show would cover it. Move it back to the top of the topmost band without activating it.
        internal static void BringToTopmost(IntPtr window)
        {
            if (!SetWindowPos(window, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(NativePoint point);

        internal static IntPtr WindowAt(Point point)
        {
            return WindowFromPoint(new NativePoint(point));
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr window, uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);

        internal static IntPtr TopLevelWindowAt(Point point)
        {
            IntPtr window = WindowAt(point);
            return window == IntPtr.Zero ? IntPtr.Zero : GetAncestor(window, 2); // GA_ROOT
        }

        // Process and window class only: titles can contain private document or message names.
        internal static string Describe(IntPtr window)
        {
            if (window == IntPtr.Zero) return "no window";
            StringBuilder name = new StringBuilder(256);
            GetClassName(window, name, name.Capacity);
            uint processId;
            GetWindowThreadProcessId(window, out processId);
            string process = "process " + processId;
            try { using (Process owner = Process.GetProcessById((int)processId)) process = owner.ProcessName; }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            catch (Win32Exception) { }
            return process + " (" + name + ")";
        }

        internal static float DpiScale(Point point)
        {
            uint x, y;
            int result = GetDpiForMonitor(MonitorFromPoint(new NativePoint(point), 2), 0, out x, out y);
            if (result != 0 || x == 0)
                throw new ExternalException("Windows could not report the monitor's DPI.", result);
            return x / 96f;
        }

        internal static bool IsDown(int key)
        {
            return (GetAsyncKeyState(key) & 0x8000) != 0;
        }

        internal static bool InputIsHeld(TriggerBinding trigger)
        {
            return HeldInputs(trigger).Count > 0;
        }

        internal static List<string> HeldInputs(TriggerBinding trigger)
        {
            int[] keys = { 0x10, 0x11, 0x12, 0x5B, 0x5C, 0x01, 0x02, 0x04, 0x05, 0x06 };
            string[] names = { "Shift", "Ctrl", "Alt", "Win", "Win", "left button", "right button",
                "middle button", "back button", "forward button" };
            List<string> held = new List<string>();
            for (int i = 0; i < keys.Length; i++)
                if (IsDown(keys[i]) && !held.Contains(names[i])) held.Add(names[i]);
            if (trigger.Keyboard != null && IsDown(trigger.Keyboard.Key)) held.Add("trigger " + trigger.Keyboard.Display);
            return held;
        }

        internal static uint CurrentModifiers()
        {
            uint result = 0;
            if (IsDown(0x11)) result |= KeyboardShortcut.Control;
            if (IsDown(0x12)) result |= KeyboardShortcut.Alt;
            if (IsDown(0x10)) result |= KeyboardShortcut.Shift;
            if (IsDown(0x5B) || IsDown(0x5C)) result |= KeyboardShortcut.Windows;
            return result;
        }

        internal static MouseButtonTrigger TriggerButton(int message, uint mouseData)
        {
            if (message == 0x0207 || message == 0x0208) return MouseButtonTrigger.Middle;
            if (message != 0x020B && message != 0x020C) return MouseButtonTrigger.None;
            uint xbutton = mouseData >> 16;
            return xbutton == 1 ? MouseButtonTrigger.Back :
                (xbutton == 2 ? MouseButtonTrigger.Forward : MouseButtonTrigger.None);
        }

        internal static bool IsTriggerButtonDown(int message)
        {
            return message == 0x0207 || message == 0x020B;
        }
    }

    internal sealed class MouseButtonListener : NativeWindow, IDisposable
    {
        private const int ClickMessage = 0x8001;
        private const int VerticalWheel = 0x020A;
        private static readonly UIntPtr ScrollInputTag = new UIntPtr(0x4D443301);
        private static readonly int InputSize = Marshal.SizeOf(typeof(Native.Input));
        private readonly MouseButtonTrigger button;
        private readonly bool captureAny;
        private readonly Action<MouseButtonTrigger> triggered;
        private readonly Native.InputSender send;
        private readonly Func<Point, MouseInputTarget> targetAt;
        private readonly Native.HookCallback callback;
        private readonly object stateLock = new object();
        private readonly LinkedList<PendingMouseInput> pendingInput = new LinkedList<PendingMouseInput>();
        private bool sendingInput;
        private bool reportedOverflow;
        private HookThread worker;
        private IntPtr hook;
        private MouseButtonTrigger pressed;
        private bool horizontalScroll;
        private int heldSides;
        private int usedSides;
        private int discardedSideReleases;
        private MouseInputTarget backTarget, forwardTarget;
        private volatile bool disposed;
        private bool rearming, rearmTimedOut;
        private int inputEpoch, stateEpoch;

        internal struct MouseInputTarget : IEquatable<MouseInputTarget>
        {
            private readonly IntPtr foreground, pointerWindow;

            internal MouseInputTarget(IntPtr foreground, IntPtr pointerWindow)
            {
                this.foreground = foreground;
                this.pointerWindow = pointerWindow;
            }

            public bool Equals(MouseInputTarget other)
            {
                return foreground == other.foreground && pointerWindow == other.pointerWindow;
            }
        }

        private struct PendingMouseInput
        {
            internal int Delta;
            internal uint Side;
            internal MouseInputTarget Target;
            internal int Epoch;
        }

        internal MouseButtonListener(MouseButtonTrigger button, Action<MouseButtonTrigger> triggered,
            bool captureAny = true, Native.InputSender send = null, Func<Point, MouseInputTarget> targetAt = null)
        {
            this.button = button;
            this.captureAny = captureAny;
            this.triggered = triggered;
            this.send = send ?? Native.SendInput;
            this.targetAt = targetAt ?? delegate(Point point)
            {
                return new MouseInputTarget(Native.GetForegroundWindow(), Native.WindowAt(point));
            };
            callback = MouseCallback;
            CreateHandle(new CreateParams { Caption = "MD301Plus.MouseButton", Parent = new IntPtr(-3) });
        }

        internal void Start()
        {
            if (Handle == IntPtr.Zero) throw new ObjectDisposedException("MouseButtonListener");
            if (worker != null) throw new InvalidOperationException("The mouse-button listener is already running.");
            worker = new HookThread(delegate
            {
                lock (Native.MouseHookOrder) hook = InstallHook();
            }, ReleaseHook);
        }

        internal bool IsRunning { get { return worker != null && worker.IsRunning; } }

        internal void Rearm(Action<Exception, bool> completed, Func<bool> hasPriorityCapture = null)
        {
            if (!IsRunning) throw new InvalidOperationException("The mouse input listener stopped. Choose Resume saved ring to restart it.");
            if (rearming)
            {
                if (rearmTimedOut) completed(RearmTimeout(), false);
                return;
            }
            bool deferred = false;
            worker.RunAsync(delegate
            {
                lock (Native.MouseHookOrder)
                {
                    if (disposed) return;
                    // A later hook gets first refusal. Never move ahead of a temporary capture.
                    deferred = hasPriorityCapture != null && hasPriorityCapture();
                    if (!deferred) ReplaceHook();
                }
            }, delegate(Exception error)
            {
                rearming = rearmTimedOut = false;
                if (!disposed) completed(error, deferred);
            }, delegate
            {
                rearmTimedOut = true;
                completed(RearmTimeout(), false);
            });
            rearming = true;
        }

        private static TimeoutException RearmTimeout()
        {
            return new TimeoutException("The mouse input listener is not responding. If it does not recover, restart MD301 Plus.");
        }

        private void ReplaceHook()
        {
            // Keep the dispatcher, held buttons, and pending replay. Only replace the native hook.
            IntPtr replacement = InstallHook();
            if (hook == replacement)
                InvalidateGestures(); // Windows reused a removed hook's handle.
            else if (hook != IntPtr.Zero && !Native.UnhookWindowsHookEx(hook))
            {
                int error = Marshal.GetLastWin32Error();
                const int invalidHook = 1404; // Windows may already have removed the old hook.
                if (error == invalidHook) InvalidateGestures();
                else
                {
                    if (!Native.UnhookWindowsHookEx(replacement))
                        AppLog.Error("Releasing an unused mouse hook", new Win32Exception(Marshal.GetLastWin32Error()));
                    throw new Win32Exception(error, "Could not replace the previous mouse hook.");
                }
            }
            hook = replacement;
        }

        private IntPtr InstallHook()
        {
            IntPtr installed = Native.SetWindowsHookEx(14, callback, Native.GetModuleHandle(null), 0);
            if (installed == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot listen for mouse buttons or scrolling.");
            return installed;
        }

        internal bool HorizontalScroll
        {
            set { lock (stateLock) horizontalScroll = value; }
        }

        internal void InvalidateGestures() { Interlocked.Increment(ref inputEpoch); }

        private void DiscardOldInput()
        {
            int current = Volatile.Read(ref inputEpoch);
            if (stateEpoch == current) return;
            stateEpoch = current;
            discardedSideReleases |= heldSides;
            pressed = MouseButtonTrigger.None;
            heldSides = usedSides = 0;
            pendingInput.Clear();
        }

        private IntPtr MouseCallback(int code, IntPtr message, IntPtr data)
        {
            if (code < 0) return Native.CallNextHookEx(hook, code, message, data);
            int kind = message.ToInt32();
            if (kind == 0x0207 || kind == 0x0208 || kind == 0x020B || kind == 0x020C || kind == VerticalWheel)
            {
                Native.MouseHookData input = (Native.MouseHookData)Marshal.PtrToStructure(data, typeof(Native.MouseHookData));
                if (!((input.Flags & 1) != 0 && input.ExtraInfo.Equals(ScrollInputTag)) &&
                    ProcessMouseEvent(kind, input.MouseData, new Point(input.Point.X, input.Point.Y))) return new IntPtr(1);
            }
            return Native.CallNextHookEx(hook, code, message, data);
        }

        internal bool ProcessMouseEvent(int message, uint mouseData, Point point = default(Point))
        {
            lock (stateLock)
            {
                if (disposed) return false;
                DiscardOldInput();
                if (message == VerticalWheel)
                {
                    if (!horizontalScroll || heldSides == 0) return false;
                    short delta = unchecked((short)(mouseData >> 16));
                    if (delta == 0) return false;
                    usedSides |= heldSides;
                    QueueInput(new PendingMouseInput { Delta = delta, Target = targetAt(point) });
                    return true;
                }
                MouseButtonTrigger current = Native.TriggerButton(message, mouseData);
                if (current == MouseButtonTrigger.None) return false;
                bool down = Native.IsTriggerButtonDown(message);
                int side = current == MouseButtonTrigger.Back ? 1 : current == MouseButtonTrigger.Forward ? 2 : 0;
                if ((discardedSideReleases & side) != 0)
                {
                    discardedSideReleases &= ~side;
                    if (!down) return true; // Windows never received the press and can navigate on release alone.
                }
                // Defer side clicks until release so a scroll gesture never also navigates or opens the ring.
                if (side != 0 && ((heldSides & side) != 0 || (horizontalScroll && down && pressed != current)))
                {
                    if (down)
                    {
                        if ((heldSides & side) == 0 && current != button)
                        {
                            if (side == 1) backTarget = targetAt(point);
                            else forwardTarget = targetAt(point);
                        }
                        heldSides |= side;
                    }
                    else
                    {
                        heldSides &= ~side;
                        if ((usedSides & side) == 0)
                        {
                            if (button == current) DispatchClick(current);
                            else QueueInput(new PendingMouseInput
                            {
                                Side = (uint)side, Target = side == 1 ? backTarget : forwardTarget
                            });
                        }
                        usedSides &= ~side;
                    }
                    return true;
                }
                if (current != button && !(button == MouseButtonTrigger.None && captureAny)) return false;
                if (down)
                {
                    pressed = current;
                }
                else if (pressed == current)
                {
                    pressed = MouseButtonTrigger.None;
                    DispatchClick(current);
                }
                return true;
            }
        }

        private void DispatchClick(MouseButtonTrigger current)
        {
            if (Native.PostMessage(Handle, ClickMessage, new IntPtr((int)current), new IntPtr(stateEpoch))) return;
            Win32Exception error = new Win32Exception(Marshal.GetLastWin32Error());
            ThreadPool.QueueUserWorkItem(delegate { AppLog.Error("Dispatching a mouse-button trigger", error); });
        }

        private static Native.Input MouseInput(uint flags, uint data)
        {
            return new Native.Input
            {
                Data = new Native.InputUnion
                {
                    Mouse = new Native.MouseInput { Flags = flags, MouseData = data, ExtraInfo = ScrollInputTag }
                }
            };
        }

        // SendInput can reenter the hook chain. Never wait for it inside a low-level callback.
        private void QueueInput(PendingMouseInput input)
        {
            input.Epoch = stateEpoch;
            LinkedListNode<PendingMouseInput> tail = pendingInput.Last;
            if (input.Delta != 0 && tail != null && tail.Value.Delta != 0 &&
                Math.Sign(input.Delta) == Math.Sign(tail.Value.Delta) && input.Target.Equals(tail.Value.Target))
            {
                // Merge only work already waiting to be sent. Never wait for more wheel input.
                int combined = tail.Value.Delta + input.Delta;
                if (combined >= Int16.MinValue && combined <= Int16.MaxValue)
                {
                    input.Delta = combined;
                    tail.Value = input;
                    return;
                }
            }
            if (pendingInput.Count >= 64)
            {
                if (!reportedOverflow)
                {
                    reportedOverflow = true;
                    ThreadPool.QueueUserWorkItem(delegate { AppLog.Note("Dropped queued mouse input because the input sender could not keep up."); });
                }
                return;
            }
            pendingInput.AddLast(input);
            if (sendingInput) return;
            sendingInput = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                while (true)
                {
                    PendingMouseInput next;
                    lock (stateLock)
                    {
                        DiscardOldInput();
                        if (disposed || pendingInput.Count == 0)
                        {
                            pendingInput.Clear();
                            reportedOverflow = false;
                            sendingInput = false;
                            return;
                        }
                        next = pendingInput.First.Value;
                        pendingInput.RemoveFirst();
                    }
                    if (!disposed) DeliverInput(next);
                }
            });
        }

        private void DeliverInput(PendingMouseInput input)
        {
            if (!CanDeliverInput(input)) return;
            if (input.Delta != 0)
            {
                uint delta = unchecked((uint)input.Delta);
                if (SendMouse("Sending horizontal scroll", MouseInput(0x1000, delta)) == 0 && CanDeliverInput(input))
                    SendMouse("Restoring vertical scroll", MouseInput(0x0800, delta));
                return;
            }
            Native.Input up = MouseInput(0x0100, input.Side);
            if (SendMouse("Replaying a side-button click", MouseInput(0x0080, input.Side), up) == 1)
                SendMouse("Releasing a partially replayed side-button click", up);
        }

        private bool CanDeliverInput(PendingMouseInput input)
        {
            return input.Target.Equals(targetAt(Cursor.Position)) &&
                !disposed && input.Epoch == Volatile.Read(ref inputEpoch);
        }

        private uint SendMouse(string operation, params Native.Input[] inputs)
        {
            uint accepted = send((uint)inputs.Length, inputs, InputSize);
            if (accepted != inputs.Length)
            {
                int error = Marshal.GetLastWin32Error();
                Win32Exception failure = new Win32Exception(error, "Windows accepted " + accepted + " of " +
                    inputs.Length + " mouse events (Windows error " + error + ").");
                AppLog.Error(operation, failure);
            }
            return accepted;
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == ClickMessage && !disposed)
            {
                long buttonId = message.WParam.ToInt64();
                if (message.LParam.ToInt64() == Volatile.Read(ref inputEpoch) &&
                    (buttonId == (int)MouseButtonTrigger.Back || buttonId == (int)MouseButtonTrigger.Forward ||
                    buttonId == (int)MouseButtonTrigger.Middle))
                    triggered((MouseButtonTrigger)buttonId);
                return;
            }
            base.WndProc(ref message);
        }

        private void ReleaseHook()
        {
            if (hook != IntPtr.Zero && !Native.UnhookWindowsHookEx(hook))
                AppLog.Error("Releasing the assigned mouse button", new Win32Exception(Marshal.GetLastWin32Error()));
            hook = IntPtr.Zero;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (worker != null) worker.Dispose();
            if (Handle != IntPtr.Zero) DestroyHandle();
            GC.KeepAlive(callback);
        }
    }

    internal sealed class TriggerRegistration : IDisposable
    {
        private HotkeyWindow keyboard;
        private MouseButtonListener mouse;
        internal TriggerBinding Binding { get; private set; }
        internal bool HorizontalScroll { get; private set; }
        internal bool UsesMouse { get { return Binding.MouseButton != MouseButtonTrigger.None || HorizontalScroll; } }
        internal bool HasRunningMouse { get { return mouse != null && mouse.IsRunning; } }
        private readonly Action triggered;
        internal bool IsActive
        {
            get
            {
                return (!Binding.IsAssigned || keyboard != null || (mouse != null && mouse.IsRunning)) &&
                    (!HorizontalScroll || (mouse != null && mouse.IsRunning));
            }
        }

        internal TriggerRegistration(TriggerBinding binding, Action triggered, bool horizontalScroll = false)
        {
            Binding = binding;
            this.triggered = triggered;
            try
            {
                if (binding.Keyboard != null)
                {
                    keyboard = new HotkeyWindow();
                    keyboard.Register(binding.Keyboard);
                    keyboard.Triggered += triggered;
                }
                if (binding.MouseButton != MouseButtonTrigger.None || horizontalScroll) PrepareMouse();
                SetHorizontalScroll(horizontalScroll);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal bool PrepareMouse()
        {
            if (HasRunningMouse) return false;
            if (mouse != null) { mouse.Dispose(); mouse = null; }
            MouseButtonListener listener = new MouseButtonListener(Binding.MouseButton, delegate { triggered(); }, false);
            try { listener.Start(); }
            catch { listener.Dispose(); throw; }
            listener.HorizontalScroll = HorizontalScroll;
            mouse = listener;
            return true;
        }

        internal void RearmMouse(Action<Exception, bool> completed, Func<bool> hasPriorityCapture)
        {
            if (mouse == null) throw new InvalidOperationException("The mouse input listener is unavailable. Choose Resume saved ring to restart it.");
            MouseButtonListener listener = mouse;
            listener.Rearm(delegate(Exception error, bool deferred)
            {
                if (mouse == listener) completed(error, deferred);
            }, hasPriorityCapture);
        }

        internal void InvalidateMouseGestures() { if (mouse != null) mouse.InvalidateGestures(); }

        internal void SetHorizontalScroll(bool enabled)
        {
            HorizontalScroll = enabled;
            if (mouse == null) return;
            mouse.HorizontalScroll = enabled;
            if (!enabled && Binding.MouseButton == MouseButtonTrigger.None)
            {
                mouse.Dispose();
                mouse = null;
            }
        }

        public void Dispose()
        {
            if (keyboard != null) { keyboard.Dispose(); keyboard = null; }
            if (mouse != null) { mouse.Dispose(); mouse = null; }
        }
    }

    internal sealed class HotkeyWindow : NativeWindow, IDisposable
    {
        private readonly HashSet<int> registrations = new HashSet<int>();
        private int nextId = 1;
        internal event Action Triggered;

        internal HotkeyWindow()
        {
            CreateHandle(new CreateParams { Caption = "MD301Plus.Hotkeys", Parent = new IntPtr(-3) });
        }

        internal int Register(KeyboardShortcut shortcut)
        {
            int id = nextId++;
            if (!Native.RegisterHotKey(Handle, id, shortcut.Modifiers | Native.NoRepeat, shortcut.Key))
                throw new Win32Exception(Marshal.GetLastWin32Error(),
                    "Cannot register " + shortcut.Display + ". It may be reserved or in use. Choose another trigger.");
            registrations.Add(id);
            return id;
        }

        internal void Unregister(int id)
        {
            if (!registrations.Contains(id))
                return;
            if (!Native.UnregisterHotKey(Handle, id))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not release the previous keyboard trigger.");
            registrations.Remove(id);
        }

        protected override void WndProc(ref Message message)
        {
            long id = message.WParam.ToInt64();
            if (message.Msg == Native.HotkeyMessage && id > 0 && id <= int.MaxValue && registrations.Contains((int)id))
            {
                Action handler = Triggered;
                if (handler != null) handler();
                return;
            }
            base.WndProc(ref message);
        }

        public void Dispose()
        {
            if (Handle == IntPtr.Zero) return;
            foreach (int id in registrations)
                if (!Native.UnregisterHotKey(Handle, id))
                    AppLog.Error("Releasing a keyboard trigger", new Win32Exception(Marshal.GetLastWin32Error()));
            registrations.Clear();
            DestroyHandle();
        }
    }

    // Message-only windows do not receive the shutdown broadcasts used by Windows servicing.
    internal sealed class LifetimeWindow : NativeWindow, IDisposable
    {
        internal const int PowerMessage = 0x0218;
        internal const int SessionMessage = 0x02B1;
        internal const int AutomaticResume = 0x12, InteractiveResume = 7;
        internal const int ConsoleConnect = 1, RemoteConnect = 3, SessionLock = 7, SessionUnlock = 8;
        private const int SessionServiceNotReady = 1702;
        private readonly Action shutdown;
        private readonly Action resumed;
        private readonly Action interrupted;
        private System.Windows.Forms.Timer sessionRetry;
        private bool sessionRegistered;
        private bool ending;

        [DllImport("wtsapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool WTSRegisterSessionNotification(IntPtr window, int flags);

        [DllImport("wtsapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool WTSUnRegisterSessionNotification(IntPtr window);

        internal LifetimeWindow(string name, Action shutdown, Action resumed, Action interrupted)
        {
            this.shutdown = shutdown;
            this.resumed = resumed;
            this.interrupted = interrupted;
            CreateHandle(new CreateParams { Caption = name, ExStyle = 0x08000080 });
            RegisterForSessionChanges();
        }

        private void RegisterForSessionChanges()
        {
            sessionRegistered = WTSRegisterSessionNotification(Handle, 0); // This session only.
            if (!sessionRegistered)
            {
                int error = Marshal.GetLastWin32Error();
                if (error == SessionServiceNotReady)
                {
                    if (sessionRetry == null)
                    {
                        sessionRetry = new System.Windows.Forms.Timer { Interval = 2000 };
                        sessionRetry.Tick += delegate { RegisterForSessionChanges(); };
                        sessionRetry.Start();
                    }
                    return;
                }
                AppLog.Error("Watching for Windows session changes", new Win32Exception(error));
            }
            StopSessionRetry();
        }

        private void StopSessionRetry()
        {
            if (sessionRetry == null) return;
            sessionRetry.Dispose();
            sessionRetry = null;
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x0011) // WM_QUERYENDSESSION: consent, but do not exit yet.
            {
                message.Result = new IntPtr(1);
                return;
            }
            if (message.Msg == 0x0016 || message.Msg == 0x0010) // WM_ENDSESSION / WM_CLOSE
            {
                if (!ending && (message.Msg == 0x0010 || message.WParam != IntPtr.Zero))
                {
                    ending = true;
                    shutdown();
                }
                return;
            }
            long reason = message.WParam.ToInt64();
            if (!ending && ((message.Msg == PowerMessage && reason == 4) || // PBT_APMSUSPEND
                (message.Msg == SessionMessage && (reason == SessionLock || reason == 2 || reason == 4)))) // Disconnect
            {
                interrupted();
                message.Result = new IntPtr(1);
                return;
            }
            if (!ending && ((message.Msg == PowerMessage && (reason == AutomaticResume || reason == InteractiveResume)) ||
                (message.Msg == SessionMessage && (reason == ConsoleConnect || reason == RemoteConnect || reason == SessionUnlock))))
            {
                resumed();
                message.Result = new IntPtr(1);
                return;
            }
            base.WndProc(ref message);
        }

        public void Dispose()
        {
            StopSessionRetry();
            if (sessionRegistered)
            {
                sessionRegistered = false;
                if (!WTSUnRegisterSessionNotification(Handle))
                    AppLog.Error("Unregistering Windows session changes", new Win32Exception(Marshal.GetLastWin32Error()));
            }
            if (Handle != IntPtr.Zero) DestroyHandle();
        }
    }

    // Lets a second launch (for example from the Start menu) open Settings in the running instance.
    internal sealed class SettingsRequestWindow : NativeWindow, IDisposable
    {
        internal const string DefaultName = "MD301Plus.SettingsRequest";
        private const int RequestMessage = 0x8001;
        private static readonly IntPtr Rejected = new IntPtr(2);
        private readonly Action requested;
        private readonly Func<bool> accepting;
        private readonly NativeWindow identity = new NativeWindow();

        internal SettingsRequestWindow(string name, Action requested, string instanceIdentity = null, Func<bool> accepting = null)
        {
            this.requested = requested;
            this.accepting = accepting;
            CreateHandle(new CreateParams { Caption = name, Parent = new IntPtr(-3) });
            try
            {
                identity.CreateHandle(new CreateParams
                {
                    Caption = instanceIdentity ?? AppInfo.InstanceIdentity, Parent = Handle, Style = 0x40000000
                });
            }
            catch
            {
                DestroyHandle();
                throw;
            }
        }

        internal static bool Send(string name)
        {
            string runningIdentity;
            return Send(name, out runningIdentity);
        }

        internal static bool Send(string name, out string runningIdentity)
        {
            return Send(name, 0, out runningIdentity);
        }

        internal static bool Send(string name, uint timeout, out string runningIdentity)
        {
            runningIdentity = null;
            IntPtr window = Native.FindWindowEx(new IntPtr(-3), IntPtr.Zero, null, name);
            if (window == IntPtr.Zero) return false;
            IntPtr child = Native.FindWindowEx(window, IntPtr.Zero, null, null);
            StringBuilder text = new StringBuilder(4096);
            if (child != IntPtr.Zero && Native.GetWindowText(child, text, text.Capacity) > 0)
                runningIdentity = text.ToString();
            uint process;
            // The launching process may pass its foreground permission so Settings appears in front.
            if (Native.GetWindowThreadProcessId(window, out process) != 0) Native.AllowSetForegroundWindow(process);
            if (timeout == 0) return Native.PostMessage(window, RequestMessage, IntPtr.Zero, IntPtr.Zero);
            IntPtr result;
            // Wait for delivery; a post to an instance that is exiting can succeed without being handled.
            const uint block = 1, abortIfHung = 2, errorOnExit = 0x20;
            // Older running copies return zero for a request they handled.
            return Native.SendMessageTimeout(window, RequestMessage, IntPtr.Zero, IntPtr.Zero,
                block | abortIfHung | errorOnExit, timeout, out result) != IntPtr.Zero && result != Rejected;
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == RequestMessage)
            {
                bool accepted = accepting == null || accepting();
                message.Result = accepted ? new IntPtr(1) : Rejected;
                // Release a synchronous sender before creating or activating a WinForms window.
                Native.ReplyMessage(message.Result);
                if (accepted) requested();
                return;
            }
            base.WndProc(ref message);
        }

        public void Dispose()
        {
            if (identity.Handle != IntPtr.Zero) identity.DestroyHandle();
            if (Handle != IntPtr.Zero) DestroyHandle();
        }
    }

    internal sealed class MenuInputCapture : IDisposable
    {
        private readonly Native.HookCallback mouseCallback;
        private readonly Native.HookCallback keyboardCallback;
        private readonly Func<Point, int> hitTest;
        private readonly Action<int> hover;
        private readonly Action<int> complete;
        private readonly TriggerBinding trigger;
        private readonly SynchronizationContext context;
        private readonly int ownerThread;
        private readonly object stateLock = new object();
        private HookThread worker;
        private IntPtr mouseHook;
        private IntPtr keyboardHook;
        private int pendingButton;
        private int pendingAction = -1;
        private int pendingKey;
        private readonly HashSet<int> inheritedKeys = new HashSet<int>();
        private volatile bool completed;
        private volatile bool disposed;
        private volatile bool bypassed;
        private int lastHovered = Int32.MinValue;
        private bool pressReachedWindow;

        internal MenuInputCapture(Func<Point, int> hitTest, Action<int> hover, Action<int> complete, TriggerBinding trigger)
        {
            this.hitTest = hitTest;
            this.hover = hover;
            this.complete = complete;
            this.trigger = trigger;
            context = new WindowsFormsSynchronizationContext();
            ownerThread = Thread.CurrentThread.ManagedThreadId;
            mouseCallback = MouseCallback;
            keyboardCallback = KeyboardCallback;
        }

        internal void Start()
        {
            if (disposed) throw new ObjectDisposedException("MenuInputCapture");
            if (worker != null) throw new InvalidOperationException("Menu capture is already running.");
            worker = new HookThread(delegate
            {
                IntPtr module = Native.GetModuleHandle(null);
                lock (Native.MouseHookOrder)
                {
                    mouseHook = Native.SetWindowsHookEx(14, mouseCallback, module, 0);
                    if (mouseHook == IntPtr.Zero)
                        throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot listen for menu clicks.");
                }
                keyboardHook = Native.SetWindowsHookEx(13, keyboardCallback, module, 0);
                if (keyboardHook == IntPtr.Zero)
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot listen for Escape and action numbers.");
                // This thread has not pumped callbacks yet. Snapshot after installation so a release
                // in the installation gap cannot leave a stale inherited-key entry.
                SnapshotHeldKeys(delegate(int key) { return (Native.GetAsyncKeyState(key) & 0x8000) != 0; });
            }, ReleaseHooks);
        }

        private IntPtr MouseCallback(int code, IntPtr message, IntPtr data)
        {
            if (code >= 0 && !completed)
            {
                Native.MouseHookData input = (Native.MouseHookData)Marshal.PtrToStructure(data, typeof(Native.MouseHookData));
                if (Mouse(message.ToInt32(), new Point(input.Point.X, input.Point.Y), input.MouseData, true))
                    return new IntPtr(1);
            }
            return Native.CallNextHookEx(mouseHook, code, message, data);
        }

        // Keep a window-message fallback for input that did not pass through the low-level hook.
        internal void WindowMouse(int kind, Point screenPoint)
        {
            if (completed) return;
            if (kind != 0x0200) bypassed = true;
            Mouse(kind, screenPoint, 0, false);
        }

        internal bool Bypassed { get { return bypassed; } }

        // Returns true when the low-level hook should swallow the event.
        internal bool Mouse(int kind, Point point, uint mouseData, bool fromHook)
        {
            lock (stateLock)
            {
                if (completed || disposed) return false;
                return ProcessMouse(kind, point, mouseData, fromHook);
            }
        }

        private bool ProcessMouse(int kind, Point point, uint mouseData, bool fromHook)
        {
            int index = hitTest(point);
            if (kind == 0x0200)
            {
                if (lastHovered != index)
                {
                    lastHovered = index;
                    Dispatch(hover, index);
                }
            }
            else if (kind == 0x0201 || kind == 0x0204)
            {
                pendingButton = kind == 0x0201 ? 1 : 2;
                pendingAction = pendingButton == 1 ? index : -1;
                pressReachedWindow = !fromHook;
                return true;
            }
            else if ((kind == 0x0202 && pendingButton == 1) || (kind == 0x0205 && pendingButton == 2))
            {
                int selected = pendingAction >= 0 && pendingAction == index ? index : -1;
                pendingButton = 0;
                Finish(selected);
                // If Windows delivered the press, it must also see the release; otherwise it keeps the button
                // held down and the action waits for a release that never comes.
                return !pressReachedWindow;
            }
            else if (Native.TriggerButton(kind, mouseData) != MouseButtonTrigger.None &&
                Native.TriggerButton(kind, mouseData) != trigger.MouseButton && Native.IsTriggerButtonDown(kind))
            {
                Finish(-1);
            }
            return false;
        }

        private IntPtr KeyboardCallback(int code, IntPtr message, IntPtr data)
        {
            if (code < 0 || completed || disposed)
                return Native.CallNextHookEx(keyboardHook, code, message, data);
            Native.KeyboardHookData input = (Native.KeyboardHookData)Marshal.PtrToStructure(data, typeof(Native.KeyboardHookData));
            lock (stateLock)
            {
                if (!completed && !disposed && Keyboard(message.ToInt32(), (int)input.VirtualKey, Native.CurrentModifiers()))
                    return new IntPtr(1);
            }
            return Native.CallNextHookEx(keyboardHook, code, message, data);
        }

        internal void SnapshotHeldKeys(Func<int, bool> held)
        {
            inheritedKeys.Clear();
            for (int key = 0x31; key <= 0x38; key++) if (held(key)) inheritedKeys.Add(key);
            for (int key = 0x61; key <= 0x68; key++) if (held(key)) inheritedKeys.Add(key);
            if (held(0x1B)) inheritedKeys.Add(0x1B);
        }

        internal bool Keyboard(int kind, int key, uint modifiers)
        {
            bool down = kind == 0x0100 || kind == 0x0104;
            bool up = kind == 0x0101 || kind == 0x0105;
            if (!down && !up) return false;
            if (inheritedKeys.Contains(key))
            {
                if (up) inheritedKeys.Remove(key);
                return false;
            }
            if (IsTriggerEvent(trigger.Keyboard, key, modifiers)) return false;
            int index = key >= 0x31 && key <= 0x38 ? key - 0x31 :
                (key >= 0x61 && key <= 0x68 ? key - 0x61 : -1);
            if (index >= 0 || key == 0x1B)
            {
                if (down && pendingKey == 0)
                    pendingKey = key;
                if (pendingKey != key) return false;
                if (up) Finish(index);
                return true;
            }
            if (down && !IsModifier(key))
                Finish(-1);
            return false;
        }

        private static bool IsModifier(int key)
        {
            return key == 0x10 || key == 0x11 || key == 0x12 ||
                key == 0x5B || key == 0x5C || (key >= 0xA0 && key <= 0xA5);
        }

        internal static bool IsTriggerEvent(KeyboardShortcut trigger, int key, uint modifiers)
        {
            return trigger != null && key == trigger.Key && modifiers == trigger.Modifiers;
        }

        private void Finish(int index)
        {
            if (completed) return;
            completed = true;
            Dispatch(complete, index);
        }

        private void Dispatch(Action<int> action, int index)
        {
            if (Thread.CurrentThread.ManagedThreadId == ownerThread)
            {
                action(index);
                return;
            }
            try { context.Post(delegate { if (!disposed) action(index); }, null); }
            catch (InvalidOperationException error)
            {
                if (!disposed) ThreadPool.QueueUserWorkItem(delegate { AppLog.Error("Dispatching menu input", error); });
            }
            catch (InvalidAsynchronousStateException error)
            {
                if (!disposed) ThreadPool.QueueUserWorkItem(delegate { AppLog.Error("Dispatching menu input", error); });
            }
        }

        private void ReleaseHooks()
        {
            if (mouseHook != IntPtr.Zero && !Native.UnhookWindowsHookEx(mouseHook))
                AppLog.Error("Releasing the menu mouse listener", new Win32Exception(Marshal.GetLastWin32Error()));
            if (keyboardHook != IntPtr.Zero && !Native.UnhookWindowsHookEx(keyboardHook))
                AppLog.Error("Releasing the menu keyboard listener", new Win32Exception(Marshal.GetLastWin32Error()));
            mouseHook = keyboardHook = IntPtr.Zero;
        }

        internal void WhenStopped(Action<bool> callback)
        {
            if (worker == null) callback(true);
            else worker.WhenStopped(callback);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (worker != null) worker.Dispose();
            GC.KeepAlive(mouseCallback);
            GC.KeepAlive(keyboardCallback);
        }
    }

    internal static class ShortcutSender
    {
        internal static Native.Input[] BuildInputs(KeyboardShortcut shortcut)
        {
            List<KeyStroke> strokes = shortcut.GetKeyStrokes();
            Native.Input[] inputs = new Native.Input[strokes.Count];
            for (int i = 0; i < strokes.Count; i++)
            {
                inputs[i].Type = 1;
                inputs[i].Data.Keyboard.VirtualKey = strokes[i].Key;
                inputs[i].Data.Keyboard.Flags = (strokes[i].IsUp ? Native.KeyUp : 0) |
                    (strokes[i].IsExtended ? Native.ExtendedKey : 0);
            }
            return inputs;
        }

        internal static void Send(KeyboardShortcut shortcut)
        {
            Send(shortcut, Native.SendInput);
        }

        internal static void Send(KeyboardShortcut shortcut, Native.InputSender sender)
        {
            Native.Input[] inputs = BuildInputs(shortcut);
            uint sent = sender((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(Native.Input)));
            if (sent == inputs.Length) return;
            int error = Marshal.GetLastWin32Error();
            List<Native.Input> releases = new List<Native.Input>();
            for (int i = (int)sent - 1; i >= 0; i--)
            {
                if ((inputs[i].Data.Keyboard.Flags & Native.KeyUp) == 0)
                {
                    Native.Input release = inputs[i];
                    release.Data.Keyboard.Flags |= Native.KeyUp;
                    releases.Add(release);
                }
            }
            string cleanup = "";
            if (releases.Count > 0 &&
                sender((uint)releases.Count, releases.ToArray(), Marshal.SizeOf(typeof(Native.Input))) != releases.Count)
                cleanup = " Windows also blocked modifier cleanup; release Ctrl, Alt, Shift and Win manually.";
            throw new Win32Exception(error, "Windows accepted " + sent + " of " + inputs.Length +
                " shortcut events. Elevated applications and secure desktops can block input." + cleanup);
        }
    }
}
