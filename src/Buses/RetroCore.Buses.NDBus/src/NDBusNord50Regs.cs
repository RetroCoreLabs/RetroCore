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
using RetroCore.Abstractions.Chips;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Nord 50/1 Regs
    ///
    /// IO Address 060-077
    /// Don't know whats this is used for, but the test program (when run in ND50 modus) accesses it
    /// </summary>
    ///
    [Chip(0,
        Name = "NORD-50 data registers",
        Description = "NORD-10 access to the NORD-50 break point, address and data registers; the emulated card answers but does no work yet",
        Manufacturer = "Norsk Data")]
    [ChipRegisterMap(typeof(NDBusNord50DataRegister), RegisterWidthBytes = 2)]
    public class NDBusNord50Regs : NDBusDeviceBase
    {
        internal enum Register
        {

        }

        public NDBusNord50Regs(byte thumbwheel, byte maxunits = 1) : base("NORD-50/n Regs", maxunits)
        {
            switch (thumbwheel)
            {
                case 0:
                    base.NDBusAddressBase = Numeric.ParseIntValue("060"); //  060-077
                    base.NDBusAddressLength = 16;
                    base.SetMemoryName($"NORD-50/1 Regs");
                    break;
                case 1:
                    base.NDBusAddressBase = Numeric.ParseIntValue("01060"); //  01060-01077
                    base.NDBusAddressLength = 16;
                    base.SetMemoryName($"NORD-50/2 Regs");
                    break;

                default:
                    break;
            }

            base.InterruptLevel = 0;
            base.IdentCode = (ushort)Numeric.ParseIntValue("0");
        }
        override public void Reset()
        {
            // Clear all
        }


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

            if (!peek) Logger.Log($"{base.MemoryName}: Read from {r} value {Numeric.Num2Str(value)}", Logger.LogLevel.Device);
            return 0;
        }
        override public void Write(int address, ushort value)
        {
            Register r = (Register)address;
            Logger.Log($"{base.MemoryName}: Write to {r} value {Numeric.Num2Str(value)}", Logger.LogLevel.Device);
        }
    }
}
