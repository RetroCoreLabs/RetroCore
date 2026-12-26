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
using RetroCore.Machines.Base;
using RetroCore.Machines.TdvFamily;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>
    /// The 9 S on its host line: what the host sends is shown, and keys typed on the 4580 go to the
    /// host. Same cable model as the TDV 2215 (the shared board's), with the 9 S firmware.
    /// </summary>
    /// <remarks>
    /// The Online switch is set-up byte 3 bit 1 on both firmwares (the 9 S's mask table at 9200 and the 2215's at 0AA0 agree for bytes 0..5),
    /// so 0x21 boots Online and the cable takes the line up once a host is attached.
    /// </remarks>
    [TestFixture]
    public class Tdv2200HostLineTests
    {
        private const int LineUpInstructions = 15_000_000;

        private static readonly string s_nvramScratch =
            Path.Combine(Path.GetTempPath(), "RetroCore.TDV2200.HostLineTests", Guid.NewGuid().ToString("N"));

        private readonly StringBuilder _sent = new StringBuilder();
        private TDV2200Machine? _injectInto;
        private bool _injectArmed;
        private bool _injected;

        [OneTimeTearDown]
        public void RemoveScratch()
        {
            if (Directory.Exists(s_nvramScratch))
            {
                Directory.Delete(s_nvramScratch, true);
            }
        }

        [Test]
        public void TextFromTheHost_IsShownOnTheScreen()
        {
            TDV2200Machine machine = BootedOnline(out IMachineConsole line);
            byte[] text = Encoding.ASCII.GetBytes("HELLO 2200");
            for (int i = 0; i < text.Length; i++)
            {
                Assert.That(line.TryWriteByte(text[i]), Is.True);
                machine.Run(50_000);
            }
            machine.Run(500_000);
            string screen = Screen(machine);
            TestContext.Out.WriteLine(screen);
            Assert.That(screen, Does.Contain("HELLO 2200"), screen);
        }

        /// <summary>
        /// machine.screen.text (and the MCP server) read the terminal's screen through
        /// IScreenTextMachine: text from the host shows up in the rows it returns, one row per
        /// data row of the display chip.
        /// </summary>
        [Test]
        public void ReadScreenText_ShowsTextFromTheHost()
        {
            TDV2200Machine machine = BootedOnline(out IMachineConsole line);
            byte[] text = Encoding.ASCII.GetBytes("\r\nWHAT IS YOUR TERMINAL TYPE?");
            for (int i = 0; i < text.Length; i++)
            {
                Assert.That(line.TryWriteByte(text[i]), Is.True);
                machine.Run(50_000);
            }
            machine.Run(500_000);
            IScreenTextMachine reader = machine;
            string[] rows = reader.ReadScreenText();
            string all = string.Join(Environment.NewLine, rows);
            TestContext.Out.WriteLine(all);
            Assert.That(rows.Length, Is.EqualTo(machine.Vtc.DataRowsPerFrame), all);
            Assert.That(all, Does.Contain("WHAT IS YOUR TERMINAL TYPE?"), all);
        }

        /// <summary>
        /// R6 of the TMS9927 is the last displayed data row, a scroll position, not a row count: the
        /// chip shows all its data rows (R3) and the row after R6 at the top. Seen live 2026-12-10:
        /// after NOTIS-BG cleared the screen R6 was 11h, the picture redrew only 18 rows and the
        /// bottom 7 kept old SINTRAN text while the screen RAM was empty. With text on the screen,
        /// the RAM cleared and R6 loaded with 11h, no text may be left in the picture.
        /// </summary>
        [Test]
        public void ScrollPositionInR6_ThePictureShowsEveryRow_NoOldTextLeft()
        {
            TDV2200Machine machine = BootedOnline(out IMachineConsole line);
            for (int n = 0; n < 30; n++)
            {
                byte[] old = Encoding.ASCII.GetBytes("OLD TEXT LINE " + n + "\r\n");
                for (int i = 0; i < old.Length; i++)
                {
                    Assert.That(line.TryWriteByte(old[i]), Is.True);
                    machine.Run(20_000);
                }
            }
            machine.Run(500_000);
            // R6 = 18h: the bottom row is RAM row 24, every row with text drawn.
            machine.Vtc.WritePort(0x30 + 6, 0x18);
            uint[] before = machine.Display.GetDisplayBuffer()!;
            int litBefore = 0;
            for (int i = 0; i < before.Length; i++)
            {
                if (before[i] != TdvDisplay.BackgroundColour)
                {
                    litBefore++;
                }
            }
            string state = "R6 before " + machine.Vtc.LastDisplayedDataRow + ", rows " + machine.Vtc.DataRowsPerFrame
                + ", scans " + machine.Vtc.ScansPerDataRow + ", dots lit before " + litBefore;
            machine.Display.ClearRam();
            machine.Vtc.WritePort(0x30 + 6, 0x11);
            uint[] picture = machine.Display.GetDisplayBuffer()!;
            int scans = machine.Vtc.ScansPerDataRow;
            string litRows = "";
            for (int r = 0; r < machine.Vtc.DataRowsPerFrame && (r + 1) * scans <= TdvDisplay.PixelHeight; r++)
            {
                int lit = 0;
                for (int y = r * scans; y < (r + 1) * scans; y++)
                {
                    for (int x = 0; x < TdvDisplay.PixelWidth; x++)
                    {
                        if (picture[(y * TdvDisplay.PixelWidth) + x] != TdvDisplay.BackgroundColour)
                        {
                            lit++;
                        }
                    }
                }
                // The cursor lights at most one cell.
                if (lit > TdvDisplay.CellWidth * scans)
                {
                    litRows += r + " ";
                }
            }
            TestContext.Out.WriteLine(state + ", R6 after " + machine.Vtc.LastDisplayedDataRow);
            Assert.That(litBefore, Is.GreaterThan(1000), "old text drawn before the clear; " + state);
            Assert.That(litRows, Is.Empty, "rows still showing text after the RAM was cleared; " + state);
        }

        /// <summary>
        /// SINTRAN sends 7-bit characters with even parity, so its prompt '@' (40h, one bit set)
        /// arrives on an 8N1 line as C0h. Seen live 2026-12-10: the prompt is drawn as '@' but
        /// machine.screen.text read it as a dot. Text from the host with the parity bit set reads
        /// as the same characters as without it.
        /// </summary>
        [Test]
        public void ReadScreenText_ParityBitFromTheHost_ReadsAsTheCharacter()
        {
            TDV2200Machine machine = BootedOnline(out IMachineConsole line);
            byte[] text = { 0x0D, 0x0A, 0xC0, 0x41, 0x42 };
            for (int i = 0; i < text.Length; i++)
            {
                Assert.That(line.TryWriteByte(text[i]), Is.True);
                machine.Run(50_000);
            }
            machine.Run(500_000);
            IScreenTextMachine reader = machine;
            string all = string.Join(Environment.NewLine, reader.ReadScreenText());
            // The byte the firmware stored in front of "AB", for the failure message.
            string stored = "AB not found in display RAM";
            for (uint a = 1; a < 0x1FFF; a++)
            {
                if (machine.Display.ReadCharacter(a) == 0x41 && machine.Display.ReadCharacter(a + 1) == 0x42)
                {
                    stored = "byte before AB in display RAM: " + machine.Display.ReadCharacter(a - 1).ToString("X2");
                    break;
                }
            }
            TestContext.Out.WriteLine(all);
            Assert.That(all, Does.Contain("@AB"), stored + Environment.NewLine + all);
        }

        /// <summary>
        /// Forty lines from the host scroll the screen many times round its 25 rows: the last line
        /// is still shown, one row above the cursor. Written for the live SINTRAN run of 2026-12-09,
        /// where the firmware had stored SINTRAN's answer in screen RAM but the picture kept showing
        /// the old rows.
        /// </summary>
        [Test]
        public void FortyLinesFromTheHost_LastLineIsShown()
        {
            TDV2200Machine machine = BootedOnline(out IMachineConsole line);
            for (int n = 1; n <= 40; n++)
            {
                byte[] text = Encoding.ASCII.GetBytes("LINE " + n.ToString("D2") + "\r\n");
                for (int i = 0; i < text.Length; i++)
                {
                    Assert.That(line.TryWriteByte(text[i]), Is.True);
                    machine.Run(50_000);
                }
            }
            machine.Run(500_000);
            string screen = Screen(machine);
            TestContext.Out.WriteLine(screen);
            Assert.That(screen, Does.Contain("LINE 40"), screen);
            Assert.That(screen, Does.Contain("LINE 30"), screen);
        }

        /// <summary>
        /// The machine as the hosts start it: the factory set-up with nothing changed, the host line
        /// attached. Text from the host is shown and a key goes to the host. Written for the live run
        /// of 2026-12-09, where neither happened on a fresh retrocore-cli.
        /// </summary>
        [Test]
        public void FactorySetup_TextIsShownAndKeysGoToTheHost()
        {
            // No firmware bytes in the package: fail with the standard text when a ROM file is not installed.
            RetroCore.Testing.TestRoms.Require(typeof(TDV2200Machine));
            TDV2200Machine machine = new TDV2200Machine();
            machine.NvramDirectoryOverride = s_nvramScratch;
            machine.Cpu.ClockSpeed = 0;
            machine.ProgramFactorySetupMemory();
            IMachineConsole line = ((IConsoleHost)machine).PrimaryConsole;
            machine.CharacterDevices.RegisterDevice(line);
            Assert.That(machine.CharacterDevices.Attach(line.Name, new FakeTransport(), "fake"), Is.True);
            line.OnByteOutput += OnHostByte;
            machine.Reset();
            machine.Run(6_000_000 + LineUpInstructions);

            byte[] text = Encoding.ASCII.GetBytes("FACTORY OK");
            for (int i = 0; i < text.Length; i++)
            {
                Assert.That(line.TryWriteByte(text[i]), Is.True);
                machine.DrainConsoleInput();
                machine.Run(50_000);
            }
            for (int i = 0; i < 20; i++)
            {
                machine.DrainConsoleInput();
                machine.Run(50_000);
            }
            string screen = Screen(machine);
            TestContext.Out.WriteLine(screen);
            Assert.That(screen, Does.Contain("FACTORY OK"), screen);

            _sent.Clear();
            Tap(machine, HostKey.A);
            Assert.That(_sent.ToString(), Does.Contain("61"), "sent to host: " + _sent);
        }

        /// <summary>
        /// The order the hosts use: the terminal starts with no host, and the host line is attached
        /// later (console.attach). Text the host sends before the line has carrier is lost, as with
        /// a real modem; text sent once the line is up is shown, and a key goes to the host.
        /// </summary>
        [Test]
        public void LineAttachedAfterStart_TextIsShownAndKeysGoToTheHost()
        {
            // No firmware bytes in the package: fail with the standard text when a ROM file is not installed.
            RetroCore.Testing.TestRoms.Require(typeof(TDV2200Machine));
            TDV2200Machine machine = new TDV2200Machine();
            machine.NvramDirectoryOverride = s_nvramScratch;
            machine.Cpu.ClockSpeed = 0;
            machine.ProgramFactorySetupMemory();
            IMachineConsole line = ((IConsoleHost)machine).PrimaryConsole;
            machine.CharacterDevices.RegisterDevice(line);
            machine.Reset();
            machine.Run(12_000_000);

            Assert.That(machine.CharacterDevices.Attach(line.Name, new FakeTransport(), "fake"), Is.True);
            line.OnByteOutput += OnHostByte;

            // Sent the moment the cable is attached, before the modem has carrier: a real modem
            // passes none of it (Ronny, 2026-12-12), so none of it may reach the screen.
            byte[] early = Encoding.ASCII.GetBytes("\u001b[2;22HTOO EARLY");
            for (int i = 0; i < early.Length; i++)
            {
                Assert.That(line.TryWriteByte(early[i]), Is.True);
            }
            machine.Run(LineUpInstructions);

            byte[] text = Encoding.ASCII.GetBytes("LATE LINE OK");
            for (int i = 0; i < text.Length; i++)
            {
                Assert.That(line.TryWriteByte(text[i]), Is.True);
            }
            for (int i = 0; i < 400; i++)
            {
                machine.DrainConsoleInput();
                machine.Run(50_000);
            }
            string screen = Screen(machine);
            TestContext.Out.WriteLine(screen);
            Assert.That(screen, Does.Contain("LATE LINE OK"), screen);
            Assert.That(screen, Does.Not.Contain("EARLY"), "bytes sent before carrier reached the screen: " + screen);
            Assert.That(screen, Does.Not.Contain("2;22H"), "an early escape sequence was shown as text: " + screen);

            _sent.Clear();
            Tap(machine, HostKey.A);
            Assert.That(_sent.ToString(), Does.Contain("61"), "sent to host: " + _sent);
        }

        /// <summary>
        /// The menu line NOTIS-BG redraws over and over (recorded from D102 on 2026-12-10, every
        /// ESC present in what the host sent), sent at the line's own speed. Every sequence must
        /// be acted on: none of it may end up on the screen as text, and the ERROR lamp (a receive
        /// error on the host line) must stay off.
        /// </summary>
        /// <remarks>
        /// Live on 2026-12-10 the terminal printed these sequences as text. No byte was lost: the
        /// terminal had joined a NOTIS-BG session already running, with Extended Control off
        /// (set-up byte 5F22 = 0), and that session never sent ESC Q, which turns it on. With 5F22
        /// forced to 0 this test shows the same screen as the live run.
        /// </remarks>
        [Test]
        public void NotisMenuRedraw_AtLineSpeed_IsActedOnWithoutLosingAByte()
        {
            TDV2200Machine machine = BootedOnline(out IMachineConsole line);
            byte[] redraw = Encoding.ASCII.GetBytes(
                "\u001b[1;4H\u0007\u001b[2;1H\u001b[2K\u001b[2;1H    Chart-description  Data-table  Page\u001b[2;40H\u001b[0K\u001b[1;4H");
            int toSend = redraw.Length * 20;
            int sent = 0;
            long steps = 0;
            while (steps < 40_000_000 && sent < toSend)
            {
                while (sent < toSend && line.TryWriteByte(redraw[sent % redraw.Length]))
                {
                    sent++;
                }
                machine.DrainConsoleInput();
                machine.Run(200);
                steps += 200;
            }
            machine.Run(5_000_000);
            string screen = Screen(machine);
            TestContext.Out.WriteLine(screen);
            Assert.That(sent, Is.EqualTo(toSend), "the host line took everything");
            Assert.That(screen, Does.Contain("    Chart-description  Data-table  Page"), screen);
            // The screen shows the national character in place of '[' as '.', so look for the rest
            // of a sequence: "2;1H" or "0K" on the screen means it was printed, not acted on (what
            // a terminal with Extended Control off shows, measured with set-up byte 5F22 = 0).
            Assert.That(screen, Does.Not.Contain("2;1H"), "a sequence printed as text\n" + screen);
            Assert.That(screen, Does.Not.Contain("0K"), "a sequence printed as text\n" + screen);
            Assert.That(machine.LampLit(7), Is.False, "ERROR lamp: a receive error on the host line");
        }

        [Test]
        public void KeysOnTheKeyboard_GoToTheHost()
        {
            TDV2200Machine machine = BootedOnline(out IMachineConsole line);
            _sent.Clear();
            line.OnByteOutput += OnHostByte;
            Tap(machine, HostKey.A);
            Tap(machine, HostKey.B);
            machine.KeyDown(HostKey.LeftShift);
            Tap(machine, HostKey.C);
            machine.KeyUp(HostKey.LeftShift);
            machine.Run(1_000_000);
            Assert.That(_sent.ToString().TrimEnd(), Does.StartWith("61 62 43"), "a, b and C as the host sees them");
        }

        /// <summary>
        /// Text typed the way kb.queue types it (the hosts' paste queue, one character per frame,
        /// through the machine's text input) reaches the host as the same characters, punctuation
        /// included. Seen wrong once in a live run: "-" arrived as "+" and ":" as "{".
        /// </summary>
        [Test]
        public void TextTypedLikeKbQueue_ReachesTheHostUnchanged()
        {
            TDV2200Machine machine = BootedOnline(out IMachineConsole line);
            _sent.Clear();
            line.OnByteOutput += OnHostByte;
            RetroCore.Machines.Base.PasteQueue queue = new RetroCore.Machines.Base.PasteQueue(1);
            queue.Enqueue("a-b:c+{");
            for (int frame = 0; frame < 20; frame++)
            {
                queue.Tick(machine);
                machine.Run(100_000);
            }
            Assert.That(_sent.ToString().TrimEnd(), Does.StartWith("61 2D 62 3A 63 2B 7B"));
        }

        /// <summary>
        /// What D102's telnet port sends first (2026-12-06): its connect line, then telnet options
        /// (IAC WILL SGA, IAC WILL ECHO, IAC WONT LINEMODE). Keys typed afterwards must still go out.
        /// </summary>
        [Test]
        public void KeysAfterTheTelnetGreeting_StillGoToTheHost()
        {
            TDV2200Machine machine = BootedOnline(out IMachineConsole line);
            byte[] greeting = Convert.FromHexString(
                "233120436F6E6E65637465642061742030362F31322F323032362030303A34373A35392066726F6D203132372E302E302E313A323531323520746F205445524D494E414C2039204C3A3630202834382900D0A0D0A".Replace("00D0A", "0D0A")
                + "FFFB03FFFB01FFFC22");
            for (int i = 0; i < greeting.Length; i++)
            {
                Assert.That(line.TryWriteByte(greeting[i]), Is.True);
                machine.Run(2560);
            }
            machine.Run(1_000_000);
            _sent.Clear();
            line.OnByteOutput += OnHostByte;
            Tap(machine, HostKey.A);
            machine.Run(1_000_000);
            Assert.That(_sent.ToString().TrimEnd(), Does.Contain("61"), "a after the greeting");
        }

        /// <summary>
        /// The host's way in: the machine's ports are wrapped and registered by the base class
        /// (InitializeActivity, as both hosts do), and the host line is attached by name, as
        /// console.attach does. Keys must still reach the host: the cable has to come up for the
        /// registered (wrapped) serial0, not only for the raw SIO channel.
        /// </summary>
        [Test]
        public void KeysGoToTheHost_WhenTheLineIsAttachedTheWayTheHostsDoIt()
        {
            // No firmware bytes in the package: fail with the standard text when a ROM file is not installed.
            RetroCore.Testing.TestRoms.Require(typeof(TDV2200Machine));
            TDV2200Machine machine = new TDV2200Machine();
            machine.NvramDirectoryOverride = s_nvramScratch;
            machine.Cpu.ClockSpeed = 0;
            machine.InitializeActivity();
            machine.ProgramFactorySetupMemory();
            machine.Earom.ProgramPackedByte(3, 0x21);
            Assert.That(machine.CharacterDevices.Attach("serial0", new FakeTransport(), "fake"), Is.True);
            machine.Reset();
            machine.Run(6_000_000 + LineUpInstructions);
            IMachineConsole line = machine.CharacterDevices.FindDevice("serial0")!;
            _sent.Clear();
            line.OnByteOutput += OnHostByte;
            Tap(machine, HostKey.A);
            machine.Run(1_000_000);
            Assert.That(_sent.ToString(), Does.Contain("61"), "a reaches the host through the registered serial0");
        }

        /// <summary>
        /// The 4580's escape key (position G0, host Escape) gives the keyboard code DB, and the main
        /// board's firmware sends ESC (1B) for it on the host line.
        /// </summary>
        [Test]
        public void EscapeKey_SendsEscToTheHost()
        {
            TDV2200Machine machine = BootedOnline(out IMachineConsole line);
            line.OnByteOutput += OnHostByte;
            _sent.Clear();
            Tap(machine, HostKey.Escape);
            machine.Run(1_000_000);
            Assert.That(_sent.ToString().TrimEnd(), Is.EqualTo("1B"));
        }

        /// <summary>
        /// CAPS on the 4580 sends FF C1 and the keyboard's codes stay lower case; the 9 S firmware
        /// does the case change, so a then 1 reach the host as A and 1 with CAPS on.
        /// </summary>
        [Test]
        public void CapsOn_TheFirmwareSendsCapitals()
        {
            TDV2200Machine machine = BootedOnline(out IMachineConsole line);
            line.OnByteOutput += OnHostByte;
            Tap(machine, HostKey.CapsLock);
            _sent.Clear();
            Tap(machine, HostKey.A);
            Tap(machine, HostKey.D1);
            Tap(machine, HostKey.CapsLock);
            Tap(machine, HostKey.A);
            machine.Run(1_000_000);
            Assert.That(_sent.ToString().TrimEnd(), Is.EqualTo("41 31 61"));
        }

        /// <summary>
        /// A byte from the host that lands while the SIO's transmit interrupt is still waiting for
        /// the CPU must not leave the transmitter without interrupts: keys typed afterwards still
        /// reach the host.
        /// </summary>
        /// <remarks>
        /// Measured live 2026-12-10 (NOTIS-BG chart on a copy of D102, XON/XOFF): the terminal
        /// stopped taking bytes from the line and stopped sending, with SIO channel A RR0 = 7E
        /// (transmit empty, interrupt pending) and the firmware's transmit flag 5D51 = 01 waiting
        /// for the transmit interrupt. Cause: the machine acknowledged every SIO request the moment
        /// the chip raised it. Receive outranks transmit in the chip, so a receive request raised
        /// over a transmit request the CPU had not taken yet was acknowledged too: two requests
        /// under service, one handler run, one Return From Interrupt, and the transmit request stayed
        /// under service for ever. The test raises the receive request at the moment the transmit
        /// request is raised for the first key, as the host line did during the chart.
        /// </remarks>
        [Test]
        public void HostByteDuringAWaitingTransmitInterrupt_KeysStillGoToTheHost()
        {
            TDV2200Machine machine = BootedOnline(out IMachineConsole line);
            _sent.Clear();
            line.OnByteOutput += OnHostByte;
            _injectInto = machine;
            _injectArmed = true;
            machine.Sio.OnInterrupt += OnSioInterruptInjectHostByte;
            Tap(machine, HostKey.A);
            machine.Sio.OnInterrupt -= OnSioInterruptInjectHostByte;
            Assert.That(_injected, Is.True, "the SIO raised an interrupt for the first key, and a host byte landed on it");
            Tap(machine, HostKey.B);
            Tap(machine, HostKey.C);
            machine.Run(1_000_000);
            Assert.That(_sent.ToString().TrimEnd(), Does.StartWith("61 62 63"), "a, b and c as the host sees them");
        }

        private void OnSioInterruptInjectHostByte(byte index, byte state)
        {
            if (state != 0 && _injectArmed && _injectInto != null)
            {
                _injectArmed = false;
                _injected = true;
                _injectInto.Sio.SetRXByte(RetroCore.Chips.Zilog.SIO.CHANNEL.A, (byte)'x');
            }
        }

        private void OnHostByte(byte value)
        {
            _sent.Append(value.ToString("X2")).Append(' ');
        }

        private static void Tap(TDV2200Machine machine, HostKey key)
        {
            machine.KeyDown(key);
            machine.KeyUp(key);
            machine.Run(300_000);
        }

        private static TDV2200Machine BootedOnline(out IMachineConsole line)
        {
            // No firmware bytes in the package: fail with the standard text when a ROM file is not installed.
            RetroCore.Testing.TestRoms.Require(typeof(TDV2200Machine));
            TDV2200Machine machine = new TDV2200Machine();
            machine.NvramDirectoryOverride = s_nvramScratch;
            machine.Cpu.ClockSpeed = 0;
            machine.ProgramFactorySetupMemory();
            machine.Earom.ProgramPackedByte(3, 0x21);
            line = ((IConsoleHost)machine).PrimaryConsole;
            machine.CharacterDevices.RegisterDevice(line);
            Assert.That(machine.CharacterDevices.Attach(line.Name, new FakeTransport(), "fake"), Is.True);
            machine.Reset();
            machine.Run(6_000_000 + LineUpInstructions);
            return machine;
        }

        private static string Screen(TDV2200Machine machine)
        {
            StringBuilder screen = new StringBuilder();
            for (int row = 0; row < 25; row++)
            {
                screen.Append(machine.Display.GetRowText(row).TrimEnd('.')).Append('\n');
            }
            return screen.ToString();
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
