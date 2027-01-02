//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.Chips.Ibm.Video.Vga
{
    /// <summary>
    /// VGA display-memory engine — the planar 256 KB aperture and the full CPU
    /// access path (addressing modes, latches, write modes 0-3 and read modes 0-1).
    /// </summary>
    /// <remarks>
    /// Display memory is held as one 32-bit cell per byte offset, packing the four
    /// planes into one word (plane 0 = bits 0-7 … plane 3 = bits 24-31). A CPU byte
    /// write therefore touches up to all four planes in a single masked
    /// read-modify-write, exactly as the real Graphics Controller does.
    ///
    /// <para>Addressing decode (which plane(s) a CPU offset reaches):
    ///  - Chain-4 (mode 13h): plane = offset bits 0-1, cell = offset shifted right 2.
    ///  - Odd/even (text): plane pair from offset bit 0, cell = offset shifted right 1.
    ///  - Planar (modes 10h/12h): one cell per offset, all four planes at that cell.</para>
    ///
    /// <para>Data: the byte a CPU write brings goes through the rotator, set/reset, the logic
    /// function and the bit mask on its way to the four maps (<see cref="WriteData"/>); a read
    /// gives the byte of one map, or the result of the colour compare (<see cref="ResolveRead"/>).
    /// Source: IBM, VGA and XGA Technical Reference Manual (May 1992), "Memory Operations",
    /// pages 2-39 and 2-40, and the Graphics Controller registers, pages 2-78 to 2-88.</para>
    /// </remarks>
    public partial class IbmVgaCard
    {
        private ushort _memoryType;

        // ── IMemoryDevice ──────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => ApertureStart;

        /// <inheritdoc/>
        public uint EndAddress => ApertureEnd;

        /// <inheritdoc/>
        public uint Size => ApertureEnd - ApertureStart + 1;

        /// <inheritdoc/>
        public ushort MemoryType
        {
            get => _memoryType;
            set => _memoryType = value;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The card claims the whole <c>0xA0000</c>-<c>0xBFFFF</c> window so it always
        /// intercepts the legacy video aperture; whether a given access actually lands
        /// in display memory is decided per-access by the active aperture sub-window
        /// and the RAM-enable bit.
        /// </remarks>
        public bool IsMappedAddress(uint address) => address >= ApertureStart && address <= ApertureEnd;

        /// <inheritdoc/>
        /// <remarks>
        /// Loads the 32-bit latch from the addressed cell (consumed by the next write)
        /// and returns the byte selected by the read mode — the read-map plane in read
        /// mode 0, or the colour-compare result in read mode 1.
        /// </remarks>
        public byte ReadByte(uint address)
        {
            if (!RamEnabled() || address < _apertureBase || address > _apertureLimit)
            {
                return 0xFF;
            }

            if (TryExtendedRead(address - _apertureBase, false, out byte extended))
            {
                return extended;
            }
            uint a = ToDisplayAddress(address - _apertureBase);
            uint planeAddr;
            int readPlane;
            DecodeRead(a, out planeAddr, out readPlane);

            _latch = planeAddr < (uint)_planes.Length ? _planes[planeAddr] : _absentCell;
            return ResolveRead(_latch, readPlane);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Debug-safe peek: resolves the same byte <see cref="ReadByte"/> would return
        /// but does NOT update the CPU latch, so inspecting display memory cannot
        /// perturb a subsequent guest write.
        /// </remarks>
        public override byte PeekByte(uint address)
        {
            if (!RamEnabled() || address < _apertureBase || address > _apertureLimit)
            {
                return 0xFF;
            }

            if (TryExtendedRead(address - _apertureBase, true, out byte extended))
            {
                return extended;
            }
            uint a = ToDisplayAddress(address - _apertureBase);
            uint planeAddr;
            int readPlane;
            DecodeRead(a, out planeAddr, out readPlane);

            return ResolveRead(planeAddr < (uint)_planes.Length ? _planes[planeAddr] : _absentCell, readPlane);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Runs the host byte through the selected write mode (rotate, set/reset,
        /// raster-op, bit-mask) and commits it to the planes enabled by the map mask
        /// and the addressing-mode plane select.
        /// </remarks>
        public void WriteByte(uint address, byte value)
        {
            if (!RamEnabled() || address < _apertureBase || address > _apertureLimit)
            {
                return;
            }

            if (TryExtendedWrite(address - _apertureBase, value))
            {
                return;
            }
            uint a = ToDisplayAddress(address - _apertureBase);
            uint planeAddr;
            uint planeSelectMask;
            DecodeWrite(a, out planeAddr, out planeSelectMask);

            uint mask = _writableMaps & planeSelectMask;
            uint data = WriteData(value);
            if (planeAddr >= (uint)_planes.Length)
            {
                // No memory at this address (see SetMemoryDecode): the write goes nowhere.
                return;
            }
            uint cell = _planes[planeAddr];
            _planes[planeAddr] = (cell & ~mask) | (data & mask);
        }

        // ── Internal — direct plane access (rendering + tests) ───────────────────────

        /// <summary>
        /// Reads one byte of one display-memory plane without any side effect, for debuggers
        /// and diagnostics.
        /// </summary>
        /// <remarks>
        /// The CPU cannot see plane 2 in text mode, and plane 2 holds the character font, so this
        /// is the only way to look at the font a text screen is drawn with. Nothing is changed:
        /// no latch load, no register state.
        /// </remarks>
        /// <param name="plane">
        /// Plane index 0-3.
        /// </param>
        /// <param name="cellOffset">
        /// Byte offset within the plane (0-0xFFFF).
        /// </param>
        /// <returns>
        /// The raw plane byte.
        /// </returns>
        public byte PeekPlaneByte(int plane, uint cellOffset) => ReadPlaneByte(plane, cellOffset);

        /// <summary>
        /// Read one plane's byte at a cell offset, bypassing the CPU access path.
        /// Used by the renderer and by unit tests to inspect raw plane contents.
        /// </summary>
        /// <param name="plane">
        /// Plane index 0-3.
        /// </param>
        /// <param name="cellOffset">
        /// Byte offset within the plane (0-0xFFFF on the IBM VGA; it wraps where the display
        /// address wraps).
        /// </param>
        /// <returns>
        /// The raw plane byte.
        /// </returns>
        internal byte ReadPlaneByte(int plane, uint cellOffset)
        {
            uint index = cellOffset & _cellMask;
            uint cell = index < (uint)_planes.Length ? _planes[index] : _absentCell;
            return (byte)(cell >> ((plane & 3) * 8));
        }

        /// <summary>
        /// Write one plane's byte at a cell offset, bypassing the CPU access path.
        /// Intended for unit tests that need to seed plane contents deterministically.
        /// </summary>
        /// <param name="plane">
        /// Plane index 0-3.
        /// </param>
        /// <param name="cellOffset">
        /// Byte offset within the plane (0-0xFFFF).
        /// </param>
        /// <param name="value">
        /// Byte to store in that plane.
        /// </param>
        internal void WritePlaneByte(int plane, uint cellOffset, byte value)
        {
            uint idx = cellOffset & _cellMask;
            if (idx >= (uint)_planes.Length)
            {
                return;
            }
            int shift = (plane & 3) * 8;
            uint keep = ~(0xFFu << shift);
            _planes[idx] = (_planes[idx] & keep) | ((uint)value << shift);
        }

        // ── Private — addressing decode ──────────────────────────────────────────────

        private void DecodeRead(uint a, out uint planeAddr, out int readPlane)
        {
            if (_chain4)
            {
                planeAddr = (a >> 2) & _cellMask;
                readPlane = (int)(a & 3);
            }
            else
            {
                planeAddr = OddEvenPlaneAddress(a);
                readPlane = _oddEvenRead
                    ? (_gfx[(int)VgaGraphicsRegister.ReadMapSelect] & 0x02) | (int)(a & 1)
                    : _gfx[(int)VgaGraphicsRegister.ReadMapSelect] & 0x03;
            }
        }

        private void DecodeWrite(uint a, out uint planeAddr, out uint planeSelectMask)
        {
            if (_chain4)
            {
                planeAddr = (a >> 2) & _cellMask;
                planeSelectMask = 0xFFu << (int)((a & 3) * 8);
            }
            else
            {
                planeAddr = OddEvenPlaneAddress(a);
                // Odd/even writes: even offset -> planes 0 & 2, odd offset -> planes 1 & 3.
                planeSelectMask = !_oddEvenWrite ? 0xFFFFFFFFu : (a & 1) == 0 ? 0x00FF00FFu : 0xFF00FF00u;
            }
        }

        /// <summary>
        /// The plane address of a host access outside chain-4: the display address itself,
        /// with A0 replaced when the Graphics Controller chains odd/even (GR06 bit 1).
        /// </summary>
        /// <remarks>
        /// <para>IBM, Miscellaneous Graphics register bit 1 (as quoted by FreeVGA): "When set
        /// to 1, this bit directs the system address bit, A0, to be replaced by a higher-order
        /// bit. The odd map is then selected when A0 is 1, and the even map when A0 is 0." The
        /// address is NOT shifted down: B8002h (text cell 1) is plane offset 2, and the CRT
        /// controller's word mode reads it there. Until 2026-11-19 this model halved the
        /// address instead and read the text back packed; Windows for Workgroups 3.11 in
        /// enhanced mode (flat 32-bit code at 0028:8001A6EDh) then cleared an 80x25 text
        /// page in the unused video memory above the 640x480 picture (from about AA000h)
        /// with odd/even on, the halved address put it on the visible picture, and it
        /// showed as stripes.</para>
        /// <para>ASSUMED: the "higher-order bit" is 0 here. The quoted text does not name it;
        /// see Nuget/BUGS.md, "VGA chip: the bit that replaces A0 in odd/even mode".</para>
        /// </remarks>
        /// <param name="a">
        /// The display address (aperture offset after any bank translation).
        /// </param>
        /// <returns>
        /// The plane cell offset.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private uint OddEvenPlaneAddress(uint a)
        {
            return (_chainOddEven ? a & ~1u : a) & _cellMask;
        }

        /// <summary>
        /// Works out the four constants of the write path from the registers.
        /// </summary>
        /// <remarks>
        /// Set/Reset, Enable Set/Reset, Data Rotate and Bit Mask act nowhere else, so a write to one of
        /// them needs this only. Drawing programs write them all the time.
        /// </remarks>
        private void RecomputeWritePath()
        {
            int rotateAndFunction = _gfx[(int)VgaGraphicsRegister.DataRotate];
            int mode = _gfx[(int)VgaGraphicsRegister.Mode] & 0x03;

            // The write path is figure 2-17 of the IBM VGA and XGA Technical Reference Manual (May
            // 1992). Two of its steps, for one bit of one map, with h the CPU's bit, l the latch's bit
            // and d the bit that goes into the logic function:
            //  - the logic function (GR03 bits 4-3) gives d, d AND l, d OR l or d XOR l. All four are
            //    (d AND alone) XOR (d AND l AND both) XOR (l AND latch), with the three constants below.
            //  - the bit mask takes that result where its bit is 1 and l where it is 0.
            // d is h, or a constant from set/reset. Multiplied out, what is written is
            //    fixed XOR (h AND host) XOR (l AND latch) XOR (h AND l AND both)
            // and the four constants depend on the registers only.
            int function = (rotateAndFunction >> 3) & 0x03;                 // 0 data, 1 AND, 2 OR, 3 XOR
            uint aloneTerm = function == 1 ? 0u : uint.MaxValue;
            uint bothTerm = function is 1 or 2 ? uint.MaxValue : 0u;
            uint latchTerm = function >= 2 ? uint.MaxValue : 0u;
            uint setResetMaps = FillMaps(_gfx[(int)VgaGraphicsRegister.SetReset]);
            uint changed = _gfx[(int)VgaGraphicsRegister.BitMask] * EveryMap;
            _hostRotate = rotateAndFunction & 0x07;
            _hostIsColour = mode == 2;
            switch (mode)
            {
                case 1:
                    // The latches are written as they are.
                    _writeFixed = 0;
                    _writeHost = 0;
                    _writeLatch = uint.MaxValue;
                    _writeBoth = 0;
                    break;

                case 3:
                    // d is the set/reset bit for every map, whatever GR01 says, and the CPU's rotated
                    // byte is one half of the bit mask: where h is 0 the latch's bit stays.
                    _writeFixed = 0;
                    _writeHost = changed & setResetMaps & aloneTerm;
                    _writeLatch = uint.MaxValue;
                    _writeBoth = changed & ~((setResetMaps & bothTerm) ^ latchTerm);
                    break;

                default:
                    // Mode 0: d is the set/reset bit in the maps GR01 enables, h in the others.
                    // Mode 2: d is h in every map; set/reset has no part in it.
                    uint constantMaps = _hostIsColour ? 0u : FillMaps(_gfx[(int)VgaGraphicsRegister.EnableSetReset]);
                    uint constant = setResetMaps & constantMaps;
                    _writeFixed = changed & constant & aloneTerm;
                    _writeHost = changed & ~constantMaps & aloneTerm;
                    _writeLatch = ~changed | ((constant & bothTerm) ^ latchTerm);
                    _writeBoth = changed & ~constantMaps & bothTerm;
                    break;
            }
        }

        /// <summary>
        /// Works out what a CPU write puts into the four maps, before the map mask.
        /// </summary>
        /// <remarks>
        /// <para>IBM, VGA and XGA Technical Reference Manual (May 1992), figure 2-17 and the write
        /// modes of figure 2-76:</para>
        ///  - mode 0: the byte turned right by the rotate count, or the set/reset bit in the maps
        ///    that have set/reset enabled; then the logic function with the latches and the bit mask.
        ///  - mode 1: the latches.
        ///  - mode 2: bit n of the byte in all eight bits of map n; then the logic function and the
        ///    bit mask.
        ///  - mode 3: the set/reset bit in every map; then the logic function; the bit mask is the
        ///    turned byte AND the Bit Mask register.
        /// <para>The logic function works in mode 3 as well: "The logic operation specified by the
        /// function select bits is performed on system data for modes 0, 2, and 3" (page 2-85), and
        /// the figure has it in the path of all modes.</para>
        /// <para><see cref="RecomputeWritePath"/> has put all of that into the four masks used here.</para>
        /// </remarks>
        /// <param name="value">
        /// The byte the CPU writes.
        /// </param>
        /// <returns>
        /// The four bytes, map 0 in bits 7-0.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private uint WriteData(byte value)
        {
            // Four copies of a byte turned as one 32-bit value are four copies of the turned byte.
            uint host = _hostIsColour
                ? FillMaps(value)
                : System.Numerics.BitOperations.RotateRight(value * EveryMap, _hostRotate);
            return _writeFixed ^ (host & _writeHost) ^ (_latch & (_writeLatch ^ (host & _writeBoth)));
        }

        /// <summary>
        /// Works out the byte a CPU read gives.
        /// </summary>
        /// <remarks>
        /// IBM, VGA and XGA Technical Reference Manual (May 1992), figure 2-18 and pages 2-81 to
        /// 2-87. Read mode 0 gives the byte of one map. Read mode 1 gives a 1 in each bit position
        /// where every map that takes part equals its bit of the Color Compare register; a map takes
        /// part when its bit in the Color Don't Care register is 1. With no map taking part every
        /// position is a 1.
        /// </remarks>
        /// <param name="latch">
        /// The four bytes read from display memory, map 0 in bits 7-0.
        /// </param>
        /// <param name="readPlane">
        /// The map read mode 0 gives, 0-3.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private byte ResolveRead(uint latch, int readPlane)
        {
            if (_readMode == 0)
            {
                return (byte)(latch >> (readPlane * 8));
            }
            uint differs = (latch ^ _compareColour) & _comparedMaps;
            differs |= differs >> 16;
            differs |= differs >> 8;
            return (byte)~differs;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool RamEnabled() => (_miscOutput & (byte)VgaMiscOutputBits.RamEnable) != 0;
    }
}
