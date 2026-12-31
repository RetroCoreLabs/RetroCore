//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   ND-05.020.1 EN, ND-5000 Hardware Description, chapter 5, Table 7 "Access Module Status Register (ASTS)", PDF page 111
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.Accp.Devices
{
    /// <summary>
    /// Access module status register (ASTS), Table 7.
    /// </summary>
    [Flags]
    public enum AccpModuleStatusBits : ushort
    {
        /// <summary>
        /// AIBF.
        /// </summary>
        [Description("AIBF: input buffer flag, the ND-5000 has written data for the ACCP")]
        InputBufferFull = 1 << 0,

        /// <summary>
        /// AOBF.
        /// </summary>
        [Description("AOBF: output buffer flag, the ND-5000 has not yet read the ACCP's data")]
        OutputBufferFull = 1 << 1,

        /// <summary>
        /// OBREC.
        /// </summary>
        [Description("OBREC: a word is valid at the output of the octobus receive FIFO")]
        OctobusReceive = 1 << 2,

        /// <summary>
        /// OSTOP.
        /// </summary>
        [Description("OSTOP: octobus emergency interrupt, used by TERMINATE (0 = asserted)")]
        OctobusStopN = 1 << 3,

        /// <summary>
        /// DMBUSY.
        /// </summary>
        [Description("DMBUSY: data memory busy (0 = busy)")]
        DataMemoryBusyN = 1 << 4,

        /// <summary>
        /// IMBUSY.
        /// </summary>
        [Description("IMBUSY: instruction memory busy (0 = busy)")]
        InstructionMemoryBusyN = 1 << 5,

        /// <summary>
        /// DMMBUSY.
        /// </summary>
        [Description("DMMBUSY: data memory management busy (0 = busy)")]
        DataManagementBusyN = 1 << 6,

        /// <summary>
        /// IMMBUSY.
        /// </summary>
        [Description("IMMBUSY: instruction memory management busy (0 = busy)")]
        InstructionManagementBusyN = 1 << 7,

        /// <summary>
        /// CSERR.
        /// </summary>
        [Description("CSERR: control store error, duplicated bits not equal (0 = error)")]
        ControlStoreErrorN = 1 << 8,

        /// <summary>
        /// EDD.
        /// </summary>
        [Description("EDD: data memory cycle, read at a memory error to tell data channel (0) from instruction channel")]
        DataCycleN = 1 << 9,

        /// <summary>
        /// ALIVE.
        /// </summary>
        [Description("ALIVE: CPU alive watch-dog signal")]
        Alive = 1 << 10,

        /// <summary>
        /// ACCPTRAP.
        /// </summary>
        [Description("ACCPTRAP: data in AIB is for the ACCP itself, not to be sent on to the octobus (0 = asserted)")]
        AccpTrapN = 1 << 11,

        /// <summary>
        /// STOP.
        /// </summary>
        [Description("STOP: the microprogram has stopped")]
        Stop = 1 << 12,

        /// <summary>
        /// POWFAIL.
        /// </summary>
        [Description("POWFAIL: power failure (0 = failure)")]
        PowerFailN = 1 << 13,

        /// <summary>
        /// ARMED.
        /// </summary>
        [Description("ARMED: from the tracer, goes off when the tracer has triggered (0 = armed)")]
        TracerArmedN = 1 << 14,

        /// <summary>
        /// TEST.
        /// </summary>
        [Description("TEST: test bit for synchronization with production test equipment")]
        Test = 1 << 15,
    }
}
