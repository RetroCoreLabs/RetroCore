//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Atari.Blitter
{
    /// <summary>Word read from / write to host RAM, used by the BLiTTER's block transfer.</summary>
    /// <param name="byteAddress">Byte address of the 16-bit word (the ST bus is big-endian).</param>
    /// <returns>The 16-bit word at <paramref name="byteAddress"/>.</returns>
    public delegate ushort BlitterRamReadWord(uint byteAddress);

    /// <summary>Word write to host RAM, used by the BLiTTER's block transfer.</summary>
    /// <param name="byteAddress">Byte address of the 16-bit word.</param>
    /// <param name="value">The 16-bit word to store.</param>
    public delegate void BlitterRamWriteWord(uint byteAddress, ushort value);

    /// <summary>Raised when a blit completes (Y count reaches 0) — drives the Mega ST/STE MFP "GPU done" line.</summary>
    public delegate void BlitterDone();

    /// <summary>
    /// Diagnostic snapshot raised at the start of a blit with the raw register
    /// values, so tooling can see exactly how software programmed the BLiTTER.
    /// </summary>
    /// <param name="srcAddr">Source base address.</param>
    /// <param name="dstAddr">Destination base address.</param>
    /// <param name="xCount">Words per line (0 means 65536).</param>
    /// <param name="yCount">Number of lines (0 means 65536).</param>
    /// <param name="srcXInc">Source X increment (signed).</param>
    /// <param name="srcYInc">Source Y increment (signed).</param>
    /// <param name="dstXInc">Destination X increment (signed).</param>
    /// <param name="dstYInc">Destination Y increment (signed).</param>
    /// <param name="hop">Halftone operation (bits 1-0).</param>
    /// <param name="lop">Logical operation (bits 3-0).</param>
    /// <param name="ctrl">Control register (BUSY/HOG/SMUDGE/line).</param>
    /// <param name="skew">Skew register (FXSR/NFSR/skew).</param>
    /// <param name="endMask1">First-word endmask.</param>
    /// <param name="endMask2">Middle-word endmask.</param>
    /// <param name="endMask3">Last-word endmask.</param>
    public delegate void BlitterStarted(uint srcAddr, uint dstAddr, int xCount, int yCount,
        short srcXInc, short srcYInc, short dstXInc, short dstYInc,
        byte hop, byte lop, byte ctrl, byte skew,
        ushort endMask1, ushort endMask2, ushort endMask3);

    /// <summary>
    /// Atari BLiTTER (BLT) block-transfer coprocessor — introduced on the Mega ST
    /// and used by the STE / TT.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Memory-mapped at <c>$FF8A00–$FF8A3D</c>. The CPU programs a source rectangle,
    /// a destination, a 16-entry halftone pattern, a halftone operation (HOP), a
    /// logical operation (LOP), endmasks and a skew, then sets the BUSY bit
    /// (<c>$FF8A3C</c> bit 7) to run the transfer. For each 16-pixel word the BLiTTER
    /// combines a SOURCE term — HOP of (1, halftone, source, source AND halftone) —
    /// with the DESTINATION via one of 16 logical ops, applies the per-position
    /// endmask (a read-modify-write when the mask is not all-ones), and writes the
    /// result. The source is shifted by the skew across word boundaries (a 32-bit
    /// shift buffer), with FXSR (force extra source read) and NFSR (no final source
    /// read) handling the line edges.
    /// </para>
    /// <para>
    /// The algorithm is ported faithfully from Hatari <c>blitter.c</c> (the HOP/LOP
    /// tables, the skew buffer, the FXSR/NFSR edge handling, the endmask RMW, and the
    /// halftone-line rotation). This model runs each blit to completion synchronously
    /// (an "instant" timing mode like our WD1772): it produces the exact destination
    /// pixels and clears BUSY, which is what software polling the BUSY bit needs. The
    /// cycle-exact CPU/blitter bus-sharing (HOG vs 64-bus-access non-hog mode) only
    /// affects CPU↔blitter parallelism timing, not the pixels, and is not modelled.
    /// </para>
    /// </remarks>
    [Chip(8_000_000,
        Name = "BLiTTER",
        Manufacturer = "Atari",
        Description = "Block-transfer coprocessor (BLT) — 16-pixel word copy with HOP/LOP, halftone, skew and endmasks",
        PartNumber = "BLT (C025914)",
        Year = 1987)]
    [ChipRegisterMap(typeof(AtariBlitterRegister))]
    public sealed class AtariBlitter : ChipBase, IMemoryDevice
    {
        private const uint Base = 0xFF8A00;
        private const uint End = 0xFF8A3D;

        // ── Register storage (mirrors the $FF8A00–$FF8A3D map) ──────────────
        private readonly ushort[] _halftone = new ushort[16];   // $FF8A00–$FF8A1E
        private short _srcXInc;     // $FF8A20
        private short _srcYInc;     // $FF8A22
        private uint _srcAddr;      // $FF8A24 (long)
        private ushort _endMask1;   // $FF8A28
        private ushort _endMask2;   // $FF8A2A
        private ushort _endMask3;   // $FF8A2C
        private short _dstXInc;     // $FF8A2E
        private short _dstYInc;     // $FF8A30
        private uint _dstAddr;      // $FF8A32 (long)
        private int _xCount;        // $FF8A36 (0 ⇒ 65536)
        private int _yCount;        // $FF8A38 (0 ⇒ 65536)
        private byte _hop;          // $FF8A3A (bits 1-0)
        private byte _lop;          // $FF8A3B (bits 3-0)
        private byte _ctrl;         // $FF8A3C (b7 BUSY, b6 HOG, b5 SMUDGE, b3-0 line)
        private byte _skewReg;      // $FF8A3D (b7 FXSR, b6 NFSR, b3-0 skew)

        // ── Blit-run state (derived at start of a blit) ─────────────────────
        private int _xCountReset;
        private int _skew;
        private bool _fxsr;
        private bool _nfsr;
        private bool _smudge;
        private int _halftoneLine;
        private uint _buffer;       // 32-bit source shift buffer (two consecutive words)
        private ushort _dstWord;    // last destination word read

        // The LAST word that crossed the bus — set by BOTH a RAM read AND a RAM
        // write (Hatari blitter.c BlitterState.bus_word, updated in Blitter_ReadWord
        // AND Blitter_WriteWord). The "No Final Source Read" weird case re-uses this
        // bus word instead of doing a real source fetch, so it must reflect whatever
        // last touched the bus — the dst read just before the write, then the value
        // just written — NOT the low half of the skew buffer.
        private ushort _busWord;

        private readonly uint _startAddress;
        private readonly uint _endAddress;
        private ushort _memoryType;

        private BlitterRamReadWord? _readWord;
        private BlitterRamWriteWord? _writeWord;

        /// <summary>Raised when a blit completes — wire to the MFP "GPU done" GPIP line.</summary>
        public event BlitterDone? OnDone;

        /// <summary>
        /// Diagnostic hook raised at the START of every blit with the raw register
        /// state (before any address/counter advance). Used by boot diagnostics to
        /// capture exactly how the OS programs the blitter; not wired in normal runs.
        /// </summary>
        public event BlitterStarted? OnStarted;

        /// <summary>Construct the BLiTTER mapped at <c>$FF8A00–$FF8A3D</c>.</summary>
        /// <param name="name">Diagnostic name shown in logs / UI.</param>
        public AtariBlitter(string name = "BLiTTER")
        {
            Name = name;
            _startAddress = Base;
            _endAddress = End;
        }

        /// <summary>Wire the BLiTTER to host RAM (big-endian word access). Required before any blit.</summary>
        /// <param name="readWord">Reads a 16-bit word from RAM at a byte address.</param>
        /// <param name="writeWord">Writes a 16-bit word to RAM at a byte address.</param>
        public void AttachRam(BlitterRamReadWord readWord, BlitterRamWriteWord writeWord)
        {
            _readWord = readWord;
            _writeWord = writeWord;
        }

        /// <summary>True while a blit is in progress (BUSY bit set). Software polls this.</summary>
        public bool Busy => (_ctrl & 0x80) != 0;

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
            Array.Clear(_halftone, 0, _halftone.Length);
            _srcXInc = _srcYInc = _dstXInc = _dstYInc = 0;
            _srcAddr = _dstAddr = 0;
            _endMask1 = _endMask2 = _endMask3 = 0;
            _xCount = _yCount = 0;
            _hop = _lop = _ctrl = _skewReg = 0;
            _buffer = 0;
            _dstWord = 0;
            _busWord = 0;
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            // Halftone RAM $FF8A00–$FF8A1F (16 words).
            if (address <= 0xFF8A1F)
            {
                int idx = (int)((address - 0xFF8A00) >> 1);
                ushort w = _halftone[idx];
                return (address & 1) == 0 ? (byte)(w >> 8) : (byte)w;
            }

            switch (address)
            {
                case 0xFF8A20: return (byte)((ushort)_srcXInc >> 8);
                case 0xFF8A21: return (byte)_srcXInc;
                case 0xFF8A22: return (byte)((ushort)_srcYInc >> 8);
                case 0xFF8A23: return (byte)_srcYInc;
                case 0xFF8A24: return (byte)(_srcAddr >> 24);
                case 0xFF8A25: return (byte)(_srcAddr >> 16);
                case 0xFF8A26: return (byte)(_srcAddr >> 8);
                case 0xFF8A27: return (byte)_srcAddr;
                case 0xFF8A28: return (byte)(_endMask1 >> 8);
                case 0xFF8A29: return (byte)_endMask1;
                case 0xFF8A2A: return (byte)(_endMask2 >> 8);
                case 0xFF8A2B: return (byte)_endMask2;
                case 0xFF8A2C: return (byte)(_endMask3 >> 8);
                case 0xFF8A2D: return (byte)_endMask3;
                case 0xFF8A2E: return (byte)((ushort)_dstXInc >> 8);
                case 0xFF8A2F: return (byte)_dstXInc;
                case 0xFF8A30: return (byte)((ushort)_dstYInc >> 8);
                case 0xFF8A31: return (byte)_dstYInc;
                case 0xFF8A32: return (byte)(_dstAddr >> 24);
                case 0xFF8A33: return (byte)(_dstAddr >> 16);
                case 0xFF8A34: return (byte)(_dstAddr >> 8);
                case 0xFF8A35: return (byte)_dstAddr;
                case 0xFF8A36: return (byte)((_xCount & 0xFFFF) >> 8);
                case 0xFF8A37: return (byte)_xCount;
                case 0xFF8A38: return (byte)((_yCount & 0xFFFF) >> 8);
                case 0xFF8A39: return (byte)_yCount;
                case 0xFF8A3A: return (byte)(_hop & 0x03);
                case 0xFF8A3B: return (byte)(_lop & 0x0F);
                case 0xFF8A3C: return _ctrl;
                case 0xFF8A3D: return (byte)(_skewReg & 0xCF);   // FXSR | NFSR | skew (bits 5-4 read 0)
                default: return 0;
            }
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            // Halftone RAM $FF8A00–$FF8A1F.
            if (address <= 0xFF8A1F)
            {
                int idx = (int)((address - 0xFF8A00) >> 1);
                if ((address & 1) == 0) _halftone[idx] = (ushort)((_halftone[idx] & 0x00FF) | (value << 8));
                else _halftone[idx] = (ushort)((_halftone[idx] & 0xFF00) | value);
                return;
            }

            switch (address)
            {
                case 0xFF8A20: _srcXInc = (short)((_srcXInc & 0x00FF) | (value << 8)); break;
                case 0xFF8A21: _srcXInc = (short)((_srcXInc & ~0xFF) | value); break;
                case 0xFF8A22: _srcYInc = (short)((_srcYInc & 0x00FF) | (value << 8)); break;
                case 0xFF8A23: _srcYInc = (short)((_srcYInc & ~0xFF) | value); break;
                case 0xFF8A24: _srcAddr = (_srcAddr & 0x00FFFFFFu) | ((uint)value << 24); break;
                case 0xFF8A25: _srcAddr = (_srcAddr & 0xFF00FFFFu) | ((uint)value << 16); break;
                case 0xFF8A26: _srcAddr = (_srcAddr & 0xFFFF00FFu) | ((uint)value << 8); break;
                case 0xFF8A27: _srcAddr = (_srcAddr & 0xFFFFFF00u) | value; break;
                case 0xFF8A28: _endMask1 = (ushort)((_endMask1 & 0x00FF) | (value << 8)); break;
                case 0xFF8A29: _endMask1 = (ushort)((_endMask1 & 0xFF00) | value); break;
                case 0xFF8A2A: _endMask2 = (ushort)((_endMask2 & 0x00FF) | (value << 8)); break;
                case 0xFF8A2B: _endMask2 = (ushort)((_endMask2 & 0xFF00) | value); break;
                case 0xFF8A2C: _endMask3 = (ushort)((_endMask3 & 0x00FF) | (value << 8)); break;
                case 0xFF8A2D: _endMask3 = (ushort)((_endMask3 & 0xFF00) | value); break;
                case 0xFF8A2E: _dstXInc = (short)((_dstXInc & 0x00FF) | (value << 8)); break;
                case 0xFF8A2F: _dstXInc = (short)((_dstXInc & ~0xFF) | value); break;
                case 0xFF8A30: _dstYInc = (short)((_dstYInc & 0x00FF) | (value << 8)); break;
                case 0xFF8A31: _dstYInc = (short)((_dstYInc & ~0xFF) | value); break;
                case 0xFF8A32: _dstAddr = (_dstAddr & 0x00FFFFFFu) | ((uint)value << 24); break;
                case 0xFF8A33: _dstAddr = (_dstAddr & 0xFF00FFFFu) | ((uint)value << 16); break;
                case 0xFF8A34: _dstAddr = (_dstAddr & 0xFFFF00FFu) | ((uint)value << 8); break;
                case 0xFF8A35: _dstAddr = (_dstAddr & 0xFFFFFF00u) | value; break;
                case 0xFF8A36: _xCount = (_xCount & 0x00FF) | (value << 8); break;
                case 0xFF8A37:
                    _xCount = (_xCount & 0xFF00) | value;
                    // A written 0 means 65536, and the reload (x_count_reset) latches
                    // HERE — at the register write, exactly like Hatari blitter.c
                    // (REG_X_COUNT handler). The same 0 that later appears via the
                    // per-line down-count must NOT be re-expanded, which is why the
                    // 0→65536 conversion lives at write time, NOT at blit start.
                    if (_xCount == 0) _xCount = 65536;
                    _xCountReset = _xCount;
                    break;
                case 0xFF8A38: _yCount = (_yCount & 0x00FF) | (value << 8); break;
                case 0xFF8A39:
                    _yCount = (_yCount & 0xFF00) | value;
                    // A written 0 means 65536 (Hatari REG_Y_COUNT handler). A y_count
                    // that reaches 0 by the per-line down-count is left at 0 and the
                    // blit's do-while loop exits — it must NOT flood 65536 lines.
                    if (_yCount == 0) _yCount = 65536;
                    break;
                case 0xFF8A3A: _hop = (byte)(value & 0x03); break;
                case 0xFF8A3B: _lop = (byte)(value & 0x0F); break;
                case 0xFF8A3C:
                    _ctrl = value;
                    // Setting BUSY (bit 7) starts the blit.
                    if ((value & 0x80) != 0) RunBlit();
                    break;
                case 0xFF8A3D: _skewReg = value; break;
                default: break;
            }
        }

        // ── Blit execution ──────────────────────────────────────────────────

        /// <summary>Run the whole blit to completion (instant timing) and clear BUSY.</summary>
        private void RunBlit()
        {
            if (_readWord == null || _writeWord == null) { _ctrl &= 0x7F; return; }

            // Diagnostic: report the raw register state before any advance.
            OnStarted?.Invoke(_srcAddr, _dstAddr, _xCount, _yCount,
                _srcXInc, _srcYInc, _dstXInc, _dstYInc,
                _hop, _lop, _ctrl, _skewReg, _endMask1, _endMask2, _endMask3);

            // The 0→65536 conversion for x/y count is done at REGISTER WRITE time
            // (see WriteByte $FF8A37/$FF8A39), NOT here — a count that reaches 0 via
            // the per-line down-count must stay 0 so the loop below exits, rather
            // than flooding 65536 lines. So this only decodes the control/skew bits.
            _fxsr = (_skewReg & 0x80) != 0;
            _nfsr = (_skewReg & 0x40) != 0;
            _skew = _skewReg & 0x0F;
            _smudge = (_ctrl & 0x20) != 0;
            _halftoneLine = _ctrl & 0x0F;

            // Degenerate guard: a blit started before x_count was ever written has
            // nothing to transfer (x_count_reset 0). Clear BUSY and bail.
            if (_xCount <= 0) { _ctrl &= unchecked((byte)~0xC0); return; }

            // Run every line. The cycle-exact non-hog bus sharing is not modelled —
            // we always run to completion (the pixel result is identical). The loop
            // is a do-while (post-check on y_count) to match Hatari blitter.c: a
            // y_count of 0 at start (a counted-down leftover) processes ONE word and
            // exits, it does NOT blit 65536 lines.
            bool haveFxsr = false;
            bool nfsrState = false;

            do
            {
                bool firstWord = _xCount == _xCountReset;

                // End mask for this word position.
                ushort endMask;
                if (firstWord || _xCountReset == 1) endMask = _endMask1;
                else if (_xCount == 1) endMask = _endMask3;
                else endMask = _endMask2;

                if (firstWord) { nfsrState = false; haveFxsr = false; }

                // Does this operation read the source / destination?
                bool needSrc = LopNeedSrc(_lop) && ((_hop & 2) != 0 || (_hop == 1 && _smudge));
                bool needDst = LopNeedDst(_lop) || endMask != 0xFFFF;

                // FXSR — force an extra source read at the start of a line (only if src used).
                if (_fxsr && !haveFxsr && needSrc)
                {
                    SourceShift();
                    SourceFetch(false);
                    _srcAddr = (uint)((int)_srcAddr + _srcXInc);
                    haveFxsr = true;
                }

                // Read source if needed (skipped when this line's final source read is suppressed).
                bool fetchSrc = false;
                if (needSrc && !nfsrState)
                {
                    SourceShift();
                    SourceFetch(false);
                    fetchSrc = true;
                }

                // Read destination if needed (forced when the endmask requires a RMW).
                if (needDst) _dstWord = ReadRam(_dstAddr);

                // Weird x_count==1 + NFSR case (a trailing source fetch, before AND
                // after the write). Gated on the NFSR REGISTER BIT (_nfsr), NOT the
                // runtime nfsrState — Hatari blitter.c guards both these blocks with
                // BlitterVars.nfsr && x_count==1 (the register bit), so a single-word
                // line with NFSR set fires them too (nfsrState never gets set there).
                if (_nfsr && _xCount == 1) { SourceShift(); SourceFetch(true); }

                ushort lop = ComputeLop();
                ushort dstData = endMask != 0xFFFF
                    ? (ushort)((lop & endMask) | (_dstWord & (ushort)~endMask))
                    : lop;
                WriteRam(_dstAddr, dstData);

                if (_nfsr && _xCount == 1) { SourceShift(); SourceFetch(true); }

                // When x_count reaches 2, the next source read of this line is suppressed.
                if (_xCount == 2 && _nfsr) nfsrState = true;

                // Advance the source address for the word just read.
                if (fetchSrc)
                {
                    if (_xCount == 1 || nfsrState) _srcAddr = (uint)((int)_srcAddr + _srcYInc);
                    else _srcAddr = (uint)((int)_srcAddr + _srcXInc);
                }

                // Advance counters + destination address; rotate the halftone line at EOL.
                if (_xCount == 1)
                {
                    haveFxsr = false;
                    _yCount--;
                    _xCount = _xCountReset;
                    _dstAddr = (uint)((int)_dstAddr + _dstYInc);
                    _halftoneLine = _dstYInc >= 0 ? (_halftoneLine + 1) & 15 : (_halftoneLine - 1) & 15;
                }
                else
                {
                    _xCount--;
                    _dstAddr = (uint)((int)_dstAddr + _dstXInc);
                }
            }
            while (_yCount > 0);

            // Blit complete: write the halftone line back, clear BUSY + HOG, signal done.
            _ctrl = (byte)((_ctrl & 0xF0) | _halftoneLine);
            _ctrl &= unchecked((byte)~0xC0);   // clear BUSY (bit 7) + HOG (bit 6)
            OnDone?.Invoke();
        }

        /// <summary>Shift the 32-bit source buffer to make room for the next word (direction-aware).</summary>
        private void SourceShift()
        {
            if (_srcXInc < 0) _buffer >>= 16;
            else _buffer <<= 16;
        }

        /// <summary>Fetch the next source word into the buffer (or reuse the last bus word for NFSR).</summary>
        /// <param name="nfsrOn">When true, reuse the last word that crossed the bus instead of a fresh read.</param>
        private void SourceFetch(bool nfsrOn)
        {
            // NFSR ("No Final Source Read") reuses the LAST bus word (Hatari
            // BlitterState.bus_word) — the dst just read, or the value just written —
            // NOT the skew buffer's low half. A real fetch goes through ReadRam so
            // the bus word is updated for any subsequent NFSR reuse.
            uint srcWord = nfsrOn ? _busWord : ReadRam(_srcAddr);
            if (_srcXInc < 0) _buffer |= srcWord << 16;
            else _buffer |= srcWord;
        }

        /// <summary>Read a word from host RAM and record it as the last bus word.</summary>
        /// <param name="address">Byte address of the 16-bit word.</param>
        /// <returns>The word read.</returns>
        private ushort ReadRam(uint address)
        {
            ushort value = _readWord!(address);
            _busWord = value;
            return value;
        }

        /// <summary>Write a word to host RAM and record it as the last bus word.</summary>
        /// <param name="address">Byte address of the 16-bit word.</param>
        /// <param name="value">The word to store.</param>
        private void WriteRam(uint address, ushort value)
        {
            _writeWord!(address, value);
            _busWord = value;
        }

        /// <summary>The skew-aligned source word from the shift buffer.</summary>
        private ushort SourceRead() => (ushort)(_buffer >> _skew);

        /// <summary>The current halftone word (source-indexed in SMUDGE mode, else the line counter).</summary>
        private ushort GetHalftoneWord()
            => _smudge ? _halftone[SourceRead() & 15] : _halftone[_halftoneLine & 15];

        /// <summary>Apply the halftone operation (HOP).</summary>
        private ushort ComputeHop()
        {
            switch (_hop)
            {
                case 0: return 0xFFFF;
                case 1: return GetHalftoneWord();
                case 2: return SourceRead();
                default: return (ushort)(SourceRead() & GetHalftoneWord());   // 3
            }
        }

        /// <summary>Apply the logical operation (LOP) combining the HOP result with the destination.</summary>
        private ushort ComputeLop()
        {
            ushort h;
            ushort d;
            switch (_lop)
            {
                case 0x0: return 0x0000;
                case 0x1: return (ushort)(ComputeHop() & Dst());
                case 0x2: return (ushort)(ComputeHop() & (ushort)~Dst());
                case 0x3: return ComputeHop();
                case 0x4: return (ushort)((ushort)~ComputeHop() & Dst());
                case 0x5: return Dst();
                case 0x6: h = ComputeHop(); d = Dst(); return (ushort)(h ^ d);
                case 0x7: h = ComputeHop(); d = Dst(); return (ushort)(h | d);
                case 0x8: h = ComputeHop(); d = Dst(); return (ushort)((ushort)~h & (ushort)~d);
                case 0x9: h = ComputeHop(); d = Dst(); return (ushort)((ushort)~h ^ d);
                case 0xA: return (ushort)~Dst();
                case 0xB: h = ComputeHop(); d = Dst(); return (ushort)(h | (ushort)~d);
                case 0xC: return (ushort)~ComputeHop();
                case 0xD: h = ComputeHop(); d = Dst(); return (ushort)((ushort)~h | d);
                case 0xE: h = ComputeHop(); d = Dst(); return (ushort)((ushort)~h | (ushort)~d);
                default: return 0xFFFF;   // 0xF
            }
        }

        /// <summary>The destination word for the current position.</summary>
        private ushort Dst() => _dstWord;

        /// <summary>Whether a logical operation reads the source term (HOP). Hatari LOP table.</summary>
        private static bool LopNeedSrc(byte lop)
        {
            switch (lop)
            {
                case 0x0: case 0x5: case 0xA: case 0xF: return false;
                default: return true;
            }
        }

        /// <summary>Whether a logical operation reads the destination. Hatari LOP table.</summary>
        private static bool LopNeedDst(byte lop)
        {
            switch (lop)
            {
                case 0x0: case 0x3: case 0xC: case 0xF: return false;
                default: return true;
            }
        }
    }
}
