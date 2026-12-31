//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Paper Tape Writer
    /// </summary>
    ///

    // See example of papertape bootloader at http://www.ndwiki.org/wiki/BPUN_File_Format

    /*
	 B.3 SPECIFICATION OF THE PAPER TAPE PUNCH INTERFACE

		Device Number (octal)	: 0410
		Device Register Address Range (octal) : 0410-0413
		interrupt Level			: 10
		Ident Code (octal)		: 2

		Write Control Word IOX (Device Number + 3)
			Bit 0: Enable interrupt
			Bit i: Not used
			Bit 2: Activate device (punch character now in buffer]
			Bit 3: Test
			Bit 4: Device clear
			Bits 5-15: Not used

		Read Status Word IOX (Device Number + 2)
			Bit 0: Interrupt enabled
			Bit 2: Device active 0
			Bit 3: Device ready

		Write data word IOX (Oevice Number + 1)
			Write the 8 bits to be punched in a buffer register.

		Read data IOX (Device Number).
			Only used under test.

		It is not wise to write a character into the buffer if the punch is not ready.

		Test:
			The interface may be tested without a punch connected.

			When bit 3 in the control word is one, the buffer register may be read back by IOX (Device Number + 0).
			If the interface ts activated, i will become ‘ready for transfer’ after a while.
	 
	 */
    [Chip(0,
        Name = "ND paper tape punch interface",
        Description = "Paper tape punch interface",
        Manufacturer = "Norsk Data",
        PartNumber = "1026")]
    [ChipRegisterMap(typeof(NDBusPapertapeWriterRegister), RegisterWidthBytes = 2)]
    public class NDBusPapertapeWriter : NDBusDeviceBase
    {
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
            /// Write control register (bit 2 == Activate)
            /// </summary>
            WriteControlWord
        }

        /// <summary>
        /// Status Register bits (IOX +2, Read)
        /// Read by CPU to check state of the paper tape punch.
        /// </summary>
        [Flags]
        internal enum StatusBits : ushort
        {
            /// <summary>
            /// Bit 0: Interrupt enabled
            /// </summary>
            InterruptEnabled = 1 << 0,
            /// <summary>
            /// Bit 2: Device active
            /// </summary>
            Active = 1 << 2,
            /// <summary>
            /// Bit 3: Device ready for transfer
            /// </summary>
            ReadyForTransfer = 1 << 3,
        }

        /// <summary>
        /// Control Word bits (IOX +3, Write)
        /// Written by CPU to configure the paper tape punch.
        /// </summary>
        [Flags]
        internal enum ControlBits : ushort
        {
            /// <summary>
            /// Bit 0: Enable interrupt
            /// </summary>
            InterruptEnable = 1 << 0,
            /// <summary>
            /// Bit 2: Activate device (punch character now in buffer)
            /// </summary>
            Activate = 1 << 2,
            /// <summary>
            /// Bit 3: Test mode (read back buffer)
            /// </summary>
            TestMode = 1 << 3,
            /// <summary>
            /// Bit 4: Device clear
            /// </summary>
            DeviceClear = 1 << 4,
        }
        public NDBusPapertapeWriter(byte thumbwheel, byte maxunits = 1) : base("Papertape Writer", maxunits)
        {
            switch (thumbwheel)
            {
                case 0:

                    base.NDBusAddressBase = Numeric.ParseIntValue("0410"); // PaperTape writer from o410-0413
                    base.NDBusAddressLength = 4;

                    base.InterruptLevel = 10; // Output channel interrupt = 10
                    base.IdentCode = (ushort)Numeric.ParseIntValue("02");
                    break;
                case 1:

                    base.NDBusAddressBase = Numeric.ParseIntValue("0414"); // PaperTape writer from o414-0417
                    base.NDBusAddressLength = 4;

                    base.InterruptLevel = 10; // Output channel interrupt = 10
                    base.IdentCode = (ushort)Numeric.ParseIntValue("022");
                    break;


                default:
                    throw new Exception($"Unexpected thumbwheel code {thumbwheel} in {MemoryName}");
            }

            base.SetMemoryName($"Papertape Writer {Numeric.Num2Str(thumbwheel + 1, trim: true)}");
        }
        StatusBits status;
        ControlBits control;
        int characterBuffer = 0;
        long _tapePosition = 0;

        override public void Reset()
        {
            // Clear all
            status = 0;
            control = 0;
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
                case Register.ReadDataRegiser:
                    if ((control & ControlBits.TestMode) != 0)
                    {
                        value = (byte)characterBuffer;
                    }
                    break;
                case Register.ReadStatusRegister:
                    value = (ushort)status;
                    break;
            }

            if (!peek) Logger.Log($"{base.MemoryName}: Read from {r} value {Numeric.Num2Str(value)}", Logger.LogLevel.Device);
            return value;
        }
        override public void Write(int address, ushort value)
        {
            Register r = (Register)address;
            Logger.Log($"{base.MemoryName}: Write to {r} value {Numeric.Num2Str(value)}", Logger.LogLevel.Device);

            switch (r)
            {
                case Register.WriteDataBuffer:
                    characterBuffer = value;
                    break;
                case Register.WriteControlWord:
                    bool wasIESet = (status & StatusBits.InterruptEnabled) != 0;
                    control = (ControlBits)value;

                    // Set IE bit in status from control
                    if ((control & ControlBits.InterruptEnable) != 0)
                    {
                        status |= StatusBits.InterruptEnabled;
                        if (!wasIESet)
                            base.GenerateDelayedInterrupt();
                    }
                    else
                        status &= ~StatusBits.InterruptEnabled;

                    // Set Active bit in status from control
                    if ((control & ControlBits.Activate) != 0)
                        status |= StatusBits.Active;
                    else
                        status &= ~StatusBits.Active;

                    if ((control & ControlBits.DeviceClear) != 0)
                    {
                        status &= ~StatusBits.Active;
                        characterBuffer = 0;
                        _tapePosition = 0;
                    }

                    status |= StatusBits.ReadyForTransfer; // TODO: Find out where to set this correctly

                    SetInterruptBit((status & StatusBits.InterruptEnabled) != 0
                        && (status & StatusBits.ReadyForTransfer) != 0);

                    if ((status & StatusBits.Active) != 0)
                    {
                        Log($"PapertapeW: {characterBuffer:X2}");

                        if (WriteCharacterToStorage(0, _tapePosition, (byte)characterBuffer))
                        {
                            _tapePosition++;
                            status |= StatusBits.ReadyForTransfer;
                        }
                        else
                        {
                            status &= ~StatusBits.ReadyForTransfer;
                        }

                        if ((status & StatusBits.InterruptEnabled) != 0)
                            base.GenerateDelayedInterrupt();
                    }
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
