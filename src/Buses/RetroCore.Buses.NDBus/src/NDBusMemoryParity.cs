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

// NORD 10 OPTION - See page 6-1-3 in "ND-06.019.01 ND-10 device programming instructions-Gandalf-OCR.PDF"

namespace RetroCore.Buses.NDBus
{
    [Chip(0,
        Name = "ND memory parity interface",
        Description = "Memory parity check of the NORD-12 and NORD-42",
        Manufacturer = "Norsk Data",
        PartNumber = "1210")]
    [ChipRegisterMap(typeof(NDBusMemoryParityRegister), RegisterWidthBytes = 2)]
    public class NDBusMemoryParity : NDBusDeviceBase
    {
        internal enum Register
        {
            /// <summary>
            /// Read data register -  Read Error Address  IOX4 (= TRA PEA)
            /// 
            /// The Parity Error Address, PEA-register holds the last used memory address.
            /// 
            /// Under normal condition it updates the address on each memory request. When
            /// a parity error occurs the content is trapped until it is read(cfr. ‘Mousetraps;
            /// the trapped mouse must be removed before another can be caught) .
            /// </summary>
            ReadDataRegister,

            /// <summary>
            /// Write data buffer
            /// IOX 5
            /// </summary>
            WriteDataRegister,

            /// <summary>
            /// Read status register  (=TRA PES)
            /// IOX 6
            /// </summary>
            ReadStatusRegister,

            /// <summary>
            /// Write control register
            /// IOX 7
            /// </summary>
            WriteControlRegister

        }


        string cmd = String.Empty;
        public NDBusMemoryParity(byte thumbwheel, byte maxunits = 0) : base("Memory Parity N-12/N-42", maxunits)
        {
            switch (thumbwheel)
            {
                case 0:
                    base.NDBusAddressBase = 4;
                    base.NDBusAddressLength = 4;
                    base.InterruptLevel = 13; // interrupt occurs if status bit 0 and status bit 6=1 (Bit 6 = bit 4+bit 5)
                    base.IdentCode = 4;
                    break;
                default:
                    throw new Exception($"Unexpected thumbwheel code {thumbwheel} in {MemoryName}");
            }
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

            switch (r)
            {
                case Register.ReadDataRegister:
                    //System.Diagnostics.Debug.WriteLine($"[READ DATA] = {Convert.ToString(value, 2)}");
                    break;
                case Register.ReadStatusRegister:

                    value = 0b1000;
                    //System.Diagnostics.Debug.WriteLine($"[READ STATUS] = {Convert.ToString(value, 2)}");
                    /*
						The status word is similiar to NORD-IO PES register and contains the following bit:
						Bit 0 : IF — Interrupt enabled
								Write bit 0 : Load control word bit 0
								Clear bit 0 : Serviced IDENT PL 13-i-Master Clear
						Bit 1 : Not used
						Bit 2 : F - Error occured during instruction fetch
						Bit 3 : DMA — Error occured during DMA
						Bit 4 : RB - Parity error in right byte (bits 0—7)
						Bit 5 : LB - Parity error in left byte (bits 8-15)
						Bit 6 : BLC — Parity error has occured. Content of address and status register is locked while this bit is set


						Write bits 2—6: Sampled from the appropriate lines by Memory
										 Data Ready if BLC = 0. Blocked if BLC = 1.

						Clear bits 2-6: Master Clear
											IOX 4 (Read PEA)
											Control word bit 2 = 1
					*/
                    break;
            }

            //Logger.Log($"{base.MemoryName}: Read from {r} value {Numeric.Num2Str(value)}", Logger.LogLevel.Device);
            return value;
        }
        override public void Write(int address, ushort value)
        {
            Register r = (Register)address;
            //Logger.Log($"{base.MemoryName}: Write to {r} value {Numeric.Num2Str(value)}", Logger.LogLevel.Device);



            switch (r)
            {
                case Register.WriteDataRegister:

                    char c = Convert.ToChar(value);
                    //System.Diagnostics.Debug.Write(c.ToString() + $"  0x{(byte)c:x2}");
                    if (value == 0x0D) //CR
                    {

                        ParseCommand(cmd);
                        cmd = String.Empty;
                    }
                    else if (value == 0x0A) //
                    {
                        // do nads
                    }
                    else

                    {
                        // Add to cmd buffer						
                        cmd += c;
                    }




                    break;
                case Register.WriteControlRegister:
                    //System.Diagnostics.Debug.WriteLine($"[WRITE CONTROL] = {Convert.ToString(value, 2)}");

                    // Bit 0 = Enable Interrupt. Write bit 0 of A-register to interrupt enable FF
                    // Bit 2 = Activate. Clear interrupt condition and prepare for next error detection
                    break;
            }
        }

        private void ParseCommand(string cmd)
        {
            System.Diagnostics.Debug.WriteLine($"{base.MemoryName}: [CMD] {cmd}");
            switch (cmd)
            {
                case "*":
                    break;
                case "TRANSF!!":
                    break;
                case "ILLEGAL CHARACTER":
                    break;
                default:
                    break;

            }
        }
    }
}
