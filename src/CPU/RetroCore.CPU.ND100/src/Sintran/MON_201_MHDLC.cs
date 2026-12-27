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
using System.Net;
using System.Reflection.Metadata;
using System.Runtime.Intrinsics.X86;
using System.Text;
using System.Threading.Tasks;
using RetroCore.Buses.NDBus.IO;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using static System.Reflection.Metadata.BlobBuilder;

namespace RetroCore.CPU.ND100.Sintran
{

    /// <summary>
    /// A Sintran Emulator layer implemented ref "ND-60.128.03_SINTRAN_III_Reference_Manual_February_1983_ocr"
    ///
    /// MON 2018 HOLCFunction MHBLC
    /// </summary>
    public partial class SintranLayer
    {

        /// <summary>
        /// ABSTR
        /// Code 131
        /// </summary>
        /// <returns></returns>
        internal bool MON_201_MHDLC()
        {

            // TODO: Implement 
            return true;
        }


        internal bool MON_201_MHDLC_TRACE()
        {
            uint abstr_params = _regs.generalRegisters[_regs.PIL].A; // Address to params
            uint logical_device = _regs.generalRegisters[_regs.PIL].T;


            // FUNC - Function code (int) - I	
            //  Function code. Use 0 to send DCB to driver and 1 to receive DCB from driver
            uint iFunc = (uint)_ndcpu.ReadVirtualMemory(abstr_params, CpuND100.PageTable.StandardPageTable);


            // DevNo - Logical device number(int) - I
            abstr_params++;
            uint iDevNo = (uint)_ndcpu.ReadVirtualMemory(abstr_params, CpuND100.PageTable.StandardPageTable);


            // Buffer - Address of "Driver Control-block"  - I
            abstr_params++;
            uint iBuffer = (uint)_ndcpu.ReadVirtualMemory(abstr_params, CpuND100.PageTable.StandardPageTable);


            // USize - Size of used part of driver - I/O
            abstr_params++;
            uint iUsize = (uint)_ndcpu.ReadVirtualMemory(abstr_params, CpuND100.PageTable.StandardPageTable);



            // DCB details
            /*
						Address of driver control block.The first word in the DCB contains command information.The commands are:
						1: Transfer frame data(TRANS)
						2: Reset logical device(RESET)
						3: Device clear(DEVCL}
						4: Device initialization(DEVINI}
						5: Get device status(DEVSTA)

						The second and third wards contain status information, while the rest may contain frame data or additional information, depending on the commana in the first word.
			*/


            // more, but depends on function code - I/O


            string iFuncName = "";
            switch (iFunc)
            {
                case 0:
                    iFuncName = "SEND";
                    break;
                case 1:
                    iFuncName = "RECEIVE";
                    break;
                default:
                    iFuncName = "UNKNOWN";
                    break;
            }

            Logger.Log($"MHDLC - Device={Numeric.Num2Str(iDevNo)} iFunc='{iFuncName}' ({Numeric.Num2Str(iFunc)})  DCB=0x{iBuffer:X2} SIZE=0x{iUsize:X2}", Logger.LogLevel.Device);

            return true;
        }

    }
}

