//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using RetroCore.Abstractions.Chips;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// ND Rack Controller
    /// IOX 1 -  IOX3  (Maybe evenIOX 0?)
    /// </summary>
    ///
    [Chip(0,
        Name = "ND rack controller",
        Description = "Device on IOX 0 to 3; its registers are in no document that was found",
        Manufacturer = "Norsk Data")]
    [ChipRegisterMap(typeof(NDBusRackControllerRegister), RegisterWidthBytes = 2)]
    public class NDBusRackController : NDBusDeviceBase
    {
        internal enum Register
        {
            /// <summary>
            /// Read data register ?
            /// IOX 0
            /// </summary>
            IOX0_ReadDataRegister, // Not used RACK CONTR.                     1      3

            /// <summary>
            /// Write data buffer ?
            /// IOX 1
            /// </summary>
            IOX1_WriteDataBuffer,

            /// <summary>
            /// Read status register  ?
            /// IOX 2
            /// </summary>
            IOX2_ReadStatusRegister,

            /// <summary>
            /// Read Control ?
            /// IOX 3
            /// </summary>
            IOX3_WriteControl

        }
        public NDBusRackController(byte thumbwheel, byte maxunits = 1) : base("RackController", maxunits)
        {
            switch (thumbwheel)
            {
                case 0:

                    base.NDBusAddressBase = 0;
                    base.NDBusAddressLength = 4;

                    base.InterruptLevel = 0;
                    base.IdentCode = 0;
                    break;
                default:
                    throw new Exception($"Unexpected thumbwheel code {thumbwheel} in {MemoryName}");
            }
        }
        override public void Reset()
        {
            // Clear all
        }


        int cnt = 0;

        // special chars valid
        // 10 (0x0a) cr
        // 13 (0x0d) lf
        // 17 (0x21) DC1 Device Control 1
        // 18 (0x21) DC2 Device Control 2
        // 138 (0x8A) - lating capital letter s  => 7 bit = > 0x0a
        //141 (0xeE) - space ? => 7 bit = > 0x0d
        //145d ‘  = 11 ? Verical Tab

        //string name = $"li-fi\r\n";  // Sends a list of files .. "FILE 0"-- "FILE 82"
        //string name = $"OPCOM\r\n"; <= Started OPCOM ??
        //string name = $"lo-fi macm-1718k\r\n";

        //string name = $"place-file mac.bpun\r\n";
        //string name = $"HELP\r\n";  //<= LIST COMMANDS

        //string name = "LOAD-FILE FLOPPY-MON-2010G.BPUN\r\n";
        string name = "LOAD-FILE (FLOPPY-USER):PAGING-B.BPUN\r\n";

        //string name = $"LOAD MACM-1718K\r\n";
        //string name = $"LOAD INSTRUCTION-B:BPUN\r\n";

        //string name = $"*\r\n";

        /// <inheritdoc/>
        public override ushort Read(int address) => ReadRegister(address, peek: false);

        /// <inheritdoc/>
        public override ushort Peek(int address) => ReadRegister(address, peek: true);

        /// <summary>
        /// The one place where a register number is turned into a word, for a read and for a look.
        /// </summary>
        /// <param name="address">
        /// The register number.
        /// </param>
        /// <param name="peek">
        /// True for a look: nothing in the card changes and nothing is logged.
        /// </param>
        /// <returns>
        /// The word.
        /// </returns>
        private ushort ReadRegister(int address, bool peek)
        {
            Register r = (Register)address;
            ushort value = 0;

            switch (r)
            {
                case Register.IOX0_ReadDataRegister:
                    if (peek)
                    {
                        value = name[cnt >= name.Length ? 0 : cnt];
                        break;
                    }

                    if (cnt >= name.Length)
                    {
                        cnt = 0;
                    }

                    value = name[cnt++];
                    break;
                case Register.IOX2_ReadStatusRegister:
                    value = 1 << 3; // ok

                    break;
                default:
                    break;
            }
            if (!peek) Logger.Log($"{base.MemoryName}: Read from {r} value {Numeric.Num2Str(value)}", Logger.LogLevel.Information); // Normally .Device but at the moment we try to get as much info as possible
            return value;
        }

        int iox4;
        override public void Write(int address, ushort value)
        {

            Register r = (Register)address;

            switch (r)
            {
                case Register.IOX1_WriteDataBuffer:
                    break;
                case Register.IOX3_WriteControl:
                    iox4 = value;
                    break;
                default:
                    break;
            }

            // During boot the floppy writes 044004 th the control register, and immediately reads the statusregister (0100_1000_0000_0100)
            Logger.Log($"{base.MemoryName}: Write to {r} value {Numeric.Num2Str(value)}", Logger.LogLevel.Information); // Normally .Device but at the moment we try to get as much info as possible
        }
    }
}
