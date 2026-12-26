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
    /// An 8-bit ISA card with one serial port: an NS16450 UART at COM1, COM2, COM3 or COM4, set
    /// by a jumper. It is the serial side of the IBM Personal Computer AT Serial/Parallel Adapter.
    /// </summary>
    /// <remarks>
    /// <para><b>The jumper.</b> COM1 (ports 3F8h-3FFh, interrupt level 4) and COM2 (2F8h-2FFh,
    /// level 3) are the adapter's two settings: IBM PC AT Technical Reference, "Serial/Parallel
    /// Adapter", pages 1-2 ("X can be either a 3 for communications port 1 (interrupt level 4) or
    /// a 2 for communications port 2 (interrupt level 3)"). COM3 at 3E8h and COM4 at 2E8h are the
    /// addresses PC references give a third and fourth port ("3E8-3EF COM3 non PS/2 UART (Reserved
    /// by IBM)", "2E8-2EF COM4 ...", HelpPC 2.10, "Common I/O Port Addresses"), on interrupt
    /// levels 4 and 3 shared with COM1 and COM2. IBM's own adapter has no COM3 or COM4 setting;
    /// the card offers them so a third and fourth single-port card can be fitted. No document for
    /// a COM3 or COM4 setting on this card is at hand, so those two settings are not from a
    /// document (BUGS.md, "PC/AT serial card COM3 and COM4").</para>
    /// <para><b>Interrupts.</b> The chip's INTRPT output reaches the bus only while its -OUT 2 pin
    /// is active, that is MCR bit 3 set (same manual, page 5: "Pin 31 controls interrupts to the
    /// system"). The adapter drives its line through a tri-state driver only then, so two cards
    /// can share a line as long as only one of them enables it; the bus keeps the line active
    /// while any card drives it.</para>
    /// <para><b>Reset.</b> The adapter ties the UART's MASTER RESET to the bus RESET DRV line
    /// (NS16450 data sheet: MR clears IER, IIR, LCR, MCR, LSR and the MSR deltas; the divisor
    /// latch keeps its value). The line keeps what is connected.</para>
    /// <para><b>Not modelled.</b> The adapter's parallel printer port; the card is the serial side
    /// only.</para>
    /// <para>The card's line (<see cref="PcSerialLine"/>) runs to its console, which the host shows
    /// as a terminal tab and connects to a telnet session, a modem or a mouse.</para>
    /// </remarks>
    [IsaCard(Id = "serial", Name = "Serial port (NS16450)", Maker = "IBM",
        Model = "Personal Computer AT Serial/Parallel Adapter, serial side", Year = 1984, Width = IsaSlotWidth.Bits8,
        Description = "One NS16450 serial port at COM1, COM2, COM3 or COM4.")]
    [IsaJumper("port", "Serial port", Choices = "COM1|COM2|COM3|COM4", Default = "COM1",
        Labels = "COM1=COM1: ports 3F8h-3FFh, IRQ 4|COM2=COM2: ports 2F8h-2FFh, IRQ 3|COM3=COM3: ports 3E8h-3EFh, IRQ 4|COM4=COM4: ports 2E8h-2EFh, IRQ 3")]
    public sealed class PcSerialCard : IIsaCard
    {
        // The base port and interrupt line of COM1 to COM4 (see the class remarks).
        private static readonly ushort[] s_basePorts = { 0x3F8, 0x2F8, 0x3E8, 0x2E8 };
        private static readonly int[] s_irqs = { 4, 3, 4, 3 };

        private readonly PcSerialLine _line;

        // The slot while the card is fitted, else null; the interrupt line its jumper selects.
        private IIsaSlot? _slot;
        private int _irq;

        /// <summary>
        /// The name of the card's port jumper.
        /// </summary>
        public const string PortJumper = "port";

        /// <summary>
        /// Builds the card and its serial line.
        /// </summary>
        /// <param name="console">
        /// The port's console, which the host connects to.
        /// </param>
        /// <param name="chipBase">
        /// The address the UART's own register window is numbered from (0x3F8 for a card first
        /// built as COM1). The card's decoder hands the chip addresses in that window whatever the
        /// port jumper says, so the chip reads the same at any setting.
        /// </param>
        public PcSerialCard(MachineConsole console, uint chipBase)
        {
            _line = new PcSerialLine(chipBase, console);
            _line.Uart.OnInterruptChanged += OnUartInterruptChanged;
        }

        /// <summary>
        /// Gets the card's serial line: its UART, its console, and its mouse or modem.
        /// </summary>
        public PcSerialLine Line => _line;

        /// <summary>
        /// Gets the card's UART.
        /// </summary>
        public Ns16550 Uart => _line.Uart;

        /// <summary>
        /// Gets whether the card is in a slot.
        /// </summary>
        public bool Fitted => _slot != null;

        /// <summary>
        /// Gets the COM number (1 to 4) of a setting of the port jumper.
        /// </summary>
        /// <param name="settings">
        /// The card's jumper values.
        /// </param>
        /// <returns>
        /// 1 for COM1 to 4 for COM4.
        /// </returns>
        public static int ComNumber(IsaJumperSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            string value = settings.Get(PortJumper);
            // The jumper's choices are COM1 to COM4 (IsaJumperSettings refuses anything else).
            return value[3] - '0';
        }

        /// <summary>
        /// Gets the jumper settings for one COM port.
        /// </summary>
        /// <param name="comNumber">
        /// 1 for COM1 to 4 for COM4.
        /// </param>
        /// <returns>
        /// The settings.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="comNumber"/> is not 1 to 4.
        /// </exception>
        public static IsaJumperSettings SettingsFor(int comNumber)
        {
            if (comNumber < 1 || comNumber > 4)
            {
                throw new ArgumentOutOfRangeException(nameof(comNumber), comNumber, "The card can be COM1 to COM4.");
            }
            IsaJumperSettings settings = IsaJumperSettings.Defaults(typeof(PcSerialCard));
            settings.Set(PortJumper, "COM" + comNumber);
            return settings;
        }

        /// <inheritdoc/>
        public IsaResources GetResources(IsaJumperSettings settings)
        {
            int com = ComNumber(settings);
            uint basePort = s_basePorts[com - 1];
            return new IsaResources().AddPorts(basePort, basePort + 7).AddIrq(s_irqs[com - 1]);
        }

        /// <inheritdoc/>
        public IReadOnlyList<IsaSerialPort> GetSerialPorts(IsaJumperSettings settings)
        {
            int com = ComNumber(settings);
            return new IsaSerialPort[] { new IsaSerialPort(1, "COM" + com, _line.Uart, _line.Console) };
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Puts the decoder on the bus as <c>COMn (NS16450, ttyN)</c>, the name the port had on
        /// the bus before it was a card, and the line in the scheduler at one call per bit time
        /// at a divisor of 1 (<see cref="PcSerialLine.BitClockHz"/>), so a received byte takes the
        /// character time the guest programmed.
        /// </remarks>
        public void Install(IIsaSlot slot, IsaJumperSettings settings, IsaCardRoms roms)
        {
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            int com = ComNumber(settings);
            uint basePort = s_basePorts[com - 1];
            _irq = s_irqs[com - 1];
            _slot = slot;
            string name = "COM" + com + " (NS16450, " + _line.Console.Name + ")";
            slot.MapIo(new PcSerialCardPorts(this, _line.Uart, basePort, name));
            slot.Clock(_line, PcSerialLine.BitClockHz, "COM" + com + " serial line");
            UpdateInterrupt();
        }

        /// <inheritdoc/>
        public void Uninstall()
        {
            _slot = null;
        }

        /// <inheritdoc/>
        public void Reset()
        {
            _line.Uart.Reset();
            _line.Reset();
            UpdateInterrupt();
        }

        /// <summary>
        /// Drives the card's interrupt line: active while the chip requests an interrupt AND its
        /// MCR OUT 2 is set. Nothing happens while the card is in no slot.
        /// </summary>
        internal void UpdateInterrupt()
        {
            IIsaSlot? slot = _slot;
            if (slot == null)
            {
                return;
            }
            Ns16550 uart = _line.Uart;
            bool out2 = (uart.PeekByte(uart.StartAddress + 4) & 0x08) != 0;
            slot.SetIrq(_irq, uart.InterruptAsserted && out2);
        }

        // The chip's INTRPT changed (a register access or an event on the line).
        private void OnUartInterruptChanged(bool asserted)
        {
            UpdateInterrupt();
        }
    }
}
