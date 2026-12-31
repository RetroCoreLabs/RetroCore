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


/*
                             FIRST   LAST  IDENT  INT.LEVEL   SINTRAN-III
HARDWARE DEVICE NAME         DEVNO  DEVNO  -CODE 10 11 12 13  LOG. DEVNO

LINE PRINTER             1     430    433      3  X                5
LINE PRINTER             2     434    437     23  X               15
LINE PRINTER             3     160    163     35  X             1014
LINE PRINTER             4     164    167     36  X             1015
LINE PRINTER             5     170    173     33  X
LINE PRINTER             6     174    177     32  X
*/
namespace RetroCore.Buses.NDBus
{

    /*
	(from ND-06.016.01 NORD 100 Input Output system 1980)

	SPECIFICATION OF LINE PRINTER INTERFACE FOR CDC 9380
	FOR NORD-10/100

	Standard device no.	: 0430 (0430-0433) octal
	No. of device no.	: 4
	Standard int. level	: 10des.
	Standard ident no.	: 3


	Write Control Word IOX DEV NO.+3
	=================================

	Bit 0:			Enable interrupt on ready for transfer
	Bit 1			Enable interrupt on error
	Bit 2:			Activate device (print character now in buffer)
	Bit 3:			Test
	Bit 4:			Device and interface clear
	Bits 5-15:		Not used


	Read Status Word IOX DEV NO.+2
	=================================

	Bit 0:			Interrupt enabled on ready	
	Bit 1:			Interrupt enabled on error	
	Bit 2:			Not used	
	Bit 3:			Ready for transfer	
	Bit 4:			Error, bit 5 or 6 set	
	Bit 5:			Line printer not ready	
	Bit 6:			Out of paper	
	Bit 7:			Compressed pitch	
	Bit 8:			LP9 is on, to indicate to the controller that data on the lines is format information and is interpreted as control code	
	Bit 9:			Inhibit, illegal character in buffer	
	Bit 10:			Not used	
	Bits 11-12:		Band detect	

	Bit 11	Bit 12	Type of band
		0		0	128 characters
		0		1	96 characters
		1		0	64 characters
		1		1	48 characters

	Note: This interface is only handling 64, 96 character printers.

	Bits 13-15: Not used

	Write Data Word IOX DEV NO. + 1
	=================================

	Writes a character in the buffer register.
	All character codes 0-37 (oct) are illegal and ignored by the interface, except the following control codes:

	11oct		HT (gives space in CDC controller)
	12oct		LF
	14oct		FF
	15oct		CR
	20oct-33oct VFU channels give LP9 and disable LP5
	20oct		VFU channel 1 (FF)
	21oct
	33oct		VFU channel 12


	Read Data Word IOX DEV. NO. +0
	=================================
	It is possible to read back the data written in the buffer when running in test mode (bit 3 set in control word).

	*/


    /// <summary>
    /// Line Printer
    /// </summary>	
    [Chip(0,
        Name = "ND line printer interface",
        Description = "Line printer interface for CDC 9380",
        Manufacturer = "Norsk Data")]
    [ChipRegisterMap(typeof(NDBusLinePrinterRegister), RegisterWidthBytes = 2)]
    public class NDBusLinePrinter : NDBusDeviceBase
    {
        internal enum Register
        {
            /// <summary>
            /// Read data register (8 bit)
            /// </summary>
            ReadDataRegister,

            /// <summary>
            /// Write data buffer
            /// </summary>
            WriteDataBuffer,

            /// <summary>
            /// Read status register
            /// </summary>
            ReadStatusRegister,

            /// <summary>
            /// Write control word
            /// </summary>
            WriteControlWord
        }

        /// <summary>
        /// Status Register bits (IOX +2, Read)
        /// Read by CPU to check state of the line printer.
        /// </summary>
        [Flags]
        internal enum StatusBits : ushort
        {
            /// <summary>
            /// Bit 0: Interrupt enabled on ready for transfer
            /// </summary>
            InterruptEnabled = 1 << 0,
            /// <summary>
            /// Bit 1: Interrupt enabled on error
            /// </summary>
            ErrorInterruptEnabled = 1 << 1,
            /// <summary>
            /// Bit 2: Device is activated
            /// </summary>
            Active = 1 << 2,
            /// <summary>
            /// Bit 3: Ready for transfer
            /// </summary>
            ReadyForTransfer = 1 << 3,
            /// <summary>
            /// Bit 4: Error (bit 5 or 6 set)
            /// </summary>
            ErrorAny = 1 << 4,
            /// <summary>
            /// Bit 5: Line printer not ready
            /// </summary>
            NotReady = 1 << 5,
            /// <summary>
            /// Bit 6: Out of paper
            /// </summary>
            OutOfPaper = 1 << 6,
            /// <summary>
            /// Bit 7: Compressed pitch
            /// </summary>
            CompressedPitch = 1 << 7,
        }

        /// <summary>
        /// Control Word bits (IOX +3, Write)
        /// Written by CPU to configure the line printer.
        /// </summary>
        [Flags]
        internal enum ControlBits : ushort
        {
            /// <summary>
            /// Bit 0: Enable interrupt on ready for transfer
            /// </summary>
            InterruptEnable = 1 << 0,
            /// <summary>
            /// Bit 1: Enable interrupt on error
            /// </summary>
            ErrorInterruptEnable = 1 << 1,
            /// <summary>
            /// Bit 2: Activate device (print character now in buffer)
            /// </summary>
            Activate = 1 << 2,
            /// <summary>
            /// Bit 3: Test mode
            /// </summary>
            TestMode = 1 << 3,
            /// <summary>
            /// Bit 4: Device and interface clear
            /// </summary>
            DeviceClear = 1 << 4,
        }

        public NDBusLinePrinter(byte thumbwheel, byte maxunits = 1) : base("Line Printer", maxunits)
        {
            switch (thumbwheel)
            {
                case 0:

                    base.NDBusAddressBase = Numeric.ParseIntValue("0430"); // Line Printer from o430-0433
                    base.NDBusAddressLength = 4;

                    base.InterruptLevel = 10; // Output channel interrupt = 10
                    base.IdentCode = (ushort)Numeric.ParseIntValue("03");
                    break;
                case 1:

                    base.NDBusAddressBase = Numeric.ParseIntValue("0434"); // Line Printer from o434-0437
                    base.NDBusAddressLength = 4;

                    base.InterruptLevel = 10; // Output channel interrupt = 10
                    base.IdentCode = (ushort)Numeric.ParseIntValue("023");
                    break;

                default:
                    throw new Exception($"Unexpected thumbwheel code {thumbwheel} in {MemoryName}");
            }
            base.SetMemoryName($"Line Printer {Numeric.Num2Str(thumbwheel + 1, trim: true)}");
        }
        StatusBits status = StatusBits.ReadyForTransfer;

        override public void Reset()
        {
            // Clear all — ReadyForTransfer stays set (printer is ready after reset)
            status = StatusBits.ReadyForTransfer;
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
                    // nop
                    break;
                case Register.ReadStatusRegister:
                    value = (ushort)status;
                    break;

            }
#if DEBUG_DETAIL
			if (!peek) Logger.Log($"{base.MemoryName}: Read from {r} value {Numeric.Num2Str(value)}", Logger.LogLevel.Device);
#endif
            return value;
        }
        override public void Write(int address, ushort value)
        {
            Register r = (Register)address;
#if DEBUG_DETAIL
			Logger.Log($"{base.MemoryName}: Write to {r} value {Numeric.Num2Str(value)}", Logger.LogLevel.Device);
#endif

            switch (r)
            {
                case Register.WriteDataBuffer:
                    char c = (char)(value & 0x7F);
                    Logger.LogC(c.ToString(), Logger.LogLevel.Device);   //TODO: Attach EVENT so this can be capured til file/display/++
                    break;
                case Register.WriteControlWord:
                    ControlBits control = (ControlBits)value;

                    // Set IE bit in status from control
                    if ((control & ControlBits.InterruptEnable) != 0)
                        status |= StatusBits.InterruptEnabled;
                    else
                    {
                        status &= ~StatusBits.InterruptEnabled;
                        SetInterruptBit(false);
                    }

                    // Set Active bit in status from control
                    if ((control & ControlBits.Activate) != 0)
                        status |= StatusBits.Active;
                    else
                        status &= ~StatusBits.Active;

                    status |= StatusBits.ReadyForTransfer; // TODO: Find out where to set this correctly

                    if ((status & StatusBits.InterruptEnabled) != 0
                        && (status & StatusBits.ReadyForTransfer) != 0)
                        base.SetInterruptBit(InterruptLevel);

                    if ((control & ControlBits.DeviceClear) != 0)
                    {
                        // Device clear
                    }
                    break;
                default:
                    break;
            }

        }


        internal override ushort IDENT(ushort level)
        {
            status &= ~StatusBits.InterruptEnabled;
            return base.IDENT(level);
        }
    }
}
