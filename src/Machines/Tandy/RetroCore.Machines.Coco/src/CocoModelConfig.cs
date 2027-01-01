//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Motorola.Video.MC6847;

namespace RetroCore.Machines.Coco
{
    /// <summary>
    /// Immutable per-model hardware facts for a <see cref="CocoModel"/>. One row
    /// of the <see cref="CocoModelConfigs"/> table drives machine construction
    /// (RAM size, CPU clock, which video chip to instantiate, NTSC vs PAL).
    /// </summary>
    /// <remarks>
    /// Mirrors the Apple II <c>AppleIIModelConfigs</c> pattern: a single table of
    /// facts keyed by an enum, consumed by thin concrete <c>[Machine]</c>
    /// subclasses so the family shares one composition path.
    ///
    /// ROM images are intentionally NOT stored here — they are resolved by the
    /// machine's ROM loader (a copyright-policy decision deferred to the ROM
    /// phase), keyed by <see cref="RomSetId"/>.
    /// </remarks>
    public readonly struct CocoModelConfig
    {
        /// <summary>The model this row describes.</summary>
        public readonly CocoModel Model;

        /// <summary>Stable machine id used by the host runner (e.g. <c>"coco2"</c>, <c>"coco3"</c>).</summary>
        public readonly string Id;

        /// <summary>Human-readable name for UI surfaces.</summary>
        public readonly string DisplayName;

        /// <summary>Shared on-disk media folder name (CoCo 1/2/3 share media conventions).</summary>
        public readonly string FolderName;

        /// <summary>Default installed RAM in bytes (the GIME's 512 KB physical array is sized separately on the CoCo 3).</summary>
        public readonly int RamSizeBytes;

        /// <summary>CPU clock in Hz. CoCo runs the MC6809E at ~0.895 MHz NTSC; the CoCo 3 can switch to ~1.79 MHz ("high speed POKE").</summary>
        public readonly uint CpuClockHz;

        /// <summary>Which video subsystem to wire — MC6847 VDG (CoCo 1/2) or GIME (CoCo 3).</summary>
        public readonly CocoVideoChip VideoChip;

        /// <summary>Which MC6847 the model has when nothing else is asked for.</summary>
        public readonly VdgPart VdgPart;

        /// <summary><c>true</c> for NTSC (60 Hz) machines, <c>false</c> for PAL (50 Hz). The North-American CoCo line is NTSC.</summary>
        public readonly bool IsNtsc;

        /// <summary>Key the ROM loader uses to resolve the BASIC ROM image(s) for this model.</summary>
        public readonly string RomSetId;

        /// <summary>
        /// Construct a model-config row. Called only by the static table
        /// initializer in <see cref="CocoModelConfigs"/>.
        /// </summary>
        public CocoModelConfig(
            CocoModel model,
            string id,
            string displayName,
            string folderName,
            int ramSizeBytes,
            uint cpuClockHz,
            CocoVideoChip videoChip,
            bool isNtsc,
            string romSetId,
            VdgPart vdgPart = VdgPart.MC6847)
        {
            Model = model;
            Id = id;
            DisplayName = displayName;
            FolderName = folderName;
            RamSizeBytes = ramSizeBytes;
            CpuClockHz = cpuClockHz;
            VideoChip = videoChip;
            IsNtsc = isNtsc;
            RomSetId = romSetId;
            VdgPart = vdgPart;
        }
    }

    /// <summary>
    /// The static table of <see cref="CocoModelConfig"/> rows, one per
    /// <see cref="CocoModel"/>, plus a lookup helper.
    /// </summary>
    public static class CocoModelConfigs
    {
        // ── Common timing constants ──────────────────────────────────────────
        // NTSC colour-burst crystal 14.31818 MHz ÷ 16 = 0.8949 MHz CPU clock —
        // the same divisor the Dragon uses. The CoCo 3 doubles this to
        // ~1.7898 MHz in its high-speed mode (handled at the machine, not here).
        private const uint NtscCpuClockHz = 894_886;

        private const int Ram16K = 16 * 1024;
        private const int Ram64K = 64 * 1024;
        private const int Ram512K = 512 * 1024;
        private const int Ram2M = 2 * 1024 * 1024;

        /// <summary>
        /// Per-model facts, indexed by <c>(int)</c><see cref="CocoModel"/>.
        /// Order MUST match the enum so <see cref="For"/> can index directly.
        /// </summary>
        private static readonly CocoModelConfig[] s_table =
        {
            // CoCo 1 — original 1980 machine, MC6847 VDG, 16 KB typical.
            new CocoModelConfig(
                CocoModel.Coco1, "coco1", "TRS-80 Color Computer", "Coco",
                Ram16K, NtscCpuClockHz, CocoVideoChip.MC6847, isNtsc: true,
                romSetId: "coco-color-basic"),

            // CoCo 2 — 1983, 64 KB common. The first ones have the MC6847. The MC6847T1 (small letters) is in
            // the models 26-3127B, 26-3134B and 26-3136B only: Radio Shack Technical Bulletin CC:28, 1984.
            new CocoModelConfig(
                CocoModel.Coco2, "coco2", "TRS-80 Color Computer 2", "Coco",
                Ram64K, NtscCpuClockHz, CocoVideoChip.MC6847, isNtsc: true,
                romSetId: "coco-extended-color-basic", vdgPart: VdgPart.MC6847T1),

            // CoCo 3 — 1986, GIME (TCC1014). 512 KB (the standard NitrOS-9 Level 2
            // configuration; gshell runs in 512 KB). The GIME requires a power-of-two
            // RAM size.
            new CocoModelConfig(
                CocoModel.Coco3, "coco3", "Tandy Color Computer 3", "Coco",
                Ram512K, NtscCpuClockHz, CocoVideoChip.GIME, isNtsc: true,
                romSetId: "coco3-super-extended-color-basic"),
        };

        /// <summary>
        /// Return the configuration row for <paramref name="model"/>.
        /// </summary>
        /// <param name="model">The Color Computer model to look up.</param>
        /// <returns>The immutable facts for that model.</returns>
        /// <exception cref="System.ArgumentOutOfRangeException">Thrown when <paramref name="model"/> is not a defined table row.</exception>
        public static CocoModelConfig For(CocoModel model)
        {
            int index = (int)model;
            if (index < 0 || index >= s_table.Length)
            {
                throw new System.ArgumentOutOfRangeException(
                    nameof(model), model, "No CocoModelConfig row defined for this model.");
            }

            return s_table[index];
        }
    }
}
