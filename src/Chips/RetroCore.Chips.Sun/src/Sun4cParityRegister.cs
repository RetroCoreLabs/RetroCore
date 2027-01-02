//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// Register map of the Sun-4c memory error register for the Cli chip browser.
    /// </summary>
    /// <remarks>
    /// Only byte <c>+3</c> holds anything in the first fullword. Bytes <c>+0</c> to <c>+2</c>
    /// (bits 31:8) read 0 and ignore stores, so they have no row. Byte <c>+7</c> is the second
    /// fullword (MER), present on the SPARCstation 2 and IPX only.
    /// </remarks>
    public enum Sun4cParityRegisterMap
    {
        /// <summary>
        /// Offset 3 -- the low byte of the fullword, the only byte that holds bits.
        /// </summary>
        [System.ComponentModel.Description("Parity control byte (bits 7:0). A read clears E, M and A-D")]
        [ChipRegisterBits(typeof(Sun4cParityBits), Access = RegisterAccess.ReadHasSideEffects)]
        Parity = 3,

        /// <summary>
        /// Offset 7 -- the low byte of the second fullword (MER), SPARCstation 2 and IPX only.
        /// Tools list <see cref="Sun4cMemoryErrorRegister.MemoryError"/>, on those two models only.
        /// </summary>
        [System.ComponentModel.Description("Memory error register MER (bits 1:0), SS2 and IPX only")]
        [ChipRegisterBits(typeof(Sun4cMemoryErrorBits))]
        [System.ComponentModel.Browsable(false)]
        MemoryError = 7,
    }

    /// <summary>
    /// The second register, which the SPARCstation 2 and the IPX have.
    /// </summary>
    public enum Sun4cMemoryErrorRegister
    {
        /// <summary>
        /// Offset 7 -- the low byte of the second fullword (MER).
        /// </summary>
        [System.ComponentModel.Description("Memory error register MER (bits 1:0)")]
        [ChipRegisterBits(typeof(Sun4cMemoryErrorBits), Access = RegisterAccess.ReadWrite)]
        MemoryError = 7,
    }

    /// <summary>
    /// Bits of the Sun-4c memory error register, as named by the
    /// <see cref="Sun4cParityRegister"/> <c>PAR_*</c> constants.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The four lane bits A-D are one constant (<see cref="Sun4cParityRegister.PAR_LANES"/>)
    /// in the code; the class remarks name each one, so each gets its own row here.
    /// </para>
    /// <para>
    /// Which lane is which: bit 0 is the byte at offset 0 of the word (data bits 31:24, big
    /// endian), bit 3 the byte at offset 3 (bits 7:0). Measured from the SS2 OpenBoot 2.9
    /// parity test (PROM 0xFFE88E18 on): a byte stored with inverse parity at offset 0, 1, 2
    /// and 3 must give 0x91, 0x92, 0x94 and 0x98. SunOS 4.1.4 sun4c memerr.h agrees
    /// (PER_ERR24 0x01 "parity error 24..31", PER_ERR00 0x08 "0..7"). The SPARCstation 1
    /// Programmer's Model text says the opposite (A, bit 3, "data bits 31:24"); the PROM that
    /// ran on the hardware and the operating system are taken over it. The names A-D below are
    /// the bit POSITIONS from the Programmer's Model diagram (E M T N A B C D, bit 7 to 0).
    /// </para>
    /// </remarks>
    [Flags]
    public enum Sun4cParityBits : byte
    {
        /// <summary>
        /// Bit 0 D -- parity error on the byte at offset 0 (data bits 31:24).
        /// </summary>
        [System.ComponentModel.Description("D: parity error on byte 0, data bits 31:24 (cleared by a read)")]
        LaneD = 1 << 0,

        /// <summary>
        /// Bit 1 C -- parity error on the byte at offset 1 (data bits 23:16).
        /// </summary>
        [System.ComponentModel.Description("C: parity error on byte 1, data bits 23:16 (cleared by a read)")]
        LaneC = 1 << 1,

        /// <summary>
        /// Bit 2 B -- parity error on the byte at offset 2 (data bits 15:8).
        /// </summary>
        [System.ComponentModel.Description("B: parity error on byte 2, data bits 15:8 (cleared by a read)")]
        LaneB = 1 << 2,

        /// <summary>
        /// Bit 3 A -- parity error on the byte at offset 3 (data bits 7:0).
        /// </summary>
        [System.ComponentModel.Description("A: parity error on byte 3, data bits 7:0 (cleared by a read)")]
        LaneA = 1 << 3,

        /// <summary>
        /// Bit 4 N -- parity checking enabled.
        /// </summary>
        [System.ComponentModel.Description("N: parity checking enabled")]
        CheckEnable = 1 << 4,

        /// <summary>
        /// Bit 5 T -- parity test, generate inverse parity.
        /// </summary>
        [System.ComponentModel.Description("T: parity test, stores to main RAM write inverse parity")]
        ParityTest = 1 << 5,

        /// <summary>
        /// Bit 6 M -- multiple errors.
        /// </summary>
        [System.ComponentModel.Description("M: multiple errors, a parity error while E was set (cleared by a read)")]
        MultipleErrors = 1 << 6,

        /// <summary>
        /// Bit 7 E -- parity error.
        /// </summary>
        [System.ComponentModel.Description("E: parity error (cleared by a read)")]
        ParityError = 1 << 7,
    }

    /// <summary>
    /// Bits of the SPARCstation 2 / IPX memory error register (MER), the fullword at
    /// <c>0xF4000004</c>.
    /// </summary>
    /// <remarks>
    /// No document found describes this register. Everything here is measured from the SS2
    /// OpenBoot 2.9 PROM, which names it "MER" in its failure message.
    /// </remarks>
    [Flags]
    public enum Sun4cMemoryErrorBits : byte
    {
        /// <summary>
        /// Bit 0 -- set by the PROM's "33-bit SIMM Parity Test": one parity bit per word.
        /// </summary>
        [System.ComponentModel.Description("Bit 0: 33-bit SIMM mode, one parity bit per word (from the SS2 PROM)")]
        Simm33 = 1 << 0,

        /// <summary>
        /// Bit 1 -- read/write; what it does is not known.
        /// </summary>
        [System.ComponentModel.Description("Bit 1: read/write, function not known")]
        Bit1 = 1 << 1,
    }

    /// <summary>
    /// Sun-4c memory error (parity control) register: a fullword read/write register at
    /// type 1 physical address <c>0xF4000000</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// From the SPARCstation-1 Programmer's Model 4.2.1.5 (S4 Chip Set 960-1043-03, PDF
    /// p20; spec §9). Bits 31:8 are 0. The low byte:
    ///  - bit 7 E: parity error, set on any parity error.
    ///  - bit 6 M: multiple errors, set when a parity error occurs and E = 1.
    ///  - bit 5 T: parity test; when set, inverse parity is generated.
    ///  - bit 4 N: parity check; enables parity checking.
    ///  - bits 3:0: parity error per byte lane; bit 0 is the byte at offset 0, bit 3 the
    ///    byte at offset 3 (see <see cref="Sun4cParityBits"/> for why this is not the order
    ///    the Programmer's Model text gives).
    /// </para>
    /// <para>
    /// "The bits that indicate errors (E, M, and A-D) are cleared when the register is
    /// read. All bits are cleared on reset." The register is described as read/write, so
    /// a store keeps all eight bits.
    /// </para>
    /// <para>
    /// Parity itself lives in main RAM, not here. A machine that models it subscribes to
    /// <see cref="OnParityControlChanged"/> and reports each error it finds through
    /// <see cref="RecordParityError"/>. Without a subscriber a store that sets T throws: the
    /// test it starts cannot run, and carrying on as if it had would hide that.
    /// </para>
    /// <para>
    /// As a bus device the register answers at <c>0xF4000000</c>-<c>0xF4000003</c>, big
    /// endian: the low byte is at <c>+3</c>, bytes <c>+0</c>..<c>+2</c> read 0 and ignore
    /// stores. Only reading byte <c>+3</c> clears the error bits.
    /// </para>
    /// <para><b>The second fullword (MER), SPARCstation 2 and IPX</b></para>
    /// The SS2 OpenBoot 2.9 "Parity/Memory Control Registers Bit Test" (PROM 0xFFE88CA4) reads
    /// <c>+0</c> and <c>+4</c>, then writes 0x02, 0, 0x01 and 0 to <c>+4</c> and wants each
    /// value back; the IPX PROM carries the same test. The SPARCstation 1 has "a single Parity
    /// Control Register" (Programmer's Model 4.2.1.5), so only a register built with
    /// <c>hasMemoryErrorRegister</c> answers there. Only bits 1:0 are known to exist; a store
    /// of any other bit throws. The reset value is not documented; 0 is used (INFERRED, the
    /// PROM saves and restores whatever it finds).
    /// </remarks>
    [Chip(0,
        Name = "Sun-4c Memory Error Register",
        Description = "Parity control register (E M T N A B C D) at OBIO 0xF4000000",
        Manufacturer = "Sun Microsystems",
        PartNumber = "PARITY",
        Year = 1989)]
    [ChipRegisterMap(typeof(Sun4cParityRegisterMap), RegionName = ParityRegion)]
    [ChipRegisterMap(typeof(Sun4cMemoryErrorRegister), RegionName = MemoryErrorRegion)]
    public sealed class Sun4cParityRegister : ChipBase, IMemoryDevice, IRegisterRegionFilter
    {
        private const string ParityRegion = "Parity";
        private const string MemoryErrorRegion = "Memory error";

        /// <summary>
        /// Type 1 physical address of the register (CS p20).
        /// </summary>
        public const uint DefaultBase = 0xF400_0000;

        /// <summary>
        /// Bit 7 E: parity error.
        /// </summary>
        public const byte PAR_ERROR = 0x80;

        /// <summary>
        /// Bit 6 M: multiple errors.
        /// </summary>
        public const byte PAR_MULTIPLE = 0x40;

        /// <summary>
        /// Bit 5 T: generate inverse parity (test).
        /// </summary>
        public const byte PAR_TEST = 0x20;

        /// <summary>
        /// Bit 4 N: parity checking enabled.
        /// </summary>
        public const byte PAR_CHECK = 0x10;

        /// <summary>
        /// Bits 3:0 A-D: which byte lane had the error.
        /// </summary>
        public const byte PAR_LANES = 0x0F;

        /// <summary>
        /// MER bit 0: 33-bit SIMM mode, one parity bit per word.
        /// </summary>
        public const byte MER_SIMM33 = 0x01;

        /// <summary>
        /// MER bit 1: read/write, function not known.
        /// </summary>
        public const byte MER_BIT1 = 0x02;

        /// <summary>
        /// The MER bits known to exist.
        /// </summary>
        private const byte MerKnownBits = MER_SIMM33 | MER_BIT1;

        /// <summary>
        /// The bits a read clears: E, M and A-D.
        /// </summary>
        private const byte ClearOnRead = PAR_ERROR | PAR_MULTIPLE | PAR_LANES;

        private readonly uint _startAddress;
        private readonly bool _hasMer;
        private byte _reg;
        private byte _mer;
        private ushort _memoryType;

        /// <summary>
        /// Called after a store to the parity byte or to MER, with both new values.
        /// </summary>
        /// <param name="parity">
        /// The parity control byte now held.
        /// </param>
        /// <param name="memoryError">
        /// The MER byte now held; 0 where MER does not exist.
        /// </param>
        public delegate void ParityControlChanged(byte parity, byte memoryError);

        /// <summary>
        /// Raised after every store to the parity byte or to MER; the main RAM parity model listens.
        /// </summary>
        public event ParityControlChanged? OnParityControlChanged;

        /// <summary>
        /// Build the register at its type 1 address.
        /// </summary>
        /// <param name="baseAddress">
        /// Address of the fullword; <c>0xF4000000</c> on every Sun-4c.
        /// </param>
        /// <param name="hasMemoryErrorRegister">
        /// <c>true</c> for the SPARCstation 2 and IPX, which also have MER at <c>+4</c>.
        /// </param>
        public Sun4cParityRegister(uint baseAddress = DefaultBase, bool hasMemoryErrorRegister = false)
        {
            Name = "Sun-4c parity register";
            _startAddress = baseAddress;
            _hasMer = hasMemoryErrorRegister;
            Reset();
        }

        /// <summary>
        /// The low byte, without the clear-on-read side effect.
        /// </summary>
        public byte Register => _reg;

        /// <summary>
        /// The MER byte; 0 where MER does not exist.
        /// </summary>
        public byte MemoryErrorRegister => _mer;

        /// <summary>
        /// <c>true</c> when MER exists at <c>+4</c>.
        /// </summary>
        public bool HasMemoryErrorRegister => _hasMer;

        /// <inheritdoc/>
        public bool HasRegisterRegion(string? regionName) => regionName != MemoryErrorRegion || _hasMer;

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _startAddress + Size - 1;

        /// <inheritdoc/>
        public uint Size => _hasMer ? 8u : 4u;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// "All bits are cleared on reset."
        /// </summary>
        public override void Reset()
        {
            _reg = 0;
            _mer = 0;
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address - _startAddress <= Size - 1;

        /// <summary>
        /// Record a parity error found by main RAM: E, plus M when E was already set, plus the lanes.
        /// </summary>
        /// <param name="lanes">
        /// The lane bits (3:0) of the bytes in error; 0x0F for a 33-bit SIMM word error.
        /// </param>
        public void RecordParityError(byte lanes)
        {
            byte bits = (byte)(PAR_ERROR | (lanes & PAR_LANES));
            if ((_reg & PAR_ERROR) != 0) bits |= PAR_MULTIPLE;
            _reg |= bits;
        }

        /// <summary>
        /// A CPU read: the low byte at <c>+3</c>, which clears E, M and A-D.
        /// </summary>
        /// <param name="address">
        /// Byte address inside the fullword.
        /// </param>
        /// <returns>
        /// The register byte at that address.
        /// </returns>
        public byte ReadByte(uint address) => ReadImpl(address, peek: false);

        /// <summary>
        /// A debugger read: the same byte, nothing cleared.
        /// </summary>
        /// <param name="address">
        /// Byte address inside the fullword.
        /// </param>
        /// <returns>
        /// The register byte at that address.
        /// </returns>
        public override byte PeekByte(uint address) => ReadImpl(address, peek: true);

        /// <summary>
        /// One read path for <see cref="ReadByte"/> and <see cref="PeekByte"/>: the byte is
        /// the same either way, only the clear of E, M and A-D is skipped on a peek.
        /// </summary>
        /// <param name="address">
        /// Byte address inside the fullword.
        /// </param>
        /// <param name="peek">
        /// <c>true</c> for a debugger read that must change nothing.
        /// </param>
        /// <returns>
        /// The register byte at that address.
        /// </returns>
        private byte ReadImpl(uint address, bool peek)
        {
            uint offset = address - _startAddress;
            if (offset == 7u) return _mer;
            if (offset != 3u) return 0;
            byte value = _reg;
            if (!peek)
            {
                _reg = (byte)(_reg & ~ClearOnRead);
            }
            return value;
        }

        /// <summary>
        /// A store to the low byte keeps all eight bits; the other bytes hold nothing.
        /// </summary>
        /// <param name="address">
        /// Byte address inside the fullword.
        /// </param>
        /// <param name="value">
        /// The byte stored.
        /// </param>
        /// <exception cref="NotSupportedException">
        /// The store sets T and no main RAM parity model listens, or it sets a MER bit that is
        /// not known to exist.
        /// </exception>
        public void WriteByte(uint address, byte value)
        {
            uint offset = address - _startAddress;
            if (offset == 3u)
            {
                if ((value & PAR_TEST) != 0 && OnParityControlChanged == null)
                {
                    throw new NotSupportedException(
                        "Sun-4c parity register: T (generate inverse parity) was set, but no main RAM parity "
                        + "model is attached, so a parity test cannot run.");
                }
                _reg = value;
                OnParityControlChanged?.Invoke(_reg, _mer);
                return;
            }
            if (offset < 3u) return;

            // MER, offsets 4 to 7 (only mapped when it exists).
            if (offset == 7u)
            {
                if ((value & ~MerKnownBits) != 0)
                {
                    throw new NotSupportedException(
                        $"Sun-4c MER: store of 0x{value:X2} sets a bit outside 1:0, and no document says what it does.");
                }
                _mer = value;
                OnParityControlChanged?.Invoke(_reg, _mer);
                return;
            }
            if (value != 0)
            {
                throw new NotSupportedException(
                    $"Sun-4c MER: store of 0x{value:X2} to byte +{offset}; only bits 1:0 (byte +7) are known to exist.");
            }
        }
    }
}
