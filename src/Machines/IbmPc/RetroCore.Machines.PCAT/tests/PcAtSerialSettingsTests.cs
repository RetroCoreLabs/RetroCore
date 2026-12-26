//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.NationalSemi;
using RetroCore.Machines.Base.Console;
using NUnit.Framework;
using RetroCore.Devices.Isa;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The PC/AT's serial-port settings: how many ports are fitted (<c>serial-ports</c>, 1 to 4)
    /// and what each one is connected to (<c>tty0</c> .. <c>tty3</c>), and the serial line
    /// between each port's NS16450 and its console.
    /// </summary>
    /// <remarks>
    /// COM1 0x3F8 / IRQ4 and COM2 0x2F8 / IRQ3 are the AT adapter's (IBM PC AT Technical
    /// Reference, "Serial/Parallel Adapter", pages 1-2); COM3 0x3E8 / IRQ4 and COM4 0x2E8 / IRQ3
    /// are the usual third and fourth (HelpPC 2.10, "Common I/O Port Addresses"). No BIOS is needed.
    /// </remarks>
    [TestFixture]
    public class PcAtSerialSettingsTests
    {
        /// <summary>
        /// By default two ports are fitted, tty0 and tty1; COM3 and COM4 answer nothing.
        /// </summary>
        [Test]
        public void Default_TwoPortsFitted_Com3AndCom4Float()
        {
            PcAt286Machine machine = new PcAt286Machine();

            machine.Bus.WriteIO(0x3FB, 0x03);
            machine.Bus.WriteIO(0x3EB, 0x03);

            Assert.That(machine.Bus.ReadIO(0x3FB), Is.EqualTo((byte)0x03), "COM1's LCR reads back");
            Assert.That(machine.Bus.ReadIO(0x3EB), Is.EqualTo((byte)0xFF), "no COM3 fitted: the port floats");
            Assert.That(machine.Consoles.Count, Is.EqualTo(2));
            Assert.That(machine.Consoles[0].Name, Is.EqualTo("tty0"));
            Assert.That(machine.Consoles[1].Name, Is.EqualTo("tty1"));
        }

        /// <summary>
        /// <c>serial-ports=4</c> fits COM3 and COM4, and the machine offers tty0 .. tty3.
        /// </summary>
        [Test]
        public void SerialPorts4_FitsCom3AndCom4()
        {
            PcAt286Machine machine = new PcAt286Machine();
            // Since 2026-11-18 the video card is in slot 5 of the default card set, so the eight
            // slots hold seven cards: COM3 and COM4 need a card taken out first (the NE2000).
            machine.ConfigureFromArgs(new[] { "--isa2=empty" });
            machine.ConfigureFromArgs(new[] { "--serial-ports=4" });

            machine.Bus.WriteIO(0x3EB, 0x1B);
            machine.Bus.WriteIO(0x2EB, 0x07);

            Assert.That(machine.SerialPortCount, Is.EqualTo(4));
            Assert.That(machine.Bus.ReadIO(0x3EB), Is.EqualTo((byte)0x1B), "COM3's LCR reads back");
            Assert.That(machine.Bus.ReadIO(0x2EB), Is.EqualTo((byte)0x07), "COM4's LCR reads back");
            Assert.That(machine.Consoles.Count, Is.EqualTo(4));
            Assert.That(machine.Consoles[3].Name, Is.EqualTo("tty3"));
        }

        /// <summary>
        /// COM3 shares interrupt level 4 with COM1: a request from COM3 stays on the line when
        /// COM1, with nothing to say, writes its MCR. The line is active while ANY fitted port on
        /// it drives it.
        /// </summary>
        [Test]
        public void Com3_SharesIrq4_WithCom1()
        {
            PcAt286Machine machine = new PcAt286Machine();
            machine.ConfigureFromArgs(new[] { "--serial-ports=3" });
            InitMasterPic(machine);

            machine.Bus.WriteIO(0x3EC, 0x08);   // COM3 MCR: OUT 2
            machine.Bus.WriteIO(0x3E9, 0x02);   // COM3 IER: transmitter holding register empty
            Assert.That(ReadIrr(machine) & 0x10, Is.EqualTo(0x10), "COM3 requests IRQ4");

            machine.Bus.WriteIO(0x3FC, 0x08);   // COM1 MCR: OUT 2, no interrupt enabled

            Assert.That(ReadIrr(machine) & 0x10, Is.EqualTo(0x10), "COM1 being quiet must not withdraw COM3's request");
        }

        /// <summary>
        /// The port count must be 1 to 4.
        /// </summary>
        [TestCase("0")]
        [TestCase("5")]
        [TestCase("two")]
        public void SerialPorts_OutOfRange_IsRefused(string value)
        {
            PcAt286Machine machine = new PcAt286Machine();

            Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--serial-ports=" + value }));
        }

        /// <summary>
        /// A byte the guest writes to COM1's transmitter comes out of tty0's console.
        /// </summary>
        [Test]
        public void Transmit_ComesOutOfTheConsole()
        {
            PcAt286Machine machine = new PcAt286Machine();
            List<byte> seen = new List<byte>();
            machine.Consoles[0].OnByteOutput += b => seen.Add(b);

            machine.Bus.WriteIO(0x3F8, (byte)'A');

            Assert.That(seen, Is.EqualTo(new[] { (byte)'A' }));
        }

        /// <summary>
        /// The modem inputs follow what is on the line: a terminal drives DCD, DSR and CTS
        /// (MSR 0xB0); a Hayes modem at its factory settings drives DCD and DSR, and CTS follows
        /// RTS, which is off after reset (0xA0); nothing connected drives nothing.
        /// </summary>
        /// <remarks>
        /// Changed 2026-11-07 on purpose: the modem case used to expect 0x30 (no DCD without a
        /// call, CTS on), which was the old placeholder modem. The Hayes V-series Smartmodem 2400
        /// User's Guide (1987) gives the factory settings ampersand-C0 (DCD always on), ampersand-S0
        /// (DSR always on) and ampersand-R0 (CTS follows RTS), pages 5-12 to 5-15. A plain
        /// <c>modem</c> is read back as <c>modem:0</c>, a modem that takes no incoming calls.
        /// </remarks>
        [TestCase("terminal", 0xB0, "terminal")]
        [TestCase("none", 0x00, "none")]
        [TestCase("modem", 0xA0, "modem:0")]
        [TestCase("mouse", 0x00, "mouse")]
        public void Tty_ModemInputsFollowWhatIsConnected(string value, int msrLevels, string readBack)
        {
            PcAt286Machine machine = new PcAt286Machine();
            machine.ConfigureFromArgs(new[] { "--tty1=" + value });

            Assert.That(machine.Bus.ReadIO(0x2FE) & 0xF0, Is.EqualTo(msrLevels), "COM2 MSR levels");
            Assert.That(machine.SerialConnectionOf(1), Is.EqualTo(readBack));
        }

        /// <summary>
        /// A value that is not a serial connection is refused with the reason.
        /// </summary>
        [Test]
        public void Tty_BadValue_IsRefused()
        {
            PcAt286Machine machine = new PcAt286Machine();

            ArgumentException? ex = Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--tty0=telnet" }));
            Assert.That(ex!.Message, Does.Contain("tty0"));
        }

        /// <summary>
        /// <c>tty1=tcp-server:2323</c> asks the host for a telnet server on port 2323 on tty1.
        /// </summary>
        [Test]
        public void Tty_TcpServer_AsksTheHostForATelnetServer()
        {
            PcAt286Machine machine = new PcAt286Machine();
            machine.InitializeActivity();
            List<string> built = new List<string>();
            machine.CharacterDevices.TransportBuilder = spec => { built.Add(spec); return new FakeTransport(); };

            machine.ConfigureFromArgs(new[] { "--tty1=tcp-server:2323" });

            Assert.That(built, Is.EqualTo(new[] { "tcp:server:2323" }));
            Assert.That(machine.CharacterDevices.AttachedTransports.Count, Is.EqualTo(1));
            Assert.That(machine.CharacterDevices.AttachedTransports[0].Device.Name, Is.EqualTo("tty1"));
        }

        /// <summary>
        /// Changing the port count after the machine is attached adds and removes the character
        /// devices the host connects to; a removed port's connection is taken down.
        /// </summary>
        [Test]
        public void SerialPorts_ChangedAfterAttach_AddsAndRemovesThePorts()
        {
            PcAt286Machine machine = new PcAt286Machine();
            machine.InitializeActivity();
            FakeTransport made = new FakeTransport();
            machine.CharacterDevices.TransportBuilder = spec => made;
            Assert.That(machine.CharacterDevices.FindDevice("tty2"), Is.Null);

            // Since 2026-11-18 the video card is in slot 5 of the default card set, so the eight
            // slots hold seven cards: COM3 and COM4 need a card taken out first (the NE2000).
            machine.ConfigureFromArgs(new[] { "--isa2=empty" });
            machine.ConfigureFromArgs(new[] { "--serial-ports=4", "--tty3=tcp-server:2324" });
            Assert.That(machine.CharacterDevices.FindDevice("tty2"), Is.Not.Null);
            Assert.That(machine.CharacterDevices.FindDevice("tty3"), Is.Not.Null);
            Assert.That(machine.ConsolePorts.Count, Is.EqualTo(4));
            Assert.That(made.AttachedTo, Is.Not.Null, "tty3's telnet server is made once tty3 exists");

            machine.ConfigureFromArgs(new[] { "--serial-ports=1" });
            Assert.That(machine.CharacterDevices.FindDevice("tty1"), Is.Null);
            Assert.That(machine.CharacterDevices.FindDevice("tty3"), Is.Null);
            Assert.That(machine.ConsolePorts.Count, Is.EqualTo(1));
            Assert.That(made.Detached, Is.True, "the removed port's connection is taken down");
        }

        /// <summary>
        /// A byte from the host reaches the chip one character time after the previous one, at
        /// the speed the guest programmed: 9600 baud (divisor 12), 8N1 is 10 bits, so 120 bit
        /// clocks per character.
        /// </summary>
        [Test]
        public void Receive_IsPacedAtTheProgrammedSpeed()
        {
            MachineConsole console = new MachineConsole("tty0", ConsoleKind.Serial);
            PcSerialLine line = new PcSerialLine(0x3F8, console);
            Ns16550 uart = line.Uart;
            uart.WriteByte(0x3FB, 0x83);   // DLAB
            uart.WriteByte(0x3F8, 12);     // divisor 12: 9600 baud from 1.8432 MHz
            uart.WriteByte(0x3F9, 0);
            uart.WriteByte(0x3FB, 0x03);   // 8N1
            console.TryWriteByte((byte)'a');
            console.TryWriteByte((byte)'b');

            Clock(line, 1);
            Assert.That(uart.ReadByte(0x3FD) & 0x01, Is.EqualTo(1), "the first byte arrives at once");
            Assert.That(uart.ReadByte(0x3F8), Is.EqualTo((byte)'a'));

            Clock(line, 119);
            Assert.That(uart.ReadByte(0x3FD) & 0x01, Is.EqualTo(0), "the second byte is still on the line");

            Clock(line, 1);
            Assert.That(uart.ReadByte(0x3FD) & 0x01, Is.EqualTo(1), "one character time (120 bit clocks) later it arrives");
            Assert.That(uart.ReadByte(0x3F8), Is.EqualTo((byte)'b'));
        }

        /// <summary>
        /// While the chip still holds a byte the guest has not read, the next one waits on the
        /// host side: no overrun.
        /// </summary>
        [Test]
        public void Receive_WaitsWhileTheChipIsFull()
        {
            MachineConsole console = new MachineConsole("tty0", ConsoleKind.Serial);
            PcSerialLine line = new PcSerialLine(0x3F8, console);
            Ns16550 uart = line.Uart;
            uart.WriteByte(0x3FB, 0x83);
            uart.WriteByte(0x3F8, 1);
            uart.WriteByte(0x3F9, 0);
            uart.WriteByte(0x3FB, 0x03);
            console.TryWriteByte((byte)'a');
            console.TryWriteByte((byte)'b');

            Clock(line, 1000);

            Assert.That(console.PendingInputCount, Is.EqualTo(1), "'b' waits");
            Assert.That(uart.ReadByte(0x3FD) & 0x02, Is.EqualTo(0), "no overrun");
            Assert.That(uart.ReadByte(0x3F8), Is.EqualTo((byte)'a'));
        }

        /// <summary>
        /// The chip sends at the speed the guest programmed, on the line's time: at 9600 baud
        /// (divisor 12) a bit is 12 bit clocks, so THR is empty again 12 clocks after the write
        /// (the byte moved into the shifter) and the character reaches the console one character
        /// time (120 clocks for 8N1) after that. The THRE interrupt drops on the write and comes
        /// back, which is the edge the AT's 8259 needs for each byte.
        /// </summary>
        [Test]
        public void Transmit_IsPacedAtTheProgrammedSpeed()
        {
            MachineConsole console = new MachineConsole("tty0", ConsoleKind.Serial);
            PcSerialLine line = new PcSerialLine(0x3F8, console);
            Ns16550 uart = line.Uart;
            List<byte> seen = new List<byte>();
            console.OnByteOutput += b => seen.Add(b);
            uart.WriteByte(0x3FB, 0x83);
            uart.WriteByte(0x3F8, 12);
            uart.WriteByte(0x3F9, 0);
            uart.WriteByte(0x3FB, 0x03);
            uart.WriteByte(0x3F9, 0x02);   // IER: THR empty
            Assert.That(uart.InterruptAsserted, Is.True);

            uart.WriteByte(0x3F8, (byte)'A');
            Assert.That(uart.InterruptAsserted, Is.False, "the write clears the THRE interrupt");

            Clock(line, 11);
            Assert.That(uart.InterruptAsserted, Is.False);
            Clock(line, 1);
            Assert.That(uart.InterruptAsserted, Is.True, "one bit later THR is empty again");
            Assert.That(seen, Is.Empty);

            Clock(line, 119);
            Assert.That(seen, Is.Empty, "the character is still on the line");
            Clock(line, 1);
            Assert.That(seen, Is.EqualTo(new[] { (byte)'A' }));
            Assert.That(uart.ReadByte(0x3FD) & 0x60, Is.EqualTo(0x60));
        }

        /// <summary>
        /// A port set to <c>mouse</c> has a Microsoft serial mouse: raising RTS (MCR bit 1) starts
        /// it, and 14 ms of line time later (14 000 us x 115 200 bit clocks per second = 1613 bit
        /// clocks) the port receives 'M' (Linux mouse(4), "Microsoft protocol"). The line looks
        /// at RTS once per bit clock, so the 14 ms start at the first bit clock after the write.
        /// </summary>
        [Test]
        public void Mouse_RtsRising_PortReceivesM_14msLater()
        {
            PcAt386Machine machine = new PcAt386Machine();
            machine.ConfigureFromArgs(new[] { "--tty0=mouse" });
            PcSerialLine line = machine.SerialLine(0);
            Assert.That(line.Mouse, Is.Not.Null, "tty0=mouse puts a mouse on COM1");
            ProgramMouseSpeed(machine);

            machine.Bus.WriteIO(0x3FC, 0x0B);   // MCR: DTR, RTS, OUT 2
            Clock(line, 1613);
            Assert.That(machine.Bus.ReadIO(0x3FD) & 0x01, Is.Zero, "nothing before 14 ms");
            Clock(line, 1);
            Assert.That(machine.Bus.ReadIO(0x3FD) & 0x01, Is.EqualTo(1));
            Assert.That(machine.Bus.ReadIO(0x3F8), Is.EqualTo(0x4D), "'M'");
        }

        /// <summary>
        /// Moving the host mouse sends one 3-byte packet into COM1, a character time apart at the
        /// speed the driver programmed: right 5, up 3, left button = 6C 05 3D.
        /// </summary>
        [Test]
        public void Mouse_HostMovement_ReachesThePortAsAPacket()
        {
            PcAt386Machine machine = new PcAt386Machine();
            machine.ConfigureFromArgs(new[] { "--tty0=mouse" });
            PcSerialLine line = machine.SerialLine(0);
            ProgramMouseSpeed(machine);
            machine.Bus.WriteIO(0x3FC, 0x0B);
            Clock(line, 1614);
            Assert.That(machine.Bus.ReadIO(0x3F8), Is.EqualTo(0x4D));

            machine.MovePointer(5, -3, button1: true, button2: false);
            List<byte> got = new List<byte>();
            // 7N1 at divisor 96: 9 bits x 96 = 864 bit clocks a character; allow four characters.
            ulong limit = 4 * line.Uart.CharacterBitClocks;
            Assert.That(line.Uart.CharacterBitClocks, Is.EqualTo(864UL));
            for (ulong i = 0; i < limit && got.Count < 3; i++)
            {
                Clock(line, 1);
                if ((machine.Bus.ReadIO(0x3FD) & 0x01) != 0)
                {
                    got.Add(machine.Bus.ReadIO(0x3F8));
                }
            }
            Assert.That(got, Is.EqualTo(new byte[] { 0x6C, 0x05, 0x3D }));
            Assert.That(machine.Bus.ReadIO(0x3FD) & 0x02, Is.Zero, "no overrun");
        }

        /// <summary>
        /// The mouse drives none of the modem inputs, and with RTS low it sends nothing, however
        /// the host mouse moves. A port not set to mouse has no mouse.
        /// </summary>
        [Test]
        public void Mouse_RtsLow_NothingArrives_AndNoModemInputs()
        {
            PcAt386Machine machine = new PcAt386Machine();
            machine.ConfigureFromArgs(new[] { "--tty0=mouse" });
            PcSerialLine line = machine.SerialLine(0);
            ProgramMouseSpeed(machine);
            Assert.That(machine.Bus.ReadIO(0x3FE) & 0xF0, Is.Zero, "MSR: a mouse drives no modem inputs");

            machine.MovePointer(10, 10, button1: false, button2: false);
            Clock(line, 5000);
            Assert.That(machine.Bus.ReadIO(0x3FD) & 0x01, Is.Zero, "RTS is low: the mouse has no power");
            Assert.That(machine.SerialLine(1).Mouse, Is.Null, "COM2 is a terminal");
        }

        /// <summary>
        /// Each port keeps its setting name (tty0 .. tty3) and carries the name the PC knows it by,
        /// COM1 .. COM4, which the host shows as the terminal tab's title.
        /// </summary>
        [Test]
        public void Ports_AreNamedTtyN_AndShownAsComN()
        {
            PcAt386Machine machine = new PcAt386Machine();
            // Since 2026-11-18 the video card is in slot 5 of the default card set, so the eight
            // slots hold seven cards: COM3 and COM4 need a card taken out first (the NE2000).
            machine.ConfigureFromArgs(new[] { "--isa2=empty" });
            machine.ConfigureFromArgs(new[] { "--serial-ports=4" });
            for (int i = 0; i < 4; i++)
            {
                IMachineConsole port = machine.Consoles[i];
                Assert.That(port.Name, Is.EqualTo("tty" + i));
                Assert.That(((IConsoleDisplayName)port).DisplayName, Is.EqualTo("COM" + (i + 1)));
            }
        }

        /// <summary>
        /// The machine description says the PC/AT takes a Microsoft serial mouse, so the host
        /// captures the mouse for it.
        /// </summary>
        [Test]
        public void MachineAttribute_DeclaresAMicrosoftSerialMouse()
        {
            System.Type[] types = { typeof(PcAt286Machine), typeof(PcAt386Machine), typeof(PcAt486Machine) };
            for (int i = 0; i < types.Length; i++)
            {
                RetroCore.Abstractions.Machines.MachineAttribute? attr =
                    (RetroCore.Abstractions.Machines.MachineAttribute?)System.Attribute.GetCustomAttribute(
                        types[i], typeof(RetroCore.Abstractions.Machines.MachineAttribute));
                Assert.That(attr, Is.Not.Null);
                Assert.That(attr!.Mouse, Is.EqualTo(RetroCore.Abstractions.Machines.MouseType.MicrosoftSerial), types[i].Name);
            }
        }

        // COM1 at 1200 baud (divisor 96), 7 data bits, no parity, 1 stop bit: the mouse's line.
        private static void ProgramMouseSpeed(PcAtMachineBase machine)
        {
            machine.Bus.WriteIO(0x3FB, 0x80);
            machine.Bus.WriteIO(0x3F8, 96);
            machine.Bus.WriteIO(0x3F9, 0);
            machine.Bus.WriteIO(0x3FB, 0x02);
        }

        private static void Clock(PcSerialLine line, int times)
        {
            SchedulerTick tick = default;
            for (int i = 0; i < times; i++)
            {
                line.Clock(in tick);
            }
        }

        // Program the master 8259 as an AT BIOS does: edge triggered, cascade, vectors 08h-0Fh,
        // 8086 mode, nothing masked.
        private static void InitMasterPic(PcAt286Machine machine)
        {
            machine.Bus.WriteIO(0x20, 0x11);
            machine.Bus.WriteIO(0x21, 0x08);
            machine.Bus.WriteIO(0x21, 0x04);
            machine.Bus.WriteIO(0x21, 0x01);
            machine.Bus.WriteIO(0x21, 0x00);
        }

        // The master 8259's interrupt request register (OCW3 "read IRR", then a read of 0x20).
        private static int ReadIrr(PcAt286Machine machine)
        {
            machine.Bus.WriteIO(0x20, 0x0A);
            return machine.Bus.ReadIO(0x20);
        }

        // A transport that only records being attached and detached.
        private sealed class FakeTransport : IConsoleTransport
        {
            public IMachineConsole? AttachedTo { get; private set; }

            public bool Detached { get; private set; }

            public string Name => "fake";

            public ConsoleTransportState State => ConsoleTransportState.Open;

#pragma warning disable CS0067 // never raised: the fake has no connection to change
            public event ConsoleTransportStateChanged? OnStateChanged;
#pragma warning restore CS0067

            public void Attach(IMachineConsole console)
            {
                AttachedTo = console;
            }

            public void Detach()
            {
                Detached = true;
                AttachedTo = null;
            }
        }
    }
}
