//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions;
using RetroCore.Chips.Sinclair;
using RetroCore.CPU.Z80;

namespace RetroCore.Machines.ZXSpectrum.Snapshot
{
    /// <summary>
    /// Applies a decoded <see cref="ZXSnapshotState"/> to a running machine, and
    /// dispatches a raw file to the right parser by extension / content. Kept
    /// separate from <see cref="ZXSpectrumMachine"/> so the snapshot logic is
    /// reusable and testable without a full machine instance.
    /// </summary>
    public static class ZXSnapshotLoader
    {
        /// <summary>
        /// Detect the snapshot format from the file name (and, for .sna, the byte
        /// length) and parse it. Returns null when the format is not recognised.
        /// </summary>
        /// <param name="path">File name / path — only its extension is used for dispatch.</param>
        /// <param name="data">The raw file bytes.</param>
        /// <returns>The decoded state, or null if unrecognised.</returns>
        public static ZXSnapshotState? Parse(string path, byte[] data)
        {
            if (data == null || data.Length == 0) return null;

            string ext = System.IO.Path.GetExtension(path ?? string.Empty).ToLowerInvariant();
            switch (ext)
            {
                case ".sna":
                    return SnaSnapshot.IsSnaImage(data) ? SnaSnapshot.Parse(data) : null;
                case ".z80":
                    return Z80SnapshotFile.LooksLikeZ80(data) ? Z80SnapshotFile.Parse(data) : null;
                default:
                    // Unknown extension — fall back to a length match for .sna.
                    return SnaSnapshot.IsSnaImage(data) ? SnaSnapshot.Parse(data) : null;
            }
        }

        /// <summary>
        /// Apply a decoded snapshot to the bus + CPU + ULA: restore the 48 KB RAM
        /// image, every register, the interrupt state, and the border colour.
        /// </summary>
        /// <param name="state">The decoded snapshot.</param>
        /// <param name="bus">The system bus to write RAM into.</param>
        /// <param name="regs">The Z80 register file to restore.</param>
        /// <param name="ula">The ULA whose border colour is restored.</param>
        public static void Apply(ZXSnapshotState state, ISystemBus bus, Z80Registers regs, Ula ula)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (bus == null) throw new ArgumentNullException(nameof(bus));
            if (regs == null) throw new ArgumentNullException(nameof(regs));

            // 48 KB RAM image -> $4000-$FFFF (ROM at $0000-$3FFF is untouched).
            for (int i = 0; i < state.Ram48k.Length; i++)
                bus.WriteMemory((uint)(ZXSnapshotState.RamBase + i), state.Ram48k[i]);

            regs.AF = state.AF;
            regs.BC = state.BC;
            regs.DE = state.DE;
            regs.HL = state.HL;
            regs.AF1 = state.AFalt;
            regs.BC1 = state.BCalt;
            regs.DE1 = state.DEalt;
            regs.HL1 = state.HLalt;
            regs.IX = state.IX;
            regs.IY = state.IY;
            regs.SP = state.SP;
            regs.PC = state.PC;
            regs.I = state.I;
            regs.R = state.R;
            regs.IFF1 = state.IFF1;
            regs.IFF2 = state.IFF2;
            regs.InterruptMode = (InterruptMode)(state.InterruptMode & 0x03);

            ula?.SetBorderColour(state.Border);
        }
    }
}
