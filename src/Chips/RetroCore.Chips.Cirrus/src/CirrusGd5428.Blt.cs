//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Source: Cirrus Logic, CL-GD542X Technical Reference Manual, January 1994 (and its 1995
// edition for the GR30 bit 6 pattern alignment): GR20-GR39 (9-39 to
// 9-63) and appendix D8 (the BitBLT engine: definitions D8-2 to D8-5, ROPs table D8-2, colour
// expansion D8-7, transparency D8-8, pattern fills D8-9, direction D8-10, system memory D8-10
// and D8-11, start/suspend/reset D8-11, the register list D8-12, the text expansion example
// D8-13 and D8-14).
//

using System;

namespace RetroCore.Chips.Cirrus
{
    /// <summary>
    /// The CL-GD5428's BitBLT engine: a block of display memory copied, filled or combined
    /// with a raster operation, line by line, while the chip goes on.
    /// </summary>
    /// <remarks>
    /// <para><b>The walk (D8-5).</b> For each of Height lines the engine processes Width bytes of
    /// destination, moving the source and destination addresses by one byte each; then it adds
    /// each pitch to the address the line began at. GR30 bit 0 walks backwards: the start
    /// addresses are the highest bytes, each byte step and each pitch is subtracted (D8-10).
    /// Width and Height are written as one less than the value (D8-2). The Height registers are
    /// not changed; the start address registers are (D8-12, D8-13): here they hold the address
    /// of the line being processed, and after the last line the address the next line would
    /// have had - what values a real chip leaves there the TRM does not say (Nuget/BUGS.md).</para>
    /// <para><b>The source.</b> Display memory at the source address; or colour expansion
    /// (GR30 bit 7), one source bit per destination pixel of one or two bytes (GR30 bit 4), the
    /// most significant bit first, a 1 giving the foreground GR1/GR11 and a 0 the background
    /// GR0/GR10, each line starting on a new source byte, the source pitch not used (D8-7,
    /// D8-8); or an 8 x 8 pattern (GR30 bit 6, read linearly from the source address, which
    /// must be on a four-byte boundary, eight for colour expansion, see <c>LatchPattern</c>)
    /// used over again, the line's row being the line number modulo 8 (D8-9); or the CPU (GR30 bit 2), which writes the data anywhere in the
    /// memory window (D8-10).</para>
    /// <para><b>The raster operation</b> (GR32) combines the source byte S with the destination
    /// byte D. The chip implements the 16 two-operand functions, with the codes of table D8-2;
    /// any other code stops with a <see cref="CirrusNotModeledException"/>.</para>
    /// <para><b>Transparency</b> (GR30 bit 3, the CL-GD5426/28 form, D8-8): a pixel whose result
    /// equals GR34 (GR35 as the high byte of a 16-bit pixel) in every bit where GR38 (GR39) is 0
    /// is not written.</para>
    /// <para><b>System memory</b> (D8-10, D8-11, 9-56). With the source in system memory the
    /// CPU's writes into the window are the data and do not reach display memory. A plain copy
    /// takes Width bytes a line and ignores the rest of the line's last double word; colour
    /// expansion data are whole bytes a line with the lines one after another, and the last
    /// double word is filled out (the text-expansion example, D8-13, D8-14). With the
    /// destination in system memory the CPU reads the results, each line filled out to a double
    /// word with bytes the TRM calls indeterminate; they read 0 here. Such a destination cannot
    /// read D, so a raster operation that uses D stops loudly.</para>
    /// <para><b>Start, suspend, reset</b> (GR31, 9-57, D8-11). Writing bit 1 = 1 starts (or
    /// resumes) the operation; bit 0 reads 1 while it runs and bit 3 from the start to the end;
    /// writing bit 1 = 0 suspends at the end of the current line; writing bit 2 = 1 stops it
    /// for good and clears bits 0 and 3.</para>
    /// <para><b>Time.</b> A display-to-display operation runs on the chip's clock, not inside the
    /// write that starts it: <see cref="BltBytesPerClock"/> destination bytes each character
    /// clock. The TRM gives no BitBLT throughput; that rate is an estimate (Nuget/BUGS.md row).
    /// An operation with the CPU as source or destination goes at the pace of the CPU's
    /// accesses.</para>
    /// <para>Not described by the TRM for the CL-GD5428 and so stopping loudly: colour expansion
    /// or a pattern walking backwards, a colour-expansion source or a colour pattern not on a
    /// four-byte boundary, a colour-expansion pattern not on an eight-byte boundary, a
    /// system-memory source or destination walking backwards, both in system memory, and a
    /// pattern or colour expansion into system memory.</para>
    /// </remarks>
    public partial class CirrusGd5428
    {
        // ── Constants ──

        /// <summary>
        /// Destination bytes the BitBLT engine processes in one character clock (the clock the
        /// chip is run on) in a display-to-display operation.
        /// </summary>
        /// <remarks>
        /// An estimate, not a measured or documented value (Nuget/BUGS.md row): the TRM gives the
        /// display memory about 100 MB/s with a 50 MHz MCLK on the 32-bit bus (D6-2). At the
        /// default 37.6 MHz MCLK that is about 75 MB/s; a copy reads and writes each byte, about
        /// 37 MB/s, which is 12 bytes per 3.146 MHz character clock; 8 is used.
        /// </remarks>
        public const int BltBytesPerClock = 8;

        // GR30 bits (9-54 to 9-56).
        private const byte BltBackwards = 0x01;
        private const byte BltDestinationSystem = 0x02;
        private const byte BltSourceSystem = 0x04;
        private const byte BltTransparency = 0x08;
        private const byte BltSixteenBit = 0x10;
        private const byte BltPattern = 0x40;
        private const byte BltColourExpand = 0x80;

        // GR31 bits (9-57).
        private const byte BltStatusBusy = 0x01;
        private const byte BltStartBit = 0x02;
        private const byte BltResetBit = 0x04;
        private const byte BltProgressBit = 0x08;

        // ── Fields ──

        // Whether an operation has started and not finished (GR31 bit 3), and whether it is held
        // at the end of a line by a suspend.
        private bool _bltRunning;
        private bool _bltSuspended;
        private bool _bltSuspendAsked;

        // The operation as latched at its start.
        private byte _bltMode;
        private byte _bltRop;
        private int _bltWidth;
        private int _bltHeight;
        private int _bltDstPitch;
        private int _bltSrcPitch;
        private int _bltUnit;

        // Where the walk is: the line, the byte in the line, and the addresses the line began at.
        private int _bltLine;
        private int _bltColumn;
        private uint _bltDstLine;
        private uint _bltSrcLine;

        // An 8 x 8 pattern source: the address its rows are read from (LatchPattern).
        private uint _bltPatternBase;

        // A CPU-fed operation: bytes of the line taken so far, and bytes still to be thrown away
        // at the end (the fill to a double word).
        private int _bltFedInLine;
        private int _bltFedTotal;
        private int _bltPadLeft;
        private readonly byte[] _bltUnitBytes = new byte[2];
        private int _bltUnitFill;

        // ── Properties ──

        /// <summary>
        /// Gets whether a BitBLT operation has started and not finished (GR31 bit 3).
        /// </summary>
        public bool BltInProgress => _bltRunning;

        // ── Public methods ──

        /// <inheritdoc/>
        /// <remarks>
        /// One character clock: the VGA's raster counter, and a running display-to-display
        /// BitBLT operation moves on by <see cref="BltBytesPerClock"/> bytes.
        /// </remarks>
        public override void Tick()
        {
            base.Tick();
            if (_bltRunning && !_bltSuspended && (_bltMode & (BltSourceSystem | BltDestinationSystem)) == 0)
            {
                StepBlt(BltBytesPerClock);
            }
        }

        // ── Private methods ──

        // A write to GR31 (9-57).
        private void WriteBltStartStatus(byte value)
        {
            _gfxExt[(int)CirrusGraphicsRegister.BltStartStatus] = (byte)(value & (BltStartBit | BltResetBit));
            if ((value & BltResetBit) != 0)
            {
                // Stops for good; GR31 bits 3 and 0 clear (D8-11).
                _bltRunning = false;
                _bltSuspended = false;
                _bltSuspendAsked = false;
                _bltPadLeft = 0;
                return;
            }
            if ((value & BltStartBit) != 0)
            {
                if (_bltRunning)
                {
                    _bltSuspended = false;
                    _bltSuspendAsked = false;
                }
                else
                {
                    StartBlt();
                }
            }
            else if (_bltRunning)
            {
                // Suspend at the end of the current line (9-57).
                _bltSuspendAsked = true;
                if (_bltColumn == 0)
                {
                    _bltSuspended = true;
                }
            }
        }

        // What GR31 reads.
        private byte ReadBltStartStatus()
        {
            byte value = (byte)(_gfxExt[(int)CirrusGraphicsRegister.BltStartStatus] & (BltStartBit | BltResetBit));
            bool feedWaiting = _bltPadLeft > 0;
            if ((_bltRunning && !_bltSuspended) || feedWaiting)
            {
                value |= BltStatusBusy;
            }
            if (_bltRunning || feedWaiting)
            {
                value |= BltProgressBit;
            }
            return value;
        }

        // Latches the registers and starts the operation.
        private void StartBlt()
        {
            _bltMode = _gfxExt[(int)CirrusGraphicsRegister.BltMode];
            _bltRop = _gfxExt[(int)CirrusGraphicsRegister.BltRasterOperation];
            _bltWidth = (((_gfxExt[(int)CirrusGraphicsRegister.BltWidthHigh] & 0x07) << 8) | _gfxExt[(int)CirrusGraphicsRegister.BltWidthLow]) + 1;
            _bltHeight = (((_gfxExt[(int)CirrusGraphicsRegister.BltHeightHigh] & 0x03) << 8) | _gfxExt[(int)CirrusGraphicsRegister.BltHeightLow]) + 1;
            _bltDstPitch = ((_gfxExt[(int)CirrusGraphicsRegister.BltDestinationPitchHigh] & 0x0F) << 8) | _gfxExt[(int)CirrusGraphicsRegister.BltDestinationPitchLow];
            _bltSrcPitch = ((_gfxExt[(int)CirrusGraphicsRegister.BltSourcePitchHigh] & 0x0F) << 8) | _gfxExt[(int)CirrusGraphicsRegister.BltSourcePitchLow];
            _bltDstLine = BltDestinationRegister();
            _bltSrcLine = BltSourceRegister();
            _bltUnit = (_bltMode & BltSixteenBit) != 0 ? 2 : 1;
            CheckBltIsDescribed();
            LatchPattern();

            _bltLine = 0;
            _bltColumn = 0;
            _bltFedInLine = 0;
            _bltFedTotal = 0;
            _bltPadLeft = 0;
            _bltUnitFill = 0;
            _bltSuspended = false;
            _bltSuspendAsked = false;
            _bltRunning = true;
        }

        // Stops loudly on what the TRM does not describe for the CL-GD5428.
        private void CheckBltIsDescribed()
        {
            if (!RopIsKnown(_bltRop))
            {
                throw new CirrusNotModeledException("BitBLT raster operation GR32 = " + _bltRop.ToString("X2")
                    + "h: not one of the 16 codes of TRM table D8-2.");
            }
            bool backwards = (_bltMode & BltBackwards) != 0;
            bool expand = (_bltMode & BltColourExpand) != 0;
            bool pattern = (_bltMode & BltPattern) != 0;
            bool sourceSystem = (_bltMode & BltSourceSystem) != 0;
            bool destinationSystem = (_bltMode & BltDestinationSystem) != 0;
            string? problem = null;
            if (sourceSystem && destinationSystem)
            {
                problem = "both source and destination in system memory (not allowed, 9-56)";
            }
            else if (backwards && (expand || pattern || sourceSystem || destinationSystem))
            {
                problem = "walking backwards (GR30 bit 0) with colour expansion, a pattern or system memory";
            }
            else if (destinationSystem && (expand || pattern))
            {
                problem = "colour expansion or a pattern into system memory (D8-11: cannot use this mode)";
            }
            else if (destinationSystem && RopUsesDestination(_bltRop))
            {
                problem = "a raster operation that reads D with the destination in system memory";
            }
            else if (pattern && sourceSystem)
            {
                problem = "a pattern from system memory (D6-4: patterns are display memory only)";
            }
            else if (pattern && (_bltSrcLine & (expand ? 7u : 3u)) != 0)
            {
                problem = expand
                    ? "a colour-expansion pattern not on an eight-byte boundary (9-55 GR30 bit 6, D8-7; the low three bits as the first row are CL-GD5429 only, D8-9)"
                    : "a colour pattern not on a four-byte boundary (9-55 GR30 bit 6)";
            }
            // A colour-expansion source in display memory may start on any byte. The TRM says it
            // must be on a four-byte boundary (9-54, D8-7), but Cirrus's Application Alert 5
            // (CL-GD543X Applications and Errata Book, April 1994), written for BitBLT
            // programmers moving from the CL-GD5426/28 to the CL-GD5434, lists that rule as one
            // of the CL-GD5434's differences, so the CL-GD5426/28 does not have it; the bytes
            // are read from the address as given. OS/2 Warp 3's Cirrus driver relies on it
            // (source 974DAh at 640 x 480 x 65536, measured 2026-11-20). An inference from a list of
            // differences, not a statement about the CL-GD5428: BUGS.md row on the BitBLT values.
            if (problem != null)
            {
                throw new CirrusNotModeledException("BitBLT with GR30 = " + _bltMode.ToString("X2") + "h: " + problem
                    + " (source " + _bltSrcLine.ToString("X5") + "h, destination " + _bltDstLine.ToString("X5") + "h, "
                    + _bltWidth + " bytes x " + _bltHeight + " lines, raster operation " + _bltRop.ToString("X2") + "h).");
            }
        }

        // Where an 8 x 8 pattern is read from: the source address as it is, the rows one after
        // another from there (8 bytes a row for 8-bit pixels, 16 for 16-bit, one byte for colour
        // expansion). The register description of GR30 bit 6 settles it (TRM January 1994 9-55
        // and the 1995 edition, printed September 1997, 9-57): "The pattern source must be aligned on a four-byte
        // boundary, except for color expansion, when the source must be aligned on an eight-byte
        // boundary. The source is linear addressed data". Table D8-7's 'Starting Address
        // Boundary' column (8, 64, 128 and 256 bytes, the size of each pattern) says otherwise in
        // both editions; the register page, which is the more exact text, is taken. A source
        // off those boundaries stops loudly (CheckBltIsDescribed). Windows 95's Cirrus driver
        // keeps its colour patterns 8 bytes past a 64-byte boundary (90C08h at 8 bits, F8D08h at
        // 16 bits, measured 2026-11-19) and writes the 64 bytes there before each fill, which is
        // the same reading.
        private void LatchPattern()
        {
            if ((_bltMode & BltPattern) == 0)
            {
                return;
            }
            _bltPatternBase = _bltSrcLine;
        }

        // The pattern row of the line being processed.
        private int PatternRow() => _bltLine & 7;

        // Runs a display-to-display operation for up to the given number of destination bytes.
        private void StepBlt(int budget)
        {
            while (budget > 0 && _bltRunning && !_bltSuspended)
            {
                int unit = BltUnitAt(_bltColumn);
                ProcessScreenUnit(_bltColumn, unit);
                budget -= unit;
                _bltColumn += unit;
                if (_bltColumn >= _bltWidth)
                {
                    EndBltLine();
                }
            }
        }

        // The bytes of the unit (pixel) that starts at a column: two for 16-bit pixels, but never
        // past the end of the line.
        private int BltUnitAt(int column) => column + _bltUnit <= _bltWidth ? _bltUnit : 1;

        // One destination pixel of a display-memory source, pattern or colour expansion.
        private void ProcessScreenUnit(int column, int unit)
        {
            bool expand = (_bltMode & BltColourExpand) != 0;
            bool pattern = (_bltMode & BltPattern) != 0;
            for (int k = 0; k < unit; k++)
            {
                int position = column + k;
                byte source;
                if (expand)
                {
                    int pixel = position / _bltUnit;
                    uint bitsAddress = pattern
                        ? _bltPatternBase + (uint)PatternRow()
                        : _bltSrcLine + (uint)(pixel >> 3);
                    bool set = (ReadDisplayMemory(bitsAddress) & (0x80 >> (pixel & 7))) != 0;
                    source = ExpansionColourByte(set, position % _bltUnit);
                }
                else if (pattern)
                {
                    int rowBytes = 8 * _bltUnit;
                    source = ReadDisplayMemory(_bltPatternBase + (uint)(PatternRow() * rowBytes) + (uint)(position % rowBytes));
                }
                else
                {
                    source = ReadDisplayMemory(BltStep(_bltSrcLine, position));
                }
                _bltUnitBytes[k] = source;
            }
            WriteResultUnit(column, unit);
        }

        // Combines the unit's source bytes in _bltUnitBytes with the destination and writes the
        // result, unless transparency keeps it.
        private void WriteResultUnit(int column, int unit)
        {
            Span<uint> addresses = stackalloc uint[2];
            Span<byte> results = stackalloc byte[2];
            for (int k = 0; k < unit; k++)
            {
                addresses[k] = BltStep(_bltDstLine, column + k);
                results[k] = Rop(_bltRop, _bltUnitBytes[k], ReadDisplayMemory(addresses[k]));
            }
            if ((_bltMode & BltTransparency) != 0 && IsTransparent(addresses, results, unit))
            {
                return;
            }
            for (int k = 0; k < unit; k++)
            {
                WriteDisplayMemory(addresses[k], results[k]);
            }
        }

        // GR30 bit 3: the result matches GR34/GR35 in every bit GR38/GR39 does not mask (D8-8).
        // The low byte of a 16-bit pixel is the one at the lower address.
        private bool IsTransparent(Span<uint> addresses, Span<byte> results, int unit)
        {
            byte colourLow = _gfxExt[(int)CirrusGraphicsRegister.BltTransparentLow];
            byte maskLow = _gfxExt[(int)CirrusGraphicsRegister.BltTransparentMaskLow];
            if (unit == 1)
            {
                return ((results[0] ^ colourLow) & ~maskLow & 0xFF) == 0;
            }
            byte colourHigh = _gfxExt[(int)CirrusGraphicsRegister.BltTransparentHigh];
            byte maskHigh = _gfxExt[(int)CirrusGraphicsRegister.BltTransparentMaskHigh];
            int low = addresses[0] < addresses[1] ? 0 : 1;
            return ((results[low] ^ colourLow) & ~maskLow & 0xFF) == 0
                && ((results[1 - low] ^ colourHigh) & ~maskHigh & 0xFF) == 0;
        }

        // The end of a line: the pitches are added to the line's start addresses (D8-5).
        private void EndBltLine()
        {
            bool backwards = (_bltMode & BltBackwards) != 0;
            bool expand = (_bltMode & BltColourExpand) != 0;
            bool pattern = (_bltMode & BltPattern) != 0;
            _bltDstLine = backwards ? _bltDstLine - (uint)_bltDstPitch : _bltDstLine + (uint)_bltDstPitch;
            if (expand && !pattern)
            {
                // Linear source: the next line starts on the next whole byte (D8-8, 9-54).
                int pixels = _bltWidth / _bltUnit;
                _bltSrcLine += (uint)((pixels + 7) >> 3);
            }
            else if (!pattern)
            {
                _bltSrcLine = backwards ? _bltSrcLine - (uint)_bltSrcPitch : _bltSrcLine + (uint)_bltSrcPitch;
            }
            _bltColumn = 0;
            _bltLine++;
            StoreBltAddresses();
            if (_bltLine >= _bltHeight)
            {
                FinishBlt();
                return;
            }
            if (_bltSuspendAsked)
            {
                _bltSuspended = true;
            }
        }

        // The operation is done: GR31 bit 1 clears (9-57).
        private void FinishBlt()
        {
            _bltRunning = false;
            _bltSuspended = false;
            _bltSuspendAsked = false;
            _gfxExt[(int)CirrusGraphicsRegister.BltStartStatus] &= unchecked((byte)~BltStartBit);
        }

        // Writes the working addresses back to GR28-GR2A and GR2C-GR2E.
        private void StoreBltAddresses()
        {
            _gfxExt[(int)CirrusGraphicsRegister.BltDestinationLow] = (byte)_bltDstLine;
            _gfxExt[(int)CirrusGraphicsRegister.BltDestinationMiddle] = (byte)(_bltDstLine >> 8);
            _gfxExt[(int)CirrusGraphicsRegister.BltDestinationHigh] = (byte)((_bltDstLine >> 16) & 0x1F);
            _gfxExt[(int)CirrusGraphicsRegister.BltSourceLow] = (byte)_bltSrcLine;
            _gfxExt[(int)CirrusGraphicsRegister.BltSourceMiddle] = (byte)(_bltSrcLine >> 8);
            _gfxExt[(int)CirrusGraphicsRegister.BltSourceHigh] = (byte)((_bltSrcLine >> 16) & 0x1F);
        }

        // One byte on from a line's start address, forwards or backwards.
        private uint BltStep(uint lineStart, int position)
            => (_bltMode & BltBackwards) != 0 ? lineStart - (uint)position : lineStart + (uint)position;

        // The colour byte colour expansion gives: GR1/GR11 for a 1, GR0/GR10 for a 0; byte 0 of
        // a pixel the low byte (tables D8-3 and D8-4).
        private byte ExpansionColourByte(bool set, int byteOfPixel)
        {
            if (set)
            {
                return byteOfPixel == 0 ? GetGraphicsRegister(EnableSetResetIndex) : _gfxExt[(int)CirrusGraphicsRegister.ForegroundHigh];
            }
            return byteOfPixel == 0 ? GetGraphicsRegister(SetResetIndex) : _gfxExt[(int)CirrusGraphicsRegister.BackgroundHigh];
        }

        // GR28-GR2A, 21 bits (D8-4).
        private uint BltDestinationRegister()
            => (uint)(((_gfxExt[(int)CirrusGraphicsRegister.BltDestinationHigh] & 0x1F) << 16)
                | (_gfxExt[(int)CirrusGraphicsRegister.BltDestinationMiddle] << 8)
                | _gfxExt[(int)CirrusGraphicsRegister.BltDestinationLow]);

        // GR2C-GR2E, 21 bits (D8-4).
        private uint BltSourceRegister()
            => (uint)(((_gfxExt[(int)CirrusGraphicsRegister.BltSourceHigh] & 0x1F) << 16)
                | (_gfxExt[(int)CirrusGraphicsRegister.BltSourceMiddle] << 8)
                | _gfxExt[(int)CirrusGraphicsRegister.BltSourceLow]);

        // ── The CPU as source or destination ──

        // A CPU write into the window while an operation takes its source from system memory:
        // the byte is source data (D8-10). Returns false when no such operation is waiting.
        private bool FeedBlt(byte value)
        {
            if (_bltPadLeft > 0)
            {
                // The rest of the last double word.
                _bltPadLeft--;
                return true;
            }
            if (!_bltRunning || (_bltMode & BltSourceSystem) == 0)
            {
                return false;
            }
            _bltFedTotal++;
            if ((_bltMode & BltColourExpand) != 0)
            {
                FeedExpansionByte(value);
            }
            else
            {
                FeedPlainByte(value);
            }
            if (!_bltRunning)
            {
                // Throw away the rest of the double word the last data byte was in.
                _bltPadLeft = (4 - (_bltFedTotal & 3)) & 3;
            }
            return true;
        }

        // A plain system-to-screen copy: Width bytes a line, then the rest of the line's last
        // double word is ignored (D8-11).
        private void FeedPlainByte(byte value)
        {
            int lineBytes = (_bltWidth + 3) & ~3;
            if (_bltFedInLine < _bltWidth)
            {
                _bltUnitBytes[_bltUnitFill++] = value;
                int unit = BltUnitAt(_bltColumn);
                if (_bltUnitFill >= unit)
                {
                    WriteResultUnit(_bltColumn, unit);
                    _bltColumn += unit;
                    _bltUnitFill = 0;
                }
            }
            _bltFedInLine++;
            if (_bltFedInLine >= lineBytes)
            {
                _bltFedInLine = 0;
                _bltColumn = _bltWidth;
                EndBltLine();
                _bltFedTotal = 0;
            }
        }

        // Colour expansion from the CPU: each byte is eight pixels of the line; a line ends on a
        // whole byte and the next line starts with the next byte (D8-13, D8-14).
        private void FeedExpansionByte(byte value)
        {
            for (int bit = 0; bit < 8 && _bltRunning; bit++)
            {
                bool set = (value & (0x80 >> bit)) != 0;
                int unit = BltUnitAt(_bltColumn);
                for (int k = 0; k < unit; k++)
                {
                    _bltUnitBytes[k] = ExpansionColourByte(set, k);
                }
                WriteResultUnit(_bltColumn, unit);
                _bltColumn += unit;
                if (_bltColumn >= _bltWidth)
                {
                    EndBltLine();
                    return;
                }
            }
        }

        // A CPU read of the window while an operation puts its results in system memory: the next
        // result byte (D8-11). Returns false when no such operation is waiting.
        private bool DrainBlt(bool peek, out byte value)
        {
            value = 0;
            if (!_bltRunning || (_bltMode & BltDestinationSystem) == 0)
            {
                return false;
            }
            if (peek)
            {
                return true;
            }
            int lineBytes = (_bltWidth + 3) & ~3;
            if (_bltFedInLine < _bltWidth)
            {
                byte source = ReadDisplayMemory(BltStep(_bltSrcLine, _bltFedInLine));
                // The raster operation does not read D here (checked at the start).
                value = Rop(_bltRop, source, 0);
            }
            _bltFedInLine++;
            if (_bltFedInLine >= lineBytes)
            {
                _bltFedInLine = 0;
                _bltColumn = _bltWidth;
                EndBltLine();
            }
            return true;
        }

        // ── Raster operations (TRM table D8-2) ──

        // The 16 codes the TRM lists.
        private static bool RopIsKnown(byte rop)
        {
            switch (rop)
            {
                case 0x00:
                case 0x90:
                case 0x50:
                case 0xD0:
                case 0x09:
                case 0x0B:
                case 0x59:
                case 0xDA:
                case 0x05:
                case 0x95:
                case 0x06:
                case 0xD6:
                case 0x0D:
                case 0xAD:
                case 0x6D:
                case 0x0E:
                    return true;
                default:
                    return false;
            }
        }

        // Whether a raster operation's result depends on the destination.
        private static bool RopUsesDestination(byte rop)
            => rop != 0x00 && rop != 0xD0 && rop != 0x0D && rop != 0x0E;

        // One byte through a raster operation, S the source and D the destination.
        private static byte Rop(byte rop, byte s, byte d)
        {
            int r;
            switch (rop)
            {
                case 0x00: r = 0; break;                  // 0, BLACKNESS
                case 0x90: r = ~(d | s); break;           // DSon, NOTSRCERASE
                case 0x50: r = d & ~s; break;             // DSna
                case 0xD0: r = ~s; break;                 // Sn, NOTSRCCOPY
                case 0x09: r = s & ~d; break;             // SDna, SRCERASE
                case 0x0B: r = ~d; break;                 // Dn, DSTINVERT
                case 0x59: r = d ^ s; break;              // DSx, SRCINVERT
                case 0xDA: r = ~(d & s); break;           // DSan
                case 0x05: r = d & s; break;              // DSa, SRCAND
                case 0x95: r = ~(d ^ s); break;           // DSxn
                case 0x06: r = d; break;                  // D
                case 0xD6: r = d | ~s; break;             // DSno, MERGEPAINT
                case 0x0D: r = s; break;                  // S, SRCCOPY
                case 0xAD: r = s | ~d; break;             // SDno
                case 0x6D: r = d | s; break;              // DSo, SRCPAINT
                case 0x0E: r = 0xFF; break;               // 1, WHITENESS
                default: r = 0; break;                    // refused at the start
            }
            return (byte)r;
        }
    }
}
