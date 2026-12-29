//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Runtime.InteropServices.Marshalling;
using RetroCore.Buses.NDBus.IO;
using RetroCore.Buses.SCSI; using RetroCore.Devices.SCSI; using RetroCore.Buses.NDBus.SCSI;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.Chips.Ncr.SCSI.NCR5386;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Identifies the specific SCSI controller type.
    /// ND made 4 different (but similar) SCSI controllers
    /// </summary>
    public enum SCSIControllerType
    {
        /// <summary>
        /// 3201 SCSI/Floppy controller
        /// https://www.ndwiki.org/wiki/3201
        /// http://norsk-data.com/hardware/nd-100/nd-350001.html
        /// </summary>
        SCSI_3201,

        /// <summary>
        /// 3204 SCSI/Floppy controller I
        /// https://www.ndwiki.org/wiki/3204
        /// http://norsk-data.com/hardware/nd-100/nd-350004.html
        /// </summary>
        SCSI_3204,


        /// <summary>
        /// 3205 SCSI/Floppy controller II
        /// https://www.ndwiki.org/wiki/3205
        /// http://norsk-data.com/hardware/nd-100/nd-350005.html
        /// </summary>
        SCSI_3205,


        /// <summary>
        /// 3205 SCSI/Floppy controller III
        /// https://www.ndwiki.org/wiki/3205
        /// http://norsk-data.com/hardware/nd-100/nd-350006.html
        /// </summary>
        SCSI_3206,


        /// <summary>
        /// 3205 SCSI/Floppy controller IV
        /// https://www.ndwiki.org/wiki/3207
        /// http://norsk-data.com/hardware/nd-100/nd-350007.html
        /// </summary>
        SCSI_3207,

    }
}
