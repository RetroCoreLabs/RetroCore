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
        /// INTB
        /// Code 1
        /// </summary>
        /// <returns></returns>

        /// See also M8INB, B4INW and B8INB. See also related OUTBT.
        ///
        /// Function:
        /// Read one byte from a device. If the device is a data link or word oriented internal device, read one word.
        ///
        /// Monitor call format:
        ///		MON 1
        ///
        /// Input Parameters:
        ///		T = logical device number.
        ///
        /// Output Parameters:
        ///		Error return: A = error number.
        ///		Skip return: A = data, see INCH below.
        /// 
        /// Rules:
        /// 1. Callable from background and foreground.
        /// 2. If there is no data in the input buffer, the program enters the I/0 wait state. This can be changed by NOWT (MON 36).
        /// 3. When data is taken from a mass-storage file, the byte pointer is incremented by one(see SETB).
        /// 4, For card reader, the card column is converted to ASCII; the 12 bit card column can be read directly using IOSET.
        /// 5. If logical device number T = 0 for background program, then echo and break strategy is set to 1 (see ECHOM and BRKM) input is taken from the command input buffer and normal SINTRAN line editing can be used.
        /// 6. Reading from LDN 0 is reading from SINTRAN command buffer (background). SINTRAN line editing can be used. (Lower case characters are converted to upper case.)
        internal bool INBT()
        {
            return true;
        }

    }
}
