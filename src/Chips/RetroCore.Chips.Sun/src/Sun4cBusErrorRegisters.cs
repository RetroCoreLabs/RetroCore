//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// Bits of the Sun-4c synchronous error register (SER), control space
    /// 0x60000000. Programmer's Model, S4 Chip Set 960-1043-03 PDF p12-13.
    /// </summary>
    [Flags]
    public enum Sun4cSyncErrorBits : uint
    {
        /// <summary>
        /// No error recorded.
        /// </summary>
        None = 0,
        /// <summary>
        /// Bit 0 SE_WATCHDOG — the last reset was a watchdog reset.
        /// </summary>
        Watchdog = 1u << 0,
        /// <summary>
        /// Bit 1 SE_SIZERR — an access of the wrong size (for example a non-word cache tag write).
        /// </summary>
        SizeError = 1u << 1,
        /// <summary>
        /// Bit 3 SE_MEMERR — a memory (parity) error.
        /// </summary>
        MemoryError = 1u << 3,
        /// <summary>
        /// Bit 4 SE_SBERR — an SBus error acknowledge.
        /// </summary>
        SbusError = 1u << 4,
        /// <summary>
        /// Bit 5 SE_TIMEOUT — nobody answered the cycle.
        /// </summary>
        Timeout = 1u << 5,
        /// <summary>
        /// Bit 6 SE_PROTERR — the page map refused the access.
        /// </summary>
        ProtectionError = 1u << 6,
        /// <summary>
        /// Bit 7 SE_INVALID — invalid page map entry, or a VA in the hole.
        /// </summary>
        Invalid = 1u << 7,
        /// <summary>
        /// Bit 15 SE_WRITE — the failing access was a write.
        /// </summary>
        Write = 1u << 15,
    }

    /// <summary>
    /// Bits of the Sun-4c asynchronous error register (ASER), control space
    /// 0x60000008. Programmer's Model, PDF p15.
    /// </summary>
    [Flags]
    public enum Sun4cAsyncErrorBits : uint
    {
        /// <summary>
        /// No error recorded.
        /// </summary>
        None = 0,
        /// <summary>
        /// Bit 4 ASE_DVMAERR — the error came from a DVMA cycle.
        /// </summary>
        DvmaError = 1u << 4,
        /// <summary>
        /// Bit 5 ASE_TIMEOUT — a buffered write timed out.
        /// </summary>
        Timeout = 1u << 5,
        /// <summary>
        /// Bit 7 ASE_WBACKERR — a write-back error.
        /// </summary>
        WriteBackError = 1u << 7,
    }

    /// <summary>
    /// The four Sun-4c bus error registers in control space at 0x6000000x: SER,
    /// SEVAR, ASER and ASEVAR (spec §2, Programmer's Model PDF p12-16).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Rules, from the Programmer's Model:
    ///  - SER records every error. "Reading any portion of the register also clears
    ///    that portion." The same holds for ASER. A byte, halfword or word read
    ///    clears just the bytes it read.
    ///  - SEVAR holds the VA of the last synchronous error; it is "not latched", so
    ///    each new error overwrites it. (The S4-Cache chip page says it latches the
    ///    first error — spec conflict B, open.)
    ///  - ASER latches the FIRST asynchronous error; ASEVAR stays held until ASEVAR
    ///    itself is read.
    ///  - All four can be written for diagnostics.
    /// </para>
    /// <para>
    /// SE_WRITE describes the latest error: a new error sets or clears it to
    /// match, the other bits accumulate. The documents do not spell this out for
    /// a second error before a read; this rule fills that gap and is not from a Sun
    /// document.
    /// </para>
    /// </remarks>
    public sealed class Sun4cBusErrorRegisters
    {
        private uint _ser;
        private uint _sevar;
        private uint _aser;
        private uint _asevar;
        private bool _asyncHeld;

        // Asynchronous error data registers 1 and 2 (0x60000010, 0x60000014), on the
        // SPARCstation 2 and IPX only (see AsyncDataRegistersPresent).
        private uint _aedr1;
        private uint _aedr2;
        private bool _aedr1Held;
        private bool _aedr2Held;

        /// <summary>
        /// ASER bits 9:8, ASE_SIZ: the IU transaction size of the failing buffered write, on
        /// boards with <see cref="AsyncDataRegistersPresent"/>.
        /// </summary>
        public const int AsyncSizeShift = 8;

        /// <summary>
        /// True on boards whose cache chip has the two asynchronous error data registers at
        /// 0x60000010 and 0x60000014.
        /// </summary>
        /// <remarks>
        /// The S4 Chip Set (S4-Cache page 25) lists four registers, 0x60000000 to 0x6000000C; the
        /// SPARCstation 1 has no more. The SPARCstation 2 and IPX OpenBoot 2.9 PROMs run an
        /// "Asynchronous Error Data Reg1 Test" and "...Reg2 Test" (SS2 PROM 0xFFE82BE8 and
        /// 0xFFE82C78, read 2026-10-29): each walks a single 1 through all 32 bits with a word
        /// store and a word load in ASI 2, wants the same word back ("FAILURE: AEDReg1 (%1) Bit
        /// Failure, Exp = %2, Obs = %3"), and writes 0 at the end. The SS1 OpenBoot 2.9, SS1+ and
        /// IPC PROMs have no such test.
        /// <para><b>What they hold</b></para>
        /// Sun's sun4c buserr.h (SunOS 4.1.4, on the SunOS disk image, read 2026-10-29), "[ the
        /// following registers are not implemented on all Sun-4Cs ]":
        ///  - "The Asynchronous Data #1 Register captures the first (or only) data word
        ///    associated with the first asynchronous write buffer error to have occurred since it
        ///    was last cleared. It is cleared automatically each time it is read."
        ///  - "The Asynchronous Data #2 Register captures the second data word ... It is only
        ///    valid when ASE_DBLE is set" (a store double).
        ///  - "#define ASE_SIZ 0x0300 /* IU transaction size */", shift 8: the ASER also records
        ///    the size of the failing write, in the IU's SIZE[1:0] code (Cypress CY7C601 Table
        ///    5-2: byte 0, halfword 1, word 2, store double 3).
        /// The value of ASE_DBLE is not in that header; this model takes size code 3 as the case
        /// in which Data #2 is written, which is an inference.
        /// </remarks>
        public bool AsyncDataRegistersPresent { get; set; }

        /// <summary>
        /// Synchronous error register value, without the clear-on-read side effect.
        /// </summary>
        public uint SyncError => _ser;

        /// <summary>
        /// Synchronous error virtual address, without side effects.
        /// </summary>
        public uint SyncErrorVa => _sevar;

        /// <summary>
        /// Asynchronous error register value, without the clear-on-read side effect.
        /// </summary>
        public uint AsyncError => _aser;

        /// <summary>
        /// Asynchronous error virtual address, without side effects.
        /// </summary>
        public uint AsyncErrorVa => _asevar;

        /// <summary>
        /// The first word of the failed write, read without clearing it.
        /// </summary>
        /// <exception cref="NotSupportedException">
        /// Thrown when <see cref="AsyncDataRegistersPresent"/> is false.
        /// </exception>
        public uint AsyncData1 => AsyncDataRegistersPresent ? _aedr1 : throw NoDataRegisters();

        /// <summary>
        /// The second word of the failed write, read without clearing it.
        /// </summary>
        /// <exception cref="NotSupportedException">
        /// Thrown when <see cref="AsyncDataRegistersPresent"/> is false.
        /// </exception>
        public uint AsyncData2 => AsyncDataRegistersPresent ? _aedr2 : throw NoDataRegisters();

        /// <summary>
        /// Clear every register (power-on). Not stated in the documents; see the spec's open points.
        /// </summary>
        public void Reset()
        {
            _ser = 0;
            _sevar = 0;
            _aser = 0;
            _asevar = 0;
            _asyncHeld = false;
            _aedr1 = 0;
            _aedr2 = 0;
            _aedr1Held = false;
            _aedr2Held = false;
        }

        /// <summary>
        /// Record a synchronous error: the error bits and the VA of the access.
        /// </summary>
        /// <param name="bits">
        /// SE_INVALID, SE_PROTERR, SE_TIMEOUT, ... (without SE_WRITE).
        /// </param>
        /// <param name="virtualAddress">
        /// VA of the failing access.
        /// </param>
        /// <param name="isWrite">
        /// The failing access was a write.
        /// </param>
        public void LatchSync(Sun4cSyncErrorBits bits, uint virtualAddress, bool isWrite)
        {
            uint ser = (_ser & ~(uint)Sun4cSyncErrorBits.Write) | (uint)bits;
            if (isWrite) ser |= (uint)Sun4cSyncErrorBits.Write;
            _ser = ser;
            _sevar = virtualAddress;
        }

        /// <summary>
        /// OR error bits into SER without touching SEVAR (an asynchronous error is also recorded in SER).
        /// </summary>
        /// <param name="bits">
        /// Bits to set.
        /// </param>
        public void MarkSync(Sun4cSyncErrorBits bits)
        {
            _ser |= (uint)bits;
        }

        /// <summary>
        /// Record an asynchronous error. Only the first is kept until ASER and ASEVAR are read.
        /// </summary>
        /// <param name="bits">
        /// ASE_TIMEOUT, ASE_DVMAERR, ASE_WBACKERR.
        /// </param>
        /// <param name="virtualAddress">
        /// VA of the failing cycle.
        /// </param>
        public void LatchAsync(Sun4cAsyncErrorBits bits, uint virtualAddress)
        {
            if (_asyncHeld) return;
            _aser = (uint)bits;
            _asevar = virtualAddress;
            _asyncHeld = true;
        }

        /// <summary>
        /// Record a buffered write that failed after the CPU went on: the error bits, the VA,
        /// and on boards with <see cref="AsyncDataRegistersPresent"/> the write's size and data.
        /// </summary>
        /// <param name="bits">
        /// ASE_TIMEOUT, ASE_WBACKERR.
        /// </param>
        /// <param name="virtualAddress">
        /// VA of the failing write.
        /// </param>
        /// <param name="sizeCode">
        /// The IU's SIZE[1:0]: 0 byte, 1 halfword, 2 word, 3 store double.
        /// </param>
        /// <param name="data1">
        /// The (first) data word written.
        /// </param>
        /// <param name="data2">
        /// The second data word of a store double; ignored otherwise.
        /// </param>
        public void LatchAsyncWrite(Sun4cAsyncErrorBits bits, uint virtualAddress, int sizeCode, uint data1, uint data2)
        {
            if (!AsyncDataRegistersPresent)
            {
                // The S4 ASER has no size field: bits 31:8 are undefined (S4-Cache page 26).
                LatchAsync(bits, virtualAddress);
                return;
            }
            if (_asyncHeld) return;
            LatchAsync(bits | (Sun4cAsyncErrorBits)((uint)(sizeCode & 3) << AsyncSizeShift), virtualAddress);
            if (!_aedr1Held)
            {
                _aedr1 = data1;
                _aedr1Held = true;
            }
            if (sizeCode == 3 && !_aedr2Held)
            {
                _aedr2 = data2;
                _aedr2Held = true;
            }
        }

        /// <summary>
        /// Control-space read at 0x60000000 + <paramref name="offset"/> with its side
        /// effects. <paramref name="offset"/> is the byte offset inside the 16-byte
        /// block (0 SER, 4 SEVAR, 8 ASER, 0xC ASEVAR plus a byte offset inside the word).
        /// </summary>
        /// <param name="offset">
        /// Byte offset 0x0-0xF, or 0x0-0x17 with <see cref="AsyncDataRegistersPresent"/>.
        /// </param>
        /// <param name="sizeBytes">
        /// 1, 2 or 4.
        /// </param>
        /// <returns>
        /// The bytes read, right-aligned (big-endian byte order inside the word).
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// An offset outside the four registers.
        /// </exception>
        public uint Read(uint offset, int sizeBytes)
        {
            uint wordOffset = offset & 0x1Cu;
            int byteInWord = (int)(offset & 3u);
            int shift = (4 - byteInWord - sizeBytes) * 8;
            uint mask = sizeBytes == 4 ? 0xFFFF_FFFFu : ((1u << (sizeBytes * 8)) - 1) << shift;

            switch (wordOffset)
            {
                case 0x0:
                {
                    uint value = (_ser & mask) >> shift;
                    _ser &= ~mask;
                    return value;
                }
                case 0x4:
                    return (_sevar & mask) >> shift;
                case 0x8:
                {
                    uint value = (_aser & mask) >> shift;
                    _aser &= ~mask;
                    return value;
                }
                case 0xC:
                {
                    uint value = (_asevar & mask) >> shift;
                    // "unlatched when it is read, not when the ASER is read" (PDF p16).
                    _asyncHeld = false;
                    return value;
                }
                case 0x10 when AsyncDataRegistersPresent:
                {
                    // "cleared automatically each time it is read" (buserr.h).
                    uint value = (_aedr1 & mask) >> shift;
                    _aedr1 = 0;
                    _aedr1Held = false;
                    return value;
                }
                case 0x14 when AsyncDataRegistersPresent:
                {
                    uint value = (_aedr2 & mask) >> shift;
                    _aedr2 = 0;
                    _aedr2Held = false;
                    return value;
                }
                default:
                    throw new InvalidOperationException($"Sun-4c bus error registers have no register at offset 0x{offset:X}.");
            }
        }

        /// <summary>
        /// Control-space write at 0x60000000 + <paramref name="offset"/> (diagnostics; the documents allow it).
        /// </summary>
        /// <remarks>
        /// <para><b>SER</b></para>
        /// A word write loads bits 7..0 from the data and sets SE_WRITE (bit 15); every other bit
        /// reads 0 afterwards. Sources:
        ///  - S4 Chip Set, S4-Cache page 25: bits 31:16 and 14:8 are zeroes.
        ///  - The SS1+ PROM's "Synchronous Error Reg Test" (ROM Rev. 1.3) writes each value 0x00 to
        ///    0xFF with a word store and wants it back with 0x8000 added; anything else prints
        ///    "bad serr reg". So all of bits 7..0 hold, and the write leaves SE_WRITE = 1.
        /// The PROM contradicts the S4-Cache page on bit 2, which that page lists as zero: the PROM
        /// wants 0x8004 after writing 4. The shipping PROM is taken as the hardware's answer.
        /// Why a write sets SE_WRITE is not stated by any document. It fits the register loading the
        /// R/W line of the cycle that loads it, which for a diagnostic write is a write; that reading
        /// is an inference. It means bit 15 of the data plays no part.
        /// A byte or halfword write to SER throws: no source shows what it does to bit 15.
        /// </remarks>
        /// <param name="offset">
        /// Byte offset 0x0-0xF, or 0x0-0x17 with <see cref="AsyncDataRegistersPresent"/>.
        /// </param>
        /// <param name="sizeBytes">
        /// 1, 2 or 4.
        /// </param>
        /// <param name="value">
        /// Bytes written, right-aligned.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// A byte or halfword write to SER.
        /// </exception>
        public void Write(uint offset, int sizeBytes, uint value)
        {
            uint wordOffset = offset & 0x1Cu;
            int byteInWord = (int)(offset & 3u);
            int shift = (4 - byteInWord - sizeBytes) * 8;
            uint mask = sizeBytes == 4 ? 0xFFFF_FFFFu : ((1u << (sizeBytes * 8)) - 1) << shift;
            uint bits = (value << shift) & mask;

            switch (wordOffset)
            {
                case 0x0:
                    if (sizeBytes != 4)
                    {
                        throw new InvalidOperationException(
                            $"Sun-4c SER: a {sizeBytes}-byte write at offset 0x{offset:X} is not modelled; no source shows what it does to SE_WRITE.");
                    }
                    _ser = (value & 0xFFu) | (uint)Sun4cSyncErrorBits.Write;
                    return;
                case 0x4: _sevar = (_sevar & ~mask) | bits; return;
                case 0x8: _aser = (_aser & ~mask) | bits; return;
                case 0xC: _asevar = (_asevar & ~mask) | bits; return;
                case 0x10 when AsyncDataRegistersPresent: _aedr1 = (_aedr1 & ~mask) | bits; return;
                case 0x14 when AsyncDataRegistersPresent: _aedr2 = (_aedr2 & ~mask) | bits; return;
                default:
                    throw new InvalidOperationException($"Sun-4c bus error registers have no register at offset 0x{offset:X}.");
            }
        }

        private static NotSupportedException NoDataRegisters()
        {
            return new NotSupportedException("This model has no registers for the data of a failed write; only the SPARCstation 2 and IPX have them.");
        }
    }
}
