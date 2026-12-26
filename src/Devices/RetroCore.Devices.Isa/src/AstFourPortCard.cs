//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Chips.NationalSemi;
using RetroCore.Machines.Base.Console;
using RetroCore.Buses.Isa;

namespace RetroCore.Devices.Isa
{
    /// <summary>
    /// The AST FourPort, sold by AST Research as the Async Cluster Adapter (board CC-832): an
    /// 8-bit ISA card with four NS16450 serial ports and one interrupt vector register through
    /// which all its ports share a single interrupt line.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources.</b> (1) AST Research, "Async Cluster Adapter User's Manual", document
    /// 000344-001A, June 1986, http://www.bitsavers.org/pdf/astResearch/000344-001A_Async_Cluster_Adapter_Jun1986.pdf
    /// ("the manual" below). (2) AST's own "FourPort/DOS Utilities Release 2.00", AST P/N
    /// 910139-001 (fourport.zip from https://electrickery.nl/comp/ast4port/): its installer
    /// BUFSTALL.EXE asks for "the ASYNC CLUSTER ADAPTER switches" of each "AST FOURPORT ADAPTER",
    /// which is how the two names are known to be one card, and turns switches 3-1 and 3-2 into
    /// the same port addresses as the manual's tables. (3) The NetBSD driver for the card,
    /// sys/dev/isa/ast.c (https://github.com/NetBSD/src/blob/trunk/sys/dev/isa/ast.c), and the
    /// Linux serial driver, drivers/tty/serial/8250/8250_port.c, UPF_FOURPORT
    /// (https://github.com/torvalds/linux/blob/master/drivers/tty/serial/8250/8250_port.c), read
    /// as a description of the hardware only.</para>
    /// <para><b>The chips.</b> Four NS16450 "Asynchronous Communications Elements", clocked at
    /// 1.8432 MHz: a 3.6864 MHz crystal divided by two (manual pages 1-1 and 4-1). AST's earlier
    /// Four-Port Async board, part 500169-001, used 8250-B chips instead (manual page 1-1, NOTE);
    /// that board is not this one and is not built.</para>
    /// <para><b>The switches</b> (manual figure 2-1 and table 2-1, pages 2-3 and 2-4; section 4).
    /// SW3-1 is the mode: ON compatible, OFF enhanced. SW3-2 picks the address range. SW1-1 to
    /// SW1-3 and SW2-1 to SW2-3 enable IRQ 2 to IRQ 7, one at a time (table 4-4, page 4-3).
    /// SW3-3 ON disables interrupt sharing. SW3-4 is reserved and must be off, so it is not a
    /// setting here. The factory setting is compatible mode, SW3-2 ON, IRQ 2 and sharing
    /// disabled (table 2-1).</para>
    /// <para><b>Addresses</b> (manual tables 4-1 to 4-3, page 4-2). Enhanced mode: channels 1 to
    /// 4 at 2A0h, 2A8h, 2B0h and 2B8h with SW3-2 ON, or 1A0h, 1A8h, 1B0h and 1B8h with it OFF.
    /// Compatible mode: channel 1 at 3F8h and channel 2 at 2F8h, the PC-AT's COM1 and COM2, and
    /// channels 3 and 4 at 2B0h and 2B8h, or 1B0h and 1B8h. The interrupt vector is at 2BFh or
    /// 1BFh, the address of channel 4's scratch register, which the guest therefore cannot reach
    /// (page 4-3, NOTE). AST's installer gives the same table: its switch word 0 gives
    /// 1A0h-1B8h, 1 gives 2A0h-2B8h, 2 gives 1B0h and 1B8h after COM1 and COM2, 3 gives 2B0h and
    /// 2B8h after them, and SW3-2 OFF gives the vector 1BFh, ON 2BFh.</para>
    /// <para><b>Interrupts</b> (manual section 4.2, pages 4-3 to 4-6). In compatible mode
    /// channel 1 interrupts on IRQ 4 and channel 2 on IRQ 3 by themselves, and channels 3 and 4
    /// share the line the IRQ switches pick; in enhanced mode all four share that line. The
    /// vector register tells which shared channel wants service: a bit reads 0 while its channel
    /// interrupts and 1 while it does not; bits 0 to 3 are channels 1 to 4 in enhanced mode, bits
    /// 2 and 3 channels 3 and 4 in compatible mode; bit 7 is the "Global Interrupt" (figures 4-1
    /// and 4-2). The manual's worked example reads 0F7h when only channel 4 interrupts, so the
    /// bits it marks "Not Used" read 1. Writing bit 7 as 1 enables the shared line, as 0
    /// disables it ("writing a logic 1 (to enable) or 0 (to disable) into the scratch register
    /// address 7", page 4-6; NetBSD and Linux both write 80h to enable it, AST's own interrupt
    /// handler ISR.COM writes FFh after each interrupt). After a reset or power-up the shared
    /// line stays off until that write (page 4-6, NOTE). Each shared channel can also be turned
    /// off by its own OUT1 output (page 4-6). Which level of OUT1 does that is not said in the
    /// manual; the drivers show it: NetBSD (ast.c: ca_noien) and Linux (8250_port.c: the FourPort
    /// branch of the interrupt probe) program DTR and RTS only, OUT1 and OUT2 low, and get their
    /// interrupts, and Linux sets OUT1 when it wants none from the port (serial8250_init_mctrl
    /// with no IRQ, and at shutdown). So the shared line is active while bit 7 is set and some
    /// shared channel interrupts with its MCR OUT1 bit clear.</para>
    /// <para><b>Compatible-mode COM1 and COM2.</b> Channels 1 and 2 are given the IBM adapter's
    /// interrupt gating, the chip's request reaching the line only while its OUT2 output is
    /// active: the manual promises "IBM PC hardware compatibility" and "COM1 and COM2 software
    /// compatibility" (page 1-1) but does not draw the gate. AST's own ISR.COM sets OUT2 on the
    /// ports at 2F8h and up and on none of the FourPort's other ports. NOT CONFIRMED by a
    /// drawing; listed in Nuget/BUGS.md.</para>
    /// <para><b>Loopback.</b> In loopback (MCR bit 4) the NS16450 holds its OUT1 and OUT2 pins
    /// inactive (NS16450 data sheet, Modem Control Register bit 4), so the card sees them off
    /// whatever MCR bits 2 and 3 say.</para>
    /// <para><b>What fails loudly</b> (<see cref="AstFourPortNotModeledException"/>, each listed
    /// in Nuget/BUGS.md): interrupt sharing between two boards (SW3-3 OFF; the lock-out and the
    /// clear ports 2F2h-2F7h of table 4-5, page 4-4, are only partly described); in enhanced
    /// mode, a channel with both OUT1 and OUT2 set, which the manual forbids without saying what
    /// happens (page 4-6); and a read of the vector while a shared channel interrupts with the
    /// shared line off or with its OUT1 set, because no source says whether its vector bit still
    /// shows then. Compatible mode with IRQ 3 or IRQ 4 on the switches is refused because the
    /// manual says not to enable them (table 2-1).</para>
    /// <para><b>Reset.</b> RESET DRV puts the four chips in their power-on state and turns the
    /// shared line off (page 4-6, NOTE). How the board wires the chips' MASTER RESET pins is not
    /// shown in the manual; listed in Nuget/BUGS.md.</para>
    /// <para>Each port's line (<see cref="PcSerialLine"/>) runs to its own console, which the host
    /// shows as a terminal tab and connects to a telnet session, a modem or a mouse like any
    /// other PC/AT serial port.</para>
    /// </remarks>
    // Year 0: the manual is dated June 1986; the year the card came out was not found.
    [IsaCard(Id = "fourport", Name = "AST FourPort (Async Cluster Adapter)", Maker = "AST Research",
        Model = "Async Cluster Adapter, board CC-832", Year = 0, Width = IsaSlotWidth.Bits8,
        Description = "Four NS16450 serial ports on one shared interrupt line, or COM1 and COM2 plus two more ports in compatible mode.")]
    [IsaJumper(ModeJumper, "Mode (SW3-1)", Choices = "compatible|enhanced", Default = "compatible",
        Labels = "compatible=SW3-1 ON: channels 1 and 2 are COM1 and COM2 (factory setting)|enhanced=SW3-1 OFF: all four channels share one interrupt line")]
    [IsaJumper(AddressJumper, "Address range (SW3-2)", Choices = "high|low", Default = "high",
        Labels = "high=SW3-2 ON: 2A0h-2BFh, or 2B0h-2BFh in compatible mode (factory setting)|low=SW3-2 OFF: 1A0h-1BFh, or 1B0h-1BFh in compatible mode")]
    [IsaJumper(IrqJumper, "Interrupt (SW1, SW2)", Choices = "2|3|4|5|6|7", Default = "2",
        Labels = "2=IRQ 2, SW1-1 (factory setting), which is IRQ 9 on an AT|3=IRQ 3, SW1-2 (enhanced mode only)|4=IRQ 4, SW1-3 (enhanced mode only)|5=IRQ 5, SW2-1|6=IRQ 6, SW2-2|7=IRQ 7, SW2-3")]
    [IsaJumper(SharingJumper, "Interrupt sharing (SW3-3)", Choices = "off|on", Default = "off",
        Labels = "off=SW3-3 ON: not shared with a second board (factory setting)|on=SW3-3 OFF: shared with a second board (not modelled yet)")]
    public sealed class AstFourPortCard : IIsaCard
    {
        // ── Fields ──

        // The channel bases for each mode and address range (manual tables 4-1 to 4-3, page 4-2).
        private static readonly uint[] s_enhancedHigh = { 0x2A0, 0x2A8, 0x2B0, 0x2B8 };
        private static readonly uint[] s_enhancedLow = { 0x1A0, 0x1A8, 0x1B0, 0x1B8 };
        private static readonly uint[] s_compatibleHigh = { 0x3F8, 0x2F8, 0x2B0, 0x2B8 };
        private static readonly uint[] s_compatibleLow = { 0x3F8, 0x2F8, 0x1B0, 0x1B8 };

        private readonly PcSerialLine[] _lines = new PcSerialLine[ChannelCount];

        // The slot while the card is fitted, else null; the settings it was fitted with.
        private IIsaSlot? _slot;
        private bool _compatible;
        private int _irq;

        // The "Global Interrupt" (vector bit 7): the shared line is off until a write sets it.
        private bool _globalEnable;

        // ── Constants ──

        /// <summary>
        /// The number of serial channels on the card.
        /// </summary>
        public const int ChannelCount = 4;

        /// <summary>
        /// The name of the mode switch (SW3-1).
        /// </summary>
        public const string ModeJumper = "mode";

        /// <summary>
        /// The name of the address range switch (SW3-2).
        /// </summary>
        public const string AddressJumper = "address";

        /// <summary>
        /// The name of the interrupt switches (SW1-1 to SW2-3).
        /// </summary>
        public const string IrqJumper = "irq";

        /// <summary>
        /// The name of the interrupt sharing switch (SW3-3).
        /// </summary>
        public const string SharingJumper = "sharing";

        /// <summary>
        /// The mode switch's value for compatible mode.
        /// </summary>
        public const string Compatible = "compatible";

        /// <summary>
        /// The mode switch's value for enhanced mode.
        /// </summary>
        public const string Enhanced = "enhanced";

        // The offset of the vector register from channel 4's base: its scratch register address.
        private const uint VectorOffset = 7;

        // MCR bits (NS16450 data sheet, Modem Control Register).
        private const byte McrOut1 = 0x04;
        private const byte McrOut2 = 0x08;
        private const byte McrLoop = 0x10;

        // ── Constructors ──

        /// <summary>
        /// Builds the card with its four serial lines.
        /// </summary>
        /// <param name="consoles">
        /// The consoles of channels 1 to 4, which the host connects to.
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="consoles"/> does not hold four consoles.
        /// </exception>
        public AstFourPortCard(MachineConsole[] consoles)
        {
            if (consoles == null || consoles.Length != ChannelCount)
            {
                throw new ArgumentException("The card has four channels, so it needs four consoles.", nameof(consoles));
            }
            for (int i = 0; i < ChannelCount; i++)
            {
                if (consoles[i] == null) throw new ArgumentException("Console " + (i + 1) + " is missing.", nameof(consoles));
                // Each chip is numbered from its enhanced-mode high-range base; the decoders hand
                // it addresses in that window whatever the switches say.
                _lines[i] = new PcSerialLine(s_enhancedHigh[i], consoles[i]);
                _lines[i].Uart.OnInterruptChanged += OnUartInterruptChanged;
            }
        }

        // ── Properties ──

        /// <summary>
        /// Gets whether the card is in a slot.
        /// </summary>
        public bool Fitted => _slot != null;

        /// <summary>
        /// Gets whether the shared interrupt line is enabled (vector bit 7 last written as 1).
        /// </summary>
        public bool GlobalInterruptEnabled => _globalEnable;

        // ── Public methods ──

        /// <summary>
        /// Gets the serial line of one channel: its UART, its console and its mouse or modem.
        /// </summary>
        /// <param name="channel">
        /// The channel, 0 for channel 1 to 3 for channel 4.
        /// </param>
        /// <returns>
        /// The line.
        /// </returns>
        public PcSerialLine Line(int channel) => _lines[channel];

        /// <summary>
        /// Gets the I/O base of each channel for a setting of the switches.
        /// </summary>
        /// <param name="settings">
        /// The card's switch values.
        /// </param>
        /// <returns>
        /// Four bases, channel 1 first (manual tables 4-1 to 4-3).
        /// </returns>
        public static uint[] ChannelBases(IsaJumperSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            bool compatible = IsCompatible(settings);
            bool high = string.Equals(settings.Get(AddressJumper), "high", StringComparison.OrdinalIgnoreCase);
            uint[] table = compatible ? (high ? s_compatibleHigh : s_compatibleLow) : (high ? s_enhancedHigh : s_enhancedLow);
            return (uint[])table.Clone();
        }

        /// <summary>
        /// Gets the address of the interrupt vector register for a setting of the switches: 2BFh
        /// with SW3-2 ON, 1BFh with it OFF, in either mode (manual tables 4-1 to 4-3).
        /// </summary>
        /// <param name="settings">
        /// The card's switch values.
        /// </param>
        /// <returns>
        /// The port.
        /// </returns>
        public static uint VectorPort(IsaJumperSettings settings)
        {
            return ChannelBases(settings)[3] + VectorOffset;
        }

        /// <summary>
        /// Gets whether a setting of the switches is compatible mode (SW3-1 ON).
        /// </summary>
        /// <param name="settings">
        /// The card's switch values.
        /// </param>
        /// <returns>
        /// True for compatible mode.
        /// </returns>
        public static bool IsCompatible(IsaJumperSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            return string.Equals(settings.Get(ModeJumper), Compatible, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Gets the name the guest knows a channel by: COM1 or COM2 for channels 1 and 2 in
        /// compatible mode, else the channel's I/O base (DOS has no name for those ports).
        /// </summary>
        /// <param name="settings">
        /// The card's switch values.
        /// </param>
        /// <param name="channel">
        /// The channel, 0 for channel 1 to 3 for channel 4.
        /// </param>
        /// <returns>
        /// The name, for example <c>COM1</c> or <c>2A0h</c>.
        /// </returns>
        public static string GuestName(IsaJumperSettings settings, int channel)
        {
            if (IsCompatible(settings) && channel < 2)
            {
                return "COM" + (channel + 1);
            }
            return ChannelBases(settings)[channel].ToString("X3") + "h";
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Enhanced mode: the 32 ports from the base and the switches' interrupt line. Compatible
        /// mode: COM1's and COM2's eight ports each with IRQ 4 and IRQ 3, and the 16 ports of
        /// channels 3 and 4 with the switches' line.
        /// </remarks>
        public IsaResources GetResources(IsaJumperSettings settings)
        {
            uint[] bases = ChannelBases(settings);
            int irq = settings.GetNumber(IrqJumper);
            IsaResources r = new IsaResources();
            if (IsCompatible(settings))
            {
                r.AddPorts(bases[0], bases[0] + 7).AddPorts(bases[1], bases[1] + 7).AddPorts(bases[2], bases[3] + 7);
                r.AddIrq(4).AddIrq(3);
                if (irq != 4 && irq != 3)
                {
                    r.AddIrq(irq);
                }
                return r;
            }
            return r.AddPorts(bases[0], bases[3] + 7).AddIrq(irq);
        }

        /// <inheritdoc/>
        public IReadOnlyList<IsaSerialPort> GetSerialPorts(IsaJumperSettings settings)
        {
            IsaSerialPort[] ports = new IsaSerialPort[ChannelCount];
            for (int i = 0; i < ChannelCount; i++)
            {
                ports[i] = new IsaSerialPort(i + 1, GuestName(settings, i), _lines[i].Uart, _lines[i].Console);
            }
            return ports;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Refuses the settings no source describes well enough to build (see the class remarks),
        /// then puts one decoder per channel on the bus and each line in the scheduler at one call
        /// per bit time at a divisor of 1 (<see cref="PcSerialLine.BitClockHz"/>; the board's
        /// chips run at 1.8432 MHz like the IBM adapter's, manual page 4-1). A card going in is a
        /// power-up: the shared line starts off.
        /// </remarks>
        /// <exception cref="AstFourPortNotModeledException">
        /// Thrown for interrupt sharing (SW3-3 OFF).
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Thrown for compatible mode with IRQ 3 or IRQ 4 on the switches.
        /// </exception>
        public void Install(IIsaSlot slot, IsaJumperSettings settings, IsaCardRoms roms)
        {
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            if (string.Equals(settings.Get(SharingJumper), "on", StringComparison.OrdinalIgnoreCase))
            {
                throw new AstFourPortNotModeledException(
                    "interrupt sharing between two boards (SW3-3 OFF). The manual (section 4.2, page 4-4) says a received interrupt locks out the next ones " +
                    "until software writes to 2F2h-2F7h, but not which signal is locked or when the lock starts. Set interrupt sharing to off.");
            }
            bool compatible = IsCompatible(settings);
            int irq = settings.GetNumber(IrqJumper);
            if (compatible && (irq == 3 || irq == 4))
            {
                throw new InvalidOperationException(
                    "In compatible mode channel 1 uses IRQ 4 and channel 2 IRQ 3 by themselves, and the AST manual says not to enable those two on the switches " +
                    "(table 2-1, page 2-4). Pick IRQ 2, 5, 6 or 7, or enhanced mode.");
            }

            uint[] bases = ChannelBases(settings);
            _compatible = compatible;
            _irq = irq;
            _globalEnable = false;
            _slot = slot;
            for (int i = 0; i < ChannelCount; i++)
            {
                string name = "AST FourPort channel " + (i + 1) + " at " + bases[i].ToString("X3") + "h (NS16450, " + _lines[i].Console.Name + ")";
                slot.MapIo(new AstFourPortPorts(this, i, bases[i], name));
                slot.Clock(_lines[i], PcSerialLine.BitClockHz, "AST FourPort channel " + (i + 1) + " serial line");
            }
            UpdateInterrupts();
        }

        /// <inheritdoc/>
        public void Uninstall()
        {
            _slot = null;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The four chips go to their power-on state and the shared line is off until the guest
        /// writes the vector register again (manual page 4-6, NOTE).
        /// </remarks>
        public void Reset()
        {
            _globalEnable = false;
            for (int i = 0; i < ChannelCount; i++)
            {
                _lines[i].Uart.Reset();
                _lines[i].Reset();
            }
            UpdateInterrupts();
        }

        // ── Internal methods ──

        /// <summary>
        /// Reads one of a channel's eight ports: a chip register, or for channel 4's scratch
        /// address the interrupt vector.
        /// </summary>
        /// <param name="channel">
        /// The channel, 0 to 3.
        /// </param>
        /// <param name="offset">
        /// The port's offset from the channel's base, 0 to 7.
        /// </param>
        /// <returns>
        /// The value on the bus.
        /// </returns>
        /// <exception cref="AstFourPortNotModeledException">
        /// Thrown for a vector read no source describes (see <see cref="ReadVector"/>).
        /// </exception>
        internal byte ReadPort(int channel, uint offset)
        {
            if (channel == 3 && offset == VectorOffset)
            {
                return ReadVector(peek: false);
            }
            Ns16550 uart = _lines[channel].Uart;
            return uart.ReadByte(uart.StartAddress + offset);
        }

        /// <summary>
        /// Reads one of a channel's ports without changing anything and without failing, for the
        /// chip browser.
        /// </summary>
        /// <param name="channel">
        /// The channel, 0 to 3.
        /// </param>
        /// <param name="offset">
        /// The port's offset from the channel's base, 0 to 7.
        /// </param>
        /// <returns>
        /// The register's value; for the vector, the bits as the chips' requests stand.
        /// </returns>
        internal byte PeekPort(int channel, uint offset)
        {
            if (channel == 3 && offset == VectorOffset)
            {
                return ReadVector(peek: true);
            }
            Ns16550 uart = _lines[channel].Uart;
            return uart.PeekByte(uart.StartAddress + offset);
        }

        /// <summary>
        /// Writes one of a channel's eight ports: a chip register, or for channel 4's scratch
        /// address the vector's Global Interrupt bit. Then drives the interrupt lines again.
        /// </summary>
        /// <param name="channel">
        /// The channel, 0 to 3.
        /// </param>
        /// <param name="offset">
        /// The port's offset from the channel's base, 0 to 7.
        /// </param>
        /// <param name="value">
        /// The value.
        /// </param>
        /// <exception cref="AstFourPortNotModeledException">
        /// Thrown in enhanced mode when an MCR write sets OUT1 and OUT2 together.
        /// </exception>
        internal void WritePort(int channel, uint offset, byte value)
        {
            if (channel == 3 && offset == VectorOffset)
            {
                // Bit 7 is the Global Interrupt (manual figure 4-2 and page 4-6); the manual gives
                // the other bits no meaning on a write.
                _globalEnable = (value & 0x80) != 0;
                UpdateInterrupts();
                return;
            }
            Ns16550 uart = _lines[channel].Uart;
            uart.WriteByte(uart.StartAddress + offset, value);
            UpdateInterrupts();
            if (offset == 4 && !_compatible && (value & (McrOut1 | McrOut2)) == (McrOut1 | McrOut2))
            {
                throw new AstFourPortNotModeledException(
                    "channel " + (channel + 1) + " has OUT1 and OUT2 set together in enhanced mode (MCR = " + value.ToString("X2") +
                    "h). The manual says that must not be done (page 4-6) but not what the board then does.");
            }
        }

        // ── Private methods ──

        // Drives the card's interrupt lines from its chips, while it is in a slot: in compatible
        // mode COM1 and COM2 as the IBM adapter does (request AND OUT2 pin), and the shared line
        // while the Global Interrupt is on and a shared channel requests with its OUT1 pin off.
        private void UpdateInterrupts()
        {
            IIsaSlot? slot = _slot;
            if (slot == null)
            {
                return;
            }
            int firstShared = 0;
            if (_compatible)
            {
                slot.SetIrq(4, _lines[0].Uart.InterruptAsserted && OutPin(0, McrOut2));
                slot.SetIrq(3, _lines[1].Uart.InterruptAsserted && OutPin(1, McrOut2));
                firstShared = 2;
            }
            bool request = false;
            for (int i = firstShared; i < ChannelCount; i++)
            {
                if (_lines[i].Uart.InterruptAsserted && !OutPin(i, McrOut1))
                {
                    request = true;
                }
            }
            slot.SetIrq(_irq, _globalEnable && request);
        }

        // The interrupt vector (manual figures 4-1 and 4-2): a 0 bit for each shared channel that
        // requests, 1 for the others and for the bits marked Not Used (the worked example reads
        // 0F7h, page 4-5), and the Global Interrupt in bit 7. A real read fails loudly where no
        // source says whether a requesting channel's bit shows: with the shared line off, or with
        // the channel's OUT1 pin on.
        private byte ReadVector(bool peek)
        {
            int value = 0x7F | (_globalEnable ? 0x80 : 0);
            int firstShared = _compatible ? 2 : 0;
            for (int i = firstShared; i < ChannelCount; i++)
            {
                if (!_lines[i].Uart.InterruptAsserted)
                {
                    continue;
                }
                value &= ~(1 << i);
                if (peek)
                {
                    continue;
                }
                if (!_globalEnable)
                {
                    throw new AstFourPortNotModeledException(
                        "a read of the interrupt vector while channel " + (i + 1) + " requests an interrupt and the Global Interrupt (bit 7) is off. " +
                        "No source says whether the channel's bit shows then.");
                }
                if (OutPin(i, McrOut1))
                {
                    throw new AstFourPortNotModeledException(
                        "a read of the interrupt vector while channel " + (i + 1) + " requests an interrupt with its OUT1 on (channel turned off). " +
                        "No source says whether the channel's bit shows then.");
                }
            }
            return (byte)value;
        }

        // Whether one of a chip's OUT pins is active: its MCR bit set and the chip not in loopback,
        // which holds the pins inactive (NS16450 data sheet, MCR bit 4).
        private bool OutPin(int channel, byte bit)
        {
            Ns16550 uart = _lines[channel].Uart;
            byte mcr = uart.PeekByte(uart.StartAddress + 4);
            return (mcr & bit) != 0 && (mcr & McrLoop) == 0;
        }

        // A chip's INTRPT changed (a register access or an event on its line).
        private void OnUartInterruptChanged(bool asserted)
        {
            UpdateInterrupts();
        }
    }
}
