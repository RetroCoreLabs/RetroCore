//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.ZXSpectrum
{
    /// <summary>
    /// Per-variant hardware configuration — the single table that drives every
    /// within-family difference (RAM size, clock, sound, paging, reset button,
    /// ROM image set). This is what makes adding a new model a one-row change.
    /// </summary>
    public readonly struct ZXSpectrumConfig
    {
        /// <summary>The variant this config describes.</summary>
        public ZXSpectrumVariant Variant { get; }

        /// <summary>RAM size in KB (16 / 48 / 128).</summary>
        public int RamSizeKB { get; }

        /// <summary>CPU clock in Hz (3_500_000 on 48K-class, 3_546_900 on 128K-class).</summary>
        public uint ClockHz { get; }

        /// <summary>True when the variant has the AY-3-8912 sound chip (128K-class).</summary>
        public bool HasAy { get; }

        /// <summary>True when the variant has $7FFD bank paging (128K-class).</summary>
        public bool HasBankPaging { get; }

        /// <summary>True when the variant has the +2A/+3 second paging port $1FFD.</summary>
        public bool HasPlus3Paging { get; }

        /// <summary>True when the case has a dedicated reset button (Spectrum+, 128, +2, +2A, +3).</summary>
        public bool HasResetButton { get; }

        /// <summary>
        /// Gets a value indicating whether this variant is built. Every variant is.
        /// </summary>
        public bool IsSupported { get; }

        /// <summary>Human-readable model name for UI / diagnostics.</summary>
        public string DisplayName { get; }

        private ZXSpectrumConfig(ZXSpectrumVariant variant, int ramSizeKB, uint clockHz, bool hasAy,
            bool hasBankPaging, bool hasPlus3Paging, bool hasResetButton, bool isSupported, string displayName)
        {
            Variant = variant;
            RamSizeKB = ramSizeKB;
            ClockHz = clockHz;
            HasAy = hasAy;
            HasBankPaging = hasBankPaging;
            HasPlus3Paging = hasPlus3Paging;
            HasResetButton = hasResetButton;
            IsSupported = isSupported;
            DisplayName = displayName;
        }

        /// <summary>
        /// Gets a value indicating whether the case has the two joystick sockets built in (+2, +2A,
        /// +3). They are wired like a ZX Interface 2: JOYSTICK 1 reads as the keys 6 to 0 and
        /// JOYSTICK 2 as the keys 1 to 5 (+3 manual, chapters 8 and 10).
        /// </summary>
        /// <remarks>
        /// <para><b>The +2</b></para>
        /// "ZX Spectrum +2" manual (Amstrad, 1986), chapter 8 part 23, page 139: "IN 63486 reads the half-row 1 to 5
        /// (and JOYSTICK 2)", "IN 61438 reads the half-row 0 to 6 (and JOYSTICK 1)", "For JOYSTICK 1, bit 0 is fire,
        /// bit 1 is up, bit 2 is down, bit 3 is right and bit 4 is left. For JOYSTICK 2, bit 0 is left, bit 1 is right,
        /// bit 2 is down, bit 3 is up and bit 4 is fire." Page 197: "the +2's joystick circuitry is designed to work
        /// exactly like the Interface Two". The circuit diagram of the "Spectrum +2 Service Manual" (Amstrad), page 6,
        /// has one chip for both sockets (IC1, Amstrad 40057) on the address lines A0, A11 and A12 and the data lines
        /// D0 to D4.
        /// <para><b>The +3 manual</b></para>
        /// The +3 manual's chapter 8 address table labels the half-row $F7FE (keys 1 to 5) "and
        /// JOYSTICK 1" and $EFFE (keys 6 to 0) "and JOYSTICK 2", the other way round from its own bit
        /// lists in the same chapter and from the ZX Interface 2 manual. The bit lists, chapter 10
        /// ("designed to work exactly like the Interface Two") and the Interface 2 manual agree, so
        /// those are followed.
        /// </remarks>
        public bool HasJoystickSockets =>
            Variant == ZXSpectrumVariant.SpectrumPlus2 || Variant == ZXSpectrumVariant.SpectrumPlus2A || Variant == ZXSpectrumVariant.SpectrumPlus3;

        /// <summary>True for 128K-class machines (128 / +2 / +2A / +3).</summary>
        public bool IsAtLeast128K => RamSizeKB >= 128;

        /// <summary>
        /// Gets the name of the ROM slot that holds ROM 0, the editor and menu ROM, of a machine with paging; null on a
        /// machine with one ROM.
        /// </summary>
        /// <remarks>
        /// The +2 has slots of its own, so its two ROM files are kept apart from the 128's. "Firmware: 48K Spectrum
        /// BASIC (compatibility mode), 128K enhanced Spectrum BASIC with full screen editor and menu driven command
        /// system, Calculator, Single-key program loading system" ("Spectrum +2 Service Manual", Amstrad, page 2); "the
        /// ROM is a single 32K device ... which is treated by the system as two 16K chips" ("ZX Spectrum +2" manual,
        /// page 166). How the bytes differ from the 128's ROMs is in none of the two manuals.
        /// </remarks>
        public string? EditorRomSlot
        {
            get
            {
                switch (Variant)
                {
                    case ZXSpectrumVariant.Spectrum128: return "editor128";
                    case ZXSpectrumVariant.SpectrumPlus2: return "editorplus2";
                    case ZXSpectrumVariant.SpectrumPlus2A: return "editorplus2a";
                    case ZXSpectrumVariant.SpectrumPlus3: return "editorplus3";
                    default: return null;
                }
            }
        }

        /// <summary>
        /// Gets the name of the ROM slot that holds the 48 BASIC ROM of a machine with paging (ROM 1 on a 128 and a +2,
        /// ROM 3 on a +2A and a +3); null on a machine with one ROM.
        /// </summary>
        public string? BasicRomSlot
        {
            get
            {
                switch (Variant)
                {
                    case ZXSpectrumVariant.Spectrum128: return "basic128";
                    case ZXSpectrumVariant.SpectrumPlus2: return "basicplus2";
                    case ZXSpectrumVariant.SpectrumPlus2A: return "basicplus2a";
                    case ZXSpectrumVariant.SpectrumPlus3: return "basicplus3";
                    default: return null;
                }
            }
        }

        /// <summary>
        /// Gets the names of the four ROM slots of a +2A or a +3, in the order of the ROM numbers; null on every other
        /// model.
        /// </summary>
        /// <remarks>
        /// "ROM 0: 128k editor, menu system and self-test program, ROM 1: 128k syntax checker, ROM 2: +3DOS, ROM 3:
        /// 48 BASIC" (comp.sys.sinclair FAQ, "128K ZX Spectrum Reference", section "ZX Spectrum +2A / +3"). "ROM
        /// 64 Kbytes (accessed as 4 x 16K pages)" ("Spectrum +3 Service Manual", Amstrad, PDF page 2).
        /// </remarks>
        public string[]? Plus3RomSlots
        {
            get
            {
                switch (Variant)
                {
                    case ZXSpectrumVariant.SpectrumPlus2A: return new[] { "editorplus2a", "syntaxplus2a", "dosplus2a", "basicplus2a" };
                    case ZXSpectrumVariant.SpectrumPlus3: return new[] { "editorplus3", "syntaxplus3", "dosplus3", "basicplus3" };
                    default: return null;
                }
            }
        }

        /// <summary>
        /// Gets a value indicating whether the machine has the disk controller and the 3 inch drive: the +3 alone.
        /// The +2A is the same board without them.
        /// </summary>
        public bool HasDiskDrive => Variant == ZXSpectrumVariant.SpectrumPlus3;

        /// <summary>The config-id strings the host catalogue / CLI accept.</summary>
        public static string[] ValidConfigIds => new[]
        {
            "16k", "48k", "+", "plus", "128k", "128", "+2", "+2a", "+3"
        };

        /// <summary>Map a config-id string to a variant. Case-insensitive. Throws <see cref="ArgumentException"/> on an unknown id.</summary>
        /// <param name="configId">One of <see cref="ValidConfigIds"/>.</param>
        public static ZXSpectrumVariant ParseConfigId(string configId)
        {
            string id = (configId ?? string.Empty).Trim().ToLowerInvariant();
            switch (id)
            {
                case "16k": return ZXSpectrumVariant.Spectrum16K;
                case "48k": case "48": case "": return ZXSpectrumVariant.Spectrum48K;
                case "+": case "plus": case "48+": return ZXSpectrumVariant.SpectrumPlus;
                case "128k": case "128": return ZXSpectrumVariant.Spectrum128;
                case "+2": case "2": return ZXSpectrumVariant.SpectrumPlus2;
                case "+2a": case "2a": return ZXSpectrumVariant.SpectrumPlus2A;
                case "+3": case "3": return ZXSpectrumVariant.SpectrumPlus3;
                default:
                    throw new ArgumentException($"Unknown ZX Spectrum config id '{configId}'. Valid: {string.Join(", ", ValidConfigIds)}", nameof(configId));
            }
        }

        /// <summary>
        /// The hardware configuration for a variant. This is the single per-model
        /// table — add a case here to introduce a new variant.
        /// </summary>
        public static ZXSpectrumConfig ForVariant(ZXSpectrumVariant variant)
        {
            // 48K PAL = 3.5 MHz; 128K = 3.5469 MHz (PAL colour-subcarrier divisor).
            const uint Clock48K = 3_500_000;
            const uint Clock128K = 3_546_900;

            switch (variant)
            {
                case ZXSpectrumVariant.Spectrum48K:
                    return new ZXSpectrumConfig(variant, 48, Clock48K, hasAy: false,
                        hasBankPaging: false, hasPlus3Paging: false, hasResetButton: false,
                        isSupported: true, "ZX Spectrum 48K");

                case ZXSpectrumVariant.SpectrumPlus:
                    // Electrically the 48K — only the case + plastic keyboard + reset button differ.
                    return new ZXSpectrumConfig(variant, 48, Clock48K, hasAy: false,
                        hasBankPaging: false, hasPlus3Paging: false, hasResetButton: true,
                        isSupported: true, "ZX Spectrum+");

                case ZXSpectrumVariant.Spectrum128:
                    return new ZXSpectrumConfig(variant, 128, Clock128K, hasAy: true,
                        hasBankPaging: true, hasPlus3Paging: false, hasResetButton: true,
                        isSupported: true, "ZX Spectrum 128");

                case ZXSpectrumVariant.Spectrum16K:
                    // The 48K with memory at $4000 to $7FFF only. The comp.sys.sinclair FAQ has one page for both
                    // ("16K / 48K ZX Spectrum Reference"), with one set of timings.
                    return new ZXSpectrumConfig(variant, 16, Clock48K, hasAy: false,
                        hasBankPaging: false, hasPlus3Paging: false, hasResetButton: false,
                        isSupported: true, "ZX Spectrum 16K");

                case ZXSpectrumVariant.SpectrumPlus2:
                    // "Z80A running at 3.54690 MHz", "RAM 128 Kbytes, ROM 32 Kbytes", "Three voices tone and/or
                    // noise" ("Spectrum +2 Service Manual", Amstrad, page 2). Paging as the 128: "ZX Spectrum +2"
                    // manual, page 166. Timing as the 128: the comp.sys.sinclair FAQ, "128K ZX Spectrum Reference",
                    // gives one set for "The ZX Spectrum 128K / +2" (228 T-states a line, 311 lines, 70908 a frame).
                    // The RESET button is "at the left side of the +2" (manual, page 18).
                    return new ZXSpectrumConfig(variant, 128, Clock128K, hasAy: true,
                        hasBankPaging: true, hasPlus3Paging: false, hasResetButton: true,
                        isSupported: true, "ZX Spectrum +2");

                case ZXSpectrumVariant.SpectrumPlus2A:
                case ZXSpectrumVariant.SpectrumPlus3:
                    // "RAM 128 Kbytes (accessed as 8 x 16K pages), ROM 64 Kbytes (accessed as 4 x 16K pages)", "Z80A
                    // running at 3.54690 MHz", "Three voices" ("Spectrum +3 Service Manual", Amstrad, PDF page 2).
                    // Lines and frames as the 128: "The +2A/+3 share the same timing information, sound chip, etc as
                    // the 128K/+2 machines" (comp.sys.sinclair FAQ, "128K ZX Spectrum Reference"). The RESET button is
                    // in the +3 manual, chapter 2. The +2A is taken as the +3 without the disk controller and drive:
                    // the two share one service manual and one set of ROMs.
                    return new ZXSpectrumConfig(variant, 128, Clock128K, hasAy: true,
                        hasBankPaging: true, hasPlus3Paging: true, hasResetButton: true,
                        isSupported: true, variant == ZXSpectrumVariant.SpectrumPlus3 ? "ZX Spectrum +3" : "ZX Spectrum +2A");

                default:
                    throw new ArgumentOutOfRangeException(nameof(variant), variant, "Unhandled ZX Spectrum variant");
            }
        }
    }
}
