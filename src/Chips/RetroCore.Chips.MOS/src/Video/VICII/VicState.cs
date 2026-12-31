//
// SPDX-License-Identifier: MIT AND Zlib
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from chips, chips/m6569.h:
//   https://github.com/floooh/chips
//   Copyright (c) 2018 Andre Weissflog, Zlib licence
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// Aggregates every piece of VIC-II runtime state: the register file, the
    /// raster/graphics/sprite/memory/border units, the video matrix, and the CRT
    /// beam tracker. One instance is owned by a <see cref="Vic2Base"/> chip.
    /// </summary>
    public sealed class VicState
    {
        /// <summary>The CRT beam tracker and framebuffer owner.</summary>
        public CrtState crt = new CrtState();

        /// <summary>The border flip-flop unit.</summary>
        public BorderUnit brd = new BorderUnit();

        /// <summary>The raster / sequencer unit.</summary>
        public RasterUnit rs = new RasterUnit();

        /// <summary>The memory-access unit.</summary>
        public MemoryUnit mem = new MemoryUnit();

        /// <summary>The graphics sequencer.</summary>
        public GraphicsUnit gunit = new GraphicsUnit();

        /// <summary>The sprite sequencer.</summary>
        public SpriteUnit sunit = new SpriteUnit();

        /// <summary>The 40-entry video-matrix line buffer.</summary>
        public VideoMatrix vm = new VideoMatrix();

        /// <summary>The 64-slot register file.</summary>
        public VicRegisters reg = new VicRegisters();

        /// <summary>Construct with the power-on register defaults applied.</summary>
        public VicState()
        {
            reg.InitRegisterConfig();
        }
    }
}
