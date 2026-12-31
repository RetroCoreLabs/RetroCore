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
    /// NDBusMagTape
    /// Controller 3020
    /// </summary>
    ///
    [Chip(0,
        Name = "ND STC magnetic tape controller",
        Description = "Magnetic tape controller for STC drives; the emulated card answers but does no work yet",
        Manufacturer = "Norsk Data",
        PartNumber = "3020")]
    [ChipRegisterMap(typeof(NDBusMagTapeRegister), RegisterWidthBytes = 2)]
    public class NDBusMagTape : NDBusDeviceBase
    {
        [Flags]
        internal enum StatusBits : ushort
        {
            InterruptEnabled = 1 << 0,
            ReadyForTransfer = 1 << 3,
        }

        StatusBits status;

        internal enum Register
        {
            /// <summary>
            /// Read data register (8 bit)
            /// </summary>
            ReadDataRegiser,

            /// <summary>
            /// Write data buffer
            /// </summary>
            WriteDataBuffer,

            /// <summary>
            /// Read status register 
            /// </summary>
            ReadStatusRegister,

            /// <summary>
            /// Write control register paper tape reader (bit 2 == Activate)
            /// </summary>
            WriteControlWord

        }
        public NDBusMagTape(byte thumbwheel, byte maxunits = 1) : base("MagTape", maxunits)
        {
            switch (thumbwheel)
            {
                case 0:

                    base.NDBusAddressBase = Numeric.ParseIntValue("0520"); //  520-527
                    base.NDBusAddressLength = 8;

                    base.InterruptLevel = 11;
                    base.IdentCode = (ushort)Numeric.ParseIntValue("o3"); // ND-06.015.02, magtape system 1
                    break;
                case 1:

                    base.NDBusAddressBase = Numeric.ParseIntValue("0530"); //  530-537
                    base.NDBusAddressLength = 8;

                    base.InterruptLevel = 11;
                    base.IdentCode = (ushort)Numeric.ParseIntValue("o7"); // ND-06.015.02, magtape system 2
                    break;

                default:
                    throw new Exception($"Unexpected thumbwheel code {thumbwheel} in {MemoryName}");
            }
            base.SetMemoryName($"MagTape {Numeric.Num2Str(thumbwheel + 1, trim: true)}");
        }
        override public void Reset()
        {
            status = 0;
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

        internal override ushort IDENT(ushort level)
        {
            status &= ~StatusBits.InterruptEnabled;
            return base.IDENT(level);
        }
    }
}
