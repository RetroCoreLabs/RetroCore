//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Chips.GeneralInstruments;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// Keys pressed on an online terminal go out on the host line, not to the screen; on a local
    /// terminal they go to the screen and nothing reaches the line.
    /// </summary>
    /// <remarks>
    /// The Online switch is setup parameter byte 3 bit 1 (factory 0x23 = Toggle, boots local;
    /// 0x21 = Online). With Online set the firmware boots into line mode 0: it shows what the host
    /// sends but drops every key, and stays there until SIO channel A reports DCD and CTS both
    /// active through an external/status interrupt; then the line-state lookup (U33 0x4000, table
    /// at 0x387E) goes to mode 2 and keys go out on the line. The machine's cable model raises
    /// CTS and then DCD while a transport on serial0 is open and the firmware holds DTR, so a
    /// terminal saved as Online comes up online by itself; the diagnostics at the bottom measured
    /// each step. Raising the status port's /CAR input, feeding host bytes, or looping the
    /// terminal's own DTR straight back as DCD did not take it online (measured too). The host
    /// line is the SIO channel behind <c>IConsoleHost.PrimaryConsole</c>; its output event carries
    /// every byte the firmware transmits.
    /// </remarks>
    [TestFixture]
    public class Tdv2215KeyboardToHostLineTests
    {
        private const ushort LineModeCell = 0x5DF8;

        /// <summary>
        /// Enough instructions for the cable model to settle, raise CTS and DCD, and for the
        /// firmware to react to them.
        /// </summary>
        private const int LineUpInstructions = 9_000_000;

        private static void Chord(TDV2215Machine machine, HostKey key)
        {
            machine.KeyDown(HostKey.LeftAlt);
            machine.KeyDown(key);
            machine.KeyUp(key);
            machine.KeyUp(HostKey.LeftAlt);
        }

        private static void Tap(TDV2215Machine machine, HostKey key, int instructions)
        {
            machine.KeyDown(key);
            machine.KeyUp(key);
            machine.Run(instructions);
        }

        private static TDV2215Machine Booted(byte parameterByte3)
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            machine.Earom.ProgramPackedByte(3, parameterByte3);
            machine.Reset();
            machine.Run(6_000_000);
            return machine;
        }

        private static FakeTransport AttachOpenHost(TDV2215Machine machine)
        {
            FakeTransport host = new FakeTransport();
            IMachineConsole line = ((IConsoleHost)machine).PrimaryConsole;
            machine.CharacterDevices.RegisterDevice(line);
            Assert.That(machine.CharacterDevices.Attach(line.Name, host, "fake"), Is.True);
            return host;
        }

        /// <summary>
        /// Boots with the Online switch set and an open host on serial0, and waits for the cable
        /// model to take the line online.
        /// </summary>
        private static TDV2215Machine BootedOnline(out FakeTransport host)
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            machine.Earom.ProgramPackedByte(3, 0x21);
            host = AttachOpenHost(machine);
            machine.Reset();
            machine.Run(6_000_000 + LineUpInstructions);
            Assert.That(machine.MemoryMap.PeekByte(LineModeCell), Is.EqualTo(2), "precondition: Online set and a host attached boots the line online");
            return machine;
        }

        private static string Hex(StringBuilder bytes) => bytes.ToString().TrimEnd();

        [Test]
        public void OnlineTerminal_SendsPressedKeysToTheHostLine_AndDoesNotEchoThem()
        {
            TDV2215Machine machine = BootedOnline(out _);
            IMachineConsole line = ((IConsoleHost)machine).PrimaryConsole;
            StringBuilder sent = new StringBuilder();
            line.OnByteOutput += b => sent.Append(b.ToString("X2")).Append(' ');

            Tap(machine, HostKey.A, 300_000);
            Tap(machine, HostKey.B, 300_000);
            machine.KeyDown(HostKey.LeftShift);
            Tap(machine, HostKey.C, 300_000);
            machine.KeyUp(HostKey.LeftShift);
            machine.KeyDown(HostKey.LeftShift);
            Tap(machine, HostKey.Return, 300_000);
            machine.KeyUp(HostKey.LeftShift);
            machine.Run(1_000_000);

            Assert.That(Hex(sent), Is.EqualTo("61 62 43 0D"), "a, b, C and RETURN as the host sees them");
            Assert.That(machine.Display.GetRowText(0).TrimEnd('.'), Is.Empty, "online, the firmware does not echo locally");
            Assert.That(machine.MemoryMap.PeekByte(LineModeCell), Is.EqualTo(2), "typing does not disturb the line");
        }

        /// <summary>
        /// The cable drives the status buffer's /CAR input as well as the SIO's DCD, because on
        /// the real connector they are the same wire. It matters: the SIO's DCD only reaches the
        /// firmware as an external/status interrupt, which is missed when it lands at the wrong
        /// moment, while the firmware POLLS /CAR in its periodic task at 0x0530 and re-evaluates
        /// the line state from it. Driving only the SIO left the terminal offline at random.
        /// </summary>
        [Test]
        public void TheCable_DrivesTheStatusPortCarrier_NotOnlyTheSioDcd()
        {
            TDV2215Machine machine = Booted(0x21);
            Assert.That(machine.Ports.Carrier, Is.False, "nothing attached: no carrier");
            Assert.That((machine.Ports.StatusPort & 0x04), Is.EqualTo(0x04), "/CAR reads high when there is no carrier");

            AttachOpenHost(machine);
            machine.Run(LineUpInstructions);

            Assert.That(machine.Ports.Carrier, Is.True, "the cable raises carrier");
            Assert.That((machine.Ports.StatusPort & 0x04), Is.EqualTo(0), "/CAR reads low, which is what the firmware polls for");
            Assert.That(machine.MemoryMap.PeekByte(LineModeCell), Is.EqualTo(2));
        }

        [Test]
        public void OnlineTerminal_SendsTextInputToTheHostLine()
        {
            TDV2215Machine machine = BootedOnline(out _);
            IMachineConsole line = ((IConsoleHost)machine).PrimaryConsole;
            StringBuilder sent = new StringBuilder();
            line.OnByteOutput += b => sent.Append(b.ToString("X2")).Append(' ');

            machine.TextInput('@');
            machine.Run(300_000);
            machine.TextInput('L');
            machine.Run(300_000);
            machine.TextInput('\r');
            machine.Run(1_000_000);

            Assert.That(Hex(sent), Is.EqualTo("40 4C 0D"));
        }

        [Test]
        public void OnlineTerminal_WithoutAHost_DropsKeys_ButShowsWhatArrivesOnTheLine()
        {
            TDV2215Machine machine = Booted(0x21);
            Assert.That(machine.MemoryMap.PeekByte(LineModeCell), Is.EqualTo(0), "Online set, nothing attached: mode 0");
            IMachineConsole line = ((IConsoleHost)machine).PrimaryConsole;
            StringBuilder sent = new StringBuilder();
            line.OnByteOutput += b => sent.Append(b.ToString("X2")).Append(' ');

            Tap(machine, HostKey.A, 300_000);
            machine.Run(1_000_000);
            Assert.That(Hex(sent), Is.Empty, "no line, so the key goes nowhere");
            Assert.That(machine.Display.GetRowText(0).TrimEnd('.'), Is.Empty, "and it is not echoed either");

            line.TryWriteByte((byte)'U');
            line.TryWriteByte((byte)'*');
            machine.Run(1_000_000);
            Assert.That(machine.Display.GetRowText(0), Does.StartWith("U*"), "the receiver still shows what the host sends");
        }

        /// <summary>
        /// Measured: losing carrier takes the terminal offline, and giving it back is not enough
        /// on its own. The firmware hangs the line up and does not put itself back on it; a reset
        /// with the host still there does (<see cref="Reset_WithTheHostStillAttached_ComesBackOnline"/>).
        /// </summary>
        [Test]
        public void ClosingTheHost_TakesTheTerminalOffline_AndReopeningAloneDoesNotBringItBack()
        {
            TDV2215Machine machine = BootedOnline(out FakeTransport host);
            IMachineConsole line = ((IConsoleHost)machine).PrimaryConsole;
            ISerialPort port = (ISerialPort)line;
            StringBuilder sent = new StringBuilder();
            line.OnByteOutput += b => sent.Append(b.ToString("X2")).Append(' ');

            host.State = ConsoleTransportState.Closed;
            machine.Run(LineUpInstructions);
            Assert.That(port.GetSignal(ConsoleSignal.Dcd), Is.False, "the cable dropped DCD");
            Assert.That(port.GetSignal(ConsoleSignal.Cts), Is.False, "and CTS");
            Assert.That(machine.MemoryMap.PeekByte(LineModeCell), Is.EqualTo(0), "no longer online");
            Tap(machine, HostKey.A, 300_000);
            machine.Run(1_000_000);
            Assert.That(Hex(sent), Is.Empty, "a key with the line down goes nowhere");

            // The host comes back, but the firmware stays hung up: it does not put itself back on
            // a line it has already let go. Its DTR stays released, and the line acts as a modem
            // (Ronny, 2026-12-09): a terminal holding DTR released after raising it has hung up,
            // so carrier stays down until DTR comes back (before, the cable raised it regardless).
            host.State = ConsoleTransportState.Open;
            machine.Run(LineUpInstructions);
            Assert.That(port.GetSignal(ConsoleSignal.Dtr), Is.False, "the terminal keeps DTR released");
            Assert.That(port.GetSignal(ConsoleSignal.Dcd), Is.False, "so the modem gives no carrier");
            Assert.That(machine.MemoryMap.PeekByte(LineModeCell), Is.EqualTo(0), "but the firmware stays offline");

            machine.Reset();
            machine.Run(6_000_000 + LineUpInstructions);
            Assert.That(machine.MemoryMap.PeekByte(LineModeCell), Is.EqualTo(2), "a reset with the host there reconnects");
            sent.Clear();
            Tap(machine, HostKey.B, 300_000);
            machine.Run(1_000_000);
            Assert.That(Hex(sent), Is.EqualTo("62"), "and keys reach the line again");
        }

        /// <summary>
        /// A PC keyboard's æ ø å reach the host as the 129903 layout's codes (7B 7C 7D). They sent
        /// nothing before: the keyboard had no entry for the PC's Norwegian keys.
        /// </summary>
        [Test]
        public void NordicLetters_FromThePcKeyboard_ReachTheHost()
        {
            TDV2215Machine machine = BootedOnline(out _);
            IMachineConsole line = ((IConsoleHost)machine).PrimaryConsole;
            StringBuilder sent = new StringBuilder();
            line.OnByteOutput += b => sent.Append(b.ToString("X2")).Append(' ');
            Tap(machine, HostKey.NordicAE, 300_000);
            Tap(machine, HostKey.NordicOE, 300_000);
            Tap(machine, HostKey.NordicAA, 300_000);
            machine.Run(1_000_000);
            Assert.That(Hex(sent), Is.EqualTo("7B 7C 7D"));
        }

        [Test]
        public void Reset_WithTheHostStillAttached_ComesBackOnline()
        {
            TDV2215Machine machine = BootedOnline(out _);
            machine.Reset();
            machine.Run(6_000_000 + LineUpInstructions);
            Assert.That(machine.MemoryMap.PeekByte(LineModeCell), Is.EqualTo(2));
            IMachineConsole line = ((IConsoleHost)machine).PrimaryConsole;
            StringBuilder sent = new StringBuilder();
            line.OnByteOutput += b => sent.Append(b.ToString("X2")).Append(' ');
            Tap(machine, HostKey.A, 300_000);
            machine.Run(1_000_000);
            Assert.That(Hex(sent), Is.EqualTo("61"));
        }

        /// <summary>
        /// The live sequence: a host builds the machine, lets it boot, and only then attaches the
        /// COM port (the machine option and <c>console.attach</c> both land after the constructor
        /// has already reset and started it). The terminal must come online then too, without
        /// needing a reset.
        /// </summary>
        [Test]
        public void AttachingTheHostAfterBoot_TakesTheTerminalOnline()
        {
            TDV2215Machine machine = Booted(0x21);
            Assert.That(machine.MemoryMap.PeekByte(LineModeCell), Is.EqualTo(0), "precondition: booted with nothing attached");

            AttachOpenHost(machine);
            machine.Run(LineUpInstructions * 4);

            Assert.That(machine.MemoryMap.PeekByte(LineModeCell), Is.EqualTo(2), "plugging the host in must bring the line up");
            IMachineConsole line = ((IConsoleHost)machine).PrimaryConsole;
            StringBuilder sent = new StringBuilder();
            line.OnByteOutput += b => sent.Append(b.ToString("X2")).Append(' ');
            Tap(machine, HostKey.A, 300_000);
            machine.Run(1_000_000);
            Assert.That(Hex(sent), Is.EqualTo("61"), "and keys must reach the line");
        }

        [Test]
        public void LocalTerminal_EchoesPressedKeys_AndSendsNothingToTheHostLine()
        {
            TDV2215Machine machine = Booted(0x23);
            Assert.That(machine.MemoryMap.PeekByte(LineModeCell), Is.EqualTo(1), "precondition: factory byte 3 = 0x23 boots the line local");
            IMachineConsole line = ((IConsoleHost)machine).PrimaryConsole;
            StringBuilder sent = new StringBuilder();
            line.OnByteOutput += b => sent.Append(b.ToString("X2")).Append(' ');

            Tap(machine, HostKey.A, 300_000);
            Tap(machine, HostKey.B, 300_000);
            machine.Run(1_000_000);

            Assert.That(machine.Display.GetRowText(0), Does.StartWith("ab"));
            Assert.That(Hex(sent), Is.Empty, "local, nothing goes out on the line");
        }

        [Test]
        public void LocalTerminal_WithAHostAttached_StaysLocal()
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            AttachOpenHost(machine);
            machine.Reset();
            machine.Run(6_000_000 + LineUpInstructions);
            Assert.That(machine.MemoryMap.PeekByte(LineModeCell), Is.EqualTo(1), "Toggle boots local whatever the cable says");
            Tap(machine, HostKey.A, 300_000);
            machine.Run(500_000);
            Assert.That(machine.Display.GetRowText(0), Does.StartWith("a"));
        }

        [Test]
        [Explicit("Diagnostic: boots with the Online switch set and drives the SIO's DCD/CTS inputs to see which transition takes the line online.")]
        public void OnlineBoot_WhichModemLineTransitionTakesTheLineOnline()
        {
            // SIO convention: state 0 = the input is active (RR0 bit set), state 1 = inactive.
            string[] names = { "DCD off then on", "CTS off then on", "both off then both on", "both off only", "DCD off only", "both on (no change)" };
            StringBuilder report = new StringBuilder();
            for (int i = 0; i < names.Length; i++)
            {
                TDV2215Machine machine = TestMachine.New();
                machine.ProgramFactorySetupMemory();
                machine.Earom.ProgramPackedByte(3, 0x21);
                machine.Reset();
                machine.Run(6_000_000);
                IMachineConsole line = ((IConsoleHost)machine).PrimaryConsole;
                StringBuilder sent = new StringBuilder();
                line.OnByteOutput += b => sent.Append(b.ToString("X2")).Append(' ');
                Chips.Zilog.SIO.Z80SIO2 sio = machine.Sio;
                Chips.Zilog.SIO.CHANNEL a = Chips.Zilog.SIO.CHANNEL.A;
                switch (i)
                {
                    case 0: sio.SetDCD(a, 1); machine.Run(200_000); sio.SetDCD(a, 0); break;
                    case 1: sio.SetCTS(a, 1); machine.Run(200_000); sio.SetCTS(a, 0); break;
                    case 2: sio.SetDCD(a, 1); sio.SetCTS(a, 1); machine.Run(200_000); sio.SetDCD(a, 0); sio.SetCTS(a, 0); break;
                    case 3: sio.SetDCD(a, 1); sio.SetCTS(a, 1); break;
                    case 4: sio.SetDCD(a, 1); break;
                    case 5: sio.SetDCD(a, 0); sio.SetCTS(a, 0); break;
                }
                machine.Run(2_000_000);
                report.Append(names[i]).Append(": mode ").Append(machine.MemoryMap.PeekByte(LineModeCell))
                    .Append(" 5DF7=0x").Append(machine.MemoryMap.PeekByte(0x5DF7).ToString("X2"))
                    .Append(" 58A6/7=").Append(machine.MemoryMap.PeekByte(0x58A6).ToString("X2")).Append(machine.MemoryMap.PeekByte(0x58A7).ToString("X2"))
                    .Append(" terminal sent [").Append(Hex(sent)).Append(']');
                sent.Clear();
                Tap(machine, HostKey.A, 300_000);
                machine.Run(1_000_000);
                report.Append(" key a sent [").Append(Hex(sent)).Append("] row0 '").Append(machine.Display.GetRowText(0).TrimEnd('.')).Append("'\n");
            }
            TestContext.Out.WriteLine(report.ToString());
        }

        [Test]
        [Explicit("Diagnostic: walks the setup menu to Online=Online and prints which setup-memory bytes changed.")]
        public void OnlineSwitch_WhichSetupMemoryBytesChange()
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            byte[] factory = new byte[Er3400.PackedByteCount];
            machine.Earom.SavePacked(factory);
            machine.Reset();
            machine.Run(3_000_000);
            Chord(machine, HostKey.M);
            machine.Run(300_000);
            Chord(machine, HostKey.M);
            machine.Run(6_000_000);
            Tap(machine, HostKey.Down, 1_000_000);
            Tap(machine, HostKey.Down, 1_000_000);
            Tap(machine, HostKey.NumPadEnter, 6_000_000);
            Assert.That(machine.Display.GetRowText(0), Does.Contain("C o m m u n i c a t i o n"));
            Tap(machine, HostKey.Down, 600_000);
            Tap(machine, HostKey.Down, 600_000);
            Tap(machine, HostKey.NumPadEnter, 3_000_000);
            Tap(machine, HostKey.Left, 1_000_000);
            Tap(machine, HostKey.NumPadEnter, 3_000_000);
            Tap(machine, HostKey.Escape, 3_000_000);
            Tap(machine, HostKey.Escape, 3_000_000);
            Tap(machine, HostKey.NumPadEnter, 40_000_000);
            Tap(machine, HostKey.Escape, 6_000_000);
            byte[] after = new byte[Er3400.PackedByteCount];
            machine.Earom.SavePacked(after);
            StringBuilder report = new StringBuilder();
            report.Append("line mode: ").Append(machine.MemoryMap.PeekByte(LineModeCell)).Append('\n');
            for (int i = 0; i < after.Length; i++)
            {
                if (after[i] != factory[i])
                {
                    report.Append("packed byte ").Append(i).Append(" (0x").Append(i.ToString("X3")).Append("): 0x")
                        .Append(factory[i].ToString("X2")).Append(" -> 0x").Append(after[i].ToString("X2")).Append('\n');
                }
            }
            TestContext.Out.WriteLine(report.ToString());
        }

        /// <summary>
        /// A host on the line whose open/closed state the test sets. Bytes are not carried: the
        /// tests write to the port directly.
        /// </summary>
        private sealed class FakeTransport : IConsoleTransport
        {
            public ConsoleTransportState State { get; set; } = ConsoleTransportState.Open;
            public string Name => "fake";
            public event ConsoleTransportStateChanged? OnStateChanged { add { } remove { } }
            public void Attach(IMachineConsole console) { }
            public void Detach() { State = ConsoleTransportState.Closed; }
        }
    }
}
