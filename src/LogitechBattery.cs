using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace MD301Plus
{
    internal delegate BatteryRead LogitechReceiverQuery(string path, out int percent, out bool identified);

    internal enum PollingRateControl { ReadOnly, Adjustable, Onboard }

    internal static class LogitechBatteryReader
    {
        private const int ReportLength = 20;
        private const byte Device = 1;
        private const byte SoftwareId = 13;
        private const string DeviceName = "G305 X SUPERLIGHT";
        private static readonly object deviceLock = new object();

        internal static byte[] Request(byte feature, byte function, byte first, byte second)
        {
            byte[] request = new byte[ReportLength];
            request[0] = 0x11;
            request[1] = Device;
            request[2] = feature;
            request[3] = (byte)((function << 4) | SoftwareId);
            request[4] = first;
            request[5] = second;
            return request;
        }

        internal static bool Matches(byte[] reply, byte[] request)
        {
            return reply != null && request != null && reply.Length == ReportLength && request.Length == ReportLength &&
                reply[1] == request[1] &&
                ((reply[0] == request[0] && reply[2] == request[2] && reply[3] == request[3]) ||
                (IsError(reply) && reply[3] == request[2] && reply[4] == request[3]));
        }

        private static bool IsError(byte[] reply)
        {
            return (reply[0] == 0x11 && reply[2] == 0xFF) || (reply[0] == 0x10 && reply[2] == 0x8F);
        }

        internal static BatteryRead ClassifyReply(byte[] reply)
        {
            if (!IsError(reply)) return BatteryRead.Ok;
            byte error = reply[5];
            // A receiver can reject a long request with a short HID++ 1.0 error report.
            if (reply[0] == 0x10 ? error == 0x07 || error == 0x08 : error == 0x08)
                return BatteryRead.Asleep;
            throw new IOException("The G305 HID++ query was rejected (report " + reply[0] + ", error " + error + ").");
        }

        internal static int ParsePercent(byte[] capabilities, byte[] status)
        {
            if (capabilities == null || status == null || capabilities.Length < 6 || status.Length < 7 ||
                (capabilities[5] & 2) == 0 || status[4] > 100 || status[6] > 4)
                return MouseBattery.Unknown;
            return status[4];
        }

        internal static bool IsG305Name(string name)
        {
            return String.Equals(name, DeviceName, StringComparison.OrdinalIgnoreCase);
        }

        internal static BatteryRead Read(out int percent, out bool identified)
        {
            lock (deviceLock) return ReadReceivers(FindReceivers(), QueryReceiver, out percent, out identified);
        }

        private static List<string> FindReceivers()
        {
            return MouseBatteryReader.FindCollections("vid_046d", delegate(string path)
            {
                ushort product = ReceiverProduct(path);
                return product != 0 && MouseBatteryReader.IsProtocol(path, 0x046D, product, 0xFF00, 2, ReportLength, null);
            });
        }

        internal static int PollingRate(bool cycle, out PollingRateControl control)
        {
            lock (deviceLock)
            {
                string receiver = null;
                int unused;
                bool identified;
                control = PollingRateControl.ReadOnly;
                BatteryRead found = ReadReceivers(FindReceivers(), delegate(string path, out int percent, out bool named)
                {
                    percent = MouseBattery.Unknown;
                    named = false;
                    using (SafeFileHandle handle = OpenReceiver(path))
                    {
                        if (handle.IsInvalid) return MouseBatteryReader.ClassifyFailure(Marshal.GetLastWin32Error(), false, DeviceName);
                        BatteryRead result = Identify(handle, Stopwatch.StartNew());
                        named = result == BatteryRead.Ok;
                        if (named) receiver = path;
                        return result;
                    }
                }, out unused, out identified);
                if (!identified || found != BatteryRead.Ok)
                    throw new IOException("Wake or connect exactly one G305 X SUPERLIGHT using its LIGHTSPEED receiver.");
                using (SafeFileHandle handle = OpenReceiver(receiver))
                {
                    if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
                    Stopwatch clock = Stopwatch.StartNew();
                    if (Identify(handle, clock) != BatteryRead.Ok)
                        throw new IOException("The G305 X SUPERLIGHT no longer responds.");
                    clock.Restart();
                    bool verifying = false;
                    return PollingRate(cycle, delegate(byte feature, byte function, byte first, byte second)
                    {
                        byte[] reply;
                        byte[] request = Request(feature, function, first, second);
                        if (verifying) clock.Restart();
                        BatteryRead result = Query(handle, clock, request, out reply);
                        if (result == BatteryRead.Asleep) return null;
                        if (result == BatteryRead.Missing)
                            throw new IOException("The G305 X SUPERLIGHT or its receiver disconnected.");
                        if (result != BatteryRead.Ok)
                            throw new IOException("The mouse rejected the polling rate request.");
                        if (function == 3) verifying = true;
                        return reply;
                    }, out control);
                }
            }
        }

        internal static int PollingRate(bool cycle, Func<byte, byte, byte, byte, byte[]> query, out PollingRateControl control)
        {
            control = PollingRateControl.ReadOnly;
            byte feature = RequirePollingReply(query(0, 0, 0x80, 0x61))[4];
            if (feature == 0) return 0;
            byte supported = RequirePollingReply(query(feature, 1, 0, 0))[5];
            byte current = RequirePollingReply(query(feature, 2, 1, 0))[4]; // LIGHTSPEED wireless
            int[] rates = { 125, 250, 500, 1000, 2000, 4000, 8000 };
            if (current >= rates.Length) throw new IOException("The mouse returned an unknown polling rate.");
            if ((supported & 0x0E) != 0x0E) return rates[current];

            byte profiles = RequirePollingReply(query(0, 0, 0x81, 0))[4];
            if (profiles != 0)
            {
                byte mode = RequirePollingReply(query(profiles, 2, 0, 0))[4];
                // On-board profiles own the rate; firmware rejects live writes while one is active.
                if (mode == 1)
                {
                    control = PollingRateControl.Onboard;
                    return rates[current];
                }
                if (mode != 2) throw new IOException("The mouse returned an unknown on-board profile mode.");
            }
            control = PollingRateControl.Adjustable;
            if (cycle)
            {
                byte next = (byte)(current == 1 || current == 2 ? current + 1 : 1);
                RequirePollingReply(query(feature, 3, next, 0), true);
                byte[] confirmed = query(feature, 2, 1, 0);
                if (confirmed == null)
                {
                    Thread.Sleep(50);
                    confirmed = query(feature, 2, 1, 0);
                }
                current = RequirePollingReply(confirmed, true)[4];
                if (current != next) throw new IOException("The mouse did not apply the requested polling rate.");
            }
            return rates[current];
        }

        private static byte[] RequirePollingReply(byte[] reply, bool changing = false)
        {
            if (reply == null) throw new IOException(changing ? "The mouse did not confirm the polling rate change." :
                "The mouse did not respond. Wake it and retry.");
            return reply;
        }

        internal static ushort ReceiverProduct(string path)
        {
            if (path == null) return 0;
            if (path.IndexOf("vid_046d&pid_c547", StringComparison.OrdinalIgnoreCase) >= 0) return 0xC547;
            if (path.IndexOf("vid_046d&pid_c53f", StringComparison.OrdinalIgnoreCase) >= 0) return 0xC53F;
            return 0;
        }

        internal static BatteryRead ReadReceivers(IList<string> paths, LogitechReceiverQuery query, out int percent, out bool identified)
        {
            percent = MouseBattery.Unknown;
            identified = false;
            BatteryRead match = BatteryRead.Missing;
            int matchPercent = MouseBattery.Unknown;
            int matches = 0;
            bool unresolved = false;
            Exception failure = null;
            foreach (string path in paths)
            {
                int value = MouseBattery.Unknown;
                bool named = false;
                BatteryRead result = BatteryRead.Failed;
                try { result = query(path, out value, out named); }
                catch (Win32Exception error) { if (failure == null) failure = error; }
                catch (IOException error) { if (failure == null) failure = error; }
                if (!named)
                {
                    if (result != BatteryRead.Missing) unresolved = true;
                    continue;
                }
                matches++;
                match = result;
                matchPercent = value;
            }
            if (matches > 1)
                throw new IOException("Multiple G305 X SUPERLIGHT mice were found; connect only the one you want to use.");
            identified = matches == 1 && !unresolved;
            if (failure != null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            if (unresolved) return BatteryRead.Asleep;
            if (match == BatteryRead.Ok) percent = matchPercent;
            return match;
        }

        private static SafeFileHandle OpenReceiver(string path)
        {
            return MouseBatteryReader.CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        }

        private static BatteryRead Identify(SafeFileHandle handle, Stopwatch clock)
        {
            byte[] reply;
            BatteryRead result = Query(handle, clock, Request(0, 0, 0, 5), out reply);
            if (result != BatteryRead.Ok) return result;
            byte nameIndex = reply[4];
            if (nameIndex == 0) return BatteryRead.Missing;
            result = Query(handle, clock, Request(nameIndex, 0, 0, 0), out reply);
            if (result != BatteryRead.Ok) return result;
            int length = reply[4];
            if (length <= 0 || length > 80) throw new IOException("The Logitech mouse returned an invalid device name.");
            StringBuilder name = new StringBuilder();
            for (int offset = 0; offset < length; offset += 16)
            {
                result = Query(handle, clock, Request(nameIndex, 1, (byte)offset, 0), out reply);
                if (result != BatteryRead.Ok) return result;
                name.Append(Encoding.UTF8.GetString(reply, 4, Math.Min(16, length - offset)));
            }
            return IsG305Name(name.ToString().TrimEnd('\0')) ? BatteryRead.Ok : BatteryRead.Missing;
        }

        private static BatteryRead QueryReceiver(string path, out int percent, out bool identified)
        {
            percent = MouseBattery.Unknown;
            identified = false;
            using (SafeFileHandle handle = OpenReceiver(path))
            {
                if (handle.IsInvalid) return MouseBatteryReader.ClassifyFailure(Marshal.GetLastWin32Error(), false, DeviceName);
                Stopwatch clock = Stopwatch.StartNew();
                byte[] reply;
                BatteryRead result = Identify(handle, clock);
                if (result != BatteryRead.Ok) return result;
                identified = true;
                result = Query(handle, clock, Request(0, 0, 0x10, 4), out reply);
                if (result != BatteryRead.Ok) return result;
                byte batteryIndex = reply[4];
                if (batteryIndex == 0) return BatteryRead.Unsupported;
                result = Query(handle, clock, Request(batteryIndex, 0, 0, 0), out reply);
                if (result != BatteryRead.Ok) return result;
                byte[] capabilities = reply;
                result = Query(handle, clock, Request(batteryIndex, 1, 0, 0), out reply);
                if (result != BatteryRead.Ok) return result;
                percent = ParsePercent(capabilities, reply);
                if (percent == MouseBattery.Unknown)
                {
                    if ((capabilities[5] & 2) == 0) return BatteryRead.Unsupported;
                    throw new IOException("The G305 mouse returned an invalid battery status.");
                }
                return BatteryRead.Ok;
            }
        }

        private static BatteryRead Query(SafeFileHandle handle, Stopwatch clock, byte[] request, out byte[] reply)
        {
            reply = null;
            BatteryRead result = MouseBatteryReader.Transfer(true, handle, request, clock, DeviceName);
            if (result != BatteryRead.Ok) return result;
            for (int attempt = 0; attempt < 16; attempt++)
            {
                byte[] candidate = new byte[ReportLength];
                result = MouseBatteryReader.Transfer(false, handle, candidate, clock, DeviceName);
                if (result != BatteryRead.Ok) return result;
                if (!Matches(candidate, request)) continue;
                result = ClassifyReply(candidate);
                if (result != BatteryRead.Ok) return result;
                reply = candidate;
                return BatteryRead.Ok;
            }
            return BatteryRead.Asleep;
        }
    }
}
