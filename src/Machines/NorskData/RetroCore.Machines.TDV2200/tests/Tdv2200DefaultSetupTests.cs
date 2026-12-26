//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines.Console;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>
    /// The set-up the emulated 9 S starts with (owner's decision 2026-12-07): Graphic Rendition
    /// SGR, Extended Control Mode On and Modem Leased, held in the set-up memory the firmware reads
    /// at power-on. Nothing in the firmware is patched and no key is pressed for it.
    /// </summary>
    /// <remarks>
    /// Where the firmware reads each changed bit (READ, mask table 9200 chosen at 2140, unpacked at
    /// 10D3 into 5F00 upward): byte 6 bit 3 to 5F22 (Extended Control Mode), byte 6 bits 1-0 to 5F24
    /// (Graphic Rendition, 2 = SGR), byte 7 bits 6-5 to 5F26 (Modem, 0 = Leased). The host line
    /// state is the RAM byte 5948: 4 = waiting for CTS and DCD, 5 = online (READ, table at 8477).
    /// </remarks>
    [TestFixture]
    public class Tdv2200DefaultSetupTests
    {
        // Line-state RAM byte and its two states (READ in the code, see the remarks).
        private const int LineStateAddress = 0x5948;
        private const byte LineWaitingForCtsDcd = 4;
        private const byte LineOnline = 5;

        // Unpacked set-up fields (READ, 10D3 through the table at 9200).
        private const int ExtendedControlField = 0x5F22;
        private const int GraphicRenditionField = 0x5F24;
        private const int ModemField = 0x5F26;

        private const int LineUpInstructions = 21_000_000;

        private static readonly string s_scratch =
            Path.Combine(Path.GetTempPath(), "RetroCore.TDV2200.DefaultSetupTests", Guid.NewGuid().ToString("N"));

        private readonly StringBuilder _sent = new StringBuilder();

        [OneTimeTearDown]
        public void RemoveScratch()
        {
            Tdv2200SpecRig.RemoveFolder(s_scratch);
        }

        /// <summary>
        /// The default bytes are the ones the firmware itself writes when the user, starting from
        /// the older set-up, steps Graphic Rendition to SGR and Extended Control Mode to On
        /// (Function Switches), Modem to Leased (Communication Switches) and makes the switches
        /// permanent. Byte 3 (Online switch) is left out: the menu run starts Online.
        /// </summary>
        [Test]
        public void DefaultSetup_IsWhatTheFirmwaresOwnMenuWrites()
        {
            byte[] stateB = Tdv2200SpecGenerator.MakeStateBSetup(Path.Combine(s_scratch, "b"), out _);
            Tdv2200SpecRig rig = Tdv2200SpecRig.Boot(stateB, Path.Combine(s_scratch, "leased"));
            Tdv2200SpecGenerator.OpenMenuPage(rig, 2);
            // Communication Switches: first row on screen row 2, Modem on row 7. The choices are
            // Leased, Dialed, Inhibit (90A9) and Right stops at Inhibit, so Left from Dialed.
            for (int i = 0; i < 5; i++)
            {
                rig.Press(HostKey.Down, false, 600_000);
            }
            Assert.That(Tdv2200SpecGenerator.ChoiceOf(rig.RowText(7)), Is.EqualTo("Dialed"), rig.RowText(7));
            rig.Press(HostKey.NumPadEnter, false, 3_000_000);
            rig.Press(HostKey.Left, false, 1_000_000);
            rig.Press(HostKey.NumPadEnter, false, 3_000_000);
            Assert.That(Tdv2200SpecGenerator.ChoiceOf(rig.RowText(7)), Is.EqualTo("Leased"), rig.RowText(7));
            rig.Press(HostKey.Escape, false, 3_000_000);
            rig.Press(HostKey.Escape, false, 3_000_000);
            Assert.That(rig.RowText(9), Does.Contain("Make Switches Permanent"), "the exit menu");
            rig.Press(HostKey.NumPadEnter, false, 3_000_000);
            rig.Press(HostKey.Escape, false, 20_000_000);
            byte[] written = new byte[Tdv2200SpecGenerator.SetupByteCount];
            for (int i = 0; i < written.Length; i++)
            {
                written[i] = rig.Machine.Earom.ReadPackedByte(i);
            }
            TestContext.Out.WriteLine("menu wrote " + Tdv2200SpecGenerator.Hex(written));
            for (int i = 0; i < written.Length; i++)
            {
                if (i == 3)
                {
                    continue;
                }
                Assert.That(written[i], Is.EqualTo(TDV2200Machine.FactoryParameters[i]), "set-up byte " + i);
            }
        }

        /// <summary>
        /// The set-up values a fresh terminal (no saved set-up) unpacks for the printer and bell
        /// fields RetroTerm and ndterm need a power-on value for (23 December 2026): Printer
        /// Form-feed 5F2F, Printer Mode 5F28, Margin Bell 5F25, Key Click 5F14, Bell 5F16 and
        /// Terminal Nationality 5F36. Each is the index of the choice in the set-up list (as 5F22, 5F24 and 5F26 above).
        /// </summary>
        [Test]
        public void FreshTerminal_PrinterAndBellFields()
        {
            TDV2200Machine machine = BootedOnline(new FakeTransport(), out IMachineConsole line);
            Assert.That(machine.SetupMemoryRestored, Is.False);
            // Measured 23 December 2026. The choice order is the set-up menu's (ghidra-command-lists.md,
            // the validated token rule): Key Click "On, Off", so 01 is OFF on a fresh terminal.
            Assert.That(machine.MemoryMap.PeekByte(0x5F2F), Is.EqualTo((byte)0), "Printer Form-feed None");
            Assert.That(machine.MemoryMap.PeekByte(0x5F28), Is.EqualTo((byte)0), "Printer Mode Local/Rem.");
            Assert.That(machine.MemoryMap.PeekByte(0x5F25), Is.EqualTo((byte)0), "Margin Bell On");
            Assert.That(machine.MemoryMap.PeekByte(0x5F14), Is.EqualTo((byte)1), "Key Click Off");
            Assert.That(machine.MemoryMap.PeekByte(0x5F16), Is.EqualTo((byte)0), "Bell On");
            Assert.That(machine.MemoryMap.PeekByte(0x5F36), Is.EqualTo((byte)0), "Terminal Nationality Norwegian");
        }

        /// <summary>
        /// A fresh terminal (no saved set-up) unpacks SGR, Extended Control On and Leased, CSI A
        /// moves the cursor up, and the TABRight key sends the Mode-On form ESC [ 4 0 _.
        /// </summary>
        [Test]
        public void FreshTerminal_StartsWithSgrAndExtendedControlOn()
        {
            TDV2200Machine machine = BootedOnline(new FakeTransport(), out IMachineConsole line);
            Assert.That(machine.SetupMemoryRestored, Is.False);
            Assert.That(machine.MemoryMap.PeekByte(ExtendedControlField), Is.EqualTo((byte)1), "Extended Control Mode On");
            Assert.That(machine.MemoryMap.PeekByte(GraphicRenditionField), Is.EqualTo((byte)2), "Graphic Rendition SGR");
            Assert.That(machine.MemoryMap.PeekByte(ModemField), Is.EqualTo((byte)0), "Modem Leased");

            Send(machine, line, new byte[] { 0x0A, 0x0A, 0x0A });
            int rowBefore = CursorRow(machine);
            Send(machine, line, new byte[] { 0x1B, (byte)'[', (byte)'A' });
            Assert.That(CursorRow(machine), Is.EqualTo(rowBefore - 1), "CSI A moved the cursor up a row");

            Tdv4580Keyboard keyboard = new Tdv4580Keyboard(Tdv2200TestRoms.Keyboard965313);
            Span<byte> codes = stackalloc byte[2];
            int n = keyboard.CodesFor(Tdv4580Keyboard.PositionOf("A49"), false, false, false, codes);
            Assert.That(n, Is.EqualTo(1));
            line.OnByteOutput += OnHostByte;
            _sent.Clear();
            machine.SendKeyCode(codes[0]);
            machine.Run(3_000_000);
            Assert.That(_sent.ToString().TrimEnd(), Is.EqualTo("1B 5B 34 30 5F"), "TABRight with Extended Control On");
        }

        /// <summary>
        /// The host cable pulled while online and plugged in again: with Modem Leased the firmware
        /// goes to "waiting for CTS and DCD" and back online by itself, and keys reach the host
        /// again. No key is pressed and nothing but the cable changes.
        /// </summary>
        [Test]
        public void Replug_TerminalComesBackOnlineByItself()
        {
            FakeTransport cable = new FakeTransport();
            TDV2200Machine machine = BootedOnline(cable, out IMachineConsole line);
            Assert.That(machine.MemoryMap.PeekByte(LineStateAddress), Is.EqualTo(LineOnline), "online after boot");

            cable.State = ConsoleTransportState.Closed;
            machine.Run(5_000_000);
            Assert.That(machine.MemoryMap.PeekByte(LineStateAddress), Is.EqualTo(LineWaitingForCtsDcd), "line lost: waiting for CTS and DCD");

            cable.State = ConsoleTransportState.Open;
            machine.Run(LineUpInstructions);
            Assert.That(machine.MemoryMap.PeekByte(LineStateAddress), Is.EqualTo(LineOnline), "online again with no key pressed");

            line.OnByteOutput += OnHostByte;
            _sent.Clear();
            machine.KeyDown(HostKey.A);
            machine.KeyUp(HostKey.A);
            machine.Run(1_000_000);
            Assert.That(_sent.ToString().TrimEnd(), Is.EqualTo("61"), "a key reaches the host after the re-plug");
        }

        /// <summary>
        /// Modem Dialed: the cable pulled while online and plugged in again leaves the firmware in
        /// state 6 (line lost, keys dropped), which only the online key leaves (code FA, the LOKAL
        /// key G14 on Pause; facts file, line state machine). After it a key reaches the host.
        /// Written for the live run of 2026-12-09, where the terminal sat in state 6.
        /// </summary>
        [Test]
        public void Dialed_Replug_OnlineKeyBringsTheLineBack()
        {
            FakeTransport cable = new FakeTransport();
            // No firmware bytes in the package: fail with the standard text when a ROM file is not installed.
            RetroCore.Testing.TestRoms.Require(typeof(TDV2200Machine));
            TDV2200Machine machine = new TDV2200Machine();
            machine.NvramDirectoryOverride = Path.Combine(s_scratch, Guid.NewGuid().ToString("N"));
            machine.Cpu.ClockSpeed = 0;
            machine.ConfigureFromArgs(new[] { "--setup=tdv2115" });
            machine.Earom.ProgramPackedByte(3, 0x21);
            IMachineConsole line = ((IConsoleHost)machine).PrimaryConsole;
            machine.CharacterDevices.RegisterDevice(line);
            Assert.That(machine.CharacterDevices.Attach(line.Name, cable, "fake"), Is.True);
            machine.Reset();
            machine.Run(LineUpInstructions);
            Assert.That(machine.MemoryMap.PeekByte(LineStateAddress), Is.EqualTo(LineOnline), "online after boot");

            cable.State = ConsoleTransportState.Closed;
            machine.Run(5_000_000);
            cable.State = ConsoleTransportState.Open;
            machine.Run(LineUpInstructions);
            Assert.That(machine.MemoryMap.PeekByte(LineStateAddress), Is.EqualTo((byte)6), "Dialed: line lost, keys dropped");

            machine.KeyDown(HostKey.Pause);
            machine.KeyUp(HostKey.Pause);
            for (int i = 0; i < 4 && machine.MemoryMap.PeekByte(LineStateAddress) != LineOnline; i++)
            {
                machine.Run(LineUpInstructions);
                TestContext.Out.WriteLine("after the online key, step " + i + ": state " + machine.MemoryMap.PeekByte(LineStateAddress));
            }
            Assert.That(machine.MemoryMap.PeekByte(LineStateAddress), Is.EqualTo(LineOnline), "the online key brings the line back");

            line.OnByteOutput += OnHostByte;
            _sent.Clear();
            machine.KeyDown(HostKey.A);
            machine.KeyUp(HostKey.A);
            machine.Run(1_000_000);
            Assert.That(_sent.ToString().TrimEnd(), Is.EqualTo("61"), "a key reaches the host");
        }

        /// <summary>
        /// The keyboard lamps follow the line: the firmware sends keyboard command 05 (lamp 4,
        /// LINE) when the line is online and 07 (lamp 6, WAIT) while it waits for CTS and DCD, and
        /// the operator panel shows them. Ronny, 2026-12-09: the line state must be visible.
        /// </summary>
        [Test]
        public void Lamps_ShowLineOnlineAndWaiting()
        {
            FakeTransport cable = new FakeTransport();
            TDV2200Machine machine = BootedOnline(cable, out IMachineConsole line);
            Assert.That(machine.MemoryMap.PeekByte(LineStateAddress), Is.EqualTo(LineOnline), "online after boot");
            TestContext.Out.WriteLine("online: lamps " + machine.Keyboard.LampsOn.ToString("X2") + " blink " + machine.Keyboard.LampsBlinking.ToString("X2"));
            Assert.That(machine.LampLit(4), Is.True, "LINE lit while online");
            Assert.That(machine.LampLit(6), Is.False, "WAIT out while online");

            cable.State = ConsoleTransportState.Closed;
            machine.Run(5_000_000);
            TestContext.Out.WriteLine("waiting: lamps " + machine.Keyboard.LampsOn.ToString("X2") + " blink " + machine.Keyboard.LampsBlinking.ToString("X2"));
            Assert.That(machine.MemoryMap.PeekByte(LineStateAddress), Is.EqualTo(LineWaitingForCtsDcd), "waiting for CTS and DCD");
            Assert.That(machine.LampLit(6), Is.True, "WAIT lit while waiting");
            // Ronny, 2026-12-12: LINE must say whether the TCP connection is there.
            Assert.That(machine.LampLit(4), Is.False, "LINE out while the TCP connection is closed");

            int lamps = 0;
            bool lokal = false;
            for (int i = 0; i < machine.OperatorPanel.Count; i++)
            {
                if (machine.OperatorPanel[i] is RetroCore.Abstractions.Machines.OperatorPanel.OperatorLamp) lamps++;
                if (machine.OperatorPanel[i].Name == "lokal") lokal = true;
            }
            Assert.That(lamps, Is.EqualTo(8), "eight keyboard lamps on the panel");
            Assert.That(lokal, Is.True, "the LOKAL key on the panel");
        }

        /// <summary>
        /// The host switches lamps L1-L4: the escape dispatch at U93 34A5 takes the final letters R / S / T
        /// through its table at 34B0 (index = letter AND 1F) to 3565 (lamp off, keyboard command
        /// 09-0C), 352E (on, 01-04) and 359C (blink, 11-14), with the lamp number read at 39F7 and
        /// refused from 9 up. The digits before the letter are the lamp number (parameter collection at 2884, dispatch at 28AC), so the form is CSI n S / T / R; this test measures it for L1.
        /// </summary>
        [Test]
        public void HostEscapes_SwitchLampL1_OnBlinkOff()
        {
            FakeTransport cable = new FakeTransport();
            TDV2200Machine machine = BootedOnline(cable, out IMachineConsole line);
            Assert.That(machine.Keyboard.LampsOn & 0x01, Is.EqualTo(0), "L1 out after boot");

            Send(machine, line, new byte[] { 0x1B, (byte)'[', (byte)'1', (byte)'S' });
            machine.Run(2_000_000);
            TestContext.Out.WriteLine("after CSI 1 S: lamps " + machine.Keyboard.LampsOn.ToString("X2") + " blink " + machine.Keyboard.LampsBlinking.ToString("X2"));
            Assert.That(machine.Keyboard.LampsOn & 0x01, Is.EqualTo(1), "CSI 1 S lights L1");

            Send(machine, line, new byte[] { 0x1B, (byte)'[', (byte)'1', (byte)'T' });
            machine.Run(2_000_000);
            TestContext.Out.WriteLine("after CSI 1 T: lamps " + machine.Keyboard.LampsOn.ToString("X2") + " blink " + machine.Keyboard.LampsBlinking.ToString("X2"));
            Assert.That(machine.Keyboard.LampsBlinking & 0x01, Is.EqualTo(1), "CSI 1 T makes L1 blink");

            Send(machine, line, new byte[] { 0x1B, (byte)'[', (byte)'1', (byte)'R' });
            machine.Run(2_000_000);
            TestContext.Out.WriteLine("after CSI 1 R: lamps " + machine.Keyboard.LampsOn.ToString("X2") + " blink " + machine.Keyboard.LampsBlinking.ToString("X2"));
            Assert.That(machine.Keyboard.LampsOn & 0x01, Is.EqualTo(0), "CSI 1 R puts L1 out");
            Assert.That(machine.Keyboard.LampsBlinking & 0x01, Is.EqualTo(0), "and stops its blink");
        }

        /// <summary>
        /// Option setup=tdv2115 gives the older set-up when the terminal has no saved set-up:
        /// Extended Control Off, Graphic Rendition Attr., Modem Dialed.
        /// </summary>
        [Test]
        public void SetupOptionTdv2115_GivesTheOlderSetup()
        {
            // No firmware bytes in the package: fail with the standard text when a ROM file is not installed.
            RetroCore.Testing.TestRoms.Require(typeof(TDV2200Machine));
            TDV2200Machine machine = new TDV2200Machine();
            machine.NvramDirectoryOverride = Path.Combine(s_scratch, "old");
            machine.Cpu.ClockSpeed = 0;
            machine.ConfigureFromArgs(new[] { "--setup=tdv2115" });
            Assert.That(machine.Tdv2115Setup, Is.True);
            for (int i = 0; i < Tdv2200SpecGenerator.SetupByteCount; i++)
            {
                Assert.That(machine.Earom.ReadPackedByte(i), Is.EqualTo(TDV2200Machine.Tdv2115CompatibleParameters[i]), "set-up byte " + i);
            }
            machine.Reset();
            machine.Run(LineUpInstructions);
            Assert.That(machine.MemoryMap.PeekByte(ExtendedControlField), Is.EqualTo((byte)0), "Extended Control Mode Off");
            Assert.That(machine.MemoryMap.PeekByte(ModemField), Is.EqualTo((byte)1), "Modem Dialed");
        }

        private static TDV2200Machine BootedOnline(FakeTransport cable, out IMachineConsole line)
        {
            // No firmware bytes in the package: fail with the standard text when a ROM file is not installed.
            RetroCore.Testing.TestRoms.Require(typeof(TDV2200Machine));
            TDV2200Machine machine = new TDV2200Machine();
            machine.NvramDirectoryOverride = Path.Combine(s_scratch, Guid.NewGuid().ToString("N"));
            machine.Cpu.ClockSpeed = 0;
            // The default set-up as constructed; only the Online switch is set, as every host-line
            // test boots.
            machine.Earom.ProgramPackedByte(3, 0x21);
            line = ((IConsoleHost)machine).PrimaryConsole;
            machine.CharacterDevices.RegisterDevice(line);
            Assert.That(machine.CharacterDevices.Attach(line.Name, cable, "fake"), Is.True);
            machine.Reset();
            machine.Run(LineUpInstructions);
            return machine;
        }

        private static void Send(TDV2200Machine machine, IMachineConsole line, byte[] bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                Assert.That(line.TryWriteByte(bytes[i]), Is.True);
                machine.Run(50_000);
            }
            machine.Run(500_000);
        }

        private static int CursorRow(TDV2200Machine machine)
        {
            return machine.Vtc.CursorRowAddress;
        }

        private void OnHostByte(byte value)
        {
            _sent.Append(value.ToString("X2")).Append(' ');
        }

        private sealed class FakeTransport : IConsoleTransport
        {
            public ConsoleTransportState State { get; set; } = ConsoleTransportState.Open;

            public string Name => "fake";

            public event ConsoleTransportStateChanged? OnStateChanged { add { } remove { } }

            public void Attach(IMachineConsole console)
            {
            }

            public void Detach()
            {
                State = ConsoleTransportState.Closed;
            }
        }
    }
}
