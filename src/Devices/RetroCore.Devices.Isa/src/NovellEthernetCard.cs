//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Machines.Base.Network;
using RetroCore.Buses.Isa;
using RetroCore.Chips.NationalSemi;

namespace RetroCore.Devices.Isa
{
    /// <summary>
    /// What the Novell NE1000 and NE2000 have in common: a National DP8390, buffer RAM and a
    /// station address PROM on the chip's local bus, all reached through the same 32 I/O ports
    /// (<see cref="Ne2000CardPorts"/>). The board class gives the RAM size and where the RAM and
    /// the PROM sit in the chip's 64 KB.
    /// </summary>
    /// <remarks>
    /// <para>One class for both boards (ISA design section 5b, PC/XT plan section 4 item 7): the
    /// NE1000 is the NE2000's code at 8 bits with 8 KB of RAM.</para>
    /// <para><b>Ethernet.</b> The card puts its chip on the machine's Ethernet manager while it is
    /// in a slot, so its frames reach the host network the machine is set to.</para>
    /// <para><b>Reset.</b> The reset port drives the chip's RESET pin (a read starts it, a write
    /// ends it, AN-887 section 3.1). The bus RESET DRV line is taken to reach the same pin
    /// (NOT VERIFIED: no NE1000 or NE2000 schematic was found; Nuget/BUGS.md).</para>
    /// <para><b>Not built.</b> The boot ROM socket: no ROM image or address list was found.</para>
    /// </remarks>
    public abstract class NovellEthernetCard : IIsaCard
    {
        // ── Fields ──

        private readonly EthernetManager _ethernet;
        private readonly Dp8390 _chip;
        private readonly Dp8390EthernetController _controller;
        private readonly byte[] _ram;
        private readonly byte[] _prom = new byte[PromBytes];
        private readonly string _boardName;

        // The address bit that selects the RAM, and how far the PROM's byte number is shifted in
        // the local address (1: each byte at two addresses in a row, 0: each byte once).
        private readonly ushort _ramSelect;
        private readonly int _promShift;

        // The slot while the card is fitted, else null; the line the IRQ jumper selects; the
        // ports on the bus.
        private IIsaSlot? _slot;
        private int _irq;
        private Ne2000CardPorts? _ports;

        // ── Constants ──

        /// <summary>
        /// The name of the I/O base jumper.
        /// </summary>
        public const string IoJumper = "io";

        /// <summary>
        /// The name of the interrupt jumper.
        /// </summary>
        public const string IrqJumper = "irq";

        // The PROM's bytes (AN-887 figure 7).
        private const int PromBytes = 16;

        // ── Constructors ──

        /// <summary>
        /// Builds the card with a station address in its PROM.
        /// </summary>
        /// <param name="ethernet">
        /// The machine's Ethernet manager, which the card joins while it is in a slot.
        /// </param>
        /// <param name="stationAddress">
        /// The six bytes of the station (MAC) address.
        /// </param>
        /// <param name="boardName">
        /// The board's name, such as NE2000, for the chip, the ports and the scheduler.
        /// </param>
        /// <param name="controllerName">
        /// The name the card's controller has on the Ethernet manager.
        /// </param>
        /// <param name="ramBytes">
        /// The size of the buffer RAM, a power of two.
        /// </param>
        /// <param name="ramSelect">
        /// The local address bit that selects the RAM (set: RAM, clear: PROM).
        /// </param>
        /// <param name="promShift">
        /// 1 when each PROM byte answers at two local addresses in a row, 0 when at one.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="ethernet"/> is null.
        /// </exception>
        protected NovellEthernetCard(EthernetManager ethernet, byte[] stationAddress, string boardName, string controllerName,
            int ramBytes, ushort ramSelect, int promShift)
        {
            _ethernet = ethernet ?? throw new ArgumentNullException(nameof(ethernet));
            _boardName = boardName;
            _ram = new byte[ramBytes];
            _ramSelect = ramSelect;
            _promShift = promShift;
            _chip = new Dp8390(boardName + " DP8390");
            _chip.LocalRead = ReadLocal;
            _chip.LocalWrite = WriteLocal;
            _chip.InterruptChanged += OnChipInterruptChanged;
            _controller = new Dp8390EthernetController(controllerName, _chip);
            SetStationAddress(stationAddress);
        }

        // ── Properties ──

        /// <summary>
        /// Gets the card's DP8390.
        /// </summary>
        public Dp8390 Chip => _chip;

        /// <summary>
        /// Gets the card's controller on the Ethernet manager.
        /// </summary>
        public Dp8390EthernetController Controller => _controller;

        /// <summary>
        /// Gets whether the card is in a slot.
        /// </summary>
        public bool Fitted => _slot != null;

        /// <summary>
        /// Gets the station address in the PROM, as a new array of six bytes.
        /// </summary>
        public byte[] StationAddress
        {
            get
            {
                byte[] address = new byte[6];
                Array.Copy(_prom, address, 6);
                return address;
            }
        }

        // ── Public methods ──

        /// <summary>
        /// Puts a station address in the PROM, as fitting a different PROM would.
        /// </summary>
        /// <remarks>
        /// PROM bytes 6 to 13 are not described in AN-887 and are left 0 (NOT VERIFIED;
        /// Nuget/BUGS.md). Bytes 14 and 15 are 57h (AN-887 section 3.2 for the NE2000; for the
        /// NE1000 NOT VERIFIED, Nuget/BUGS.md).
        /// </remarks>
        /// <param name="stationAddress">
        /// The six bytes of the station address.
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when <paramref name="stationAddress"/> is not six bytes.
        /// </exception>
        public void SetStationAddress(byte[] stationAddress)
        {
            if (stationAddress == null || stationAddress.Length != 6)
            {
                throw new ArgumentException("A station address is six bytes.", nameof(stationAddress));
            }
            Array.Clear(_prom);
            Array.Copy(stationAddress, _prom, 6);
            _prom[14] = 0x57;
            _prom[15] = 0x57;
        }

        /// <summary>
        /// Reads the chip's local memory as the chip would, with no side effect: buffer RAM or
        /// PROM, with the board's aliases.
        /// </summary>
        /// <param name="address">
        /// The chip's 16-bit local address.
        /// </param>
        /// <returns>
        /// The byte there.
        /// </returns>
        public byte PeekLocal(ushort address) => ReadLocal(address);

        /// <summary>
        /// Gets the I/O base a jumper setting selects.
        /// </summary>
        /// <param name="settings">
        /// The card's jumper values.
        /// </param>
        /// <returns>
        /// The first of the 32 ports.
        /// </returns>
        public static uint BasePort(IsaJumperSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            return (uint)settings.GetNumber(IoJumper);
        }

        /// <summary>
        /// Gets the interrupt line a jumper setting selects, named by its pin on the slot (2 is the
        /// pin the AT routes to IRQ 9).
        /// </summary>
        /// <param name="settings">
        /// The card's jumper values.
        /// </param>
        /// <returns>
        /// The line, 2 to 5.
        /// </returns>
        public static int IrqLine(IsaJumperSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            return settings.GetNumber(IrqJumper);
        }

        /// <inheritdoc/>
        public IsaResources GetResources(IsaJumperSettings settings)
        {
            uint basePort = BasePort(settings);
            return new IsaResources().AddPorts(basePort, basePort + Ne2000CardPorts.PortCount - 1).AddIrq(IrqLine(settings));
        }

        /// <inheritdoc/>
        public IReadOnlyList<IsaSerialPort> GetSerialPorts(IsaJumperSettings settings)
        {
            return Array.Empty<IsaSerialPort>();
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Puts the ports on the bus, the chip in the scheduler at one call per byte time of
        /// 10 Mbit/s Ethernet (<see cref="Dp8390.ByteClockHz"/>), and the chip's controller on the
        /// Ethernet manager.
        /// </remarks>
        public void Install(IIsaSlot slot, IsaJumperSettings settings, IsaCardRoms roms)
        {
            if (slot == null) throw new ArgumentNullException(nameof(slot));
            uint basePort = BasePort(settings);
            _irq = IrqLine(settings);
            _ports = new Ne2000CardPorts(this, _chip, basePort, _boardName + " (DP8390) at " + basePort.ToString("X3") + "h");
            _slot = slot;
            slot.MapIo(_ports);
            slot.Clock(_chip, Dp8390.ByteClockHz, _boardName + " DP8390 wire");
            _ethernet.Register(_controller);
            UpdateInterrupt();
        }

        /// <inheritdoc/>
        public void Uninstall()
        {
            _ethernet.Unregister(_controller);
            _slot = null;
            _ports = null;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// RESET DRV pulses the chip's RESET pin (see the class remarks); the buffer RAM keeps
        /// what it holds.
        /// </remarks>
        public void Reset()
        {
            _ports?.Reset();
            _chip.SetResetPin(true);
            _chip.SetResetPin(false);
            UpdateInterrupt();
        }

        // ── Internal methods ──

        /// <summary>
        /// Drives the chip's RESET pin from the reset port.
        /// </summary>
        /// <param name="active">
        /// True to start the reset, false to end it.
        /// </param>
        internal void SetBoardReset(bool active)
        {
            if (active)
            {
                _ports?.Reset();
            }
            _chip.SetResetPin(active);
            UpdateInterrupt();
        }

        // ── Private methods ──

        // The chip's local bus read: the RAM where the select bit is set (repeating every RAM
        // size), else the PROM, repeating every 16 bytes.
        private byte ReadLocal(ushort address)
        {
            if ((address & _ramSelect) != 0)
            {
                return _ram[address & (_ram.Length - 1)];
            }
            return _prom[(address >> _promShift) & 0x0F];
        }

        // The chip's local bus write: the RAM takes it, the PROM does not.
        private void WriteLocal(ushort address, byte value)
        {
            if ((address & _ramSelect) != 0)
            {
                _ram[address & (_ram.Length - 1)] = value;
            }
        }

        // The card's interrupt line follows the chip's INT pin while the card is in a slot.
        private void UpdateInterrupt()
        {
            _slot?.SetIrq(_irq, _chip.InterruptAsserted);
        }

        private void OnChipInterruptChanged(bool asserted)
        {
            UpdateInterrupt();
        }
    }
}
