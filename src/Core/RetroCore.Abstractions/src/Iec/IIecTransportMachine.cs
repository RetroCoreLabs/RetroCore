//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Iec
{
    /// <summary>
    /// How a Commodore machine moves bytes over its IEC serial bus.
    /// </summary>
    public enum IecTransportMode
    {
        /// <summary>
        /// The fast path: a KERNAL <c>LOAD</c>/<c>SAVE</c> PC-trap serves the request
        /// straight from the drive, skipping the slow bit-banged serial loop. Fast and
        /// proven, but not cycle-authentic. The default on machines that support it.
        /// </summary>
        FastKernalTrap,

        /// <summary>
        /// The authentic path: the genuine KERNAL bit-bangs ATN/CLK/DATA and the drive's
        /// Butterfield handshake answers over the real wired-OR bus. Cycle-authentic (and
        /// the only path a bus analyzer / genuine-ROM drive sees), but ~100x slower.
        /// </summary>
        BitLevel
    }

    /// <summary>
    /// Capability a Commodore machine implements so a host / the CLI can choose between the
    /// fast KERNAL-trap IEC path and the authentic bit-level serial bus at runtime, and
    /// persist that choice. Orthogonal to <see cref="IIecBusMachine"/> (which device sits at
    /// each address) — this decides only HOW the bytes are transported.
    /// </summary>
    public interface IIecTransportMachine
    {
        /// <summary>
        /// The current IEC transport mode. Setting <see cref="IecTransportMode.FastKernalTrap"/>
        /// on a machine whose <see cref="SupportsFastKernalTrap"/> is <c>false</c> has no effect
        /// (it stays on the bit-level bus).
        /// </summary>
        IecTransportMode IecTransportMode { get; set; }

        /// <summary>
        /// True when the machine offers the fast KERNAL-trap path. Machines without a LOAD
        /// trap (e.g. the Commodore LCD) return <c>false</c> and always run bit-level.
        /// </summary>
        bool SupportsFastKernalTrap { get; }
    }
}
