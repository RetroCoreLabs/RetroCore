//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

/*
 * 6510 / 8502 on-chip I/O port ($00 = data-direction, $01 = data).
 *
 * This is a clean-room reimplementation written from the published register
 * description; it does NOT reuse any third-party emulator source.
 *
 * Address 0x00 — Processor port data direction register.
 *     Bit #x: 0 = bit #x is input (read only); 1 = bit #x is output (read/write).
 *     Default: $2F (%00101111).
 *
 * Address 0x01 — Processor port.
 *     Bits #0-#2: bank control for $A000-$BFFF, $D000-$DFFF and $E000-$FFFF:
 *         LORAM  (bit 0): 0 = RAM, 1 = BASIC ROM at $A000-$BFFF.
 *         HIRAM  (bit 1): 0 = RAM, 1 = KERNAL ROM at $E000-$FFFF.
 *         CHAREN (bit 2): 0 = Character ROM, 1 = I/O at $D000-$DFFF.
 *     Bit #3: Datasette output signal level.
 *     Bit #4: Datasette button status (input): 0 = a button is pressed, 1 = none.
 *     Bit #5: Datasette motor control: 0 = on, 1 = off.
 *     Bits #6-#7: unused. When set to input they "float": a written 1 decays back
 *                 to 0 after roughly 350 ms (see the falloff note below).
 *     Default: $37 (%00110111).
 *
 * Ref:
 *     https://sta.c64.org/cbm64mem.html
 *     http://www.c64os.com/post/6510procport
 */
namespace RetroCore.Chips.MOS.MMU.MOS6510
{
    /// <summary>
    /// Emulates the 6510 / 8502 on-chip I/O port at <c>$00</c> (data direction) and
    /// <c>$01</c> (data). On the C64 the low three data bits drive the PLA bank
    /// control lines (LORAM / HIRAM / CHAREN); the upper bits handle the datasette.
    /// </summary>
    /// <remarks>
    /// We use <c>CpuMOS6502</c> for the CPU and model this port as a small
    /// bus device mapped over <c>$00-$01</c> rather than building a 6510 CPU core.
    /// The owning machine attaches it via <c>bus.AttachMemoryDevice(port, 0, 1)</c>
    /// and listens to <see cref="OnPortOutputChanged"/> to re-evaluate its memory
    /// banking overlays.
    ///
    /// Unused-bit falloff: when bit 6 or 7 is switched to input after a 1 was
    /// driven, the floating input reads 1 for a short time then decays to 0. The
    /// decay deadline is tracked in φ2 cycles advanced by <see cref="Tick"/>.
    /// </remarks>
    [Chip(0,
        Name = "MOS 6510 CPU I/O Port",
        Description = "6510/8502 on-chip I/O port ($00 DDR / $01 data) — C64 PLA bank control + datasette",
        Manufacturer = "MOS Technology",
        PartNumber = "MOS6510",
        Year = 1982)]
    public class Mos6510CpuPort : ChipBase, IMemoryDevice
    {
        // Register file.
        byte _ddr;            // $00 data-direction register (1 = output)
        byte _data;           // $01 data register (latched output bits)

        // Effective port output: output bits driven from the latch, input bits
        // pulled high. This is what the PLA sees for bank control.
        byte _portOutput;

        // External input pins.
        bool _cassetteButtonPressed;   // drives bit 4 low when true

        // Unused-bit (6/7) capacitor falloff state, advanced by Tick().
        ulong _cycle;
        bool _bit6Charged, _bit7Charged;       // currently reading 1
        ulong _bit6FallOffAt, _bit7FallOffAt;  // cycle at which the charge decays to 0

        // Power-on defaults (published values).
        const byte DefaultDdr = 0x2F;   // %00101111
        const byte DefaultData = 0x37;  // %00110111

        // $01 bits 6 and 7 fall-off time. The datasette-era 6510 floats these for
        // roughly 350 ms; at ~1 MHz that is ~350000 cycles. A generous value keeps
        // the documented "reads 1 then decays to 0" behaviour without being so
        // short that ordinary code observes the decay.
        const ulong UnusedBitFallOffCycles = 350000;

        /// <summary>
        /// Raised when the effective port output changes (a write to <c>$00</c> or
        /// <c>$01</c> that alters the driven bits). The machine re-evaluates its
        /// PLA bank control from <see cref="PortOutput"/>.
        /// </summary>
        public event CpuPortOutputChanged? OnPortOutputChanged;

        private uint _startAddress;
        private uint _endAddress;
        private ushort _memoryType;

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _endAddress;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>Effective $01 output value (driven bits from the latch, input bits high).</summary>
        public byte PortOutput => _portOutput;

        /// <summary>LORAM line (bit 0 of the effective port output).</summary>
        public bool Loram => (_portOutput & 0x01) != 0;

        /// <summary>HIRAM line (bit 1 of the effective port output).</summary>
        public bool Hiram => (_portOutput & 0x02) != 0;

        /// <summary>CHAREN line (bit 2 of the effective port output).</summary>
        public bool Charen => (_portOutput & 0x04) != 0;

        /// <summary>
        /// Construct the CPU I/O port. The chip does not own an address range; the
        /// host attaches it to the bus over <c>$00-$01</c> and calls
        /// <see cref="SetAddressRange(uint, uint)"/>.
        /// </summary>
        /// <param name="name">Diagnostic name shown in logs / UI.</param>
        public Mos6510CpuPort(string name = "MOS6510CpuPort")
        {
            Name = name;
            Reset();
        }

        /// <summary>
        /// Configure the address window owned by this chip on the system bus.
        /// </summary>
        /// <param name="startAddress">First address (inclusive, normally <c>$00</c>).</param>
        /// <param name="endAddress">Last address (inclusive, normally <c>$01</c>).</param>
        public void SetAddressRange(uint startAddress, uint endAddress)
        {
            _startAddress = startAddress;
            _endAddress = endAddress;
        }

        /// <summary>
        /// Drive the datasette button-status input (bit 4). When a button is
        /// pressed the bit reads 0; otherwise it reads 1.
        /// </summary>
        /// <param name="pressed">True if one or more datasette buttons are pressed.</param>
        public void SetCassetteButtonPressed(bool pressed)
        {
            _cassetteButtonPressed = pressed;
        }

        /// <inheritdoc/>
        public override void Tick()
        {
            _cycle++;
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address) => ReadInternal(address, peek: false);

        /// <summary>
        /// Debug-safe read used by the Cli chip browser; identical to
        /// <see cref="ReadByte(uint)"/> but never advances the falloff state.
        /// </summary>
        /// <param name="address">Full bus address.</param>
        /// <returns>Register value, side-effect free.</returns>
        public byte PeekByte(uint address) => ReadInternal(address, peek: true);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            uint reg = (address - _startAddress) & 0x01;
            if (reg == 0x00)
            {
                // Switching an unused bit from output to input restarts its falloff
                // with whatever value was being driven.
                ChargeUnusedBitsOnDirectionChange(value);
                if (_ddr != value)
                {
                    _ddr = value;
                    RecomputeOutput();
                }
            }
            else
            {
                // Writing an unused bit that is configured as output (re)charges it.
                ChargeUnusedBitsOnDataWrite(value);
                if (_data != value)
                {
                    _data = value;
                    RecomputeOutput();
                }
            }
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _ddr = DefaultDdr;
            _data = DefaultData;
            _cycle = 0;
            _bit6Charged = false;
            _bit7Charged = false;
            _bit6FallOffAt = 0;
            _bit7FallOffAt = 0;
            RecomputeOutput();
        }

        // ── internals ──

        private byte ReadInternal(uint address, bool peek)
        {
            uint reg = (address - _startAddress) & 0x01;
            if (reg == 0x00)
            {
                // Reading $00 returns the data-direction register verbatim.
                return _ddr;
            }

            // $01: output bits read back the latch; input bits read the pin level.
            // read = (data & ddr) | (pin & ~ddr)
            byte pin = ReadInputPins(peek);
            return (byte)((_data & _ddr) | (pin & ~_ddr));
        }

        /// <summary>
        /// Compute the input-pin levels for bits where the DDR selects input. Pulled
        /// high by default, with bit 4 reflecting the datasette button and bits 6/7
        /// reflecting the capacitor falloff state.
        /// </summary>
        private byte ReadInputPins(bool peek)
        {
            // Default: all input pins pulled high.
            byte pin = 0xFF;

            // Bit 4 — datasette button status (0 when a button is pressed).
            if (_cassetteButtonPressed)
            {
                pin &= 0xEF;
            }

            // Bits 6/7 — floating unused inputs decay to 0 after the falloff window.
            if (!peek)
            {
                if (_bit6Charged && _cycle >= _bit6FallOffAt) _bit6Charged = false;
                if (_bit7Charged && _cycle >= _bit7FallOffAt) _bit7Charged = false;
            }
            bool b6 = _bit6Charged && (peek ? _cycle < _bit6FallOffAt : true);
            bool b7 = _bit7Charged && (peek ? _cycle < _bit7FallOffAt : true);
            if (!b6) pin &= 0xBF;   // clear bit 6
            if (!b7) pin &= 0x7F;   // clear bit 7

            return pin;
        }

        private void ChargeUnusedBitsOnDirectionChange(byte newDdr)
        {
            // Bit 6: output -> input transition restarts the falloff with the driven value.
            if ((_ddr & 0x40) != 0 && ((_ddr ^ newDdr) & 0x40) != 0)
            {
                _bit6Charged = (_data & 0x40) != 0;
                _bit6FallOffAt = _cycle + UnusedBitFallOffCycles;
            }
            // Bit 7.
            if ((_ddr & 0x80) != 0 && ((_ddr ^ newDdr) & 0x80) != 0)
            {
                _bit7Charged = (_data & 0x80) != 0;
                _bit7FallOffAt = _cycle + UnusedBitFallOffCycles;
            }
        }

        private void ChargeUnusedBitsOnDataWrite(byte newData)
        {
            // Writing an unused bit configured as output (re)charges its capacitor.
            if ((_ddr & 0x40) != 0)
            {
                _bit6Charged = (newData & 0x40) != 0;
                _bit6FallOffAt = _cycle + UnusedBitFallOffCycles;
            }
            if ((_ddr & 0x80) != 0)
            {
                _bit7Charged = (newData & 0x80) != 0;
                _bit7FallOffAt = _cycle + UnusedBitFallOffCycles;
            }
        }

        /// <summary>
        /// Recompute the effective port output (driven bits from the latch, input
        /// bits pulled high) and notify listeners when the bank-control bits change.
        /// </summary>
        private void RecomputeOutput()
        {
            // Output bits come from the latch; input bits are pulled high (the PLA
            // sees an un-driven control line as 1 → ROM/I-O visible).
            byte newOutput = (byte)((_data & _ddr) | (~_ddr & 0xFF));
            if (newOutput != _portOutput)
            {
                _portOutput = newOutput;
                OnPortOutputChanged?.Invoke(_portOutput);
            }
        }
    }
}
