//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.BBCMicro
{
    /// <summary>
    /// Acorn / Ferranti Video ULA (the "VIDPROC" custom gate array) — the part that
    /// turns the bytes the MC6845 CRTC addresses into coloured pixels for the BBC
    /// Micro's bitmap MODES 0-6.
    /// </summary>
    /// <remarks>
    /// The Video ULA is a tiny but pivotal chip. It has exactly two write-only
    /// registers behind <c>$FE20-$FE2F</c> (only A0 is decoded):
    ///  - <c>$FE20</c> control register — picks teletext vs bitmap, the pixel clock
    ///    rate, the colour depth and the hardware-cursor segments.
    ///  - <c>$FE21</c> palette register — maps one of the 16 logical colours to a
    ///    physical colour; written 16 times (one per logical colour) to set a palette.
    ///
    /// Control register (<c>$FE20</c>) bit layout:
    ///  - bit 0   flashing-colour select (software toggles this at the flash rate; a
    ///            flashing palette entry shows its physical colour on one phase and
    ///            the complementary colour on the other).
    ///  - bit 1   teletext / normal select — 1 routes video through the SAA5050
    ///            (MODE 7); 0 selects the ULA's own bitmap path.
    ///  - bits 2-3 colour-depth select (the "ula_mode" 0-3 that indexes the pixel
    ///            de-interleave table — 2, 4 or 16 colours).
    ///  - bit 4   6845 clock rate — 1 = high frequency (80-column bitmap / text modes,
    ///            8 framebuffer pixels per byte); 0 = low frequency (40-column, 16
    ///            framebuffer pixels per byte, i.e. each logical pixel doubled).
    ///  - bits 5-7 hardware-cursor width / segments.
    ///
    /// Palette register (<c>$FE21</c>) byte: high nibble = the logical colour being
    /// programmed (0-15); low nibble = bit 3 flash-enable + bits 0-2 physical colour.
    /// IMPORTANT quirk faithfully reproduced here: the physical colour stored in the
    /// register is the ONE'S COMPLEMENT of the displayed colour, so the displayed
    /// physical colour is <c>(value &amp; 7) ^ 7</c>. A flashing entry (bit 3 set)
    /// swaps to the un-complemented colour while the control-register flash bit is set.
    ///
    /// The pixel de-interleave (<see cref="DecodeLogical"/>) and the palette/flash
    /// logic are a clean-room port of the DECODE LOGIC in b-em <c>video.c</c>
    /// (videoula_write + the table4bpp build) — the authoritative BBC reference — not
    /// of any ROM or copyrighted asset. BBC bitmap bytes pack their pixels with the
    /// bit-planes interleaved (e.g. in 16-colour mode the two pixels of a byte take
    /// the odd and even bits); the table turns a (mode, byte, output-column) triple
    /// straight into a 4-bit logical colour, including the per-mode pixel doubling.
    /// </remarks>
    [Chip(2_000_000,
        Name = "Video ULA",
        Description = "BBC Micro Video ULA (VIDPROC) — control + 16-colour palette for bitmap MODES 0-6",
        Manufacturer = "Ferranti",
        PartNumber = "Video ULA (Acorn 5C / 12C)",
        Year = 1981)]
    public sealed class BbcVideoUla : ChipBase, IMemoryDevice
    {
        // ── Static decode tables (built once) ────────────────────────────────────

        /// <summary>
        /// The 8 BBC physical colours indexed by a 3-bit value (bit0 = red, bit1 =
        /// green, bit2 = blue), each component fully on or off. ARGB 0xAARRGGBB —
        /// identical to the SAA5050's teletext palette so the two video paths agree.
        /// </summary>
        private static readonly uint[] Collook =
        {
            0xFF000000, // 0 black
            0xFFFF0000, // 1 red
            0xFF00FF00, // 2 green
            0xFFFFFF00, // 3 yellow
            0xFF0000FF, // 4 blue
            0xFFFF00FF, // 5 magenta
            0xFF00FFFF, // 6 cyan
            0xFFFFFFFF, // 7 white
        };

        /// <summary>
        /// Pixel de-interleave table, flat [mode * 256 * 16 + data * 16 + column].
        /// For a given colour-depth mode (0-3), a display byte, and an output column
        /// (0-15), gives the 4-bit logical colour to look up in the palette. Built in
        /// the static constructor exactly as b-em builds its <c>table4bpp</c>.
        /// </summary>
        private static readonly byte[] Table4Bpp = BuildTable4Bpp();

        // ── Instance state ───────────────────────────────────────────────────────

        // The control register ($FE20) — also exposed via Control for the SHEILA read-back.
        private byte _control;

        // palbak: the raw 4-bit value last written for each logical colour 0-15
        // (bit 3 = flash-enable, bits 0-2 = complement of the physical colour).
        private readonly byte[] _paletteStore = new byte[16];

        // The resolved physical colour 0-7 for each logical colour, recomputed on
        // every palette write and on every flash-phase change (mirrors b-em ula_pal).
        private readonly int[] _palettePhysical = new int[16];

        private readonly uint _startAddress;
        private readonly uint _endAddress;
        private ushort _memoryType;

        /// <summary>
        /// Construct the Video ULA. The chip decodes only A0 within whatever block
        /// the host gives it; the BBC routes <c>$FE20-$FE2F</c> here through SHEILA.
        /// </summary>
        /// <param name="startAddress">Base bus address (use <c>0xFE20</c> on the BBC).</param>
        /// <param name="length">Bytes claimed on the bus (the BBC mirrors the chip across 16 bytes — pass 16; only A0 selects the register).</param>
        /// <param name="name">Diagnostic name for logging / UI.</param>
        public BbcVideoUla(uint startAddress = 0xFE20, uint length = 0x10, string name = "Video ULA")
        {
            Name = name;
            _startAddress = startAddress;
            _endAddress = startAddress + length - 1;
            Reset();
        }

        // ── Decoded control-register fields ──────────────────────────────────────

        /// <summary>The raw control register value last written to <c>$FE20</c>.</summary>
        public byte Control => _control;

        /// <summary>True when the control register selects teletext output (MODE 7, bit 1) — the SAA5050 path rather than the ULA's own bitmap path.</summary>
        public bool TeletextMode => (_control & 0x02) != 0;

        /// <summary>Current flash-colour phase (control bit 0). Software toggles this at the flash rate; flashing palette entries swap colour with it.</summary>
        public bool FlashColourPhase => (_control & 0x01) != 0;

        /// <summary>True when the 6845 runs at the high (2 MHz) character rate — 80-column modes, 8 framebuffer pixels per display byte. False = low rate, 16 pixels per byte (each logical pixel doubled).</summary>
        public bool HighFrequencyClock => (_control & 0x10) != 0;

        /// <summary>Colour-depth selector (control bits 2-3, 0-3) — the mode index into the pixel de-interleave table.</summary>
        public int ColourModeBits => (_control >> 2) & 0x03;

        /// <summary>Hardware-cursor width / segment bits (control bits 5-7). Not yet rendered.</summary>
        public byte CursorSegments => (byte)(_control & 0xE0);

        /// <summary>Number of framebuffer pixels a single display byte expands to in the current mode (8 at high frequency, 16 at low).</summary>
        public int PixelsPerByte => HighFrequencyClock ? 8 : 16;

        // ── Pixel / colour resolution (called by the bitmap renderer) ────────────

        /// <summary>
        /// Resolve the logical colour (0-15) for one output column of a display byte,
        /// de-interleaving the BBC's plane-packed pixel format for the current mode.
        /// </summary>
        /// <param name="modeBits">Colour-depth mode 0-3 (see <see cref="ColourModeBits"/>).</param>
        /// <param name="data">The display byte fetched from screen RAM.</param>
        /// <param name="column">Output column within the byte (0..15; only 0..<see cref="PixelsPerByte"/>-1 are drawn).</param>
        /// <returns>The 4-bit logical colour index to feed to <see cref="Argb"/>.</returns>
        public int DecodeLogical(int modeBits, byte data, int column)
            => Table4Bpp[((modeBits & 3) * 256 + data) * 16 + (column & 15)];

        /// <summary>Resolve a logical colour (0-15) to its current ARGB pixel through the programmed palette + flash phase.</summary>
        /// <param name="logical">Logical colour index 0-15.</param>
        /// <returns>The ARGB (0xAARRGGBB) pixel value.</returns>
        public uint Argb(int logical) => Collook[_palettePhysical[logical & 0x0F] & 0x07];

        /// <summary>
        /// Copy the 16 currently-resolved physical colours (0-7) into
        /// <paramref name="dest"/> for a per-scanline palette snapshot.
        /// </summary>
        /// <remarks>
        /// The per-scanline bitmap renderer records one of these per displayed
        /// scanline so a mid-frame palette write (a raster split — colour bars,
        /// status panels) is honoured: each scanline is later resolved through the
        /// palette that was live when that scanline was scanned out, not the final
        /// frame state.
        /// </remarks>
        /// <param name="dest">Destination span; up to 16 entries are written.</param>
        public void SnapshotPalette(Span<byte> dest)
        {
            int n = dest.Length < 16 ? dest.Length : 16;
            for (int c = 0; c < n; c++)
                dest[c] = (byte)(_palettePhysical[c] & 0x07);
        }

        /// <summary>
        /// Resolve a physical colour (0-7) straight to its ARGB pixel, bypassing the
        /// logical palette. Used by the per-scanline renderer, which already holds a
        /// snapshot of the resolved physical palette for the scanline.
        /// </summary>
        /// <param name="physical">Physical colour index 0-7.</param>
        /// <returns>The ARGB (0xAARRGGBB) pixel value.</returns>
        public uint PhysicalArgb(int physical) => Collook[physical & 0x07];

        // ── ChipBase ─────────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public override void Reset()
        {
            _control = 0;
            // Power-on: clear the palette store and resolve every logical colour with
            // the flash bit clear (so each entry shows (0 & 7) ^ 7 = white until the
            // OS programs a real palette for the selected mode).
            for (int c = 0; c < 16; c++)
                _paletteStore[c] = 0;
            RecomputePaletteForFlashPhase(false);
        }

        // ── IMemoryDevice ────────────────────────────────────────────────────────
        // Only A0 is decoded: even offset = control register, odd offset = palette.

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

        /// <summary>
        /// The Video ULA registers are write-only on real hardware (reads float the
        /// SHEILA bus). For deterministic debug/test reads we return the last control
        /// value; the SHEILA dispatcher decides what a CPU read of the range yields.
        /// </summary>
        /// <param name="address">Bus address (only A0 is decoded).</param>
        /// <returns>The control register value.</returns>
        public byte ReadByte(uint address) => _control;

        /// <inheritdoc/>
        public byte PeekByte(uint address) => _control;

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            if ((address & 1) == 0)
                WriteControl(value);
            else
                WritePalette(value);
        }

        // ── Register writes ──────────────────────────────────────────────────────

        /// <summary>Write the control register (<c>$FE20</c>). A change in the flash bit re-resolves the whole palette so flashing entries swap colour.</summary>
        /// <param name="value">The byte written by the CPU.</param>
        public void WriteControl(byte value)
        {
            // When the flash-phase bit (bit 0) flips, recompute every palette entry
            // for the new phase — exactly as b-em does on a control write.
            if (((_control ^ value) & 0x01) != 0)
                RecomputePaletteForFlashPhase((value & 0x01) != 0);
            _control = value;
        }

        /// <summary>Write the palette register (<c>$FE21</c>): high nibble = logical colour, low nibble = flash-enable + complemented physical colour.</summary>
        /// <param name="value">The byte written by the CPU.</param>
        public void WritePalette(byte value)
        {
            int logical = value >> 4;
            _paletteStore[logical] = (byte)(value & 0x0F);

            // The stored physical colour is the one's complement of the displayed one.
            int physical = (value & 0x07) ^ 0x07;
            // A flashing entry (bit 3) shows the un-complemented colour while the
            // control flash bit is currently set.
            if ((value & 0x08) != 0 && (_control & 0x01) != 0)
                physical = value & 0x07;

            _palettePhysical[logical] = physical;
        }

        // ── Private helpers ──────────────────────────────────────────────────────

        /// <summary>Re-resolve all 16 logical colours for the given flash phase (mirrors the b-em control-write recompute loop).</summary>
        private void RecomputePaletteForFlashPhase(bool flashSelect)
        {
            for (int c = 0; c < 16; c++)
            {
                int store = _paletteStore[c];
                if (flashSelect && (store & 0x08) != 0)
                    _palettePhysical[c] = store & 0x07;              // flashing entry, alternate phase
                else
                    _palettePhysical[c] = (store & 0x07) ^ 0x07;     // normal: complement of stored
            }
        }

        /// <summary>
        /// Build the pixel de-interleave table the same way b-em builds
        /// <c>table4bpp</c>: mode 3 (16-colour) is derived bit by bit from the byte,
        /// and the lower-colour modes index the same data with the output column
        /// shifted right (which is what produces the per-mode pixel doubling).
        /// </summary>
        private static byte[] BuildTable4Bpp()
        {
            byte[] table = new byte[4 * 256 * 16];

            for (int data = 0; data < 256; data++)
            {
                // Mode 3 = full 4-bit-per-pixel decode. For each output column the
                // byte is shifted left one place (low bits filled with 1, matching
                // b-em) and the four interleaved plane bits (2, 8, 32, 128) gathered.
                int temp = data;
                for (int c = 0; c < 16; c++)
                {
                    int left = 0;
                    if ((temp & 2) != 0) left |= 1;
                    if ((temp & 8) != 0) left |= 2;
                    if ((temp & 32) != 0) left |= 4;
                    if ((temp & 128) != 0) left |= 8;
                    table[(3 * 256 + data) * 16 + c] = (byte)left;
                    temp = (temp << 1) | 1;
                }

                // Modes 0/1/2 reuse the mode-3 column with the index shifted right by
                // 3/2/1 — fewer distinct pixels per byte, each shown wider.
                for (int c = 0; c < 16; c++)
                {
                    table[(2 * 256 + data) * 16 + c] = table[(3 * 256 + data) * 16 + (c >> 1)];
                    table[(1 * 256 + data) * 16 + c] = table[(3 * 256 + data) * 16 + (c >> 2)];
                    table[(0 * 256 + data) * 16 + c] = table[(3 * 256 + data) * 16 + (c >> 3)];
                }
            }

            return table;
        }
    }
}
