//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND100.Sintran
{

    /// <summary>
    /// A Sintran Emulator layer implemented ref "ND-60.128.03_SINTRAN_III_Reference_Manual_February_1983_ocr"
    /// </summary>
    public partial class SintranLayer
    {

        /// <summary>
        /// OUTBT
        /// Code 2
        /// </summary>
        /// <returns></returns>

        /// See also MBOUT and BBOUT See also related INBT M&amp;INB B8INB and BA4INW
        /// 
        /// Write one byte to a device or a tile It the device is a data link or word oriented internal device.write ane word
        ///
        /// Monitor call format:
        ///
        /// MON 2
        /// Input Parameters:
        ///		T -= loaical device number
        ///		A = data in least significant byte or full word if data link or word oriented internal device
        /// Output Parameters:
        ///		Error return: A = error number
        ///		Skip return: no error
        /// Rules:
        ///		1 Callable from background and foreground
        ///		2 If the output buffer is full, the proagram enters the 1/0O wait state.This canhe changed by NOWT(MON 36)
        ///		3. When data is output to a mass storaqge file, the bvte pointer is incremented by one.
        internal bool OUTBT()
        {
            if (_regs.currentRegisters.T == 1) // stdout
            {
                char a = (char)(_regs.currentRegisters.A & 0x7F);
                Logger.DbgC(a.ToString());
                _regs.currentRegisters.A = 0;
                return false;
            }

            return true;
        }
        internal bool OUTBT_TRACE()
        {
            if (_regs.currentRegisters.T == 1) // stdout
            {
                char a = (char)(_regs.currentRegisters.A & 0x7F);
                Logger.DbgC(a.ToString());
            }
            return true;
        }
    }
}
