//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.MOS6502;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// The Apple II family members this machine can emulate. Each maps to an
    /// <see cref="AppleIIModelConfig"/> that drives the CPU variant, the video
    /// rendering model, soft-switch behaviour, keyboard capabilities, memory
    /// size, and the ROM file sets.
    /// </summary>
    public enum AppleIIModel
    {
        /// <summary>Apple ][ (1977) — 6502, Integer BASIC + non-autostart Monitor, uppercase-only, no IIe memory management.</summary>
        AppleII,

        /// <summary>Apple ][+ (1979) — 6502, Applesoft + Autostart Monitor, uppercase-only, 48K + optional 16K Language Card.</summary>
        AppleIIPlus,

        /// <summary>Apple ][ J-Plus — Japanese ][+ with a katakana character ROM selected by annunciator 2 (AN2).</summary>
        AppleIIJPlus,

        /// <summary>Apple //e (1983) — 6502, 16K ROM, 128K (main + aux), lowercase + alt-charset but NO MouseText, full keyboard.</summary>
        AppleIIe,

        /// <summary>Enhanced Apple //e (1985) — 65C02, enhanced 16K ROM, lowercase + MouseText, double-hi-res, full keyboard.</summary>
        AppleIIeEnhanced,

        /// <summary>A clone (Pravetz, Unitron, …). Generic IIe-class base; supply the system + character ROM via overrides.</summary>
        Clone,
    }

    /// <summary>
    /// The video-rendering personality of a machine. Drives how
    /// <see cref="AppleIIDisplay"/> maps text screen codes to glyphs, inverse,
    /// flash, MouseText, and the alternate character set.
    /// </summary>
    public enum AppleIIVideoModel
    {
        /// <summary>Original ][ / ][+ : $00-$3F inverse, $40-$7F flash, $80-$FF normal; uppercase-only ROM; no alternate character set.</summary>
        II,

        /// <summary>][ J-Plus : like <see cref="II"/> but annunciator 2 (AN2) chooses the half of the character ROM: on ($C05D, the state after a reset) Latin only, off ($C05C) katakana for $00-$7F.</summary>
        JPlus,

        /// <summary>//e (unenhanced) : alternate character set adds lowercase; $40-$5F in alt mode is INVERSE (no MouseText).</summary>
        IIe,

        /// <summary>Enhanced //e : alternate character set adds lowercase AND MouseText at $40-$5F.</summary>
        IIeEnhanced,
    }

    /// <summary>
    /// Immutable per-model configuration. Built once from <see cref="AppleIIModelConfigs.For(AppleIIModel)"/>
    /// and consumed by the machine constructor to wire the CPU, display, soft
    /// switches, keyboard, and ROM slots correctly for the chosen variant.
    /// </summary>
    public sealed class AppleIIModelConfig
    {
        /// <summary>The model this config describes.</summary>
        public AppleIIModel Model { get; }

        /// <summary>Human-readable name for catalogue / window title.</summary>
        public string DisplayName { get; }

        /// <summary>6502 silicon variant — NMOS for everything except the Enhanced //e (65C02).</summary>
        public CpuLevel6502 Cpu { get; }

        /// <summary>Video-rendering personality.</summary>
        public AppleIIVideoModel Video { get; }

        /// <summary>
        /// When <c>true</c> the IIe memory-management soft switches are live:
        /// the <c>$C000-$C00F</c> control pairs (80STORE / RAMRD / RAMWRT /
        /// ALTZP / INTCXROM / SLOTC3ROM / 80COL / ALTCHAR) and the
        /// <c>$C010-$C01F</c> status-bit reads. On the original ][ / ][+ these
        /// don't exist (the addresses float), so the flag is <c>false</c>.
        /// </summary>
        public bool IIeMemoryManagement { get; }

        /// <summary>When <c>true</c> the keyboard delivers lowercase letters (//e). On ][ / ][+ letters fold to uppercase.</summary>
        public bool AllowLowercase { get; }

        /// <summary>When <c>true</c> the four arrow keys, Delete, and the Open/Solid-Apple keys are meaningful (//e). On ][ / ][+ only ←/→ exist.</summary>
        public bool FullKeyboard { get; }

        /// <summary>When <c>true</c> the machine has 64K of auxiliary RAM (128K total, //e). On ][ / ][+ aux RAM is absent.</summary>
        public bool HasAuxMemory { get; }

        /// <summary>Candidate system-ROM filenames (first match wins), for the <c>system</c> ROM slot.</summary>
        public string[] SystemRomFiles { get; }

        /// <summary>Accepted system-ROM image sizes in bytes.</summary>
        public int[] SystemRomSizes { get; }

        /// <summary>Candidate character / video-ROM filenames, for the optional <c>video</c> ROM slot.</summary>
        public string[] VideoRomFiles { get; }

        /// <summary>Accepted character-ROM image sizes in bytes (2 KB primary-only, 4 KB primary + alternate).</summary>
        public int[] VideoRomSizes { get; }

        /// <summary>Construct an immutable model config.</summary>
        public AppleIIModelConfig(
            AppleIIModel model,
            string displayName,
            CpuLevel6502 cpu,
            AppleIIVideoModel video,
            bool iieMemoryManagement,
            bool allowLowercase,
            bool fullKeyboard,
            bool hasAuxMemory,
            string[] systemRomFiles,
            int[] systemRomSizes,
            string[] videoRomFiles,
            int[] videoRomSizes)
        {
            Model = model;
            DisplayName = displayName;
            Cpu = cpu;
            Video = video;
            IIeMemoryManagement = iieMemoryManagement;
            AllowLowercase = allowLowercase;
            FullKeyboard = fullKeyboard;
            HasAuxMemory = hasAuxMemory;
            SystemRomFiles = systemRomFiles ?? Array.Empty<string>();
            SystemRomSizes = systemRomSizes ?? Array.Empty<int>();
            VideoRomFiles = videoRomFiles ?? Array.Empty<string>();
            VideoRomSizes = videoRomSizes ?? Array.Empty<int>();
        }
    }

    /// <summary>
    /// The per-model configuration table. One entry per <see cref="AppleIIModel"/>.
    /// </summary>
    public static class AppleIIModelConfigs
    {
        // Character / video ROM candidate names shared by the IIe-class models.
        // The enhanced US ROM (342-0265-A) carries lowercase + MouseText; the
        // unenhanced US ROM (342-0133) carries lowercase but no MouseText.
        private static readonly string[] IIeVideoFiles =
        {
            "APPLE2E_VIDEO.ROM", "apple2e_video.rom",
            "342-0265-A.bin", "342-0265.bin", "3420265A.bin",
            "342-0133.bin", "3420133.bin",
        };

        // Uppercase-only character generator for the ][ / ][+ (no lowercase).
        private static readonly string[] ClassicVideoFiles =
        {
            "a2.chr", "341-0036.chr", "3410036.bin",
            "APPLE2E_VIDEO.ROM",  // tolerated fallback so a IIe char ROM still renders $00-$7F.
        };

        private static readonly int[] VideoSizes = { 0x0800, 0x1000 };

        /// <summary>Resolve the configuration for <paramref name="model"/>.</summary>
        /// <param name="model">The Apple II family member.</param>
        /// <returns>The immutable config describing that model.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown for an unknown model.</exception>
        public static AppleIIModelConfig For(AppleIIModel model)
        {
            switch (model)
            {
                case AppleIIModel.AppleII:
                    return new AppleIIModelConfig(
                        model, "Apple ][", CpuLevel6502.NMOS, AppleIIVideoModel.II,
                        iieMemoryManagement: false, allowLowercase: false, fullKeyboard: false, hasAuxMemory: false,
                        systemRomFiles: new[] { "apple2o.rom", "apple2.rom", "appleII.rom", "intbasic.rom" },
                        systemRomSizes: new[] { 0x0800, 0x2800, 0x3000 },
                        videoRomFiles: ClassicVideoFiles, videoRomSizes: VideoSizes);

                case AppleIIModel.AppleIIPlus:
                    return new AppleIIModelConfig(
                        model, "Apple ][+", CpuLevel6502.NMOS, AppleIIVideoModel.II,
                        iieMemoryManagement: false, allowLowercase: false, fullKeyboard: false, hasAuxMemory: false,
                        systemRomFiles: new[] { "apple.rom", "apple2plus.rom", "appleII+.rom", "appleii+.rom", "apple2p.rom" },
                        systemRomSizes: new[] { 0x2800, 0x3000 },
                        videoRomFiles: ClassicVideoFiles, videoRomSizes: VideoSizes);

                case AppleIIModel.AppleIIJPlus:
                    return new AppleIIModelConfig(
                        model, "Apple ][ J-Plus", CpuLevel6502.NMOS, AppleIIVideoModel.JPlus,
                        iieMemoryManagement: false, allowLowercase: false, fullKeyboard: false, hasAuxMemory: false,
                        systemRomFiles: new[] { "apple2jp.rom", "a2jp.rom", "apple.rom" },
                        systemRomSizes: new[] { 0x2800, 0x3000 },
                        videoRomFiles: new[] { "a2jp.chr", "apple2jp.chr", "3410070.bin" }, videoRomSizes: VideoSizes);

                case AppleIIModel.AppleIIe:
                    return new AppleIIModelConfig(
                        model, "Apple //e", CpuLevel6502.NMOS, AppleIIVideoModel.IIe,
                        iieMemoryManagement: true, allowLowercase: true, fullKeyboard: true, hasAuxMemory: true,
                        systemRomFiles: new[] { "apple2eu.rom", "apple2e.rom", "APPLE2E.ROM", "appleIIe.rom" },
                        systemRomSizes: new[] { 0x4000, 0x8000 },
                        videoRomFiles: IIeVideoFiles, videoRomSizes: VideoSizes);

                case AppleIIModel.AppleIIeEnhanced:
                    return new AppleIIModelConfig(
                        model, "Enhanced Apple //e", CpuLevel6502.CMOS_65C02, AppleIIVideoModel.IIeEnhanced,
                        iieMemoryManagement: true, allowLowercase: true, fullKeyboard: true, hasAuxMemory: true,
                        systemRomFiles: new[] { "apple2e.rom", "APPLE2E.ROM", "apple2ee.rom", "appleIIe.rom" },
                        systemRomSizes: new[] { 0x4000, 0x8000 },
                        videoRomFiles: IIeVideoFiles, videoRomSizes: VideoSizes);

                case AppleIIModel.Clone:
                    // Generic IIe-class base; the user supplies system + char ROM
                    // via the ROMs folder or --rom:<slot>=<path> overrides.
                    return new AppleIIModelConfig(
                        model, "Apple II Clone", CpuLevel6502.NMOS, AppleIIVideoModel.IIe,
                        iieMemoryManagement: true, allowLowercase: true, fullKeyboard: true, hasAuxMemory: true,
                        systemRomFiles: new[] { "apple2e.rom", "APPLE2E.ROM", "apple.rom", "clone.rom" },
                        systemRomSizes: new[] { 0x0800, 0x2800, 0x3000, 0x4000, 0x8000 },
                        videoRomFiles: IIeVideoFiles, videoRomSizes: VideoSizes);

                default:
                    throw new ArgumentOutOfRangeException(nameof(model), model, "Unknown Apple II model.");
            }
        }

        /// <summary>Parse a <c>--model=</c> value (case-insensitive; accepts a few aliases) into an <see cref="AppleIIModel"/>.</summary>
        /// <param name="text">The textual model name.</param>
        /// <param name="model">The parsed model on success.</param>
        /// <returns><c>true</c> when <paramref name="text"/> matched a known model.</returns>
        public static bool TryParse(string text, out AppleIIModel model)
        {
            model = AppleIIModel.AppleIIPlus;
            if (string.IsNullOrWhiteSpace(text)) return false;
            switch (text.Trim().ToLowerInvariant().Replace(" ", "").Replace("-", "").Replace("_", ""))
            {
                case "ii": case "appleii": case "2": case "original": model = AppleIIModel.AppleII; return true;
                case "ii+": case "iiplus": case "appleiiplus": case "2plus": case "plus": model = AppleIIModel.AppleIIPlus; return true;
                case "iijplus": case "jplus": case "appleiijplus": case "japan": model = AppleIIModel.AppleIIJPlus; return true;
                case "iie": case "appleiie": case "e": model = AppleIIModel.AppleIIe; return true;
                case "iieenhanced": case "enhanced": case "appleiieenhanced": case "enhancediie": model = AppleIIModel.AppleIIeEnhanced; return true;
                case "clone": model = AppleIIModel.Clone; return true;
                default: return false;
            }
        }
    }
}
