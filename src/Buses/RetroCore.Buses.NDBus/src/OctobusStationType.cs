//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.Buses.NDBus.SharedMemory;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Octobus station types as defined in the protocol specification.
    /// Each type corresponds to a range of station numbers.
    ///
    /// IMPORTANT: All station numbers in the ND documentation are OCTAL
    /// (station table in ND-05.020.01 page 329, range 1-76B = 1-62 decimal).
    /// The enum values below are the DECIMAL equivalents so they fit the 6-bit
    /// station field on the wire (max 63). Earlier versions of this file used
    /// the octal digits as decimal literals (e.g. ND5000_CPU = 70), which does
    /// not fit in 6 bits - that was a bug.
    /// </summary>
    public enum OctobusStationType
    {
        /// <summary>Unknown or unspecified station type</summary>
        Unknown = 0,

        /// <summary>ND-120 CPU (Station 1 octal = 1 decimal)</summary>
        ND120_CPU = 1,

        /// <summary>MFbus controllers (Stations 2-7 octal = 2-7 decimal)</summary>
        MFbus = 2,

        /// <summary>SCSI controllers for disk (Stations 10-13 octal = 8-11 decimal)</summary>
        SCSI = 8,

        /// <summary>Matra VME (Stations 14-15 octal = 12-13 decimal)</summary>
        MatraVME = 12,

        /// <summary>Multifunction communication (Stations 16-17 octal = 14-15 decimal)</summary>
        MultifunctionComm = 14,

        /// <summary>Hyperchannel (Station 20 octal = 16 decimal)</summary>
        Hyperchannel = 16,

        /// <summary>FDDI/Fibernet (Stations 21-23 octal = 17-19 decimal)</summary>
        FDDI = 17,

        /// <summary>FPS-5000 (Stations 24-27 octal = 20-23 decimal)</summary>
        FPS5000 = 20,

        /// <summary>Graphic controller (Stations 30-33 octal = 24-27 decimal)</summary>
        GraphicController = 24,

        /// <summary>ND-5000 CPU (Stations 70-76 octal = 56-62 decimal)</summary>
        ND5000_CPU = 56
    }
}
