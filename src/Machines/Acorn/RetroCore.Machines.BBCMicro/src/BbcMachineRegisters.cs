//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.BBCMicro
{
    /// <summary>
    /// The registers on the BBC board itself, in the I/O page.
    /// </summary>
    /// <remarks>
    /// Advanced User Guide for the BBC Microcomputer. The bits of the Master are the ones BbcMasterMemory decodes.
    /// </remarks>
    public enum SheilaRegister
    {
        /// <summary>
        /// Serial ULA, $FE10. Write only; shows the value last written.
        /// </summary>
        [Description("Serial ULA, $FE10. Write only; shows the value last written")]
        SerialUla = 0x00,

        /// <summary>
        /// ROM at $8000, $FE30. Write only; shows the value last written.
        /// </summary>
        [Description("ROM at $8000, $FE30. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(BbcRomSelectBits))]
        RomSelect = 0x01,

        /// <summary>
        /// Memory paging of the Master, $FE34. Write only; shows the value last written.
        /// </summary>
        [Description("Memory paging of the Master, $FE34. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(BbcAccessControlBits))]
        AccessControl = 0x02,
    }

    /// <summary>
    /// $FE30.
    /// </summary>
    [Flags]
    public enum BbcRomSelectBits : byte
    {
        /// <summary>
        /// Number of the ROM.
        /// </summary>
        [Description("Number of the ROM")]
        Bank = 0x0F,

        /// <summary>
        /// B+ and Master: private RAM at $8000.
        /// </summary>
        [Description("B+ and Master: private RAM at $8000")]
        PrivateRam = 1 << 7,
    }

    /// <summary>
    /// $FE34 on the Master.
    /// </summary>
    [Flags]
    public enum BbcAccessControlBits : byte
    {
        /// <summary>
        /// The picture comes from the shadow memory.
        /// </summary>
        [Description("The picture comes from the shadow memory")]
        ShadowDisplay = 1 << 0,

        /// <summary>
        /// Shadow memory when the operating system writes to the screen.
        /// </summary>
        [Description("Shadow memory when the operating system writes to the screen")]
        ShadowForMos = 1 << 1,

        /// <summary>
        /// Shadow memory for every program.
        /// </summary>
        [Description("Shadow memory for every program")]
        ShadowForAll = 1 << 2,

        /// <summary>
        /// RAM for the filing system at $C000.
        /// </summary>
        [Description("RAM for the filing system at $C000")]
        FilingRam = 1 << 3,
    }

    /// <summary>
    /// The registers of the uPD7002, as offsets from its start address.
    /// </summary>
    /// <remarks>
    /// Advanced User Guide for the BBC Microcomputer, chapter 26, pages 429 to 432.
    /// </remarks>
    public enum Upd7002Register
    {
        /// <summary>
        /// Read: state and the top bits. Write: start on a channel.
        /// </summary>
        [Description("Read: state and the top bits. Write: start on a channel")]
        [ChipRegisterBits(typeof(Upd7002StatusBits), Access = RegisterAccess.ReadOnly)]
        Status = 0x00,

        /// <summary>
        /// Result, high byte.
        /// </summary>
        [Description("Result, high byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        High = 0x01,

        /// <summary>
        /// Result, low bits, in the top of the byte.
        /// </summary>
        [Description("Result, low bits, in the top of the byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        Low = 0x02,
    }

    /// <summary>
    /// Status, read.
    /// </summary>
    [Flags]
    public enum Upd7002StatusBits : byte
    {
        /// <summary>
        /// Channel, 0 to 3.
        /// </summary>
        [Description("Channel, 0 to 3")]
        Channel = 0x03,

        /// <summary>
        /// Flag input, as written.
        /// </summary>
        [Description("Flag input, as written")]
        Flag = 1 << 2,

        /// <summary>
        /// 10 bits (0 = 8 bits).
        /// </summary>
        [Description("10 bits (0 = 8 bits)")]
        TenBits = 1 << 3,

        /// <summary>
        /// Top two bits of the result.
        /// </summary>
        [Description("Top two bits of the result")]
        Result = 0x30,

        /// <summary>
        /// 0 = converting.
        /// </summary>
        [Description("0 = converting")]
        NotBusy = 1 << 6,

        /// <summary>
        /// 0 = the result is ready.
        /// </summary>
        [Description("0 = the result is ready")]
        NotDone = 1 << 7,
    }

    /// <summary>
    /// The registers of the Acorn 1770 floppy board, as offsets from $FE80.
    /// </summary>
    public enum Bbc1770Register
    {
        /// <summary>
        /// Floppy chip: read the status, and its interrupt is cleared; write a command.
        /// </summary>
        [Description("Floppy chip: read the status, and its interrupt is cleared; write a command")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        StatusOrCommand = 0x04,

        /// <summary>
        /// Floppy chip: track.
        /// </summary>
        [Description("Floppy chip: track")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Track = 0x05,

        /// <summary>
        /// Floppy chip: sector.
        /// </summary>
        [Description("Floppy chip: sector")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Sector = 0x06,

        /// <summary>
        /// Floppy chip: data. Reading takes the byte.
        /// </summary>
        [Description("Floppy chip: data. Reading takes the byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        Data = 0x07,
    }

    /// <summary>
    /// What the board holds but does not give back on a read.
    /// </summary>
    public enum Bbc1770WrittenRegister
    {
        /// <summary>
        /// Drive, side, density. Write only; shows the value last written.
        /// </summary>
        [Description("Model B and B+: drive, side, density. Write only; shows the value last written")]
        [ChipRegisterBits(typeof(Bbc1770ControlBits))]
        Control = 0x00,

        /// <summary>
        /// The control register of the Master, $FE24, which has its bits in other places.
        /// </summary>
        [Description("Master: drive, side, density")]
        [ChipRegisterBits(typeof(BbcMaster1770ControlBits))]
        MasterControl = 0x01,
    }

    /// <summary>
    /// $FE80, on the Model B board.
    /// </summary>
    [Flags]
    public enum Bbc1770ControlBits : byte
    {
        /// <summary>
        /// Drive 1.
        /// </summary>
        [Description("Drive 1")]
        Drive1 = 1 << 1,

        /// <summary>
        /// Second side.
        /// </summary>
        [Description("Second side")]
        Side1 = 1 << 2,

        /// <summary>
        /// Density.
        /// </summary>
        [Description("Single density (0 = double)")]
        SingleDensity = 1 << 3,
    }

    /// <summary>
    /// Bits of the floppy control register of the BBC Master.
    /// </summary>
    [Flags]
    public enum BbcMaster1770ControlBits : byte
    {
        /// <summary>
        /// Drive 0 is selected.
        /// </summary>
        [Description("Drive 0")]
        Drive0 = 1 << 0,

        /// <summary>
        /// Drive 1 is selected.
        /// </summary>
        [Description("Drive 1")]
        Drive1 = 1 << 1,

        /// <summary>
        /// The second side of the disc.
        /// </summary>
        [Description("Second side")]
        Side1 = 1 << 4,

        /// <summary>
        /// Single density when set.
        /// </summary>
        [Description("Single density (0 = double)")]
        SingleDensity = 1 << 5,
    }
}
