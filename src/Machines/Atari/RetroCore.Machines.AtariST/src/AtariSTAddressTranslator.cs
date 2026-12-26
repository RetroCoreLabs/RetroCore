//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Cpu;
using RetroCore.Abstractions.Memory;

namespace RetroCore.Machines.AtariST
{
    /// <summary>
    /// Bus-level memory spaces on the Atari ST. The ST is a flat machine — a
    /// single physical space — but it is declared via <c>MachineBuilder.Space</c>
    /// so the CPU reaches memory through the canonical
    /// <c>IAddressTranslator</c> → <c>SystemBus.ReadPhysical(pa, space)</c> path
    /// (the same mechanism the Sun / Mac MMU machines use).
    /// </summary>
    public enum AtariSTSpace
    {
        /// <summary>The single flat physical bus (RAM, ROM, I-O, cartridge).</summary>
        Physical = 0,
    }

    /// <summary>
    /// Atari ST address decoder — the MMU / GLUE gate-array logic that maps the
    /// 68000's logical address onto the physical bus and decides, per address,
    /// whether the access completes or raises a bus error.
    /// </summary>
    /// <remarks>
    /// The ST has no paging — translation is identity (physical == logical,
    /// masked to the 24-bit address bus, single physical space 0). What the MMU
    /// and GLUE actually do is generate DTACK or BERR per region: populated DRAM
    /// and the ROM/cartridge/I-O windows acknowledge; unpopulated DRAM, the
    /// address-space gaps, and unassigned I-O addresses assert BERR. TOS relies
    /// on this — it sizes RAM by writing past the populated banks and catching
    /// the bus error, and it detects optional hardware (the Blitter, STE
    /// registers, a second MFP) the same way.
    ///
    /// Plugged into the MC68000 as an <see cref="IAddressTranslator"/>
    /// (<c>cpu.State.Translator</c>); the CPU's MemoryAccess hot path calls
    /// <see cref="Translate"/> and, on success, reads through
    /// <c>cpu.State.PhysicalBus.ReadPhysical*</c>. Addresses that are tolerated
    /// but carry no device (the documented "void" I-O addresses) translate
    /// successfully and read back the space's <c>0xFF</c> bus-float default.
    ///
    /// Region map (24-bit ST address space):
    ///  - <c>$000000</c>..<c>$000007</c> — reset-vector boot overlay: redirected to the
    ///    ROM header so the 68000 fetches SSP/PC from ROM at reset (the GLUE maps
    ///    ROM low for the initial fetch). Harmless permanently — these are reset
    ///    vectors, read only at reset.
    ///  - <c>$000000</c>..<c>ramTop-1</c> — populated DRAM.
    ///  - <c>ramTop</c>..<c>$3FFFFF</c> — unpopulated DRAM → bus error.
    ///  - <c>$400000</c>..<c>romBase-1</c> — gap → bus error (except the cartridge window).
    ///  - <c>$FA0000</c>..<c>$FBFFFF</c> — cartridge window (device reads $FF when empty).
    ///  - <c>romBase</c>..<c>romEnd</c> — TOS ROM.
    ///  - <c>$FF8000</c>..<c>$FFFFFF</c> — I-O: device registers and documented void
    ///    addresses acknowledge; everything else (the Blitter window on a plain
    ///    ST, unassigned I-O) → bus error.
    ///  - all other addresses → bus error.
    /// </remarks>
    public sealed class AtariSTAddressTranslator : IAddressTranslator
    {
        /// <summary>24-bit ST address bus mask.</summary>
        private const uint AddressMask = 0x00FFFFFF;

        /// <summary>Top of the RAM area on the ST (4 MB max DRAM); above this is the gap to ROM/I-O.</summary>
        private const uint RamAreaTop = 0x400000;

        /// <summary>First / last byte of the 128 KB cartridge window.</summary>
        private const uint CartridgeStart = 0xFA0000;
        private const uint CartridgeEnd = 0xFBFFFF;

        /// <summary>First byte of the I-O region.</summary>
        private const uint IoStart = 0xFF8000;

        /// <summary>
        /// First / last byte of the BLiTTER register window. Tolerated ONLY when a
        /// BLiTTER is fitted (Mega ST onward) — see <see cref="SetBlitterPresent"/>.
        /// On a plain ST this window is absent, so TOS's blitter probe bus-errors
        /// and TOS records "no blitter".
        /// </summary>
        private const uint BlitterStart = 0xFF8A00;
        private const uint BlitterEnd = 0xFF8A3F;

        /// <summary>
        /// Tolerated I-O sub-ranges (device register windows + documented "void"
        /// addresses). Every byte in <c>$FF8000-$FFFFFF</c> that is NOT inside one
        /// of these pairs raises a bus error — the plain-ST default per the Atari
        /// hardware documentation (the Blitter window $FF8A00-$FF8A3F is
        /// deliberately absent, so TOS's blitter probe bus-errors and TOS records
        /// "no blitter"). Pairs are inclusive [start, end].
        /// </summary>
        private static readonly uint[] IoToleratedRanges =
        {
            0xFF8000, 0xFF8001,   // MMU memory configuration register
            0xFF8200, 0xFF827F,   // Shifter video registers + palette + the void tail $FF8262-$FF827F
            0xFF8604, 0xFF860D,   // DMA / FDC-HDC access + DMA base address
            0xFF8800, 0xFF88FF,   // YM2149 PSG — only A1 decoded, so select/data mirror
                                  // every 4 bytes across the whole $FF8800-$FF88FF sound
                                  // window. Games poke the PSG through those mirror
                                  // addresses (e.g. Monkey Island writes $FF8804), so the
                                  // whole window must be tolerated, not just $FF8800-$FF8803.
            0xFFFA00, 0xFFFA3F,   // MC68901 MFP (registers + the void tail $FFFA31-$FFFA3F)
            0xFFFC00, 0xFFFC1F,   // Keyboard + MIDI ACIAs and the interleaved void bytes
            0xFFFC21, 0xFFFC3F,   // RTC window on Mega ST; void/clock-test bytes on a plain ST
            0xFFFC40, 0xFFFDFF,   // Upper I-O void below the MonSTer window (reads $FF — TOS relies on this)
            // GAP: $FFFE00-$FFFEFF is the MonSTer RAM-expansion register window and is
            // deliberately NOT tolerated — on a plain ST (no MonSTer card) it MUST
            // bus-error. EmuTOS probes the MonSTer register at $FFFFFE00
            // (detect_monster → check_read_byte) and concludes the card is ABSENT
            // only because the probe bus-errors. Tolerating it (reading $FF) made
            // EmuTOS believe a MonSTer was present and call xmaddalt($400000, 8 MB),
            // writing a phantom memory descriptor at $400000 → bus error. TOS 2.06
            // predates the MonSTer and never touches this window, so bus-erroring it
            // is safe for TOS and correct for EmuTOS.
            0xFFFF00, 0xFFFFFF,   // Upper I-O void above the MonSTer window (reads $FF — TOS relies on this)
        };

        private uint _romBase;        // $E00000 (TOS 2.x) or $FC0000 (TOS 1.x)
        private uint _romEndExclusive;
        private bool _romPresent;

        // True when a BLiTTER is fitted (Mega ST / STE / TT). Makes the decoder
        // acknowledge the $FF8A00-$FF8A3F window instead of bus-erroring it, so
        // TOS detects the blitter and routes GEM blits through it.
        private bool _blitterPresent;

        /// <summary>
        /// Construct the ST address decoder.
        /// </summary>
        /// <remarks>
        /// The decoder is RAM-size-agnostic: the entire <c>$000000-$3FFFFF</c>
        /// DRAM window translates identity and never bus-errors, so which rows are
        /// populated RAM vs floating open bus is decided by what is installed in
        /// the physical memory space (RAM up to the configured size, open-bus
        /// default beyond) — not here. TOS sizes RAM by writing a pattern and
        /// reading it back: a populated row matches, an unpopulated (floating) row
        /// mismatches. (An earlier experiment aliased the window per the MMU bank
        /// config to satisfy EmuTOS's repeat-detection sizing, but that made TOS
        /// 2.06's write-readback test see RAM everywhere and mis-size to 4 MB — so
        /// the float model is the correct shared behaviour.)
        /// </remarks>
        public AtariSTAddressTranslator()
        {
        }

        /// <summary>
        /// Record where the TOS ROM is installed so the decoder acknowledges the
        /// ROM window and redirects the reset-vector fetch ($0-$7) to it. Called
        /// by the machine when the ROM is installed.
        /// </summary>
        /// <param name="romBase">Base address of the ROM ($E00000 or $FC0000).</param>
        /// <param name="romLength">ROM length in bytes.</param>
        public void SetRom(uint romBase, uint romLength)
        {
            _romBase = romBase;
            _romEndExclusive = romBase + romLength;
            _romPresent = true;
        }

        /// <summary>
        /// Declare whether a BLiTTER is fitted (Mega ST onward). When set, the
        /// decoder acknowledges the <c>$FF8A00-$FF8A3F</c> register window so TOS's
        /// blitter probe succeeds and GEM routes blits through it; when clear (a
        /// plain ST) the window bus-errors and TOS records "no blitter".
        /// </summary>
        /// <param name="present"><see langword="true"/> on a blitter-equipped model.</param>
        public void SetBlitterPresent(bool present)
        {
            _blitterPresent = present;
        }

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Translate(uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
        {
            space = 0;
            uint a = virtualAddr & AddressMask;

            // Reset-vector boot overlay — $0-$7 read from the ROM header.
            if (a <= 0x7 && _romPresent)
            {
                physicalAddr = _romBase + a;
                fault = TranslationFault.None;
                return true;
            }

            // DRAM address window ($000000-$3FFFFF). The ST MMU drives the whole
            // 4 MB DRAM space; $FF8001 only selects which rows are POPULATED.
            // Populated rows are RAM (handled here when a < the configured size);
            // unpopulated rows FLOAT — they read back open bus and silently drop
            // writes, and crucially they do NOT bus-error. TOS sizes RAM by
            // writing a pattern and reading it back (a populated row matches; an
            // unpopulated row floats and mismatches); a bus error here would break
            // that sizing loop (ROM+0x13E memory test). So every address below
            // $400000 translates identity — real RAM if it falls in a populated
            // bank, otherwise space 0 returns its open-bus default and discards
            // the write.
            //
            // (Reference behaviour: the $000000-$3FFFFF window is a RAM/Void bank,
            // never a bus-error bank — float reads return the last data-bus value
            // rather than a fixed byte; modelling that exact float value is a
            // refinement, the open-bus default suffices for the write-readback
            // mismatch TOS depends on.)
            if (a < RamAreaTop)
            {
                physicalAddr = a;
                fault = TranslationFault.None;
                return true;
            }

            // Cartridge window — acknowledged (device returns $FF when empty).
            if (a >= CartridgeStart && a <= CartridgeEnd)
            {
                physicalAddr = a;
                fault = TranslationFault.None;
                return true;
            }

            // TOS ROM window.
            if (_romPresent && a >= _romBase && a < _romEndExclusive)
            {
                physicalAddr = a;
                fault = TranslationFault.None;
                return true;
            }

            // I-O region — device registers + documented void addresses acknowledge;
            // everything else (blitter on a plain ST, unassigned I-O) bus-errors.
            if (a >= IoStart)
            {
                // The BLiTTER window is acknowledged only on a blitter-equipped
                // model (Mega ST onward); on a plain ST it falls through to the
                // bus-error below so TOS's probe records "no blitter".
                if (IsIoTolerated(a) || (_blitterPresent && a >= BlitterStart && a <= BlitterEnd))
                {
                    physicalAddr = a;
                    fault = TranslationFault.None;
                    return true;
                }
                physicalAddr = 0;
                fault = TranslationFault.BusError;
                return false;
            }

            // Address-space gaps ($400000..romBase-1 outside the cartridge,
            // romEnd..$FF7FFF) — bus error.
            physicalAddr = 0;
            fault = TranslationFault.BusError;
            return false;
        }

        /// <inheritdoc/>
        public bool TranslateAtContext(uint virtualAddr, AccessKind kind, int sideChannel, int contextOverride,
            out uint physicalAddr, out int space, out TranslationFault fault)
            => Translate(virtualAddr, kind, sideChannel, out physicalAddr, out space, out fault);

        /// <inheritdoc/>
        public bool TestAddress(uint virtualAddr, AccessKind kind, int sideChannel,
            out uint physicalAddr, out int space, out TranslationFault fault)
            => Translate(virtualAddr, kind, sideChannel, out physicalAddr, out space, out fault);

        /// <inheritdoc/>
        public void Flush(FlushScope scope, int context, uint virtualAddr)
        {
            // No TLB — identity translation with a fixed region map. Nothing to flush.
        }

        /// <inheritdoc/>
        public void Reset()
        {
            // Region map is fixed (DRAM size + ROM base); reset clears nothing.
            // The ROM registration survives reset (the ROM is still installed).
        }

        /// <inheritdoc/>
        public event MemoryAccessedHandler? VirtualMemoryAccessed;

        /// <summary>
        /// Raise <see cref="VirtualMemoryAccessed"/> for virtual-address
        /// watchpoints. Not wired into the hot path yet (the ST has no virtual
        /// watchpoints today), but kept as the single raise site so a future
        /// watchpoint integration has one place to call — and so the event has a
        /// real use without a CS0067 suppression.
        /// </summary>
        /// <param name="address">Virtual address of the access.</param>
        /// <param name="space">Bus space (always 0 on the ST).</param>
        /// <param name="value">Byte transferred.</param>
        /// <param name="isWrite">True for a write, false for a read.</param>
        /// <param name="deviceName">Diagnostic device name.</param>
        /// <param name="accessType">Access classification.</param>
        internal void RaiseVirtualMemoryAccessed(uint address, int space, byte value, bool isWrite, string deviceName, MemoryAccessType accessType)
            => VirtualMemoryAccessed?.Invoke(address, space, value, isWrite, deviceName, accessType);

        /// <summary>
        /// True when <paramref name="a"/> (already known to be in <c>$FF8000-$FFFFFF</c>)
        /// falls inside a tolerated I-O sub-range (device register window or
        /// documented void address). Linear scan over <see cref="IoToleratedRanges"/>
        /// — a handful of pairs, no allocation.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool IsIoTolerated(uint a)
        {
            for (int i = 0; i < IoToleratedRanges.Length; i += 2)
            {
                if (a >= IoToleratedRanges[i] && a <= IoToleratedRanges[i + 1])
                {
                    return true;
                }
            }
            return false;
        }
    }
}
