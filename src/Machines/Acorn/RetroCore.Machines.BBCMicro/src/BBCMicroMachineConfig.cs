//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.BBCMicro
{
    /// <summary>
    /// The members of the BBC Micro family this package knows about. All five are
    /// config-driven variants of the same machine class and are fully wired: Model A /
    /// Model B (flat RAM), Model B+ 64K / 128K (shadow + private + sideways RAM), and
    /// the Master 128 (CMOS 65C02 + ACCCON shadow/Hazel paging + CMOS/RTC).
    /// </summary>
    public enum BBCMicroMachineVariant
    {
        /// <summary>1981 Model A — 16 KB RAM, OS 1.20, no user-port VIA. Derivable from Model B.</summary>
        ModelA,

        /// <summary>1981 Model B — 32 KB RAM, OS 1.20, system + user VIA, 16 sideways ROM sockets. The default / regression-gate variant.</summary>
        ModelB,

        /// <summary>1985 Model B+ 64K — 64 KB RAM with shadow-screen paging (12 KB shadow screen bank + 12 KB private RAM, paged by $FE34 + ROMSEL bit 7). Supported.</summary>
        ModelBPlus64,

        /// <summary>1985 Model B+ 128K — the B+ 64K plus 64 KB of sideways RAM (4 writable 16 KB banks at 0, 1, 12, 13). Supported.</summary>
        ModelBPlus128,

        /// <summary>1986 Master 128 — 65C02, 128 KB, MOS 3.20, ACCCON paging (shadow + Hazel FS-RAM), integral ADFS + Terminal/Edit/View ROMs, HD146818 CMOS RAM + real-time clock. Supported.</summary>
        Master128
    }

    /// <summary>
    /// Immutable per-variant configuration for a BBC Micro machine instance: the
    /// variant identity, its RAM size, and whether the current package supports
    /// booting it.
    /// </summary>
    public readonly struct BBCMicroMachineConfig
    {
        /// <summary>Which family member this configuration describes.</summary>
        public BBCMicroMachineVariant Variant { get; }

        /// <summary>Installed main RAM in bytes (16 KB Model A, 32 KB Model B).</summary>
        public uint RamSizeBytes { get; }

        /// <summary>True when this package can actually build and boot the variant (Model A / Model B in v1).</summary>
        public bool IsSupportedInV1 { get; }

        /// <summary>Human-readable variant name for diagnostics / UI.</summary>
        public string DisplayName { get; }

        private BBCMicroMachineConfig(BBCMicroMachineVariant variant, uint ramSizeBytes, bool supportedInV1, string displayName)
        {
            Variant = variant;
            RamSizeBytes = ramSizeBytes;
            IsSupportedInV1 = supportedInV1;
            DisplayName = displayName;
        }

        /// <summary>The highest RAM address (inclusive) of the contiguous main RAM region — RAM spans <c>0x0000</c>..this.</summary>
        public uint RamEndAddress => RamSizeBytes - 1;

        /// <summary>
        /// Map a config id string (as passed to the machine constructor or
        /// <c>machine.start &lt;id&gt;</c>) to a variant. Accepts "a", "b", "b+",
        /// "master" (case-insensitive). Unknown ids throw.
        /// </summary>
        /// <param name="configId">The variant id.</param>
        /// <returns>The matching <see cref="BBCMicroMachineVariant"/>.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="configId"/> is not a recognised variant id.</exception>
        public static BBCMicroMachineVariant ParseConfigId(string configId)
        {
            switch ((configId ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "a": return BBCMicroMachineVariant.ModelA;
                case "b": return BBCMicroMachineVariant.ModelB;
                case "b+":
                case "b+64":
                case "bplus": return BBCMicroMachineVariant.ModelBPlus64;
                case "b+128":
                case "bplus128": return BBCMicroMachineVariant.ModelBPlus128;
                case "master":
                case "master128": return BBCMicroMachineVariant.Master128;
                default:
                    throw new ArgumentException($"Unknown BBC Micro config id '{configId}' (expected a, b, b+, b+128, master).", nameof(configId));
            }
        }

        /// <summary>Build the configuration record for a given variant.</summary>
        /// <param name="variant">The family member.</param>
        /// <returns>The immutable per-variant configuration.</returns>
        public static BBCMicroMachineConfig ForVariant(BBCMicroMachineVariant variant)
        {
            switch (variant)
            {
                case BBCMicroMachineVariant.ModelA:
                    return new BBCMicroMachineConfig(variant, 16u * 1024u, supportedInV1: true, "BBC Micro Model A");
                case BBCMicroMachineVariant.ModelB:
                    return new BBCMicroMachineConfig(variant, 32u * 1024u, supportedInV1: true, "BBC Micro Model B");
                case BBCMicroMachineVariant.ModelBPlus64:
                    // 64 KB with shadow-screen + private-RAM paging (BbcBPlusMemory).
                    return new BBCMicroMachineConfig(variant, 64u * 1024u, supportedInV1: true, "BBC Micro Model B+ 64K");
                case BBCMicroMachineVariant.ModelBPlus128:
                    // B+ 64K paging + 64 KB sideways RAM (banks 0, 1, 12, 13).
                    return new BBCMicroMachineConfig(variant, 128u * 1024u, supportedInV1: true, "BBC Micro Model B+ 128K");
                case BBCMicroMachineVariant.Master128:
                    // 65C02 + 128 KB + ACCCON shadow/Hazel paging + CMOS/RTC.
                    return new BBCMicroMachineConfig(variant, 128u * 1024u, supportedInV1: true, "BBC Master 128");
                default:
                    throw new ArgumentOutOfRangeException(nameof(variant), variant, "Unhandled BBC Micro variant.");
            }
        }
    }
}
