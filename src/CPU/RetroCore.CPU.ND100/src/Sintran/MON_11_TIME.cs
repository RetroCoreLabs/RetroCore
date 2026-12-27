//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Reflection.Metadata;
using System.Runtime.Intrinsics.X86;
using System.Text;
using System.Threading.Tasks;
using RetroCore.Buses.NDBus.IO;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using static RetroCore.Buses.NDBus.Network.NetworkServer;

namespace RetroCore.CPU.ND100.Sintran
{

    /// <summary>
    /// A Sintran Emulator layer implemented ref "ND-60.128.03_SINTRAN_III_Reference_Manual_February_1983_ocr"
    /// </summary>
    public partial class SintranLayer
    {

        /// <summary>
        /// TIME
        /// Code 11
        /// </summary>
        /// <returns></returns>
        ///
        /// See also CLOCK and @ DATCL. See also related UPDAT and CLADJ.
        ///
        /// Function:
        ///		Read current internal time.
        /// 
        /// Monitor call format:
        ///		MON 11
        /// 
        /// Input Parameters:
        ///		None.
        /// Output Parameters:
        /// AD = time in basic time units(normally 20 msec).
        ///
        /// Rules:
        ///
        /// 1. Callable from background and foreground.
        /// 2. The internal time is set to zero each time SINTRAN is started.


        int time = 0;

        internal bool TIME()
        {
            time = time + 100;

            _regs.currentRegisters.A = (ushort)((time >> 16) & 0xFFFF);
            _regs.currentRegisters.D = ((ushort)(time & 0xFFFF));
            return true;
        }

    }
}
