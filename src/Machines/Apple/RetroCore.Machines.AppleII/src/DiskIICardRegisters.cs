//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   J. Sather, Understanding the Apple II, chapter 9, table 9.1 (controller commands)
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// Switches and state of the Disk II controller card.
    /// </summary>
    public enum DiskIIRegister
    {
        /// <summary>
        /// Phase 0 magnet off, and data register.
        /// </summary>
        [Description("Phase 0 magnet off, and data register")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Phase0Off = 0,

        /// <summary>
        /// Phase 0 magnet on.
        /// </summary>
        [Description("Phase 0 magnet on")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Phase0On = 1,

        /// <summary>
        /// Phase 1 magnet off, and data register.
        /// </summary>
        [Description("Phase 1 magnet off, and data register")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Phase1Off = 2,

        /// <summary>
        /// Phase 1 magnet on.
        /// </summary>
        [Description("Phase 1 magnet on")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Phase1On = 3,

        /// <summary>
        /// Phase 2 magnet off, and data register.
        /// </summary>
        [Description("Phase 2 magnet off, and data register")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Phase2Off = 4,

        /// <summary>
        /// Phase 2 magnet on.
        /// </summary>
        [Description("Phase 2 magnet on")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Phase2On = 5,

        /// <summary>
        /// Phase 3 magnet off, and data register.
        /// </summary>
        [Description("Phase 3 magnet off, and data register")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Phase3Off = 6,

        /// <summary>
        /// Phase 3 magnet on.
        /// </summary>
        [Description("Phase 3 magnet on")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Phase3On = 7,

        /// <summary>
        /// Drives off, one second later.
        /// </summary>
        [Description("Drives off, one second later; and data register")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        DrivesOff = 8,

        /// <summary>
        /// Selected drive on.
        /// </summary>
        [Description("Selected drive on")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        DriveOn = 9,

        /// <summary>
        /// Drive 1 selected, and data register.
        /// </summary>
        [Description("Drive 1 selected, and data register")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        SelectDrive1 = 10,

        /// <summary>
        /// Drive 2 selected.
        /// </summary>
        [Description("Drive 2 selected")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        SelectDrive2 = 11,

        /// <summary>
        /// Q6 off.
        /// </summary>
        [Description("Q6 off: read data, or shift while writing; and data register")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Shift = 12,

        /// <summary>
        /// Q6 on.
        /// </summary>
        [Description("Q6 on: read write protect, or load while writing")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Load = 13,

        /// <summary>
        /// Q7 off.
        /// </summary>
        [Description("Q7 off: read, and data register")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        ReadMode = 14,

        /// <summary>
        /// Q7 on.
        /// </summary>
        [Description("Q7 on: write")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        WriteMode = 15,

        /// <summary>
        /// Data register of the sequencer.
        /// </summary>
        [Description("Data register of the sequencer")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        DataRegister = 16,

        /// <summary>
        /// The eight switches.
        /// </summary>
        [Description("The eight switches")]
        [ChipRegisterBits(typeof(DiskIISwitchBits), Access = RegisterAccess.ReadOnly)]
        Switches = 17,

        /// <summary>
        /// State of the sequencer, 0 to 15.
        /// </summary>
        [Description("State of the sequencer, 0 to 15")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        SequencerState = 18,

        /// <summary>
        /// Place of the head of drive 1, in quarter tracks.
        /// </summary>
        [Description("Place of the head of drive 1, in quarter tracks")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Drive1QuarterTrack = 19,

        /// <summary>
        /// Place of the head of drive 2, in quarter tracks.
        /// </summary>
        [Description("Place of the head of drive 2, in quarter tracks")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Drive2QuarterTrack = 20,
    }

    /// <summary>
    /// The eight switches Q0 to Q7 of the card.
    /// </summary>
    [Flags]
    public enum DiskIISwitchBits : byte
    {
        /// <summary>
        /// Phase 0 magnet, bit 0.
        /// </summary>
        [Description("Phase 0 magnet, bit 0")]
        Phase0 = 1 << 0,

        /// <summary>
        /// Phase 1 magnet, bit 1.
        /// </summary>
        [Description("Phase 1 magnet, bit 1")]
        Phase1 = 1 << 1,

        /// <summary>
        /// Phase 2 magnet, bit 2.
        /// </summary>
        [Description("Phase 2 magnet, bit 2")]
        Phase2 = 1 << 2,

        /// <summary>
        /// Phase 3 magnet, bit 3.
        /// </summary>
        [Description("Phase 3 magnet, bit 3")]
        Phase3 = 1 << 3,

        /// <summary>
        /// Drive on, bit 4.
        /// </summary>
        [Description("Drive on, bit 4")]
        DriveOn = 1 << 4,

        /// <summary>
        /// Drive 2 selected, bit 5.
        /// </summary>
        [Description("Drive 2 selected, bit 5")]
        Drive2 = 1 << 5,

        /// <summary>
        /// Q6, bit 6.
        /// </summary>
        [Description("Q6, bit 6: load, or read write protect")]
        Q6 = 1 << 6,

        /// <summary>
        /// Q7, bit 7.
        /// </summary>
        [Description("Q7, bit 7: write")]
        Q7 = 1 << 7,
    }
}
