//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Hosting.Machines.Shell
{
    /// <summary>
    /// The family a machine belongs to, for its icon and colour in a machine list. Every host uses
    /// the same answer (<see cref="MachineKinds.Of"/>); the window app turns it into RetroFrame's
    /// item kind of the same name.
    /// </summary>
    public enum MachineKind
    {
        /// <summary>A machine of no other family: CPU test boards, CP/M systems, RISC-V boards.</summary>
        OtherMachine,

        /// <summary>A home computer: BBC Micro, ZX Spectrum, C64, Apple II, Atari ST.</summary>
        HomeComputer,

        /// <summary>A personal computer: IBM PC/XT, PC/AT.</summary>
        PersonalComputer,

        /// <summary>An Apple Macintosh.</summary>
        Mac,

        /// <summary>A workstation: the Sun machines.</summary>
        Workstation,

        /// <summary>A minicomputer: the Norsk Data machines.</summary>
        Minicomputer,

        /// <summary>A mainframe: IBM System/360 and System/370.</summary>
        Mainframe,

        /// <summary>A terminal: the Tandberg TDV 2215.</summary>
        Terminal,

        /// <summary>A games console.</summary>
        GamesConsole,
    }
}
