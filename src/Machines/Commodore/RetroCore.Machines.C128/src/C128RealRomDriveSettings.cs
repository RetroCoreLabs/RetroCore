//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.C128
{
    /// <summary>
    /// What the C128 does to itself when a real-ROM disk drive (kind <c>lle1571</c>) is attached,
    /// one switch per thing. Read by the machine at the moment of the attach
    /// (<see cref="C128Machine.RealRomDriveAttach"/>).
    /// </summary>
    /// <remarks>
    /// All four switches start on, which is what an attach has always done: the set-up that boots
    /// CP/M from a real 1571 over burst. Turn switches off BEFORE attaching to get another set-up,
    /// for example a real-ROM drive under the normal 8502 start with the KERNAL's own serial
    /// routines:
    ///  - <see cref="StartWithZ80"/> off: the machine keeps its normal start with the 8502 running.
    ///  - <see cref="TurnKernalTrapOff"/> on: the KERNAL talks to the drive ROM over the bus
    ///    (with the trap on, LOAD and SAVE never reach a real-ROM drive).
    ///  - <see cref="WireBurst"/> on or off: with or without the fast serial lines.
    ///
    /// A detach puts back only what the attach changed: a switch that was off at the attach leaves
    /// its part of the machine alone at the detach too.
    /// </remarks>
    public sealed class C128RealRomDriveSettings
    {
        /// <summary>
        /// On: the attach sets <see cref="C128Machine.Z80FirstBoot"/>, so the next reset starts
        /// the Z80 first, as the real machine does and as the CP/M start needs. The detach clears
        /// it again. Off: <see cref="C128Machine.Z80FirstBoot"/> is left as it is.
        /// </summary>
        public bool StartWithZ80 { get; set; } = true;

        /// <summary>
        /// On: the attach turns <see cref="C128Machine.KernalTrapEnabled"/> off, so LOAD and SAVE
        /// go through the KERNAL's serial routines to the drive's own ROM. The detach turns the
        /// trap on again. Off: the trap setting is left as it is.
        /// </summary>
        public bool TurnKernalTrapOff { get; set; } = true;

        /// <summary>
        /// On: the attach wires the fast serial (burst) path between CIA #1 and the drive's CIA:
        /// <see cref="C128Machine.BurstFastSerialInputsEnabled"/> and
        /// <see cref="C128Machine.BurstReceiveWholeByte"/> on the machine, the same two on the
        /// drive, and whole bytes handed from one CIA to the other. The detach takes it all away.
        /// Off: the drive is on the bus with the slow serial lines only.
        /// </summary>
        public bool WireBurst { get; set; } = true;

        /// <summary>
        /// On: the machine is reset after the attach and after the detach, so it starts again from
        /// the state the other switches chose. Off: no reset; the machine runs on.
        /// </summary>
        public bool ResetMachine { get; set; } = true;
    }
}
