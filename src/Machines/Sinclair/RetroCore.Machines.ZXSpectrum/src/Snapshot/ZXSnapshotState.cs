//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.ZXSpectrum.Snapshot
{
    /// <summary>
    /// A decoded ZX Spectrum 48K snapshot — the full CPU register set, interrupt
    /// state, border colour, and the 48 KB RAM image ($4000-$FFFF).
    /// </summary>
    /// <remarks>
    /// This is a format-neutral POCO: the <c>.sna</c> and <c>.z80</c> parsers both
    /// produce it, and <see cref="ZXSnapshotLoader"/> applies it to a running
    /// machine. Keeping it separate from the parsers and from the machine keeps
    /// each piece independently testable and reusable.
    /// </remarks>
    public sealed class ZXSnapshotState
    {
        /// <summary>Number of RAM bytes in a 48K snapshot ($4000-$FFFF).</summary>
        public const int Ram48kSize = 0xC000;

        /// <summary>Bus address the RAM image starts at ($4000).</summary>
        public const int RamBase = 0x4000;

        // ── Main registers ──
        /// <summary>AF register pair.</summary>
        public ushort AF;
        /// <summary>BC register pair.</summary>
        public ushort BC;
        /// <summary>DE register pair.</summary>
        public ushort DE;
        /// <summary>HL register pair.</summary>
        public ushort HL;

        // ── Shadow registers ──
        /// <summary>AF' shadow pair.</summary>
        public ushort AFalt;
        /// <summary>BC' shadow pair.</summary>
        public ushort BCalt;
        /// <summary>DE' shadow pair.</summary>
        public ushort DEalt;
        /// <summary>HL' shadow pair.</summary>
        public ushort HLalt;

        // ── Index / control ──
        /// <summary>Index register IX.</summary>
        public ushort IX;
        /// <summary>Index register IY.</summary>
        public ushort IY;
        /// <summary>Stack pointer.</summary>
        public ushort SP;
        /// <summary>Program counter (already resolved — for .sna this is the value popped off the stack).</summary>
        public ushort PC;

        // ── Special ──
        /// <summary>Interrupt-vector register I.</summary>
        public byte I;
        /// <summary>Memory-refresh register R.</summary>
        public byte R;

        // ── Interrupt state ──
        /// <summary>Interrupt flip-flop 1.</summary>
        public bool IFF1;
        /// <summary>Interrupt flip-flop 2.</summary>
        public bool IFF2;
        /// <summary>Interrupt mode (0, 1, or 2).</summary>
        public int InterruptMode;

        /// <summary>Border colour (0..7).</summary>
        public int Border;

        /// <summary>The 48 KB RAM image; index 0 maps to bus address <see cref="RamBase"/>.</summary>
        public byte[] Ram48k = new byte[Ram48kSize];
    }
}
