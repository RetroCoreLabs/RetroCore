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
    /// IO Address 030-033
    /// Don't know whats this is used for, but the test program (when run in ND50 modus) accesses it
    /// </summary>
    ///
    [Chip(0,
        Name = "NORD-50 interface",
        Description = "NORD-10 control and status interface to the NORD-50; the emulated card answers but does no work yet",
        Manufacturer = "Norsk Data",
        PartNumber = "1071")]
    [ChipRegisterMap(typeof(NDBusNord50Register), RegisterWidthBytes = 2)]
    public class NDBusNord50 : NDBusDeviceBase
    {
        internal enum Register
        {

        }

        public NDBusNord50(byte thumbwheel, byte maxunits = 1) : base("NORD-50/1", maxunits)
        {

            base.NDBusAddressBase = Numeric.ParseIntValue("030"); //  030-033
            base.NDBusAddressLength = 4;

            base.InterruptLevel = 12;
            base.IdentCode = (ushort)Numeric.ParseIntValue("016");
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
