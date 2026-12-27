//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RetroCore.CPU.ND500.Helpers.Headers
{
    public class CommonPart : HelperBase
    {
        /// <summary>
        /// FREIND - Free pointer in name pool (16-bit)
        /// Octal 0306-0307: 
        /// </summary>
        public ushort FREIND { get; set; }


        // ** DEB ***

        // Octal 0310-0313: Debug Info area LB (Lower bound in pages)
        public uint DEB_LB { get; set; }  // LB - Lower bound (in pages)

        // Octal 0314-0317: Debug Info area SZ (Size in pages)
        public uint DEB_SZ { get; set; }    // SZ - Size (in pages)

        // ** LINK ***

        // Octal 0320-0323: Link Info area LB (Lower bound in pages)
        public uint LINK_LB { get; set; }   // LB - Lower bound (in pages)

        // Octal 0324-0327: Link Info area SZ (Size in pages)
        public uint LINK_SZ { get; set; }     // SZ - Size (in pages)


        // ** Start and restart address **

        // Octal 0330-0343: Start addresses 
        public uint STADDR { get; set; }     // K - Start address
        public uint RESTADDR { get; set; }   // Restart address



        // ** TRAP BLOCK **

        // Octal 00340
        public uint THA { get; set; }              // Trap Handler vector Address

        // Octal 0344-0403: Trap enabling registers (64-bit each, split into Most/Least)


        /// <summary>
        /// Mother Traps Enable (Most)
        /// 344 oct
        /// </summary>
        public uint MTE2 { get; set; }

        /// <summary>
        /// Memory Traps Enable (Least)
        /// Oct 350
        /// </summary>
        public uint MTE1 { get; set; }

        public ulong MTE { get { return (ulong)(MTE2 << 32 | MTE1); } }

        /// <summary>
        ///  Own Traps Enabled (Most)
        ///  OCt 354
        /// </summary>
        public uint OTE2 { get; set; }

        /// <summary>
        ///  Own Traps Enabled (Least)
        ///  Oct 360
        /// </summary>
        public uint OTE1 { get; set; }

        public ulong OTE { get { return (ulong)(OTE2 << 32 | OTE1); } }

        /// <summary>
        /// Child Traps Enabled (Most)
        /// Oct 364
        /// </summary>
        public uint CTE2 { get; set; }

        /// <summary>
        /// Child Traps Enabled (Least)
        /// Oct 370
        /// </summary>
        public uint CTE1 { get; set; }

        public ulong CTE { get { return (ulong)(CTE2 << 32 | CTE1); } }

        /// <summary>
        /// Trap Enable modification mask (Most)
        /// Oct 374
        /// </summary>
        public uint TEMM2 { get; set; }

        /// <summary>
        /// Trap Enable modification mask (Least)
        /// Oct 376
        /// </summary>
        public uint TEMM1 { get; set; }

        public ulong TEMM { get { return (ulong)(TEMM2 << 32 | TEMM1); } }

        /// <summary>
        /// Octal 0404: Process priority
        /// </summary>
        public uint PRIORITY { get; set; }

        internal void Init(byte[] header)
        {
            FREIND = Load16(header, 0xC6); // Octal 0306
            DEB_LB = Load32(header, 0xC8); // Octal 0310
            DEB_SZ = Load32(header, 0xCC); // Octal 0314
            LINK_LB = Load32(header, 0xD0); // Octal 0320
            LINK_SZ = Load32(header, 0xD4); // Octal 0324
            STADDR = Load32(header, 0xD8); // Octal 0330
            RESTADDR = Load32(header, 0xDC); // Octal 0334
            THA = Load32(header, 0xE0); // Octal 0340
            MTE2 = Load32(header, 0xE4); // Octal 0344
            MTE1 = Load32(header, 0xE8); // Octal 0350
            OTE2 = Load32(header, 0xEC); // Octal 0354
            OTE1 = Load32(header, 0xF0); // Octal 0360
            CTE2 = Load32(header, 0xF4); // Octal 0364
            CTE1 = Load32(header, 0xF8); // Octal 0370
            TEMM2 = Load32(header, 0xFC); // Octal 0374
            TEMM1 = Load32(header, 0x100); // Octal 0376
            PRIORITY = Load32(header, 0x104); // Octal 0404
        }


        public string DumpHeaderInfo()
        {
            StringBuilder sb = new StringBuilder();
            // Dump header information
            sb.AppendLine("═══════════════════════════════════════════════════════");
            sb.AppendLine($"COMMON Parts: ");
            sb.AppendLine("═══════════════════════════════════════════════════════");

            sb.AppendLine($"FREIND         :  0x{FREIND:X4}");

            sb.AppendLine($"DEBUG LB       :  0x{DEB_LB:X8} (Lower bound of DEBUG info area within :DOM file)");
            sb.AppendLine($"DEBUG SZ       :  0x{DEB_SZ:X8} (Size of DEBUG info area)");

            sb.AppendLine($"LINK LB        :  0x{LINK_LB:X8} (Lower bound of LINK info area within :DOM file)");
            sb.AppendLine($"LINK SZ        :  0x{LINK_SZ:X8} (Size of LINK info area)");


            sb.AppendLine($"STADDR         :  0x{STADDR:X8} (Start address)");
            sb.AppendLine($"RESTADDR       :  0x{RESTADDR:X8} (Restart address)");

            sb.AppendLine($"THA            :  0x{THA:X8} (traphandler vector address)");

            sb.AppendLine($"MTE2           :  0x{MTE2:X8}");
            sb.AppendLine($"MTE1           :  0x{MTE1:X8}");

            sb.AppendLine($"OTE2           :  0x{OTE2:X8}");
            sb.AppendLine($"OTE1           :  0x{OTE1:X8}");

            sb.AppendLine($"CTE2           :  0x{CTE2:X8}");
            sb.AppendLine($"CTE1           :  0x{CTE1:X8}");

            sb.AppendLine($"TEMM2          :  0x{TEMM2:X8}");
            sb.AppendLine($"TEMM1          :  0x{TEMM1:X8}");

            sb.AppendLine($"PRIORITY       :  0x{PRIORITY:X8} (Process priority)");


            return sb.ToString();
        }
    }
}
