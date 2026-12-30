//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.GeneralInstruments.YM2149
{
    /// <summary>Raised when YM2149 Port A (R14) is written. Used by Atari ST for floppy drive / side select / parallel control.</summary>
    /// <param name="value">Byte the guest wrote to Port A.</param>
    public delegate void YM2149PortAWritten(byte value);

    /// <summary>Raised when YM2149 Port B (R15) is written. On Atari ST this is the parallel printer data port.</summary>
    /// <param name="value">Byte the guest wrote to Port B.</param>
    public delegate void YM2149PortBWritten(byte value);

    /// <summary>
    /// Raised when the mixer register (R7) is written. Its bits 6 and 7 set ports A and B as
    /// inputs (0) or outputs (1), so a pin can change level without a write to the port itself.
    /// </summary>
    /// <param name="value">Byte the guest wrote to R7.</param>
    public delegate void YM2149MixerWritten(byte value);

    /// <summary>
    /// YM2149 / AY-3-8910 Programmable Sound Generator (PSG) emulation.
    /// </summary>
    /// <remarks>
    /// The Yamaha YM2149 is the GI AY-3-8910 with minor electrical differences;
    /// from a programmer's view the register map is identical. This class wraps
    /// the chip in a memory-mapped pair (address-latch + data) at the wiring
    /// convention used by the Atari ST: $FF8800 is the address latch, $FF8802
    /// is the data write / register read.
    ///
    /// Register map:
    /// - R0/R1   Channel A tone period (12-bit)
    /// - R2/R3   Channel B tone period (12-bit)
    /// - R4/R5   Channel C tone period (12-bit)
    /// - R6      Noise period (5-bit)
    /// - R7      Mixer / I/O direction
    /// - R8/R9/R10  Channel A/B/C amplitude (4-bit + envelope flag)
    /// - R11/R12 Envelope period (16-bit)
    /// - R13     Envelope shape
    /// - R14     I/O Port A
    /// - R15     I/O Port B
    ///
    /// On the Atari ST, Port A (R14) is critical:
    /// - Bit 0: Drive A select (active low)
    /// - Bit 1: Drive B select (active low)
    /// - Bit 2: Floppy side select (0 = side 1, 1 = side 0)
    /// - Bit 3: RS-232 RTS
    /// - Bit 4: RS-232 DTR
    /// - Bit 5: Centronics strobe
    /// - Bit 6: General-purpose output (active low)
    /// - Bit 7: Reserved
    ///
    /// Sound generation is deferred. This implementation provides register
    /// storage and the I/O port functionality every host machine actually
    /// drives at boot.
    /// </remarks>
    // NOTE on chip browser metadata (retrocore-chip-cli-decoration):
    //   The YM2149 is AY-3-8910-compatible and uses the same INDIRECT access
    //   (address latch + data port → 16 logical registers). The flat
    //   [ChipRegisterMap] cannot reach them, so it uses [ChipIndirectRegisterMap]
    //   + IIndirectRegisterFile; the Cli `chip.ireg` command reads any logical
    //   register by name via GetRegister (side-effect free). The register names
    //   reuse the AY-3-8910 layout (AY38910Register), which is identical.
    [Chip(2_000_000,
        Name = "YM2149",
        Manufacturer = "Yamaha",
        Description = "Programmable Sound Generator (PSG) — 3 tone + noise + envelope + 2 I/O ports",
        PartNumber = "YM2149",
        Year = 1983,
        Channels = 3,
        HasNoiseGenerator = true,
        HasEnvelopeGenerator = true)]
    [ChipIndirectRegisterMap(typeof(AY38910Register))]
    public partial class YM2149 : ChipBase, IMemoryDevice, IIndirectRegisterFile, ISoundChip
    {
        private readonly byte[] _registers = new byte[16];
        private byte _addressLatch;

        private readonly uint _startAddress;
        private readonly uint _endAddress;
        private ushort _memoryType;

        /// <summary>Raised when Port A (R14) is written.</summary>
        public event YM2149PortAWritten? OnPortAWrite;

        /// <summary>Raised when Port B (R15) is written.</summary>
        public event YM2149PortBWritten? OnPortBWrite;

        /// <summary>Raised when the mixer / I/O direction register (R7) is written.</summary>
        public event YM2149MixerWritten? OnMixerWrite;

        /// <summary>
        /// Construct a YM2149 mapped at <paramref name="start_address"/> with the
        /// Atari ST address-latch + data layout (latch at offset 0, data at offset 2).
        /// </summary>
        /// <param name="start_address">First byte of the chip window (e.g., <c>0xFF8800</c> on Atari ST).</param>
        /// <param name="length">Length of the chip window — typically 4 (latch + 1 unused + data + 1 unused).</param>
        /// <param name="name">Diagnostic name shown in logs / UI.</param>
        public YM2149(uint start_address, uint length, string name = "YM2149")
        {
            Name = name;
            _startAddress = start_address;
            _endAddress = start_address + length - 1;
        }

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

        /// <inheritdoc/>
        public override void Reset()
        {
            _wake?.Invoke();
            Array.Clear(_registers, 0, _registers.Length);
            _addressLatch = 0;
            // Default Port A: all drives deselected (active low = all high).
            _registers[14] = 0xFF;
            ResetSound();
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            // Reads from any mapped address return the currently selected register.
            // (Atari ST hardware treats $FF8800 as the read port; the chip itself
            // ignores the offset on read.)
            if (_addressLatch < 16)
                return _registers[_addressLatch];
            return 0xFF;
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            // The Atari ST glue decodes ONLY address line A1 for the PSG: A1=0 selects
            // the register-address latch ($FF8800), A1=1 writes the data port ($FF8802).
            // Every other address bit is ignored, so the two ports mirror every 4 bytes
            // throughout the whole $FF8800-$FF88FF sound window ($FF8804/$FF8806/... are
            // valid aliases of $FF8800/$FF8802). Some games (e.g. Monkey Island's sound
            // driver) poke the PSG through those mirror addresses, so we must honour the
            // A1-only decode rather than matching the base offsets exactly — otherwise a
            // mirror write falls through to an unmapped address and bus-errors.
            if ((address & 0x2) == 0)
            {
                // Address latch — select register.
                _addressLatch = (byte)(value & 0x0F);
            }
            else
            {
                // Data write to selected register.
                WriteRegister(_addressLatch, value);
            }
        }

        /// <summary>
        /// Direct register write (used internally and for address-port writes on some access patterns).
        /// </summary>
        private void WriteRegister(byte reg, byte value)
        {
            if (reg >= 16) return;

            _wake?.Invoke();
            _registers[reg] = value;

            if (reg == 13)
            {
                // Writing the envelope-shape register (re)starts the envelope
                // generator from the beginning of its cycle — even if the value is
                // unchanged (real hardware restarts on every write to R13).
                OnEnvelopeShapeWritten(value);
            }
            else if (reg == 7)
            {
                OnMixerWrite?.Invoke(value);
            }
            else if (reg == 14)
            {
                OnPortAWrite?.Invoke(value);
            }
            else if (reg == 15)
            {
                OnPortBWrite?.Invoke(value);
            }
        }

        /// <summary>Current value of Port A (R14) — used for floppy drive / side / RS-232 control on Atari ST.</summary>
        public byte PortA => _registers[14];

        /// <summary>Current value of Port B (R15) — Centronics parallel data on Atari ST.</summary>
        public byte PortB => _registers[15];

        /// <summary>Read a register by index — useful for debugging and tests.</summary>
        /// <param name="index">Register index 0..15.</param>
        /// <returns>The register value, or 0 when <paramref name="index"/> is out of range.</returns>
        public byte GetRegister(int index)
        {
            if (index >= 0 && index < 16)
                return _registers[index];
            return 0;
        }

        /// <summary>
        /// Read one of the 16 logical registers side-effect free (Cli
        /// <c>chip.ireg</c> / <see cref="IIndirectRegisterFile"/>). Single
        /// channel, so <paramref name="channel"/> must be 0.
        /// </summary>
        /// <param name="channel">Must be 0 (single-bank chip).</param>
        /// <param name="registerIndex">Logical register 0..15.</param>
        /// <returns>Register value, or 0 for out-of-range indices.</returns>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            if (channel != 0) return 0;
            return GetRegister(registerIndex);
        }
    }
}
