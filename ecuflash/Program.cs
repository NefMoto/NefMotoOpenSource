/*
Nefarious Motorsports ME7 ECU Flasher
Copyright (C) 2026  Nefarious Motorsports Inc

This program is free software: you can redistribute it and/or modify
it under the terms of the GNU General Public License as published by
the Free Software Foundation, either version 3 of the License, or
(at your option) any later version.

This program is distributed in the hope that it will be useful,
but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
GNU General Public License for more details.

You should have received a copy of the GNU General Public License
along with this program.  If not, see <http://www.gnu.org/licenses/>.

Contact by Email: nyet@nyet.org
*/

using System.Diagnostics;
using System.Reflection;
using System.Xml.Serialization;

using Communication;
using Shared;

namespace Ecuflash
{
    public static class Program
    {
        const uint DefaultKwpBaud = 124800;
        const uint DefaultBootmodeBaud = 57600;
        const int OperationWaitMinutes = 60;
        const int PercentColumns = 4;
        static int LineColumns = PercentColumns;

        static readonly object LogLock = new object();
        static bool PercentOnLine;
        static bool PercentFinished;
        static readonly uint[] KnownBaudRates = { 9600, 10400, 38400, 52800, 124800 };
        static bool Force;
        static int Verbosity;
        static bool DebugTrace;
        static Stopwatch? CommandClock;

        static readonly (int Bytes, string Name, string Word)[] SizeLayouts =
        {
            (1024 * 1024, "29F800BB", "1m"),
            (512 * 1024, "29F400BB", "512k"),
            (256 * 1024, "29F200", "256k"),
        };

        public static int Main(string[] args)
        {
            if (args.Any(arg => arg == "--help"))
            {
                Help(Console.Out);
                return 0;
            }

            if ((args.Length == 0) || args.Any(arg => (arg == "-h") || (arg == "-?")))
            {
                Usage(Console.Out);
                return 0;
            }

            foreach (string arg in args)
            {
                if ((arg == "-V") || (arg == "--version"))
                {
                    Console.WriteLine("ecuflash " + VersionText());
                    return 0;
                }
            }

            if (!TryParse(args, out Request? request, out string? error))
            {
                if (HasVerbose(args))
                {
                    Err("ecuflash " + VersionText());
                }

                if (!string.IsNullOrEmpty(error))
                {
                    Error("ecuflash: " + error);
                }

                Error("Try 'ecuflash -h' for usage.");
                return 2;
            }

            Verbosity = request!.Verbosity;
            DebugTrace = request.Debug;
            DeviceManager.LogMessage = LogStatus;
            if (Verbosity > 0)
            {
                Err("ecuflash " + VersionText());
            }
            if (request.UsbList)
            {
                return ListUsb();
            }

            if (request.LayoutList)
            {
                return ListLayouts();
            }

            int status;
            var started = Stopwatch.StartNew();
            CommandClock = started;
            try
            {
                status = Run(request);
            }
            finally
            {
                // A line still open stopped short of 100%. Finish it before the prompt.
                FinishRewrittenLine();
            }

            Err("Elapsed " + FormatElapsed(started.Elapsed) + ".");
            return status;
        }

        static int Run(Request request)
        {
            Force = request.Force;
            if (request.Info)
            {
                return RunInfo(request);
            }

            if (request.TimingWake)
            {
                return RunTimingWake(request);
            }

            if (request.DtcObd)
            {
                return RunObdDtc(request);
            }

            if (request.DtcRead || request.DtcClear)
            {
                return RunDtc(request);
            }

            if (request.ImmoOff || request.LockoutClear)
            {
                return RunEepromEdit(request);
            }

            if (request.EepromRead || request.EepromWrite)
            {
                return RunEeprom(request);
            }

            if (request.Reset)
            {
                return RunBootmodeReset(request);
            }

            if (request.OnChip)
            {
                return RunOnChip(request);
            }

            byte[]? image = null;
            if (request.InputPath != null)
            {
                if (!File.Exists(request.InputPath))
                {
                    Error("Image file was not found: " + request.InputPath);
                    return 2;
                }

                image = File.ReadAllBytes(request.InputPath);
                request.M38M59FileLength = image.Length;
            }

            if (request.Kwp && request.Diff && !request.Read && M38M59.Matches(image))
            {
                Error("Diff write does not apply to an M3.8.x/M5.9.2 file. Nothing was sent.");
                return 1;
            }

            MemoryLayout? layout = null;
            bool m38m59 = request.Kwp && !request.Read && !request.Diff && !request.Cal && !request.HeldEeprom
                && M38M59.Matches(image);
            request.M38M59File = m38m59;
            if (request.DryRun && !m38m59)
            {
                Error("--dry-run applies to an M3.8.x/M5.9.2 kwp write full. Nothing was sent.");
                return 1;
            }

            if (request.Kwp && !m38m59 && !request.Cal && !request.HeldEeprom && !KwpReadWithoutLayout(request))
            {
                if (!TryLoadKwpLayout(request, image, out layout))
                {
                    return 2;
                }
            }

            if (!request.Verify && !Confirm(request))
            {
                Error("Cancelled. Nothing was sent.");
                return 1;
            }

            DeviceInfo? device = ClaimDevice(request, out int selectStatus);
            if (device == null)
            {
                return selectStatus;
            }

            if (request.M38M59File)
            {
                return RunM38M59(request, device, image);
            }

            if (request.Kwp)
            {
                return RunKwp(request, device, layout, image);
            }

            return RunBootmode(request, device, image);
        }

        static int RunM38M59(Request request, DeviceInfo device, byte[]? image)
        {
            if ((image == null) || (image.Length == 0))
            {
                Error("The file was not read. No speed byte was sent.");
                return 2;
            }

            uint selected = request.HasBaud ? request.Baud : 0;
            Progress(M38M59Wake.Line(request.Slow, selected) + (request.DryRun ? " The speed byte is not sent." : ""));
            foreach (DeviceInfo candidate in OpenCandidates(device))
            {
                int status = M38M59Once(request, candidate, image, FirstWakeFlashCodec.ProgrammingBaud(selected), out bool opened);
                if (opened)
                {
                    return status;
                }
            }

            Error("Init did not start. No speed byte was sent.");
            return 1;
        }

        static int M38M59Once(Request request, DeviceInfo device, byte[] image, uint baud, out bool opened)
        {
            opened = false;
            bool slow = request.Slow;
            string method = slow ? "Slow" : "Fast";
            var kwp = new KWP2000Interface(LogStatus);
            HookPrompts(kwp);
            using var connected = new ManualResetEvent(false);
            using var terminated = new ManualResetEvent(false);
            WatchConnection(kwp, connected, terminated);
            kwp.SelectedDeviceInfo = device;
            byte[] addresses = M38M59Wake.Addresses;
            for (int i = 0; i < addresses.Length; i++)
            {
                byte address = addresses[i];
                if ((i > 0) && !WaitForSendThread(kwp))
                {
                    Error("Init did not start. No speed byte was sent.");
                    return 1;
                }

                connected.Reset();
                terminated.Reset();
                Log(1, "Opening " + OpenLabel(device) + ". " + method + " init address 0x" + address.ToString("X2") + ".");
                if (!M38M59Wake.Start(kwp, slow, address))
                {
                    opened = kwp.IsDeviceOpen();
                    if (opened)
                    {
                        Error("Init did not start. No speed byte was sent.");
                    }

                    return 1;
                }

                opened = true;
                var until = DateTime.UtcNow.AddSeconds(slow ? 120 : 60);
                bool up = false;
                while (DateTime.UtcNow < until)
                {
                    if (kwp.ConnectionStatus == CommunicationInterface.ConnectionStatusType.Connected)
                    {
                        up = true;
                        break;
                    }

                    int left = (int)(until - DateTime.UtcNow).TotalMilliseconds;
                    if ((left <= 0) || terminated.WaitOne(Math.Min(left, 200)))
                    {
                        break;
                    }
                }

                if (!up)
                {
                    bool ended = kwp.ConnectionStatus == CommunicationInterface.ConnectionStatusType.CommunicationTerminated;
                    if (ended && ((i + 1) < addresses.Length))
                    {
                        Progress("0x" + address.ToString("X2") + " was silent. Trying 0x" + addresses[i + 1].ToString("X2") + ".");
                        continue;
                    }

                    Error(ended
                        ? "Both addresses were silent. No speed byte was sent."
                        : "The wake was not answered. No speed byte was sent.");
                    ReleaseKwp(kwp, terminated);
                    return 1;
                }

                if (M38M59Wake.IsKwp1281(kwp))
                {
                    Error("Pin 43 is off. No speed byte was sent.");
                    ReleaseKwp(kwp, terminated);
                    return 1;
                }

                var operation = new FirstWakeFlashOperation(kwp, image, baud);
                if (request.DryRun)
                {
                    operation.StopBeforeSpeedByte();
                }

                string label = request.DryRun ? "Reading idents." : "Writing ECU flash memory.";
                bool success = WaitForOperation(operation, label, () => ReleaseKwp(kwp, terminated));
                if (!string.IsNullOrEmpty(operation.ResultText))
                {
                    Progress(operation.ResultText);
                }

                ReleaseKwp(kwp, terminated);
                return success ? 0 : 1;
            }

            Error("Both addresses were silent. No speed byte was sent.");
            return 1;
        }

        static bool WaitForSendThread(KWP2000Interface kwp)
        {
            var until = DateTime.UtcNow.AddSeconds(5);
            while (kwp.IsSendReceiveThreadRunning() && (DateTime.UtcNow < until))
            {
                Thread.Sleep(50);
            }

            return !kwp.IsSendReceiveThreadRunning();
        }

        static int RunInfo(Request request)
        {
            DeviceInfo? device = ClaimDevice(request, out int selectStatus);
            if (device == null)
            {
                return selectStatus;
            }

            if (request.Kwp)
            {
                return RunKwpInfo(request, device);
            }

            return RunBootmodeInfo(request, device);
        }

        static int RunTimingWake(Request request)
        {
            DeviceInfo? device = ClaimDevice(request, out int selectStatus);
            if (device == null)
            {
                return selectStatus;
            }

            Progress("Fast init 0x11. 10 85 50, then timing limits, then the ident list. Erase does not start.");
            Log(1, "Opening " + OpenLabel(device) + ". Fast init address 0x11.");
            var kwp = new KWP2000Interface(LogStatus);
            HookPrompts(kwp);
            using var connected = new ManualResetEvent(false);
            using var terminated = new ManualResetEvent(false);
            WatchConnection(kwp, connected, terminated);
            kwp.SelectedDeviceInfo = device;
            kwp.NumConnectionAttempts = 1;
            kwp.FastInitUseConnectAddressOnly = true;
            bool started = kwp.ConnectToECUFastInit(KWP2000AddressMode.Physical, KWP2000Interface.DEFAULT_ECU_SLOWINIT_KWP2000_ADDRESS);
            if (!started)
            {
                Error("Fast init did not start. No speed byte was sent.");
                return 1;
            }

            var until = DateTime.UtcNow.AddSeconds(60);
            bool up = false;
            while (DateTime.UtcNow < until)
            {
                if (kwp.ConnectionStatus == CommunicationInterface.ConnectionStatusType.Connected)
                {
                    up = true;
                    break;
                }

                int left = (int)(until - DateTime.UtcNow).TotalMilliseconds;
                if ((left <= 0) || terminated.WaitOne(Math.Min(left, 200)))
                {
                    break;
                }
            }

            if (!up)
            {
                Error("Fast init was not answered. No speed byte was sent.");
                ReleaseKwp(kwp, terminated);
                return 1;
            }

            var operation = FirstWakeFlashOperation.CreateProbe(kwp, FirstWakeFlashCodec.FastSpeed, false);
            operation.ReadIdentsAfterTimingLimits();
            bool success = WaitForOperation(operation, "Reading idents after timing limits.", () => ReleaseKwp(kwp, terminated), showPercent: false);
            Result("KWP2000 Identification");
            foreach (string line in operation.IdentLines)
            {
                Result("  " + line);
            }

            if (!string.IsNullOrEmpty(operation.ResultText))
            {
                Progress(operation.ResultText);
            }

            ReleaseKwp(kwp, terminated);
            return success ? 0 : 1;
        }

        static int RunOnChip(Request request)
        {
            string low = request.OutputPath!;
            string high = request.InputPath!;
            if (File.Exists(low))
            {
                Error("File already exists: " + Path.GetFullPath(low) + ". Pass a different output file name.");
                return 1;
            }

            if (File.Exists(high))
            {
                Error("File already exists: " + Path.GetFullPath(high) + ". Pass a different output file name.");
                return 1;
            }

            return RunOnDevice(request, device => WithBoot(request, device, boot => FinishOnChip(boot, low, high)));
        }

        static int FinishOnChip(BootstrapInterface boot, string lowPath, string highPath)
        {
            if (!boot.TryReadF27xIdentification(out F27xIdentification.Chip chip))
            {
                Error("On-chip identification was not read.");
                return 1;
            }

            Progress(chip.Summary());
            if (!chip.Known)
            {
                Error(chip.Reason + ".");
                return 1;
            }

            if (chip.IncludesXflash)
            {
                if (!boot.TryEnableXflash(chip.Xpercon))
                {
                    Error("XFLASH was not enabled. The read stopped before 0x090000.");
                    return 1;
                }
            }
            else if (!boot.OnChipRomIsEnabled())
            {
                Error("On-chip flash is not mapped.");
                return 1;
            }

            if (!boot.ReadCpuMemory(BootstrapInterface.OnChipLowAddress, BootstrapInterface.OnChipLowSize, out byte[] low)
                || (low == null)
                || !boot.ReadCpuMemory(BootstrapInterface.OnChipHighAddress, chip.HighSize, out byte[] high)
                || (high == null))
            {
                Error("On-chip read failed.");
                return 1;
            }

            if (!SaveImmoBytes(lowPath, low) || !SaveImmoBytes(highPath, high))
            {
                return 1;
            }

            return 0;
        }

        static int RunBootmodeReset(Request request)
        {
            DeviceInfo? device = ClaimDevice(request, out int selectStatus);
            if (device == null)
            {
                return selectStatus;
            }

            return WithBoot(request, device, boot =>
            {
                if (!boot.TrySoftwareReset())
                {
                    Error("Software reset was not sent.");
                    return 1;
                }

                Progress("Software reset sent. The port is closed. The boot pin chooses what starts.");
                Progress("Pin held: the chip waits for the loader. Pin released: the chip starts from flash.");
                return 0;
            });
        }

        static DeviceInfo? ClaimDevice(Request request, out int status)
        {
            if (Process.GetProcessesByName("ECUFlasher").Length > 0)
            {
                Error("ECUFlasher is running. Close it. It owns the USB serial device.");
                status = 1;
                return null;
            }

            return SelectDevice(request.UsbIndex, out status);
        }

        static void WatchConnection(CommunicationInterface comm, ManualResetEvent connected, ManualResetEvent terminated)
        {
            comm.ConnectionStatusChangedEvent += (c, status, willReconnect) =>
            {
                if (status == CommunicationInterface.ConnectionStatusType.Connected)
                {
                    connected.Set();
                }

                if (status == CommunicationInterface.ConnectionStatusType.CommunicationTerminated)
                {
                    terminated.Set();
                }
            };
        }

        static int WithKwp(Request request, DeviceInfo device, Func<KWP2000Interface, ManualResetEvent, int> body)
        {
            Log(1, "Session baud list: " + string.Join(", ", SessionBaudRates(request.Baud)) + ".");
            foreach (DeviceInfo candidate in OpenCandidates(device))
            {
                int status = KwpOnce(request, candidate, body, out bool opened);
                if (opened)
                {
                    return status;
                }
            }

            Error((request.Slow ? "Slow" : "Fast") + " init did not start.");
            return 1;
        }

        static int KwpOnce(Request request, DeviceInfo device, Func<KWP2000Interface, ManualResetEvent, int> body, out bool opened)
        {
            opened = false;
            string initName = request.Slow ? "Slow" : "Fast";
            Log(1, "Opening " + OpenLabel(device) + ". " + initName + " init.");

            var kwp = new KWP2000Interface(LogStatus);
            HookPrompts(kwp);
            using var connected = new ManualResetEvent(false);
            using var terminated = new ManualResetEvent(false);
            WatchConnection(kwp, connected, terminated);
            kwp.SelectedDeviceInfo = device;
            if (request.Slow)
            {
                // A dialogue left open ignores the first 5-baud address.
                // Three attempts is the GUI connect retry.
                kwp.NumConnectionAttempts = KWP2000SettingsDefaults.NumConnectionAttempts;
            }

            byte connectAddress = request.Slow
                ? KWP2000Interface.DEFAULT_ECU_SLOWINIT_KWP1281_ADDRESS
                : KWP2000Interface.DEFAULT_ECU_FASTINIT_KWP2000_PHYSICAL_ADDRESS;
            bool started = request.Slow
                ? kwp.ConnectToECUSlowInit(connectAddress)
                : kwp.ConnectToECUFastInit(KWP2000AddressMode.Physical, connectAddress);
            if (!started)
            {
                opened = kwp.IsDeviceOpen();
                if (opened)
                {
                    Error(initName + " init did not start.");
                }

                return 1;
            }

            opened = true;

            int connectSeconds = request.Slow ? 120 : 60;
            var until = DateTime.UtcNow.AddSeconds(connectSeconds);
            bool up = false;
            while (DateTime.UtcNow < until)
            {
                if (kwp.ConnectionStatus == CommunicationInterface.ConnectionStatusType.Connected)
                {
                    up = true;
                    break;
                }

                int left = (int)(until - DateTime.UtcNow).TotalMilliseconds;
                if ((left <= 0) || terminated.WaitOne(Math.Min(left, 200)))
                {
                    break;
                }
            }

            if (!up)
            {
                Error(initName + " init was not answered.");
                if (!request.Slow && (request.Info || request.DtcRead || request.DtcClear))
                {
                    Error("Pass --slow.");
                }

                ReleaseKwp(kwp, terminated);
                return 1;
            }

            try
            {
                return body(kwp, terminated);
            }
            finally
            {
                ReleaseKwp(kwp, terminated);
            }
        }

        static int WithBoot(Request request, DeviceInfo device, Func<BootstrapInterface, int> body)
        {
            Log(1, "The ECU must already be in boot mode.");
            foreach (DeviceInfo candidate in OpenCandidates(device))
            {
                int status = BootOnce(request, candidate, body, out bool opened);
                if (opened)
                {
                    return status;
                }
            }

            Error("Boot mode connection did not start.");
            return 1;
        }

        static int BootOnce(Request request, DeviceInfo device, Func<BootstrapInterface, int> body, out bool opened)
        {
            opened = false;
            uint baud = request.HasBaud ? request.Baud : DefaultBootmodeBaud;
            Log(1, "Opening " + OpenLabel(device) + " at " + baud + ".");

            var boot = new BootstrapInterface(LogStatus);
            HookPrompts(boot);
            using var connected = new ManualResetEvent(false);
            using var terminated = new ManualResetEvent(false);
            WatchConnection(boot, connected, terminated);
            boot.SelectedDeviceInfo = device;
            if (!boot.OpenConnection(baud))
            {
                opened = boot.IsDeviceOpen();
                if (opened)
                {
                    boot.CloseConnection();
                    Error("Boot mode connection did not start.");
                }

                return 1;
            }

            opened = true;

            if (WaitHandle.WaitAny(new WaitHandle[] { connected, terminated }, TimeSpan.FromSeconds(30)) != 0)
            {
                Error("Boot mode did not answer.");
                CloseBoot(boot);
                return 1;
            }

            try
            {
                return body(boot);
            }
            finally
            {
                CloseBoot(boot);
            }
        }

        static int RunKwpInfo(Request request, DeviceInfo device)
        {
            return WithKwp(request, device, (kwp, terminated) =>
            {
                if (kwp.IsHeldKWP1281Session)
                {
                    if (!FinishHeldIdent(kwp))
                    {
                        return 1;
                    }

                    return FinishTitledLines("KWP1281 Identification", kwp.HeldConnectLines(), request.OutputPath, "ECU info entries");
                }

                if (!kwp.StandardSessionNoted)
                {
                    var probe = new StandardSessionProbeOperation(kwp);
                    WaitForOperation(probe, "Checking the standard session.", () => ReleaseKwp(kwp, terminated), showPercent: false, statusLevel: 1);
                    if (kwp.ConnectionStatus != CommunicationInterface.ConnectionStatusType.Connected)
                    {
                        return 1;
                    }
                }

                if (kwp.StandardSessionCode == (byte)KWP2000ResponseCode.SubFunctionNotSupported_InvalidFormat)
                {
                    return ReadInfoAfterRefusal(request, kwp, terminated);
                }

                return ReadMe7Info(request, kwp, terminated);
            });
        }

        static int ReadInfoAfterRefusal(Request request, KWP2000Interface kwp, ManualResetEvent terminated)
        {
            var part = SendIdent(kwp, terminated, KWP2000IdentificationOption.vehicleManufacturerSparePartNumber);
            if (kwp.ConnectionStatus != CommunicationInterface.ConnectionStatusType.Connected)
            {
                return 1;
            }

            if (KwpInfoIdent.UseMe7Read(part.Answered, part.NegativeCode))
            {
                Log(1, "1A 87 answered. Reading the ME7 idents.");
            }
            else if (KwpInfoIdent.ReadCalibrationIdent(part.Answered, part.NegativeCode))
            {
                Progress("1A 87 was refused with 7F 1A 12. The session stays open.");
            }
            else
            {
                Error("1A 87 was not answered. The session was not opened again.");
                return 1;
            }

            return ReadMe7Info(request, kwp, terminated);
        }

        static OneIdentOperation SendIdent(KWP2000Interface kwp, ManualResetEvent terminated, KWP2000IdentificationOption option)
        {
            var ident = new OneIdentOperation(kwp, (byte)option);
            WaitForOperation(ident, "Reading 1A " + ((byte)option).ToString("X2") + ". One send.", () => ReleaseKwp(kwp, terminated), showPercent: false);
            return ident;
        }

        static int ReadMe7Info(Request request, KWP2000Interface kwp, ManualResetEvent terminated)
        {
            var operation = new ReadAllECUIdentificationOptionsOperation(kwp, SessionBaudRates(request.Baud), KWP2000DiagnosticSessionType.StandardSession);
            bool success = WaitForOperation(operation, "Reading all ECU info.", () => ReleaseKwp(kwp, terminated), showPercent: false, statusLevel: 1);
            if (!success)
            {
                Error("Reading all ECU info failed.");
                return 1;
            }

            return PrintKwpInfo(operation.ECUInfo, request.OutputPath);
        }

        static int PrintKwpInfo(KWP2000IdentificationInfo identInfo, string? outputPath)
        {
            if (identInfo.IdentOptionData.Count == 0)
            {
                Progress("No ECU info read.");
                return FinishTitledLines("KWP2000 Identification", new List<string>(), outputPath, "ECU info entries");
            }

            List<string> lines = identInfo.OptionLines(out bool ramProgram);
            int status = FinishTitledLines("KWP2000 Identification", lines, outputPath, "ECU info entries");
            if (ramProgram)
            {
                Progress(KWP2000RamProgramIdent.UserStatusMessage);
            }

            return status;
        }

        static int RunBootmodeInfo(Request request, DeviceInfo device)
        {
            return WithBoot(request, device, boot =>
            {
                Progress("Reading bootmode ECU information...");
                var entries = BootmodeEcuInfo.Read(boot);
                var lines = new List<string>();
                foreach (BootmodeEcuInfo.Entry entry in entries)
                {
                    lines.Add(entry.Name + ": " + entry.Value);
                }

                return FinishProductLines(lines, request.OutputPath, "bootmode ECU info entries");
            });
        }

        static int FinishTitledLines(string title, IReadOnlyList<string> lines, string? outputPath, string label)
        {
            IReadOnlyList<string> body = lines ?? new List<string>();
            var titled = new List<string> { title };
            titled.AddRange(body);

            if (outputPath != null)
            {
                return SaveLines(outputPath, titled, label) ? 0 : 1;
            }

            Result(title);
            return FinishProductLines(body, null, label);
        }

        static int FinishProductLines(IReadOnlyList<string> lines, string? outputPath, string label)
        {
            if (outputPath != null)
            {
                return SaveLines(outputPath, lines, label) ? 0 : 1;
            }

            foreach (string line in lines)
            {
                foreach (string row in line.Split('\n'))
                {
                    Result("  " + row);
                }
            }

            return 0;
        }

        static int RunDtc(Request request)
        {
            return RunOnDevice(request, device => WithKwp(request, device, (kwp, terminated) =>
            {
                if (kwp.IsHeldKWP1281Session)
                {
                    return FinishHeldDtcs(kwp, request.DtcClear, request.OutputPath);
                }

                if (!KWP2000Operation.DtcAllowed(kwp.CurrentDiagnosticSessionType))
                {
                    Error("ECU is in a programming session. Turn the ignition off first.");
                    return 1;
                }

                uint[] baudRates = SessionBaudRates(request.Baud);
                var probe = new StandardSessionProbeOperation(kwp);
                bool probed = WaitForOperation(probe, "Checking the standard session.", () => ReleaseKwp(kwp, terminated), showPercent: false, statusLevel: 1);
                if (!probed)
                {
                    Error(request.DtcClear ? "Clearing ECU diagnostic information failed." : "Reading all ECU DTCs failed.");
                    return 1;
                }

                if (kwp.StandardSessionCode == (byte)KWP2000ResponseCode.SubFunctionNotSupported_InvalidFormat)
                {
                    var part = SendIdent(kwp, terminated, KWP2000IdentificationOption.vehicleManufacturerSparePartNumber);
                    if (kwp.ConnectionStatus != CommunicationInterface.ConnectionStatusType.Connected)
                    {
                        return 1;
                    }

                    if (KwpInfoIdent.ReadCalibrationIdent(part.Answered, part.NegativeCode))
                    {
                        Error("M3/M5 OTP does not support DTC.");
                        return 1;
                    }
                }

                if (request.DtcClear)
                {
                    var clear = new ClearDiagnosticInformationOperation(kwp, baudRates);
                    bool cleared = WaitForOperation(clear, "Clearing ECU diagnostic information.", () => ReleaseKwp(kwp, terminated));
                    EmitOutcome(cleared,
                        cleared
                            ? "Clearing ECU diagnostic information succeeded."
                            : "Clearing ECU diagnostic information failed.");
                    return cleared ? 0 : 1;
                }

                var read = new ReadDiagnosticTroubleCodesOperation(kwp, baudRates);
                bool success = WaitForOperation(read, "Reading all ECU DTCs.", () => ReleaseKwp(kwp, terminated));
                if (!success)
                {
                    Error("Reading all ECU DTCs failed.");
                    return 1;
                }

                return FinishDtcRead(read.DTCsRead, read.ExpectedNumDTCs, request.OutputPath);
            }));
        }

        static int RunObdDtc(Request request)
        {
            DeviceInfo? device = ClaimDevice(request, out int status);
            if (device == null)
            {
                return status;
            }

            Log(1, "Opening " + OpenLabel(device) + ". Address 0x33.");
            var kwp = new KWP2000Interface(LogStatus);
            HookPrompts(kwp);
            kwp.SelectedDeviceInfo = device;
            kwp.NumConnectionAttempts = 1;
            if (!kwp.ReadObdStoredDtcs(out IReadOnlyList<ushort> codes))
            {
                Error("Reading ECU DTCs failed.");
                return 1;
            }

            if (codes == null)
            {
                Error("Reading ECU DTCs failed.");
                return 1;
            }

            var dtcs = new List<KWP2000DTCInfo>();
            foreach (ushort code in codes)
            {
                dtcs.Add(new KWP2000DTCInfo { DTC = code, Status = 0 });
            }

            return FinishDtcRead(dtcs, dtcs.Count, request.OutputPath);
        }

        static bool FinishHeldIdent(KWP2000Interface kwp)
        {
            using var done = new ManualResetEvent(false);
            bool ok = false;
            kwp.RequestHeldKWP1281Ident(success =>
            {
                ok = success;
                try
                {
                    done.Set();
                }
                catch (ObjectDisposedException)
                {
                }
            });

            if (!done.WaitOne(TimeSpan.FromMinutes(OperationWaitMinutes)))
            {
                Error("The operation did not finish within " + OperationWaitMinutes + " minutes.");
                return false;
            }

            if (!ok)
            {
                Error("KWP1281 ident blocks were not read.");
                return false;
            }

            return true;
        }

        static int FinishHeldDtcs(KWP2000Interface kwp, bool clear, string? outputPath)
        {
            Progress(clear ? "Clearing ECU DTCs." : "Reading ECU DTCs.");
            using var done = new ManualResetEvent(false);
            bool ok = false;
            string report = "";
            kwp.RequestHeldKWP1281Dtcs(clear, (success, text) =>
            {
                ok = success;
                report = text ?? "";
                try
                {
                    done.Set();
                }
                catch (ObjectDisposedException)
                {
                }
            });

            if (!done.WaitOne(TimeSpan.FromMinutes(OperationWaitMinutes)))
            {
                Error("The operation did not finish within " + OperationWaitMinutes + " minutes.");
                return 1;
            }

            if (!ok)
            {
                Error("DTC request failed. " + report);
                return 1;
            }

            if (clear)
            {
                Progress(string.IsNullOrEmpty(report) ? "Clearing ECU DTCs succeeded." : report);
                return 0;
            }

            var held = KWP1281CalibrationRead.ParseFaultReport(report);
            return FinishDtcRead(held, held.Count, outputPath);
        }

        static int FinishDtcRead(IEnumerable<KWP2000DTCInfo> dtcs, int expected, string? outputPath)
        {
            var lines = new List<string>();
            foreach (KWP2000DTCInfo dtc in dtcs)
            {
                lines.Add(dtc.DisplayLine());
            }

            if (lines.Count == 0)
            {
                Progress("No DTCs.");
            }

            return FinishProductLines(lines, outputPath, "DTCs");
        }

        static bool SaveLines(string path, IReadOnlyList<string> lines, string label)
        {
            try
            {
                string text = (lines.Count == 0) ? "" : string.Join("\n", lines) + "\n";
                File.WriteAllText(path, text);
            }
            catch (Exception ex)
            {
                Error("The read finished, but the file was not saved: " + ex.Message);
                return false;
            }

            Progress("Wrote " + lines.Count + " " + label + " to " + Path.GetFullPath(path) + ".");
            return true;
        }

        static int RunEepromEdit(Request request)
        {
            return RunOnDevice(request, device => WithBoot(request, device, boot => FinishEepromEdit(request, boot)));
        }

        static int RunOnDevice(Request request, Func<DeviceInfo, int> body)
        {
            DeviceInfo? device = ClaimDevice(request, out int status);
            return device == null ? status : body(device);
        }

        static int FinishEepromEdit(Request request, BootstrapInterface boot)
        {
            if (!ResolveEepromSettings(request, boot, " Chip was not written.", out BootstrapInterface.BootmodeEepromSettings settings, out string part))
            {
                return 1;
            }

            var read = new BootmodeReadEepromOperation(boot, settings);
            bool readOk = WaitForOperation(read, "Reading EEPROM.", () => CloseBoot(boot));
            if (!readOk || (read.ReadMemory == null) || (read.ReadMemory.RawData == null))
            {
                Error("Reading EEPROM failed. Chip was not written.");
                return 1;
            }

            byte[] original = (byte[])read.ReadMemory.RawData.Clone();
            if ((uint)original.Length != settings.Size)
            {
                Error("EEPROM read is " + original.Length + " bytes. Preset is " + settings.Size + " bytes. Chip was not written.");
                return 1;
            }

            if (!request.LockoutClear)
            {
                string advice = Me7Eeprom95040Checksum.ImmoPartAdvice(part, original);
                if (advice != null)
                {
                    Error(advice + " Chip was not written.");
                    return 1;
                }
            }

            byte[] image = (byte[])original.Clone();
            EepromEditResult result = ApplyEepromEdit(request, image, part);
            if (result != EepromEditResult.Applied)
            {
                bool already = result == EepromEditResult.AlreadyDone;
                EmitOutcome(already, EepromEditSkipMessage(request, already));
                if ((request.OutputPath != null) && !SaveImmoBytes(request.OutputPath, original))
                {
                    return 1;
                }

                return already ? 0 : 1;
            }

            string backupPath = request.OutputPath ?? DefaultEepromEditBackupName(request, part);
            if (!SaveImmoBytes(backupPath, original))
            {
                Error("Chip was not written.");
                return 1;
            }

            bool verify = !request.NoVerify;
            var write = new BootmodeWriteEepromOperation(boot, settings, image, verify);
            bool wrote = WaitForOperation(write, "Writing EEPROM.", () => CloseBoot(boot));
            if (!wrote)
            {
                Error("Writing EEPROM failed. The backup from before the edit is " + Path.GetFullPath(backupPath) + ".");
                return 1;
            }

            string done = request.LockoutClear ? "Lockout cleared." : "Immo off.";
            Progress(verify ? done + " Written and verified." : done + " Written (not verified).");
            return 0;
        }

        static EepromEditResult ApplyEepromEdit(Request request, byte[] image, string part)
        {
            if (request.LockoutClear)
            {
                Me7Eeprom95040Page3031.Result result = Me7Eeprom95040Page3031.TryResetLockout(image);
                if (result == Me7Eeprom95040Page3031.Result.Applied)
                {
                    return EepromEditResult.Applied;
                }

                return result == Me7Eeprom95040Page3031.Result.AlreadyDone
                    ? EepromEditResult.AlreadyDone
                    : EepromEditResult.Refused;
            }

            Me7Eeprom95040Immo.Result immo = part != "95040"
                ? Me7Eeprom95P08Immo.TryDisable(image)
                : Me7Eeprom95040Immo.TryDisable(image);
            if (immo == Me7Eeprom95040Immo.Result.Applied)
            {
                return EepromEditResult.Applied;
            }

            return immo == Me7Eeprom95040Immo.Result.AlreadyOff
                ? EepromEditResult.AlreadyDone
                : EepromEditResult.Refused;
        }

        static string EepromEditSkipMessage(Request request, bool already)
        {
            if (request.LockoutClear)
            {
                return already
                    ? "Lockout bytes are already 00 00. Chip was not written."
                    : "Lockout edit refused. Chip was not written.";
            }

            return already
                ? "Immo is already off. Chip was not written."
                : "Immo status byte is not 0x01. Chip was not written.";
        }

        static bool SaveImmoBytes(string path, byte[] data)
        {
            if (File.Exists(path))
            {
                Error("File already exists: " + Path.GetFullPath(path) + ". Pass a different output file name.");
                return false;
            }

            try
            {
                File.WriteAllBytes(path, data);
            }
            catch (Exception ex)
            {
                Error("The file was not saved: " + ex.Message);
                return false;
            }

            Progress("Wrote " + data.Length + " bytes to " + Path.GetFullPath(path) + ".");
            return true;
        }

        static string DefaultEepromEditBackupName(Request request, string part)
        {
            string kind = request.LockoutClear ? "lockout" : "immo";
            return "eeprom-" + part.ToLowerInvariant() + "-before-" + kind + ".bin";
        }

        enum EepromEditResult
        {
            Applied,
            AlreadyDone,
            Refused
        }

        static int RunEeprom(Request request)
        {
            byte[]? image = null;
            if (request.EepromWrite)
            {
                if (!File.Exists(request.InputPath))
                {
                    Error("Image file was not found: " + request.InputPath);
                    return 2;
                }

                image = File.ReadAllBytes(request.InputPath!);
                if (request.EepromPart != null)
                {
                    BootstrapInterface.BootmodeEepromSettings settings = EepromSettings(request);
                    if ((uint)image.Length != settings.Size)
                    {
                        Error("EEPROM file is " + image.Length + " bytes. Preset is " + settings.Size + " bytes. Chip was not written.");
                        return 2;
                    }

                    if (!ConfirmEepromWrite(request, EepromPreset(request)))
                    {
                        Error("Cancelled. Nothing was sent.");
                        return 1;
                    }
                }
            }

            return RunOnDevice(request, device => WithBoot(request, device, boot => FinishEeprom(request, boot, image)));
        }

        static int FinishEeprom(Request request, BootstrapInterface boot, byte[]? image)
        {
            string failureTail = request.EepromWrite ? " Chip was not written." : " File was not saved.";
            if (!ResolveEepromSettings(request, boot, failureTail, out BootstrapInterface.BootmodeEepromSettings settings, out string part))
            {
                return 1;
            }

            if (request.EepromWrite && (request.EepromPart == null))
            {
                if ((uint)image!.Length != settings.Size)
                {
                    Error("EEPROM file is " + image.Length + " bytes. Detected part is " + part + ", " + settings.Size + " bytes. Chip was not written.");
                    return 1;
                }

                if (!ConfirmEepromWrite(request, DetectedEepromText(part, settings)))
                {
                    Error("Cancelled. Chip was not written.");
                    return 1;
                }
            }

            if (request.EepromRead)
            {
                var read = new BootmodeReadEepromOperation(boot, settings);
                bool readOk = WaitForOperation(read, "Reading EEPROM.", () => CloseBoot(boot));
                if (!readOk || (read.ReadMemory == null) || (read.ReadMemory.RawData == null))
                {
                    Error("Reading EEPROM failed.");
                    return 1;
                }

                byte[] data = read.ReadMemory.RawData;
                if ((uint)data.Length != settings.Size)
                {
                    Error("EEPROM read is " + data.Length + " bytes. Preset is " + settings.Size + " bytes. File was not saved.");
                    return 1;
                }

                string[] summary = Me7Eeprom95040Fields.HasSummary(part)
                    ? Me7Eeprom95040Fields.FormatSummary(data)
                    : ((part == "24C02") || KWP1281CalibrationRead.IsImage(data))
                        ? KWP1281CalibrationRead.SummaryLines(data)
                        : new string[0];
                foreach (string line in summary)
                {
                    Progress(line);
                }

                string suspect = Me7Eeprom95040Checksum.ReadSuspectWarning(part, data);
                if (suspect != null)
                {
                    Progress(suspect);
                }
                else
                {
                    Me7Eeprom95040Checksum.ValidationResult checksum = Me7Eeprom95040Checksum.Validate(data);
                    if (checksum.AllChecksumPagesValid)
                    {
                        Progress(checksum.FormatStatusMessage(chip: part));
                    }
                }

                return SaveImmoBytes(request.OutputPath!, data) ? 0 : 1;
            }

            bool verify = !request.NoVerify;
            var write = new BootmodeWriteEepromOperation(boot, settings, image!, verify);
            bool wrote = WaitForOperation(write, "Writing EEPROM.", () => CloseBoot(boot));
            if (!wrote)
            {
                Error("Writing EEPROM failed.");
                return 1;
            }

            Progress(verify ? "EEPROM written and verified." : "EEPROM written (not verified).");
            return 0;
        }

        static bool ConfirmEepromWrite(Request request, string preset)
        {
            Prompt("This writes the physical EEPROM (" + preset + ").");
            Prompt("Immobilizer, VIN, and adaptations can change. The ECU must already be in boot mode.");
            if (request.Force)
            {
                Prompt("Continuing because --force was passed.");
                return true;
            }

            return ReadChoice(UserPromptType.OK_CANCEL) == UserPromptResult.OK;
        }

        static string EepromPreset(Request request)
        {
            string chip = WideImmo(request) ? "ME7.1.1 P6.3" : "ME7.5 P4.7";
            return chip + ", " + BootmodeEepromCatalog.DisplayNameFor(EepromSettings(request));
        }

        static string ImmoPart(Request request)
        {
            return request.EepromPart ?? "95040";
        }

        static bool WideImmo(Request request)
        {
            return ImmoPart(request) != "95040";
        }

        static BootstrapInterface.BootmodeEepromSettings EepromSettings(Request request)
        {
            if (!WideImmo(request))
            {
                return BootstrapInterface.BootmodeEepromSettings.ForMe75();
            }

            return BootmodeEepromCatalog.ToSettings(
                BootmodeEepromCatalog.FindChipSelect("ME7.1.1 P6.3"),
                BootstrapInterface.BootmodeEepromPeriph.SSC,
                BootmodeEepromCatalog.FindPart(false, ImmoPart(request)));
        }

        static bool ResolveEepromSettings(
            Request request,
            BootstrapInterface boot,
            string failureTail,
            out BootstrapInterface.BootmodeEepromSettings settings,
            out string part)
        {
            if (request.EepromPart != null)
            {
                settings = EepromSettings(request);
                part = ImmoPart(request);
                Log(1, "Preset: " + EepromPreset(request) + ".");
                return true;
            }

            if (!TryDetectEeprom(boot, out BootstrapInterface.BootmodeEepromSettings? detected, out string? detectedPart, out string? detectError)
                || (detected == null)
                || (detectedPart == null))
            {
                Error(detectError == BootmodeCpuId.RebootMessage ? failureTail.Trim() : detectError + failureTail);
                settings = BootstrapInterface.BootmodeEepromSettings.ForMe75();
                part = "";
                return false;
            }

            settings = detected;
            part = detectedPart;
            Progress(DetectedEepromText(part, settings));
            return true;
        }

        static string DetectedEepromText(string part, BootstrapInterface.BootmodeEepromSettings settings)
        {
            return part + " on P" + settings.PortNumber + "." + settings.PinNumber + ", " + settings.Size + " bytes";
        }

        static bool TryDetectEeprom(
            BootstrapInterface boot,
            out BootstrapInterface.BootmodeEepromSettings? settings,
            out string? part,
            out string? error)
        {
            settings = null;
            part = null;
            error = null;
            boot.TryReadF27xIdentification(out F27xIdentification.Chip chip);
            bool known = (chip != null) && chip.Known;
            bool c167cs = (chip != null) && chip.IsC167Cs;
            if (!BootmodeEepromDetect.TryChipSelect(known, boot.LastKnownDeviceID, c167cs, out byte port, out byte pin))
            {
                error = (boot.DeviceID == 0xAA) && (boot.LastKnownDeviceID == 0)
                    ? BootmodeCpuId.RebootMessage
                    : "Chip select was not detected. " + EepromPartFlagText;
                return false;
            }

            const ushort window = Me7Eeprom95040Checksum.EepromSize;
            if (!ReadFirstWindow(boot, ref port, ref pin, window, out BootstrapInterface.BootmodeEepromSettings type1, out byte[] type1Head, out error))
            {
                return false;
            }

            bool type1Valid = Me7Eeprom95040Checksum.ProbeWindowMatches(type1Head);
            byte[]? type1At512 = null;
            byte[]? type0Head = null;
            byte[]? type0At1024 = null;
            byte[]? type0At2048 = null;
            bool type0Valid = false;
            if (type1Valid)
            {
                if (!boot.ReadEepromWindow(type1, window, window, out type1At512, out _))
                {
                    error = EepromNotRead();
                    return false;
                }
            }
            else
            {
                BootstrapInterface.BootmodeEepromSettings type0 = ProbeSettings(port, pin, BootstrapInterface.BootmodeEepromType.Type95080To95320);
                if (!ReadType0Windows(boot, type0, window, out type0Head, out type0At1024, out type0At2048, out type0Valid, out error))
                {
                    return false;
                }
            }

            BootmodeEepromDetect.Kind kind = BootmodeEepromDetect.Choose(
                type1Valid,
                type1Head,
                type1At512,
                type0Valid,
                type0Head,
                type0At1024,
                type0At2048,
                out part);
            if ((kind == BootmodeEepromDetect.Kind.Part) && (part != null))
            {
                settings = BootmodeEepromDetect.Settings(part, port, pin);
                return true;
            }

            if (kind == BootmodeEepromDetect.Kind.LargerThan95160)
            {
                error = "EEPROM is larger than 95160.";
                return false;
            }

            string advice = Me7Eeprom95040Checksum.P63SizeAdvice(type1, Me7Eeprom95040Checksum.Validate(type1Head));
            error = (advice == null ? "" : advice + " ") + EepromPartFlagText;
            return false;
        }

        static bool ReadFirstWindow(
            BootstrapInterface boot,
            ref byte port,
            ref byte pin,
            ushort window,
            out BootstrapInterface.BootmodeEepromSettings type1,
            out byte[] head,
            out string? error)
        {
            head = Array.Empty<byte>();
            error = null;
            byte firstPort = port;
            byte firstPin = pin;
            type1 = ProbeSettings(port, pin, BootstrapInterface.BootmodeEepromType.Type95040);
            for (int attempt = 0; ; attempt++)
            {
                if (boot.ReadEepromWindow(type1, 0, window, out head, out ushort state))
                {
                    return true;
                }

                if ((state != 0x00FF) || (attempt != 0))
                {
                    error = (state == 0x00FF)
                        ? "Chip select P" + firstPort + "." + firstPin + " and P" + port + "." + pin + " did not answer. " + EepromPartFlagText
                        : EepromNotRead();
                    return false;
                }

                BootmodeEepromDetect.OtherPin(port, pin, out port, out pin);
                type1 = ProbeSettings(port, pin, BootstrapInterface.BootmodeEepromType.Type95040);
            }
        }

        static bool ReadType0Windows(
            BootstrapInterface boot,
            BootstrapInterface.BootmodeEepromSettings type0,
            ushort window,
            out byte[]? head,
            out byte[]? at1024,
            out byte[]? at2048,
            out bool valid,
            out string? error)
        {
            head = null;
            at1024 = null;
            at2048 = null;
            valid = false;
            error = null;
            if (!boot.ReadEepromWindow(type0, 0, window, out head, out _))
            {
                error = EepromNotRead();
                return false;
            }

            valid = Me7Eeprom95040Checksum.ProbeWindowMatches(head);
            if (!valid)
            {
                return true;
            }

            if (!boot.ReadEepromWindow(type0, 1024, window, out at1024, out _))
            {
                error = EepromNotRead();
                return false;
            }

            if (BootmodeEepromDetect.SameWindow(head, at1024))
            {
                return true;
            }

            if (!boot.ReadEepromWindow(type0, 2048, window, out at2048, out _))
            {
                error = EepromNotRead();
                return false;
            }

            return true;
        }

        static BootstrapInterface.BootmodeEepromSettings ProbeSettings(byte port, byte pin, BootstrapInterface.BootmodeEepromType type)
        {
            return new BootstrapInterface.BootmodeEepromSettings
            {
                Periph = BootstrapInterface.BootmodeEepromPeriph.SSC,
                EepromType = type,
                PortNumber = port,
                PinNumber = pin,
                Size = Me7Eeprom95040Checksum.EepromSize
            };
        }

        const string EepromPartFlagText = "Pass --95040, --95P08, --95080, or --95160.";

        static string EepromNotRead()
        {
            return "EEPROM was not read. " + EepromPartFlagText;
        }

        static bool TryEepromPart(string arg, out string? part)
        {
            part = null;
            if ((arg.Length < 3) || !arg.StartsWith("--", StringComparison.Ordinal))
            {
                return false;
            }

            string name = arg.Substring(2);
            foreach (string candidate in new[] { "95040", "95P08", "95080", "95160" })
            {
                if (candidate.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    part = candidate;
                    return true;
                }
            }

            return false;
        }

        static int ListUsb()
        {
            var devices = ListedDevices();
            if (devices.Count == 0)
            {
                Error("No USB serial device.");
                return 1;
            }

            PrintDevices(devices, true);
            return 0;
        }

        static int ListLayouts()
        {
            string dir = MemoryLayout.GetLayoutsDirectory();
            if (string.IsNullOrEmpty(dir))
            {
                Error("No layouts.");
                return 1;
            }

            string[] paths;
            try
            {
                paths = Directory.GetFiles(dir, "*" + MemoryLayout.MEMORY_LAYOUT_FILE_EXT);
            }
            catch
            {
                Error("No layouts.");
                return 1;
            }

            var names = new List<string>();
            foreach (string path in paths)
            {
                string name = LayoutBasename(Path.GetFileName(path));
                if (!string.IsNullOrEmpty(name))
                {
                    names.Add(name);
                }
            }

            if (names.Count == 0)
            {
                Error("No layouts.");
                return 1;
            }

            names.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (string name in names)
            {
                Result(name);
            }

            return 0;
        }

        static bool TryLoadKwpLayout(Request request, byte[]? image, out MemoryLayout? layout)
        {
            layout = null;
            string? name = request.LayoutName;
            if ((name == null) && (image != null))
            {
                name = LayoutNameForLength(image.Length);
                if (name == null)
                {
                    Error("Image is " + image.Length + " bytes. Pass --layout.");
                    return false;
                }

                Log(1, "Image is " + image.Length + " bytes. Using layout " + name + ".");
            }

            if (string.IsNullOrEmpty(name))
            {
                Error("Pass --layout.");
                return false;
            }

            string resolved = ResolveLayoutName(name);
            if (!resolved.Equals(LayoutBasename(name), StringComparison.OrdinalIgnoreCase))
            {
                Log(1, name + " selects layout " + resolved + ".");
            }

            name = resolved;
            layout = LoadLayout(name, out string? error);
            if (layout == null)
            {
                Error(error ?? "Layout was not loaded.");
                return false;
            }

            if ((image != null) && ((uint)image.Length != layout.Size))
            {
                Error("Image is " + image.Length + " bytes. Layout " + name + " is " + layout.Size + " bytes.");
                return false;
            }

            Log(1, "Layout " + name + ", " + layout.Size + " bytes, base 0x" + layout.BaseAddress.ToString("X6") + ".");
            return true;
        }

        static int RunKwp(Request request, DeviceInfo device, MemoryLayout? layout, byte[]? image)
        {
            return WithKwp(request, device, (kwp, terminated) =>
            {
                if (request.Cal || request.HeldEeprom)
                {
                    if (!kwp.IsHeldKWP1281Session)
                    {
                        Error(request.HeldEeprom
                            ? "kwp read eeprom needs the held session. Pass --slow."
                            : "kwp read cal and kwp write cal need the held session. Pass --slow.");
                        return 1;
                    }

                    if (request.HeldEeprom)
                    {
                        return FinishEepromRead(kwp, terminated, request);
                    }

                    if (request.Read)
                    {
                        return FinishCalibrationRead(kwp, terminated, request.OutputPath!);
                    }

                    return FinishCalibrationWrite(kwp, terminated, image, request);
                }

                if (kwp.IsHeldKWP1281Session)
                {
                    Error("This session reads with kwp read cal. kwp read full does not read the calibration.");
                    return 1;
                }

                if (layout == null)
                {
                    Error("Pass --layout.");
                    Error(SizeLayoutText());
                    int listed = ListLayouts();
                    return listed == 0 ? 2 : listed;
                }

                Operation probe = KwpFullWrite.ProbeIfNeeded(kwp);
                if (probe != null)
                {
                    WaitForOperation(probe, "Checking the standard session.", () => ReleaseKwp(kwp, terminated), showPercent: false, statusLevel: 1);
                    if (kwp.ConnectionStatus != CommunicationInterface.ConnectionStatusType.Connected)
                    {
                        return 1;
                    }
                }

                uint[] baudRates = SessionBaudRates(request.Baud);
                uint selectedBaud = request.HasBaud ? request.Baud : 0;
                Operation operation = request.Read
                    ? CreateKwpRead(kwp, baudRates, layout, image, request)
                    : KwpFullWrite.Create(kwp, image!, selectedBaud, baudRates, layout, request.Diff, !request.NoVerify, null);
                string status = request.Read ? "Reading ECU flash memory." : "Writing ECU flash memory.";
                bool success = WaitForOperation(operation, status, () => ReleaseKwp(kwp, terminated));
                if (request.Read)
                {
                    return FinishKwpRead(operation, success, layout, request.OutputPath!);
                }

                EmitOutcome(success, KwpWriteResult(operation, success));
                return success ? 0 : 1;
            });
        }

        static Operation CreateKwpRead(KWP2000Interface kwp, uint[] baudRates, MemoryLayout layout, byte[]? image, Request request)
        {
            bool verify = true;
            int checksumCount = 0;
            if (!request.Diff)
            {
                FullReadVerify(layout, request.NoVerify, out verify, out checksumCount);
            }

            byte[] readImage = request.Diff ? image! : BlankImage(layout);
            var sectors = new List<MemoryImage>(MemoryUtils.SplitMemoryImageIntoSectors(readImage, layout));
            var settings = new ReadExternalFlashOperation.ReadExternalFlashSettings();
            settings.CheckIfSectorReadRequired = request.Diff;
            settings.OnlyReadNonMatchingSectors = request.Diff;
            settings.VerifyReadData = verify;
            settings.ChecksumSectorCount = checksumCount;

            return new ReadExternalFlashOperation(kwp, baudRates, settings, sectors);
        }

        static int FinishCalibrationRead(KWP2000Interface kwp, ManualResetEvent terminated, string outputPath)
        {
            var operation = new KWP1281CalibrationReadOperation(kwp);
            bool success = WaitForOperation(
                operation,
                "Reading calibration 0x0000-0xBFFF. This is not a full flash read.",
                () => ReleaseKwp(kwp, terminated));
            if (!success || (operation.Calibration == null))
            {
                Error("Calibration read failed.");
                return 1;
            }

            return SaveRead(
                new MemoryImage(operation.Calibration, 0),
                outputPath,
                "Calibration read succeeded. 49152 bytes, 0x0000-0xBFFF. Not a full flash image.");
        }

        static int FinishEepromRead(KWP2000Interface kwp, ManualResetEvent terminated, Request request)
        {
            var operation = new KWP1281CalibrationReadOperation(kwp, true);
            bool success = WaitForOperation(
                operation,
                "Reading the 24C02, 256 bytes. This does not write the chip.",
                () => ReleaseKwp(kwp, terminated));
            if (!success || (operation.Eeprom == null) || (operation.Eeprom.Length != KWP1281CalibrationRead.EepromSize))
            {
                Error("24C02 read failed.");
                return 1;
            }

            foreach (string line in KWP1281CalibrationRead.SummaryLines(operation.Eeprom))
            {
                Progress(line);
            }

            int saved = SaveRead(
                new MemoryImage(operation.Eeprom, 0),
                request.OutputPath!,
                "24C02 read succeeded. 256 bytes.");
            if ((saved == 0) && (operation.EepromGaps.Length > 0))
            {
                Error("24C02 read has gaps. Unanswered blocks at " + FormatEepromGaps(operation.EepromGaps) + " are FF in the file.");
            }

            return saved;
        }

        static string FormatEepromGaps(int[] gaps)
        {
            var text = new string[gaps.Length];
            for (int i = 0; i < gaps.Length; i++)
            {
                text[i] = "0x" + gaps[i].ToString("X2");
            }

            return string.Join(", ", text);
        }

        static int FinishCalibrationWrite(KWP2000Interface kwp, ManualResetEvent terminated, byte[]? image, Request request)
        {
            if ((image == null) || (image.Length < KWP1281CalibrationRead.CalibrationSize))
            {
                Error("Image is shorter than the calibration. Nothing was erased.");
                return 1;
            }

            uint selected = request.HasBaud ? request.Baud : FirstWakeFlashCodec.DefaultProgrammingBaud;
            var operation = new CalibrationWriteOperation(kwp, image, kwp.Kwp1281ConnectInfo, selected);
            bool success = WaitForOperation(
                operation,
                "Writing calibration 0x0000-0xBFFF.",
                () => ReleaseKwp(kwp, terminated));
            string text = operation.ResultText;
            if (string.IsNullOrEmpty(text))
            {
                text = success
                    ? "Calibration write succeeded. 49152 bytes, 0x0000-0xBFFF."
                    : "Calibration write failed.";
            }

            EmitOutcome(success, text);
            return success ? 0 : 1;
        }

        static int FinishKwpRead(Operation operation, bool success, MemoryLayout layout, string outputPath)
        {
            if (!success)
            {
                Error("Reading ECU flash memory failed.");
                return 1;
            }

            var read = (ReadExternalFlashOperation)operation;
            var sectorData = new List<byte[]>();
            foreach (MemoryImage sector in read.FlashBlockList)
            {
                sectorData.Add(sector.RawData);
            }

            if (!MemoryUtils.CombineMemorySectorsIntoImage(sectorData, layout, out MemoryImage combined))
            {
                Error("Failed to combine memory sectors into one memory image.");
                return 1;
            }

            return SaveRead(combined, outputPath);
        }

        static int RunBootmode(Request request, DeviceInfo device, byte[]? image)
        {
            return WithBoot(request, device, boot =>
            {
                if (!boot.GetBootmodeFlashLayout(out MemoryLayout layout, out string error) || (layout == null))
                {
                    Error(string.IsNullOrEmpty(error) ? "Flash layout was not read." : error);
                    return 1;
                }

                if ((layout.SectorSizes == null) || (layout.SectorSizes.Count == 0) || (layout.Size == 0))
                {
                    Error("The flash layout has no sectors.");
                    return 1;
                }

                Log(1, "Chip layout is " + layout.Size + " bytes, base 0x" + layout.BaseAddress.ToString("X6") + ".");
                if (request.Verify)
                {
                    return FinishBootmodeVerify(boot, layout, image);
                }

                if (request.Read)
                {
                    if (request.Diff && !ImageFits(layout, image))
                    {
                        return 1;
                    }

                    return FinishBootmodeRead(boot, layout, request.OutputPath!, request.Diff ? image : null, !request.NoVerify);
                }

                if (!ImageFits(layout, image))
                {
                    return 1;
                }

                var settings = new BootmodeWriteExternalFlashOperation.BootmodeWriteExternalFlashSettings();
                settings.Variant = InferBootmodeVariant(layout);
                settings.FlashMemoryLayout = layout;
                settings.SkipMatchingSectors = request.Diff;
                settings.VerifyWrittenData = !request.NoVerify;
                var sectors = new List<MemoryImage>(MemoryUtils.SplitMemoryImageIntoSectors(image!, layout));
                var operation = new BootmodeWriteExternalFlashOperation(boot, settings, sectors);
                bool success = WaitForOperation(operation, "Writing ECU flash memory (bootmode).", () => CloseBoot(boot));
                EmitOutcome(success, BootmodeWriteResult(operation, success));
                return success ? 0 : 1;
            });
        }

        static int FinishBootmodeRead(BootstrapInterface boot, MemoryLayout layout, string outputPath, byte[]? baseImage, bool verify)
        {
            byte[] readImage = baseImage ?? BlankImage(layout);
            var sectors = new List<MemoryImage>(MemoryUtils.SplitMemoryImageIntoSectors(readImage, layout));
            var settings = new BootmodeReadExternalFlashOperation.BootmodeReadExternalFlashSettings();
            settings.Variant = InferBootmodeVariant(layout);
            settings.StartAddress = layout.BaseAddress;
            settings.Size = layout.Size;
            settings.SkipMatchingSectors = baseImage != null;
            settings.VerifyReadData = verify;
            var operation = new BootmodeReadExternalFlashOperation(boot, settings, sectors);
            bool success = WaitForOperation(operation, "Reading ECU flash memory via BootMode.", () => CloseBoot(boot));
            if (!success || (operation.mReadFlashMemory == null))
            {
                Error("Reading ECU flash memory failed.");
                return 1;
            }

            return SaveRead(operation.mReadFlashMemory, outputPath);
        }

        static int FinishBootmodeVerify(BootstrapInterface boot, MemoryLayout layout, byte[]? image)
        {
            if (!ImageFits(layout, image))
            {
                return 1;
            }

            var operation = new BootmodeVerifyFlashOperation(boot, layout, image!);
            bool success = WaitForOperation(operation, BootmodeVerifyFlashOperation.UserStatus, () => CloseBoot(boot));
            EmitOutcome(success, BootmodeVerifyFlashOperation.ResultMessage(success));
            return success ? 0 : 1;
        }

        static bool ImageFits(MemoryLayout layout, byte[]? image)
        {
            if ((image != null) && ((uint)image.Length == layout.Size))
            {
                return true;
            }

            Error(BootmodeVerifyFlashOperation.LengthMessage(layout.Size, image!));
            return false;
        }

        static int SaveRead(MemoryImage image, string outputPath, string? succeeded = null)
        {
            if (!image.SaveToFile(outputPath))
            {
                Error("The read finished, but the file was not saved: " + outputPath);
                return 1;
            }

            Progress(succeeded ?? "Reading ECU flash memory succeeded.");
            Progress("Wrote " + image.Size + " bytes to " + Path.GetFullPath(outputPath) + ".");
            return 0;
        }

        static bool WaitForOperation(Operation operation, string status, Action release, bool showPercent = true, int statusLevel = 0)
        {
            Log(statusLevel, status);
            using var done = new ManualResetEvent(false);
            bool operationSucceeded = false;
            if (showPercent)
            {
                PercentFinished = false;
                operation.PercentCompletedEvent += WritePercent;
            }
            operation.CompletedOperationEvent += (op, success) =>
            {
                operationSucceeded = success;
                try
                {
                    done.Set();
                }
                catch (ObjectDisposedException)
                {
                }
            };

            operation.Start();
            bool finished = done.WaitOne(TimeSpan.FromMinutes(OperationWaitMinutes));
            if (showPercent)
            {
                operation.PercentCompletedEvent -= WritePercent;
                FinishRewrittenLine();
            }

            if (finished)
            {
                return operationSucceeded;
            }

            Error("The operation did not finish within " + OperationWaitMinutes + " minutes.");
            operation.Abort();
            done.WaitOne(TimeSpan.FromSeconds(5));
            release();
            return false;
        }

        static string KwpWriteResult(Operation operation, bool success)
        {
            var firstWake = operation as FirstWakeFlashOperation;
            if (firstWake != null)
            {
                if (!string.IsNullOrEmpty(firstWake.ResultText))
                {
                    return firstWake.ResultText;
                }

                return success ? "Writing ECU flash memory succeeded." : "Writing ECU flash memory failed.";
            }

            return Me7WriteResult((WriteExternalFlashOperation)operation, success);
        }

        static string Me7WriteResult(WriteExternalFlashOperation write, bool success)
        {
            if (success)
            {
                return "Writing ECU flash memory succeeded. Wrote " + write.NumSuccessfullyFlashedSectors + " of " + write.NumSectors + " sectors in flash memory."
                    + "\n" + KWP2000RamProgramIdent.WriteSuccessAdvice;
            }

            if (write.WasFailureCausedByPreviousIncompleteDownload)
            {
                return "Writing ECU flash memory failed because a previous programming operation was incomplete. Please reconnect and retry."
                    + " Do not power cycle.";
            }

            return "Writing ECU flash memory failed."
                + "\n" + KWP2000RamProgramIdent.WriteFailureAdvice;
        }

        static string BootmodeWriteResult(BootmodeWriteExternalFlashOperation write, bool success)
        {
            if (success)
            {
                return "Writing ECU flash memory succeeded. Wrote " + write.NumSuccessfullyFlashedSectors + " of " + write.NumSectors + " sectors in flash memory.";
            }

            return "Writing ECU flash memory failed.";
        }

        static void FullReadVerify(MemoryLayout layout, bool noVerify, out bool verify, out int checksumCount)
        {
            verify = false;
            checksumCount = 0;
            var sizes = layout.SectorSizes;
            bool bottomBoot = (sizes != null)
                && (sizes.Count > 1)
                && (layout.BaseAddress == ChecksumFlashBlocksOperation.SectorAddress)
                && (sizes[0] == ChecksumFlashBlocksOperation.SectorSize);
            if (!bottomBoot || (sizes == null))
            {
                return;
            }

            verify = true;
            if (!noVerify)
            {
                return;
            }

            if (sizes.Count < 4)
            {
                verify = false;
                return;
            }

            checksumCount = 4;
        }

        static BootstrapInterface.ECUFlashVariant InferBootmodeVariant(MemoryLayout layout)
        {
            return layout.BaseAddress == 0x400000
                ? BootstrapInterface.ECUFlashVariant.Simos3
                : BootstrapInterface.ECUFlashVariant.ME7;
        }

        static byte[] BlankImage(MemoryLayout layout)
        {
            var buffer = new byte[checked((int)layout.Size)];
            for (int i = 0; i < buffer.Length; i++)
            {
                buffer[i] = 0xFF;
            }

            return buffer;
        }

        static bool KwpReadWithoutLayout(Request request)
        {
            return request.Kwp && request.Read && !request.Diff && string.IsNullOrEmpty(request.LayoutName);
        }

        internal static string ResolveLayoutName(string name)
        {
            string compact = name.Trim().ToLowerInvariant();
            foreach (var size in SizeLayouts)
            {
                if ((compact == size.Word) || (compact == size.Word + "b"))
                {
                    return size.Name;
                }
            }

            return LayoutBasename(name);
        }

        static string? LayoutNameForLength(int length)
        {
            foreach (var size in SizeLayouts)
            {
                if (length == size.Bytes)
                {
                    return size.Name;
                }
            }

            return null;
        }

        static string SizeLayoutText()
        {
            return string.Join(", ", SizeLayouts.Select(size => size.Word + "/" + size.Word + "b selects " + size.Name)) + ".";
        }

        static MemoryLayout? LoadLayout(string name, out string? error)
        {
            error = null;
            string baseName = LayoutBasename(name);
            string path = Path.Combine(MemoryLayout.GetLayoutsDirectory(), baseName + MemoryLayout.MEMORY_LAYOUT_FILE_EXT);
            if (!File.Exists(path))
            {
                error = "Layout was not found: " + path;
                return null;
            }

            using FileStream stream = File.OpenRead(path);
            var serializer = new XmlSerializer(typeof(MemoryLayout));
            var layout = serializer.Deserialize(stream) as MemoryLayout;
            if ((layout == null) || !layout.Validate())
            {
                error = "Layout is not valid: " + baseName;
                return null;
            }

            return layout;
        }

        static string LayoutBasename(string name)
        {
            string fileName = Path.GetFileName(name);
            string ext = MemoryLayout.MEMORY_LAYOUT_FILE_EXT;
            if (fileName.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
            {
                return fileName.Substring(0, fileName.Length - ext.Length);
            }

            return fileName;
        }

        static uint[] SessionBaudRates(uint desired)
        {
            if (desired == 0)
            {
                desired = DefaultKwpBaud;
            }

            var rates = new List<uint>();
            for (int i = KnownBaudRates.Length - 1; i >= 0; i--)
            {
                if (KnownBaudRates[i] <= desired)
                {
                    rates.Add(KnownBaudRates[i]);
                }
            }

            if (rates.Count == 0)
            {
                rates.Add((uint)KWP2000BaudRates.BAUD_10400);
            }

            return rates.ToArray();
        }

        static bool Confirm(Request request)
        {
            foreach (string line in Checklist(request))
            {
                Prompt(line);
            }

            if (request.Force)
            {
                Prompt("Continuing because --force was passed.");
                return true;
            }

            return ReadChoice(UserPromptType.OK_CANCEL) == UserPromptResult.OK;
        }

        static List<string> Checklist(Request request)
        {
            var lines = new List<string>();
            if (request.M38M59File)
            {
                uint last = (request.M38M59FileLength == 0) ? 0 : (uint)request.M38M59FileLength - 1;
                uint selected = request.HasBaud ? request.Baud : 0;
                lines.Add(M38M59Wake.Line(request.Slow, selected));
                lines.Add(request.DryRun
                    ? "Idents are read. The speed byte is not sent. Erase does not start."
                    : "This erases 0 through 0x" + last.ToString("X") + " and writes " + request.M38M59FileLength + " bytes.");
                lines.Add("Pin 43 is at +12 V.");
                lines.Add("The engine is not running.");
            }
            else if (request.Cal && request.Read)
            {
                lines.Add("If you are ready to read, confirm the following things:");
                lines.Add("1) The engine is not running.");
                lines.Add("This reads 49152 bytes, 0x0000-0xBFFF. It is not a full flash.");
                lines.Add("Pin 43 is off +12 V.");
            }
            else if (request.HeldEeprom)
            {
                lines.Add("If you are ready to read, confirm the following things:");
                lines.Add("1) The engine is not running.");
                lines.Add("This reads the 24C02, 256 bytes. It does not write the chip.");
                lines.Add("Pin 43 is off +12 V.");
            }
            else if (request.Cal)
            {
                lines.Add("This writes 0x0000-0xBFFF (49152 bytes) and erases that range.");
                lines.Add("It does not write the rest of the flash.");
                uint programBaud = FirstWakeFlashCodec.ProgrammingBaud(request.HasBaud ? request.Baud : 0);
                lines.Add("The programming wake stays at 10400. The session is " + programBaud + ".");
                lines.Add("With no --baud this command uses 38400. Other KWP commands use 124800.");
                lines.Add("The ident in the file must match the ECU.");
                lines.Add("Pin 43 has to be at +12 V, then the ECU power-cycled, before the programming wake.");
                lines.Add("If that wake does not answer, nothing is erased.");
                lines.Add("A longer file uses the first 49152 bytes.");
                lines.Add("The engine is not running.");
            }
            else if (KwpReadWithoutLayout(request))
            {
                lines.Add("If you are ready to read, confirm the following things:");
                lines.Add("1) The engine is not running.");
                lines.Add("A held session uses kwp read cal. This command needs --layout.");
            }
            else if (request.Read && !request.Diff)
            {
                lines.Add("If you are ready to read, confirm the following things:");
                lines.Add("1) You have loaded a valid memory layout for the ECU.");
                lines.Add("2) The engine is not running.");
                lines.Add("Note: Some non-standard flash memory chips may prevent reading the flash memory.");
            }
            else if (request.Read)
            {
                lines.Add("If you are ready to read, confirm the following things:");
                lines.Add("1) You have loaded a valid file and memory layout for the ECU.");
                lines.Add("2) The engine is not running.");
                lines.Add("Note: Diff read will only read sectors that differ from the loaded file.");
                lines.Add("Note: Some non-standard flash memory chips may prevent reading the flash memory.");
            }
            else
            {
                lines.Add("If you are ready to write, confirm the following things:");
                lines.Add("1) You have loaded a valid file and memory layout for the ECU (top-boot vs bottom-boot must match the flash chip).");
                lines.Add("2) The engine is not running.");
                lines.Add("3) Battery voltage is at least 12 volts.");
                lines.Add("4) It is OK the ECU adaptation channels will be reset to defaults");
                lines.Add("5) Flashing process can run uninterrupted until complete.");
                lines.Add("6) You agree to release Nefarious Motorsports Inc from all liability.");
                if (request.Diff)
                {
                    lines.Add("7) You agree to not use this tool commercially, as the nefmoto karma gods shall smite you if you do.");
                }

                lines.Add("Note: Some non-standard flash memory chips may prevent writing the flash memory.");
            }

            if (request.Kwp && !request.Cal && !request.HeldEeprom && !request.M38M59File)
            {
                lines.Add(KWP2000SettingsDefaults.Me75Pin121Hint);
            }
            else if (!request.Kwp)
            {
                lines.Add("The ECU must already be in boot mode. Ground the boot pin as power comes up, then release it.");
            }

            return lines;
        }

        static void HookPrompts(CommunicationInterface comm)
        {
            comm.mBeginDisplayUserPrompt += BeginPrompt;
            comm.ProgressSampled += OnProgressSample;
        }

        static void OnProgressSample(ProgressSample sample)
        {
            if (string.IsNullOrEmpty(sample.Text))
            {
                return;
            }

            if (sample.HoldLine)
            {
                WriteRewritten(sample.Text, sample.Percent >= 100f);
                return;
            }

            Err(sample.Text);
        }

        static void BeginPrompt(string title, string message, UserPromptType promptType, Action<UserPromptResult> completed)
        {
            var thread = new Thread(() =>
            {
                UserPromptResult result;
                try
                {
                    result = Ask(title, message, promptType);
                }
                catch (Exception ex)
                {
                    Error(ex.Message);
                    result = UserPromptResult.CANCEL;
                }

                completed(result);
            });
            thread.IsBackground = true;
            thread.Name = "ecuflash prompt";
            thread.Start();
        }

        static UserPromptResult Ask(string title, string message, UserPromptType promptType)
        {
            if (Force)
            {
                LogPrompt(title, message);
                if (TryForcedAnswer(promptType, out UserPromptResult forced))
                {
                    Prompt(forced == UserPromptResult.CHECK
                        ? "Checking the layout mirror because --force was passed."
                        : "Continuing because --force was passed.");
                    return forced;
                }

                Error("Stopping. --force does not erase the entire flash.");
                return UserPromptResult.CANCEL;
            }

            LogPrompt(title, message);
            return ReadChoice(promptType);
        }

        static UserPromptResult ReadChoice(UserPromptType promptType)
        {
            while (true)
            {
                Prompt(PromptHint(promptType));
                string? line = Console.ReadLine();
                if ((line != null) && TryMapAnswer(line.Trim(), promptType, out UserPromptResult result))
                {
                    return result;
                }

                if (line == null)
                {
                    return UserPromptResult.CANCEL;
                }
            }
        }

        static void LogPrompt(string title, string message)
        {
            Prompt(title);
            if (!string.IsNullOrEmpty(message))
            {
                Prompt(message);
            }
        }

        static bool TryForcedAnswer(UserPromptType promptType, out UserPromptResult result)
        {
            switch (promptType)
            {
                case UserPromptType.OK:
                case UserPromptType.OK_CANCEL:
                    result = UserPromptResult.OK;
                    return true;
                case UserPromptType.CONTINUE_CHECK_CANCEL:
                    result = UserPromptResult.CHECK;
                    return true;
                default:
                    result = UserPromptResult.NONE;
                    return false;
            }
        }

        static string PromptHint(UserPromptType promptType)
        {
            switch (promptType)
            {
                case UserPromptType.OK:
                case UserPromptType.OK_CANCEL:
                    return "Press Enter to continue. Ctrl-C aborts.";
                case UserPromptType.YES_NO_CANCEL:
                    return "yes, no, or cancel";
                case UserPromptType.CONTINUE_CHECK_CANCEL:
                    return "yes checks, no continues, cancel aborts";
                default:
                    return "Ctrl-C aborts.";
            }
        }

        static bool TryMapAnswer(string answer, UserPromptType promptType, out UserPromptResult result)
        {
            result = UserPromptResult.NONE;
            if ((answer.Length == 0)
                && ((promptType == UserPromptType.OK) || (promptType == UserPromptType.OK_CANCEL)))
            {
                result = UserPromptResult.OK;
                return true;
            }

            if (answer.Equals("cancel", StringComparison.OrdinalIgnoreCase))
            {
                if (promptType == UserPromptType.OK)
                {
                    return false;
                }

                result = UserPromptResult.CANCEL;
                return true;
            }

            if (answer.Equals("ok", StringComparison.OrdinalIgnoreCase))
            {
                if ((promptType == UserPromptType.YES_NO_CANCEL))
                {
                    return false;
                }

                result = UserPromptResult.OK;
                return true;
            }

            if (answer.Equals("yes", StringComparison.OrdinalIgnoreCase))
            {
                if (promptType == UserPromptType.YES_NO_CANCEL)
                {
                    result = UserPromptResult.YES;
                    return true;
                }

                if (promptType == UserPromptType.CONTINUE_CHECK_CANCEL)
                {
                    result = UserPromptResult.CHECK;
                    return true;
                }

                return false;
            }

            if (answer.Equals("no", StringComparison.OrdinalIgnoreCase))
            {
                if (promptType == UserPromptType.YES_NO_CANCEL)
                {
                    result = UserPromptResult.NO;
                    return true;
                }

                if (promptType == UserPromptType.CONTINUE_CHECK_CANCEL)
                {
                    result = UserPromptResult.OK;
                    return true;
                }

                return false;
            }

            if (answer.Equals("check", StringComparison.OrdinalIgnoreCase) && (promptType == UserPromptType.CONTINUE_CHECK_CANCEL))
            {
                result = UserPromptResult.CHECK;
                return true;
            }

            return false;
        }

        static void ReleaseKwp(KWP2000Interface kwp, ManualResetEvent terminated)
        {
            var status = kwp.ConnectionStatus;
            if (status == CommunicationInterface.ConnectionStatusType.CommunicationTerminated)
            {
                return;
            }

            // KWP2000 sends 0x82. Forcing Disconnected skips that, and the next
            // 5-baud address is ignored until P3.
            if (status == CommunicationInterface.ConnectionStatusType.Connected)
            {
                kwp.DisconnectFromECU();
            }

            var until = DateTime.UtcNow.AddSeconds(5);
            while ((kwp.ConnectionStatus != CommunicationInterface.ConnectionStatusType.Disconnected)
                && (kwp.ConnectionStatus != CommunicationInterface.ConnectionStatusType.CommunicationTerminated)
                && (DateTime.UtcNow < until))
            {
                Thread.Sleep(20);
            }

            status = kwp.ConnectionStatus;
            if ((status != CommunicationInterface.ConnectionStatusType.Disconnected)
                && (status != CommunicationInterface.ConnectionStatusType.CommunicationTerminated))
            {
                kwp.ConnectionStatus = CommunicationInterface.ConnectionStatusType.Disconnected;
            }

            terminated.WaitOne(TimeSpan.FromSeconds(5));
        }

        static void CloseBoot(BootstrapInterface boot)
        {
            if (boot.ConnectionStatus != CommunicationInterface.ConnectionStatusType.CommunicationTerminated)
            {
                boot.CloseConnection();
            }
        }

        static List<DeviceInfo> ListedDevices()
        {
            var devices = new List<DeviceInfo>();
            foreach (DeviceInfo info in DeviceManager.EnumerateAllDevices())
            {
                if ((info.Type == DeviceType.FTDI) || (info.Type == DeviceType.CH340) || (info.Type == DeviceType.OpenPort))
                {
                    devices.Add(info);
                }
            }

            return devices;
        }

        static string OpenLabel(DeviceInfo device)
        {
            return device.Type + " " + device.Description + " " + device.SerialNumber;
        }

        static void PrintDevices(IReadOnlyList<DeviceInfo> devices, bool toStdout, bool[]? held = null)
        {
            Action<string> emit = toStdout ? Result : Error;
            held ??= PortBusy.Held(devices);
            var rows = new string[devices.Count][];
            for (int i = 0; i < devices.Count; i++)
            {
                rows[i] = DeviceColumns(i, devices[i].Type.ToString(), devices[i].Description, devices[i].SerialNumber, held[i]);
            }

            foreach (string line in FormatDeviceRows(rows))
            {
                emit(line);
            }
        }

        internal static string[] DeviceColumns(int index, string type, string description, string serial, bool busy)
        {
            return new[]
            {
                index.ToString(),
                type ?? "",
                busy ? "in use" : "free",
                description ?? "",
                serial ?? ""
            };
        }

        internal static string[] FormatDeviceRows(IReadOnlyList<string[]> rows)
        {
            if (rows.Count == 0)
            {
                return Array.Empty<string>();
            }

            int cols = rows[0].Length;
            var width = new int[cols];
            for (int r = 0; r < rows.Count; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    int n = rows[r][c].Length;
                    if (n > width[c])
                    {
                        width[c] = n;
                    }
                }
            }

            var lines = new string[rows.Count];
            for (int r = 0; r < rows.Count; r++)
            {
                var parts = new string[cols];
                for (int c = 0; c < cols; c++)
                {
                    parts[c] = (c + 1 < cols) ? rows[r][c].PadRight(width[c]) : rows[r][c];
                }

                lines[r] = string.Join("  ", parts);
            }

            return lines;
        }

        internal static int? FirstFreeIndex<T>(IReadOnlyList<T> devices, Func<int, T, bool> busy)
        {
            for (int i = 0; i < devices.Count; i++)
            {
                if (!busy(i, devices[i]))
                {
                    return i;
                }
            }

            return null;
        }

        static readonly List<DeviceInfo> OpenOrder = new List<DeviceInfo>();

        static List<DeviceInfo> OpenCandidates(DeviceInfo first)
        {
            return (OpenOrder.Count > 0) ? OpenOrder : new List<DeviceInfo> { first };
        }

        static DeviceInfo? SelectDevice(int? index, out int status)
        {
            OpenOrder.Clear();
            var devices = ListedDevices();
            if (devices.Count == 0)
            {
                Error("No USB serial device.");
                status = 1;
                return null;
            }

            bool[] held = PortBusy.Held(devices);
            if (index.HasValue)
            {
                if ((index.Value < 0) || (index.Value >= devices.Count))
                {
                    Error("USB index " + index.Value + " is not in the list.");
                    PrintDevices(devices, false, held);
                    status = 2;
                    return null;
                }

                if (held[index.Value])
                {
                    Error("USB index " + index.Value + " is in use.");
                    PrintDevices(devices, false, held);
                    status = 2;
                    return null;
                }

                OpenOrder.Add(devices[index.Value]);
                status = 0;
                return devices[index.Value];
            }

            int? free = FirstFreeIndex(devices, (i, _) => held[i]);
            if (free == null)
            {
                Error("No free USB serial device.");
                PrintDevices(devices, false, held);
                status = 2;
                return null;
            }

            for (int i = free.Value; i < devices.Count; i++)
            {
                if (!held[i])
                {
                    OpenOrder.Add(devices[i]);
                }
            }

            status = 0;
            return OpenOrder[0];
        }

        internal static bool TryParse(string[] args, out Request? request, out string? error)
        {
            request = new Request();
            error = null;
            if (args.Length == 0)
            {
                error = "missing command";
                return false;
            }

            var positionals = new List<string>();
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (arg == "--layout")
                {
                    if (request.LayoutName != null)
                    {
                        error = "--layout was given twice.";
                        return false;
                    }

                    if (((i + 1) >= args.Length) || args[i + 1].StartsWith("-"))
                    {
                        request.LayoutList = true;
                        continue;
                    }

                    request.LayoutName = args[++i];
                    continue;
                }

                if ((arg == "--baud") || (arg == "--usb"))
                {
                    if ((i + 1) >= args.Length)
                    {
                        error = "Missing value for " + arg + ".";
                        return false;
                    }

                    string value = args[++i];
                    if (arg == "--baud")
                    {
                        if (request.HasBaud || !uint.TryParse(value, out uint baud) || (baud == 0))
                        {
                            error = request.HasBaud ? "--baud was given twice." : "Baud must be a positive number.";
                            return false;
                        }

                        request.Baud = baud;
                        request.HasBaud = true;
                    }
                    else
                    {
                        if (request.UsbIndex.HasValue || !int.TryParse(value, out int usb) || (usb < 0))
                        {
                            error = request.UsbIndex.HasValue ? "--usb was given twice." : "USB index must be a number from the list.";
                            return false;
                        }

                        request.UsbIndex = usb;
                    }

                    continue;
                }

                if (arg == "--slow")
                {
                    if (request.Slow)
                    {
                        error = "--slow was given twice.";
                        return false;
                    }

                    request.Slow = true;
                    continue;
                }

                if (arg == "--dry-run")
                {
                    if (request.DryRun)
                    {
                        error = "--dry-run was given twice.";
                        return false;
                    }

                    request.DryRun = true;
                    continue;
                }

                if (arg == "--no-verify")
                {
                    if (request.NoVerify)
                    {
                        error = "--no-verify was given twice.";
                        return false;
                    }

                    request.NoVerify = true;
                    continue;
                }

                if ((arg == "-f") || (arg == "--force"))
                {
                    if (request.Force)
                    {
                        error = "--force was given twice.";
                        return false;
                    }

                    request.Force = true;
                    continue;
                }

                if (TryEepromPart(arg, out string? eepromPart))
                {
                    if (request.EepromPart != null)
                    {
                        error = "EEPROM part was given twice.";
                        return false;
                    }

                    request.EepromPart = eepromPart;
                    continue;
                }

                if ((arg == "-v") || (arg == "--verbose"))
                {
                    request.Verbosity = Math.Min(3, request.Verbosity + 1);
                    continue;
                }

                if ((arg.Length >= 2) && (arg[0] == '-') && arg.Skip(1).All(c => c == 'v'))
                {
                    request.Verbosity = Math.Min(3, request.Verbosity + (arg.Length - 1));
                    continue;
                }

                if ((arg == "-d") || (arg == "--debug"))
                {
                    if (request.Debug)
                    {
                        error = "-d/--debug was given twice.";
                        return false;
                    }

                    request.Debug = true;
                    continue;
                }

                if (arg.StartsWith("-"))
                {
                    error = "Unknown option " + arg + ".";
                    return false;
                }

                positionals.Add(arg);
            }

            if (request.LayoutList)
            {
                return Accept(request, out error);
            }

            if (positionals.Count == 0)
            {
                error = CommandError();
                return false;
            }

            string first = positionals[0];
            if (first.Equals("usb", StringComparison.OrdinalIgnoreCase) || first.Equals("layouts", StringComparison.OrdinalIgnoreCase))
            {
                if (Trailing(positionals, 1).Count != 0)
                {
                    error = first + " does not take a file.";
                    return false;
                }

                if (HasFlashOption(request))
                {
                    error = first + " does not take options.";
                    return false;
                }

                if (first.Equals("usb", StringComparison.OrdinalIgnoreCase))
                {
                    request.UsbList = true;
                }
                else
                {
                    request.LayoutList = true;
                }

                return Accept(request, out error);
            }

            if (positionals.Count < 2)
            {
                error = CommandError();
                return false;
            }

            string second = positionals[1];
            if (second.Equals("eeprom", StringComparison.OrdinalIgnoreCase))
            {
                if (positionals.Count < 3)
                {
                    error = first.Equals("bootmode", StringComparison.OrdinalIgnoreCase)
                        ? "Pass bootmode eeprom read FILE or bootmode eeprom write FILE."
                        : "EEPROM read and write are bootmode commands.";
                    return false;
                }

                return ParseEeprom(positionals, request, out error);
            }

            if (second.Equals("lockout", StringComparison.OrdinalIgnoreCase))
            {
                if (positionals.Count < 3)
                {
                    error = first.Equals("bootmode", StringComparison.OrdinalIgnoreCase)
                        ? "Pass bootmode lockout clear."
                        : "Lockout clear is a bootmode command.";
                    return false;
                }

                return ParseEepromEdit(positionals, request, lockout: true, out error);
            }

            if (second.Equals("verify", StringComparison.OrdinalIgnoreCase))
            {
                return ParseVerify(positionals, request, out error);
            }

            if (second.Equals("reset", StringComparison.OrdinalIgnoreCase))
            {
                return ParseReset(positionals, request, out error);
            }

            if (second.Equals("info", StringComparison.OrdinalIgnoreCase))
            {
                return ParseInfo(positionals, request, out error);
            }

            if (second.Equals("timing", StringComparison.OrdinalIgnoreCase))
            {
                return ParseTiming(positionals, request, out error);
            }

            if (positionals.Count < 3)
            {
                error = CommandError();
                return false;
            }

            if (second.Equals("dtc", StringComparison.OrdinalIgnoreCase))
            {
                return ParseDtc(positionals, request, out error);
            }

            if (second.Equals("immo", StringComparison.OrdinalIgnoreCase))
            {
                return ParseEepromEdit(positionals, request, lockout: false, out error);
            }

            string protocol = positionals[0];
            string verb = positionals[1];
            string mode = positionals[2];
            if (protocol.Equals("kwp", StringComparison.OrdinalIgnoreCase))
            {
                request.Kwp = true;
            }
            else if (!protocol.Equals("bootmode", StringComparison.OrdinalIgnoreCase))
            {
                error = "Protocol must be kwp or bootmode.";
                return false;
            }

            if (verb.Equals("read", StringComparison.OrdinalIgnoreCase))
            {
                request.Read = true;
            }
            else if (!verb.Equals("write", StringComparison.OrdinalIgnoreCase))
            {
                error = "Command must be read, write, dtc, immo, or lockout.";
                return false;
            }

            if (mode.Equals("dtc", StringComparison.OrdinalIgnoreCase)
                || mode.Equals("immo", StringComparison.OrdinalIgnoreCase)
                || mode.Equals("lockout", StringComparison.OrdinalIgnoreCase)
                || mode.Equals("off", StringComparison.OrdinalIgnoreCase)
                || mode.Equals("clear", StringComparison.OrdinalIgnoreCase))
            {
                error = "Pass kwp dtc read, kwp dtc obd, kwp dtc clear, bootmode immo off, or bootmode lockout clear.";
                return false;
            }

            if (mode.Equals("diff", StringComparison.OrdinalIgnoreCase))
            {
                request.Diff = true;
            }
            else if (mode.Equals("cal", StringComparison.OrdinalIgnoreCase))
            {
                request.Cal = true;
            }
            else if (mode.Equals("eeprom", StringComparison.OrdinalIgnoreCase))
            {
                if (!request.Kwp || !request.Read)
                {
                    error = request.Kwp
                        ? "Pass kwp read eeprom FILE."
                        : "Pass bootmode eeprom read FILE.";
                    return false;
                }

                request.HeldEeprom = true;
            }
            else if (mode.Equals("onchip", StringComparison.OrdinalIgnoreCase))
            {
                if (request.Kwp || !request.Read)
                {
                    error = "Pass bootmode read onchip LOW HIGH.";
                    return false;
                }

                request.OnChip = true;
            }
            else if (!mode.Equals("full", StringComparison.OrdinalIgnoreCase))
            {
                error = "Mode must be full, diff, cal, eeprom, or onchip.";
                return false;
            }

            if (!request.Kwp)
            {
                error = BootmodeOptionError(request);
                if (error != null)
                {
                    return false;
                }
            }

            IReadOnlyList<string> files = Trailing(positionals, 3);
            if (request.Read)
            {
                if (request.OnChip)
                {
                    if (files.Count != 2)
                    {
                        error = files.Count < 2
                            ? "An on-chip read needs LOW and HIGH."
                            : "An on-chip read takes LOW and HIGH.";
                        return false;
                    }

                    request.OutputPath = files[0];
                    request.InputPath = files[1];
                    return Accept(request, out error);
                }

                if (request.Diff)
                {
                    if (files.Count != 2)
                    {
                        error = files.Count < 2
                            ? "A diff read needs BASE and OUT."
                            : "A diff read takes BASE and OUT.";
                        return false;
                    }

                    request.InputPath = files[0];
                    request.OutputPath = files[1];
                }
                else if (!TakeOneFile(files,
                    request.HeldEeprom ? "kwp read eeprom needs FILE." : request.Cal ? "A cal read needs FILE." : "A read needs FILE.",
                    request.HeldEeprom ? "kwp read eeprom takes one FILE." : request.Cal ? "A cal read takes one FILE." : "A full read takes one FILE.",
                    out request.OutputPath, out error))
                {
                    return false;
                }
            }
            else if (!TakeOneFile(files,
                request.Cal ? "A cal write needs FILE." : "A write needs FILE.",
                request.Cal ? "A cal write takes one FILE." : "A write takes one FILE.",
                out request.InputPath, out error))
            {
                return false;
            }

            return Accept(request, out error);
        }

        static IReadOnlyList<string> Trailing(List<string> positionals, int prefixLen)
        {
            if (positionals.Count <= prefixLen)
            {
                return Array.Empty<string>();
            }

            return positionals.GetRange(prefixLen, positionals.Count - prefixLen);
        }

        static bool TakeOneFile(IReadOnlyList<string> files, string need, string tooMany, out string? path, out string? error)
        {
            if (files.Count != 1)
            {
                path = null;
                error = files.Count == 0 ? need : tooMany;
                return false;
            }

            path = files[0];
            error = null;
            return true;
        }

        static bool TakeOptionalOutput(IReadOnlyList<string> files, Request request, string command, out string? error)
        {
            if (files.Count > 1)
            {
                error = command + " takes at most one FILE.";
                return false;
            }

            if (files.Count == 1)
            {
                request.OutputPath = files[0];
            }

            error = null;
            return true;
        }

        static bool ParseDtc(List<string> positionals, Request request, out string? error)
        {
            if (!positionals[0].Equals("kwp", StringComparison.OrdinalIgnoreCase))
            {
                error = "DTC read and clear are KWP commands.";
                return false;
            }

            bool read = positionals[2].Equals("read", StringComparison.OrdinalIgnoreCase);
            bool obd = positionals[2].Equals("obd", StringComparison.OrdinalIgnoreCase);
            bool clear = positionals[2].Equals("clear", StringComparison.OrdinalIgnoreCase);
            if (!read && !obd && !clear)
            {
                error = "DTC command must be read, obd, or clear.";
                return false;
            }

            if ((request.LayoutName != null) || request.NoVerify || (request.EepromPart != null))
            {
                error = "dtc does not take --layout, --no-verify, or an EEPROM part.";
                return false;
            }

            IReadOnlyList<string> files = Trailing(positionals, 3);
            if (clear)
            {
                if (files.Count != 0)
                {
                    error = "dtc clear does not take a file.";
                    return false;
                }
            }
            else if (!TakeOptionalOutput(files, request, obd ? "dtc obd" : "dtc read", out error))
            {
                return false;
            }

            request.Kwp = true;
            request.DtcRead = read;
            request.DtcObd = obd;
            request.DtcClear = clear;
            error = null;
            return true;
        }

        static bool ParseEepromEdit(List<string> positionals, Request request, bool lockout, out string? error)
        {
            string command = lockout ? "lockout clear" : "immo off";
            if (!positionals[0].Equals("bootmode", StringComparison.OrdinalIgnoreCase))
            {
                error = lockout ? "Lockout clear is a bootmode command." : "Immo off is a bootmode command.";
                return false;
            }

            string mode = lockout ? "clear" : "off";
            if (!positionals[2].Equals(mode, StringComparison.OrdinalIgnoreCase))
            {
                error = lockout ? "Lockout command must be clear." : "Immo command must be off.";
                return false;
            }

            if (request.Slow)
            {
                error = "--slow applies to KWP.";
                return false;
            }

            if (request.LayoutName != null)
            {
                error = command + " does not take --layout.";
                return false;
            }

            if (!TakeOptionalOutput(Trailing(positionals, 3), request, command, out error))
            {
                return false;
            }

            if (lockout)
            {
                request.LockoutClear = true;
            }
            else
            {
                request.ImmoOff = true;
            }

            return true;
        }

        static bool ParseEeprom(List<string> positionals, Request request, out string? error)
        {
            if (!BeginBootmode(positionals, request, "EEPROM read and write are bootmode commands.", out error))
            {
                return false;
            }

            bool read = positionals[2].Equals("read", StringComparison.OrdinalIgnoreCase);
            bool write = positionals[2].Equals("write", StringComparison.OrdinalIgnoreCase);
            if (!read && !write)
            {
                error = "EEPROM command must be read or write.";
                return false;
            }

            IReadOnlyList<string> files = Trailing(positionals, 3);
            if (read)
            {
                if (request.NoVerify)
                {
                    error = "An EEPROM read does not take --no-verify.";
                    return false;
                }

                if (!TakeOneFile(files, "An EEPROM read needs FILE.", "An EEPROM read takes one FILE.", out request.OutputPath, out error))
                {
                    return false;
                }

                request.EepromRead = true;
            }
            else
            {
                if (!TakeOneFile(files, "An EEPROM write needs FILE.", "An EEPROM write takes one FILE.", out request.InputPath, out error))
                {
                    return false;
                }

                request.EepromWrite = true;
            }

            return Accept(request, out error);
        }

        static bool Accept(Request request, out string? error)
        {
            bool eepromCommand = request.ImmoOff || request.LockoutClear || request.EepromRead || request.EepromWrite;
            if ((request.EepromPart != null) && !eepromCommand)
            {
                error = "An EEPROM part applies to bootmode immo off, lockout clear, eeprom read, or eeprom write.";
                return false;
            }

            bool writeFull = request.Kwp && !request.Read && !request.Diff && !request.Cal && !request.HeldEeprom && !request.OnChip;
            if (request.DryRun && !writeFull)
            {
                error = "--dry-run applies to an M3.8.x/M5.9.2 kwp write full. Nothing was sent.";
                return false;
            }

            error = null;
            return true;
        }

        static string CommandError()
        {
            return "Pass usb, layouts, or kwp or bootmode, then info, verify, reset, read, write, dtc, immo, or lockout.";
        }

        static bool BeginBootmode(List<string> positionals, Request request, string kwpError, out string? error)
        {
            if (positionals[0].Equals("kwp", StringComparison.OrdinalIgnoreCase))
            {
                error = kwpError;
                return false;
            }

            if (!positionals[0].Equals("bootmode", StringComparison.OrdinalIgnoreCase))
            {
                error = "Protocol must be kwp or bootmode.";
                return false;
            }

            error = BootmodeOptionError(request);
            return error == null;
        }

        static bool ParseReset(List<string> positionals, Request request, out string? error)
        {
            if (!BeginBootmode(positionals, request, "Reset is a bootmode command.", out error))
            {
                return false;
            }

            if ((Trailing(positionals, 2).Count != 0) || request.NoVerify || (request.EepromPart != null))
            {
                error = "reset does not take a file, --no-verify, or an EEPROM part.";
                return false;
            }

            request.Reset = true;
            return Accept(request, out error);
        }

        static bool ParseVerify(List<string> positionals, Request request, out string? error)
        {
            if (!BeginBootmode(positionals, request, "Full-chip verify is a bootmode command.", out error))
            {
                return false;
            }

            if (request.NoVerify)
            {
                error = "verify does not take --no-verify.";
                return false;
            }

            if (!TakeOneFile(Trailing(positionals, 2), "verify needs FILE.", "verify takes one FILE.", out request.InputPath, out error))
            {
                return false;
            }

            request.Verify = true;
            return Accept(request, out error);
        }

        static string? BootmodeOptionError(Request request)
        {
            if (request.Slow)
            {
                return "--slow applies to KWP.";
            }

            if (request.LayoutName != null)
            {
                return "Boot mode reads the chip id. Do not pass --layout.";
            }

            return null;
        }

        static bool ParseTiming(List<string> positionals, Request request, out string? error)
        {
            if (!positionals[0].Equals("kwp", StringComparison.OrdinalIgnoreCase))
            {
                error = "Timing check is a kwp command.";
                return false;
            }

            if ((Trailing(positionals, 2).Count != 0) || request.Slow || request.DryRun || request.NoVerify || (request.LayoutName != null) || (request.EepromPart != null))
            {
                error = "kwp timing does not take a file, --slow, --dry-run, --layout, --no-verify, or an EEPROM part.";
                return false;
            }

            request.Kwp = true;
            request.TimingWake = true;
            return Accept(request, out error);
        }

        static bool ParseInfo(List<string> positionals, Request request, out string? error)
        {
            error = null;
            if (positionals[0].Equals("kwp", StringComparison.OrdinalIgnoreCase))
            {
                request.Kwp = true;
            }
            else if (!positionals[0].Equals("bootmode", StringComparison.OrdinalIgnoreCase))
            {
                error = "Protocol must be kwp or bootmode.";
                return false;
            }

            if (!request.Kwp && request.Slow)
            {
                error = "--slow applies to KWP.";
                return false;
            }

            if ((request.LayoutName != null) || request.NoVerify || request.Force)
            {
                error = "info does not take --layout, --no-verify, or --force.";
                return false;
            }

            if (!TakeOptionalOutput(Trailing(positionals, 2), request, "info", out error))
            {
                return false;
            }

            request.Info = true;
            return Accept(request, out error);
        }

        static bool HasFlashOption(Request request)
        {
            return (request.LayoutName != null)
                || request.HasBaud
                || request.UsbIndex.HasValue
                || request.Slow
                || request.DryRun
                || request.NoVerify
                || request.Force;
        }

        static void Usage(TextWriter writer)
        {
            writer.WriteLine("Usage: ecuflash [-h|-?] [--help] [-V|--version]");
            writer.WriteLine("       ecuflash [-v...] [-d|--debug] <command>...");
            writer.WriteLine("       ecuflash usb");
            writer.WriteLine("       ecuflash layouts");
            writer.WriteLine("       ecuflash <kwp|bootmode> info [FILE]");
            writer.WriteLine("       ecuflash kwp timing");
            writer.WriteLine("       ecuflash kwp dtc <read|obd> [FILE]");
            writer.WriteLine("       ecuflash kwp dtc clear");
            writer.WriteLine("       ecuflash bootmode <immo off|lockout clear> [--95040|--95P08|--95080|--95160] [FILE]");
            writer.WriteLine("       ecuflash bootmode eeprom <read|write> [--95040|--95P08|--95080|--95160] FILE");
            writer.WriteLine("       ecuflash bootmode verify FILE");
            writer.WriteLine("       ecuflash bootmode reset");
            writer.WriteLine("       ecuflash kwp read full [--layout NAME] FILE");
            writer.WriteLine("       ecuflash kwp read <cal|eeprom> FILE");
            writer.WriteLine("       ecuflash bootmode read full FILE");
            writer.WriteLine("       ecuflash bootmode read onchip LOW HIGH");
            writer.WriteLine("       ecuflash <kwp|bootmode> read diff BASE OUT");
            writer.WriteLine("       ecuflash <kwp|bootmode> write <full|diff> FILE");
            writer.WriteLine("       ecuflash kwp write cal FILE");
        }

        static void Help(TextWriter writer)
        {
            Usage(writer);
            writer.WriteLine();
            writer.WriteLine("A write erases sectors as part of the write. There is no erase command.");
            writer.WriteLine("Boot-mode commands need the ECU already in boot mode.");
            writer.WriteLine("File arguments come after the command words. Role depends on the command.");
            writer.WriteLine();
            writer.WriteLine("Commands:");
            Command(writer, "usb", "Print each FTDI, CH340, or OpenPort device as index, type, free or in use, description, and serial.");
            Command(writer, "layouts", "Print each layout basename under MemoryLayouts.");
            Command(writer, "kwp info", "Read the ECU identification. An optional FILE writes the same lines.");
            Command(writer, "kwp timing", "On the programming wake, set the inter-byte gap from the timing limits and read the ident list. Erase does not start.");
            Command(writer, "kwp dtc read", "Read the diagnostic trouble codes in the 0x01 session. An optional FILE writes the same lines.");
            Command(writer, "kwp dtc obd", "Read stored and pending codes at address 0x33. The session stays at 10400. An optional FILE writes the same lines.");
            Command(writer, "kwp dtc clear", "Clear diagnostic information in the 0x01 session.");
            Command(writer, "bootmode info", "Read device, bus, and flash layout. An optional FILE writes the same lines.");
            Command(writer, "bootmode immo off", "Read the EEPROM, set immo off, save a backup, and write it back.");
            Command(writer, "bootmode lockout clear", "Read the EEPROM, clear lockout, save a backup, and write it back.");
            Command(writer, "bootmode eeprom read", "Read the physical EEPROM to FILE. Does not write the chip.");
            Command(writer, "bootmode eeprom write", "Write FILE to the physical EEPROM. Asks before writing.");
            Command(writer, "bootmode verify", "Checksum each sector of FILE. Does not read or write the chip.");
            Command(writer, "bootmode reset", "Software reset, then close the port. The boot pin chooses what starts.");
            Command(writer, "kwp read full", "Read the layout to FILE. A held session uses kwp read cal.");
            Command(writer, "kwp read cal", "Read 49152 bytes, 0x0000-0xBFFF, to FILE. Pass --slow.");
            Command(writer, "kwp read eeprom", "Read the 24C02, 256 bytes, to FILE. Pass --slow. Pin 43 stays off +12 V. A missed block is FF in the file.");
            Command(writer, "kwp read diff", "Read sectors that differ from BASE into OUT.");
            Command(writer, "kwp write full", "Write FILE. A 128KB or 256KB file with /1/M3.8 or /1/M5.9 in the ident fast-inits unless --slow, tries 0x11 then 0x01, sends the speed byte before the key, and erases. --baud 10400 or 9600 selects 0x14. --dry-run stops after the idents. A layout is not required. Any other file uses the ME7 writer.");
            Command(writer, "kwp write cal", "Erase and write 0x0000-0xBFFF from FILE. Pass --slow.");
            Command(writer, "kwp write diff", "Write sectors that differ from FILE. An M3.8.x/M5.9.2 file is refused.");
            Command(writer, "bootmode read full", "Read the chip to FILE.");
            Command(writer, "bootmode read onchip", "Read on-chip flash to LOW and HIGH. The length follows IDMEM.");
            Command(writer, "bootmode read diff", "Read sectors that differ from BASE into OUT.");
            Command(writer, "bootmode write full", "Write FILE.");
            Command(writer, "bootmode write diff", "Write sectors that differ from FILE.");
            writer.WriteLine("Options:");
            Option(writer, "-h, -?", "print the usage and exit");
            Option(writer, "--help", "print this help and exit");
            Option(writer, "-V, --version", "print the build version and exit");
            Option(writer, "-v..., --verbose", "more stderr detail (USER, LOG, DEV)");
            Option(writer, "-d, --debug", "print TRACE protocol detail on stderr");
            Option(writer, "--layout [NAME]", "layout basename or 1m, 512k, 256k; no NAME lists them");
            Option(writer, "--usb N", "device index from usb; the first free device is used if omitted");
            Option(writer, "--baud RATE", "KWP session baud, the boot-mode baud, or the M3.8.x/M5.9.2 speed byte");
            Option(writer, "--slow", "KWP slow init. Fast init is the default. The speed byte still comes from --baud");
            Option(writer, "--dry-run", "M3.8.x/M5.9.2 kwp write full wakes, reads the idents, and closes before the speed byte");
            Option(writer, "--no-verify", "match clearing Verify Read or Verify Write");
            Option(writer, "--95040, --95P08, --95080, --95160", "EEPROM part. No flag reads the chip and chooses. A flag forces that part: 95040 on P4.7, others on P6.3");
            Option(writer, "-f, --force", "answer confirmation prompts and do not wait");
            writer.WriteLine();
            writer.WriteLine("Output: product lines go to stdout indented two spaces, or to FILE unindented.");
            writer.WriteLine("Stderr: errors, progress, prompts, Elapsed, and -v/-d. Quiet except errors, progress, and Elapsed.");
            writer.WriteLine("-v shows USER status; -vv adds LOG; -vvv adds DEV; -d adds TRACE.");
            writer.WriteLine("With -vv or higher, USER, LOG, and DEV lines start with elapsed time from command start.");
            writer.WriteLine("With -d, TRACE lines start with elapsed time from command start.");
            writer.WriteLine();
            writer.WriteLine(SizeLayoutText());
            writer.WriteLine("kwp read cal reads 49152 bytes, 0x0000-0xBFFF. It is not a full flash.");
            writer.WriteLine("kwp read eeprom reads the 24C02, 256 bytes. It does not write the chip. A missed block is FF in the file.");
            writer.WriteLine("kwp write cal keeps the wake at 10400. With no --baud the session is 38400.");
            writer.WriteLine("--baud 10400 or 9600 stays at 10400. 38400 and above use 38400.");
            writer.WriteLine("An M3.8.x/M5.9.2 kwp write full uses that same speed byte. With no --baud the byte is 0x50 at 38400. --slow chooses slow init.");
            writer.WriteLine("Other KWP commands default to 124800, the highest listed rate that does not exceed --baud.");
            writer.WriteLine("KWP baud list: 124800, 52800, 38400, 10400, 9600. Boot mode defaults to 57600.");
        }

        static void Command(TextWriter writer, string name, string text)
        {
            writer.WriteLine("  " + name);
            writer.WriteLine("          " + text);
            writer.WriteLine();
        }

        static void Option(TextWriter writer, string spec, string text)
        {
            const int column = 24;
            string prefix = "  " + spec;
            if (prefix.Length >= column)
            {
                writer.WriteLine(prefix);
                writer.WriteLine(new string(' ', column) + text);
                return;
            }

            writer.WriteLine(prefix.PadRight(column) + text);
        }

        static bool HasVerbose(string[] args)
        {
            foreach (string arg in args)
            {
                if ((arg == "--verbose") || ((arg.Length >= 2) && (arg[0] == '-') && arg.Skip(1).All(c => c == 'v')))
                {
                    return true;
                }
            }

            return false;
        }

        static string VersionText()
        {
            var attribute = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>();
            string version = attribute?.InformationalVersion ?? "";
            if (string.IsNullOrEmpty(version))
            {
                version = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "0.0.0.0";
            }

            return version;
        }

        static void LogStatus(string message, StatusMessageType messageType)
        {
            if (messageType == StatusMessageType.TRACE)
            {
                if (DebugTrace)
                {
                    Err(StampElapsed(message));
                }

                return;
            }

            int need;
            switch (messageType)
            {
                case StatusMessageType.ERROR:
                case StatusMessageType.PROGRESS:
                    need = 0;
                    break;
                case StatusMessageType.USER:
                    need = 1;
                    break;
                case StatusMessageType.LOG:
                    need = 2;
                    break;
                case StatusMessageType.DEV:
                case StatusMessageType.DEV_USER:
                    need = 3;
                    break;
                default:
                    need = 2;
                    break;
            }

            if ((Verbosity >= 2) && (need >= 1))
            {
                message = StampElapsed(message);
            }

            Log(need, message);
        }

        static string StampElapsed(string message)
        {
            if (CommandClock == null)
            {
                return message;
            }

            return FormatElapsed(CommandClock.Elapsed) + " " + message;
        }

        static void Result(string message)
        {
            lock (LogLock)
            {
                Console.Out.WriteLine(message);
            }
        }

        static void Err(string message)
        {
            lock (LogLock)
            {
                if (PercentOnLine)
                {
                    Console.Error.Write('\r');
                    if (message.Length < LineColumns)
                    {
                        message = message.PadRight(LineColumns);
                    }

                    PercentOnLine = false;
                    LineColumns = PercentColumns;
                }

                Console.Error.WriteLine(message);
            }
        }

        static void FinishRewrittenLine()
        {
            lock (LogLock)
            {
                if (!PercentOnLine)
                {
                    return;
                }

                Console.Error.WriteLine();
                PercentOnLine = false;
                LineColumns = PercentColumns;
            }
        }

        static void WritePercent(float percentComplete)
        {
            int shown = (int)Math.Floor(percentComplete);
            bool done = shown >= 100;
            if (done && PercentFinished)
            {
                return;
            }

            PercentFinished = done;
            WriteRewritten(shown.ToString() + "%", done);
        }

        static void WriteRewritten(string text, bool done)
        {
            lock (LogLock)
            {
                LineColumns = Math.Max(LineColumns, Math.Max(PercentColumns, text.Length));
                Console.Error.Write('\r');
                Console.Error.Write(text.PadRight(LineColumns));
                if (done)
                {
                    Console.Error.WriteLine();
                    PercentOnLine = false;
                    LineColumns = PercentColumns;
                }
                else
                {
                    Console.Error.Flush();
                    PercentOnLine = true;
                }
            }
        }

        static void Error(string message) => Err(message);
        static void Progress(string message) => Err(message);
        static void Prompt(string message) => Err(message);

        static void ErrLines(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            foreach (string line in text.Replace("\r\n", "\n").Split('\n'))
            {
                Err(line);
            }
        }

        static void EmitOutcome(bool success, string text) => ErrLines(text);

        static void Log(int minLevel, string message)
        {
            if (Verbosity >= minLevel)
            {
                Err(message);
            }
        }

        static string FormatElapsed(TimeSpan elapsed)
        {
            return $"{(int)elapsed.TotalHours:D2}:{elapsed.Minutes:D2}:{elapsed.Seconds:D2}.{elapsed.Milliseconds:D3}";
        }

        internal sealed class Request
        {
            public bool UsbList;
            public bool LayoutList;
            public bool Info;
            public bool TimingWake;
            public bool Kwp;
            public bool M38M59File;
            public int M38M59FileLength;
            public bool Read;
            public bool Verify;
            public bool Diff;
            public bool Cal;
            public bool HeldEeprom;
            public string? LayoutName;
            public string? InputPath;
            public string? OutputPath;
            public uint Baud;
            public bool HasBaud;
            public int? UsbIndex;
            public bool Slow;
            public bool NoVerify;
            public bool Force;
            public bool DtcRead;
            public bool DtcObd;
            public bool DtcClear;
            public bool DryRun;
            public bool ImmoOff;
            public bool LockoutClear;
            public bool EepromRead;
            public bool EepromWrite;
            public string? EepromPart;
            public bool Reset;
            public bool OnChip;
            public int Verbosity;
            public bool Debug;
        }
    }
}

// vi: set sw=4 ts=8 expandtab:
