//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   ND-30.013.02 Test Micro Program Descriptions for ND-500: sec 3.1 to 3.5, 3.10 and 3.14 (pages 22 to 26)
//   NEC-01 ND-500 course: sec 3.14 (page 77); the same table, with the two DATA lines and the limit lines right where ND-30.013.02 page 26 has misprints
//

using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// IOX registers of the ND-500 interface card 3022.
    /// </summary>
    public enum NDBusND500IFRegister
    {
        /// <summary>
        /// Read memory address register.
        /// </summary>
        [Description("IOX base+0: RMAR, read memory address register; 24 bits in two reads, the low 16 bits first")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        ReadMemoryAddress = 0,

        /// <summary>
        /// Load memory address register.
        /// </summary>
        [Description("IOX base+1: LMAR, load memory address register; 24 bits in two loads, the high part first")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        LoadMemoryAddress = 1,

        /// <summary>
        /// Read STATUS register.
        /// </summary>
        [Description("IOX base+2: RSTA, read STATUS register")]
        [ChipRegisterBits(typeof(NDBusND500IF.StatusRegisterBits), Access = RegisterAccess.ReadOnly)]
        ReadStatus = 2,

        /// <summary>
        /// Load STATUS register.
        /// </summary>
        [Description("IOX base+3: LSTA, load STATUS register; unlocked and in test mode only")]
        [ChipRegisterBits(typeof(NDBusND500IF.StatusRegisterBits), Access = RegisterAccess.WriteOnly)]
        LoadStatus = 3,

        /// <summary>
        /// Read CONTROL register.
        /// </summary>
        [Description("IOX base+4: RCON, read CONTROL register; in test mode")]
        [ChipRegisterBits(typeof(NDBusND500IF.ControlWordBits), Access = RegisterAccess.ReadOnly)]
        ReadControl = 4,

        /// <summary>
        /// Load CONTROL register.
        /// </summary>
        [Description("IOX base+5: LCON, load CONTROL register")]
        [ChipRegisterBits(typeof(NDBusND500IF.ControlWordBits), Access = RegisterAccess.WriteOnly)]
        LoadControl = 5,

        /// <summary>
        /// ND-500 master clear.
        /// </summary>
        [Description("IOX base+6: MCLR, ND-500 master clear; unlocked and in test mode it reads the DATA register instead")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        MasterClear = 6,

        /// <summary>
        /// Terminate.
        /// </summary>
        [Description("IOX base+7: TERM, terminate; unlocked and in test mode it loads the DATA register instead")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        Terminate = 7,

        /// <summary>
        /// Read TAG-IN.
        /// </summary>
        [Description("IOX base+10: RTAG, read TAG-IN; unlocked and in test mode it reads the upper limit register instead")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadTagIn = 8,

        /// <summary>
        /// Write TAG-OUT.
        /// </summary>
        [Description("IOX base+11: WTAG, write TAG-OUT; unlocked and in test mode it loads the upper limit register instead")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteTagOut = 9,

        /// <summary>
        /// Read lower limit register.
        /// </summary>
        [Description("IOX base+12: RLOW, read lower limit register; unlocked and in test mode only")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        ReadLowerLimit = 10,

        /// <summary>
        /// Write DATAX.
        /// </summary>
        [Description("IOX base+13: WDAT, write DATAX; unlocked and in test mode it loads the lower limit register instead")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        WriteDataX = 11,

        /// <summary>
        /// Set locked.
        /// </summary>
        [Description("IOX base+14: SLOC, set locked; any access sets the lock")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        SetLock = 12,

        /// <summary>
        /// Clock DATA.
        /// </summary>
        [Description("IOX base+15: CLKD, clock DATA; locked and not in test mode")]
        [ChipRegisterBits(Access = RegisterAccess.WriteOnly)]
        ClockData = 13,

        /// <summary>
        /// Release locked.
        /// </summary>
        [Description("IOX base+16: UNLC, release locked; any access releases the lock")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        ReleaseLock = 14,

        /// <summary>
        /// Return tag.
        /// </summary>
        [Description("IOX base+17: RETG, return tag; bit 1 sets the stop bit of the ND-500")]
        [ChipRegisterBits(typeof(NDBusND500IF.ReturnGateBits), Access = RegisterAccess.WriteOnly)]
        ReturnTag = 15,
    }
}
