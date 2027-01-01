//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Coco
{
    /// <summary>
    /// The members of the Tandy/Radio Shack Color Computer family that this
    /// package emulates.
    /// </summary>
    /// <remarks>
    /// CoCo 1 and CoCo 2 share the same core hardware (MC6809E + MC6883 SAM +
    /// MC6847 VDG + two MC6821 PIAs) and differ mainly in ROM, RAM size and the
    /// VDG variant (the MC6847T1 of the last CoCo 2s adds true lowercase). The CoCo 3
    /// replaces the SAM+VDG with the GIME (TCC1014), which folds a banking MMU,
    /// an enhanced video generator and a programmable interrupt/timer into one
    /// ASIC. See <see cref="CocoModelConfig"/> for the per-model facts.
    /// </remarks>
    public enum CocoModel
    {
        /// <summary>TRS-80 Color Computer (1980) — MC6847 VDG, original "Color BASIC" / "Extended Color BASIC" ROMs.</summary>
        Coco1 = 0,

        /// <summary>TRS-80 Color Computer 2 (1983) — MC6847 VDG, or MC6847T1 (lowercase) in the last models, revised ROM, commonly 64 KB.</summary>
        Coco2 = 1,

        /// <summary>Tandy Color Computer 3 (1986) — GIME (TCC1014), 128 KB/512 KB RAM, Super Extended Color BASIC.</summary>
        Coco3 = 2,
    }

    /// <summary>
    /// Identifies the video subsystem a Color Computer model uses.
    /// </summary>
    public enum CocoVideoChip
    {
        /// <summary>Motorola MC6847 or MC6847T1 Video Display Generator (CoCo 1 / CoCo 2).</summary>
        MC6847 = 0,

        /// <summary>GIME / TCC1014 — the CoCo 3's combined MMU + enhanced video + interrupt chip.</summary>
        GIME = 1,
    }
}
