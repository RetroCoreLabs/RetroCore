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
    /// <para>The write-mode / raster-op algebra (<see cref="ModeOperation"/> +
    /// <see cref="RasterOp"/>) is the documented VGA behaviour, cross-checked against
    /// dosbox-x <c>vga_memory.cpp</c> — clean-room, MIT.</para>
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
        public byte PeekByte(uint address)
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

            uint mask = _fullMapMask & planeSelectMask;
            uint data = ModeOperation(value);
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

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private byte ResolveRead(uint latch, int readPlane)
        {
            if (_readMode == 0)
            {
                return (byte)(latch >> ((readPlane & 3) * 8));
            }

            // Read mode 1: per-bit colour compare across the don't-care planes.
            uint t = (latch & s_fillTable[_colorDontCare]) ^ s_fillTable[_colorCompare & _colorDontCare];
            byte combined = (byte)((byte)t | (byte)(t >> 8) | (byte)(t >> 16) | (byte)(t >> 24));
            return (byte)~combined;
        }

        // ── Private — write-mode algebra ─────────────────────────────────────────────

        /// <summary>
        /// Transform a host byte into a four-plane word according to the current
        /// write mode (0-3): rotate, set/reset selection, raster-op against the latch,
        /// and the bit mask.
        /// </summary>
        /// <param name="val">
        /// The host byte the CPU is writing.
        /// </param>
        /// <returns>
        /// The four-plane result word before the map mask is applied.
        /// </returns>
        private uint ModeOperation(byte val)
        {
            uint full;
            switch (_writeMode)
            {
                case 0:
                {
                    // Rotate, expand to planes, apply enable-set/reset, then raster-op + bit mask.
                    byte rotated = (byte)((val >> _dataRotate) | (val << (8 - _dataRotate)));
                    full = s_expandTable[rotated];
                    full = (full & _fullNotEnableSetReset) | _fullEnableAndSetReset;
                    full = RasterOp(full, _fullBitMask);
                    break;
                }
                case 1:
                    // Latch passthrough — host data unused.
                    full = _latch;
                    break;
                case 2:
                    // Replicate the low nibble across each plane, then raster-op + bit mask.
                    full = RasterOp(s_fillTable[val & 0x0F], _fullBitMask);
                    break;
                case 3:
                {
                    // Set/reset value gated by (rotated host data AND bit mask).
                    byte rotated = (byte)((val >> _dataRotate) | (val << (8 - _dataRotate)));
                    full = RasterOp(_fullSetReset, s_expandTable[rotated] & _fullBitMask);
                    break;
                }
                default:
                    full = 0;
                    break;
            }
            return full;
        }

        /// <summary>
        /// Combine new data with the latched data under the selected logical function
        /// (none / AND / OR / XOR) and the supplied per-bit mask.
        /// </summary>
        /// <param name="input">
        /// The four-plane candidate data.
        /// </param>
        /// <param name="mask">
        /// The four-plane bit mask selecting candidate bits versus latch bits.
        /// </param>
        /// <returns>
        /// The combined four-plane word.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private uint RasterOp(uint input, uint mask)
        {
            switch (_rasterOp)
            {
                case 0: return (input & mask) | (_latch & ~mask);
                case 1: return (input | ~mask) & _latch;
                case 2: return (input & mask) | _latch;
                case 3: return (input & mask) ^ _latch;
                default: return 0;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool RamEnabled() => (_miscOutput & (byte)VgaMiscOutputBits.RamEnable) != 0;
    }
}
