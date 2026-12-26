//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.MCS51
{
    /// <summary>
    /// The members of the MCS-51 family this core emulates.
    /// </summary>
    /// <remarks>
    /// Source: Intel, "MCS-51 Microcontroller Family User's Manual", 272383-002, February 1994,
    /// chapter 3 "Hardware Description of the 8051, 8052 and 80C51", page 3-3 (the family
    /// members) and page 3-27 (the CHMOS power-saving modes). The ROMless parts (8031, 8032,
    /// 80C31) are the same cores with the EA pin tied low; set
    /// <see cref="Mcs51Cpu.ExternalAccessPinLow"/> for them.
    /// </remarks>
    public enum Mcs51Variant
    {
        /// <summary>
        /// The HMOS 8051: 128 bytes of internal RAM, 4 KB internal program ROM, timers 0 and 1,
        /// five interrupt sources. PCON holds only SMOD.
        /// </summary>
        I8051,

        /// <summary>
        /// The HMOS 8052: 256 bytes of internal RAM (the upper 128 reached only indirectly),
        /// 8 KB internal program ROM, and timer 2 with its sixth interrupt source.
        /// </summary>
        I8052,

        /// <summary>
        /// The CHMOS 80C51: an 8051 with the Idle and Power Down modes in PCON.
        /// </summary>
        I80C51,

        /// <summary>
        /// The CHMOS 80C52: an 8052 with the Idle and Power Down modes in PCON.
        /// </summary>
        I80C52,
    }

    /// <summary>
    /// The facts about one family member that the core needs: RAM size, internal ROM size,
    /// whether it has timer 2, and whether PCON has the power-saving bits.
    /// </summary>
    public sealed class Mcs51VariantProfile
    {
        /// <summary>
        /// Build a profile. Use <see cref="Resolve"/> to get the profile of a family member.
        /// </summary>
        /// <param name="variant">
        /// The family member.
        /// </param>
        /// <param name="internalRamSize">
        /// Bytes of internal data RAM: 128 or 256.
        /// </param>
        /// <param name="internalRomSize">
        /// Bytes of internal program ROM.
        /// </param>
        /// <param name="hasTimer2">
        /// True for the 8052 family.
        /// </param>
        /// <param name="hasPowerModes">
        /// True for the CHMOS parts (Idle and Power Down in PCON).
        /// </param>
        private Mcs51VariantProfile(Mcs51Variant variant, int internalRamSize, int internalRomSize, bool hasTimer2, bool hasPowerModes)
        {
            Variant = variant;
            InternalRamSize = internalRamSize;
            InternalRomSize = internalRomSize;
            HasTimer2 = hasTimer2;
            HasPowerModes = hasPowerModes;
        }

        /// <summary>
        /// The family member this profile describes.
        /// </summary>
        public Mcs51Variant Variant { get; }

        /// <summary>
        /// Bytes of internal data RAM. 128 on the 8051 (00h-7Fh), 256 on the 8052, where
        /// 80h-FFh is reached only by indirect addressing and the stack (manual pages 1-8 and 1-9).
        /// </summary>
        public int InternalRamSize { get; }

        /// <summary>
        /// Bytes of internal program ROM: 4096 on the 8051, 8192 on the 8052. With EA high,
        /// program fetches below this address are internal and fetches at or above it go to
        /// external program memory (manual page 3-9).
        /// </summary>
        public int InternalRomSize { get; }

        /// <summary>
        /// True when the part has timer 2 (T2CON, RCAP2L, RCAP2H, TL2, TH2, interrupt 002Bh).
        /// </summary>
        public bool HasTimer2 { get; }

        /// <summary>
        /// True when PCON has GF1, GF0, PD and IDL (the CHMOS parts, manual page 3-27). On the
        /// HMOS parts PCON contains only SMOD.
        /// </summary>
        public bool HasPowerModes { get; }

        /// <summary>
        /// Get the profile of a family member.
        /// </summary>
        /// <param name="variant">
        /// The family member.
        /// </param>
        /// <returns>
        /// Its profile.
        /// </returns>
        public static Mcs51VariantProfile Resolve(Mcs51Variant variant)
        {
            switch (variant)
            {
                case Mcs51Variant.I8051: return new Mcs51VariantProfile(variant, 128, 4096, false, false);
                case Mcs51Variant.I8052: return new Mcs51VariantProfile(variant, 256, 8192, true, false);
                case Mcs51Variant.I80C51: return new Mcs51VariantProfile(variant, 128, 4096, false, true);
                case Mcs51Variant.I80C52: return new Mcs51VariantProfile(variant, 256, 8192, true, true);
                default: throw new ArgumentOutOfRangeException(nameof(variant), variant, "Unknown MCS-51 family member.");
            }
        }
    }
}
