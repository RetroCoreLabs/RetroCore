//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#define DEBUG_DETAIL
#define DEBUG_DETAIL_PLUS_DESCRIPTION
using System;
using System.Diagnostics;
using RetroCore.Abstractions.Chips;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Paper Tape Reader
    /// </summary>
    ///

    /*
	The following example shows.a simple subroutine which reads a byte from the tape reader:

		INPUT, SAA 4
		IOX DEV + 3			% SET CONTROL (ACTIVATE DEVICE) 
		IOX DEVS + 2		% READ DEVICE STATUS
		BSKP ONE 30 DA		% DEVICE READY?
		JMP * — 2			% NO
		IOX RDEV+ BRDR		% READ DEVICE BUFFER
		EXIT

		RDR =400			% 1. DRA FOR TAPE READER
		DEVC = 3
		DEVS = 2
		RDEVB = 0
	 */


    /*
		ND-06.015.02 100-Functional Description-1985, page 8-6

		B.2 SPECIFICATION OF PAPER TAPE READER

		INTERFACE

		Device Number (octal) : 0400

		Register Address Range {octal) : 0400-0403

		interrupt Level : 12

		Ident Coda (octal) : 2

		Control Word I0X (Device Nurnber + 3)

			Bit 0: Enable interrupt on ready for transfer

			Bit 1: Not used

			Bit 3: Test

			Bit 4: Device clear

			Bits 6-15: Not used

		Status Word 1OX (Device Number + 2}

			Bit 0: Interrupt enabies on ready for transfer

			Bit 2: Read active

			Bit 3: Reader ready for transfer (character read}


	    IOX (Not used Device Number + 1)

		1OX Read character. The same character may be read several times if desired (Device Number + 0)


		Test:
			When bit 3 in the control ward is set to 1, the interface may be tested without reader.

			If bit 2 is also set to 1, the interface will give ‘ready for transfer’ after a while.
			if ‘ready for transter’ is constantly 1. the data register will increment each time
			IOX (device number + 3) (control word write) is used.

			It is then possible to test the data patch.
	 
	 */


    // See example of papertape bootloader at http://www.ndwiki.org/wiki/BPUN_File_Format
    [Chip(0,
        Name = "ND paper tape reader interface",
        Description = "Paper tape reader interface",
        Manufacturer = "Norsk Data",
        PartNumber = "1018")]
    [ChipRegisterMap(typeof(NDBusPapertapeReaderRegister), RegisterWidthBytes = 2)]
    public class NDBusPapertapeReader : NDBusDeviceBase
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
            /// Write control register paper tape reader (bit 2 == Activate)
            /// </summary>
            WriteControlWord
        }

        /// <summary>
        /// Status Register bits (IOX +2, Read)
        /// Read by CPU to check state of the paper tape reader.
        /// </summary>
        [Flags]
        internal enum StatusBits : ushort
        {
            /// <summary>
            /// Bit 0: Interrupt enabled on ready for transfer
            /// </summary>
            InterruptEnabled = 1 << 0,
            /// <summary>
            /// Bit 2: Read is active
            /// </summary>
            ReadActive = 1 << 2,
            /// <summary>
            /// Bit 3: Reader ready for transfer (character read)
            /// </summary>
            ReadyForTransfer = 1 << 3,
        }

        /// <summary>
        /// Control Word bits (IOX +3, Write)
        /// Written by CPU to configure the paper tape reader.
        /// </summary>
        [Flags]
        internal enum ControlBits : ushort
        {
            /// <summary>
            /// Bit 0: Enable interrupt on ready for transfer
            /// </summary>
            InterruptEnable = 1 << 0,
            /// <summary>
            /// Bit 2: Activate read
            /// </summary>
            Activate = 1 << 2,
            /// <summary>
            /// Bit 3: Ready for transfer
            /// </summary>
            ReadyForTransfer = 1 << 3,
            /// <summary>
            /// Bit 4: Device clear
            /// </summary>
            DeviceClear = 1 << 4,
        }
        public NDBusPapertapeReader(byte thumbwheel, byte maxunits = 1) : base("Papertape reader", maxunits)
        {
            switch (thumbwheel)
            {
                case 0:

                    base.NDBusAddressBase = Numeric.ParseIntValue("0400"); // PaperTape reader from o400-0403
                    base.NDBusAddressLength = 4;

                    base.InterruptLevel = 12; // Input channel interrupt = 12
                    base.IdentCode = (ushort)Numeric.ParseIntValue("02");
                    break;
                case 1:

                    base.NDBusAddressBase = Numeric.ParseIntValue("0404"); // PaperTape reader from o404-0407
                    base.NDBusAddressLength = 4;

                    base.InterruptLevel = 12; // Input channel interrupt = 12
                    base.IdentCode = (ushort)Numeric.ParseIntValue("022");
                    break;

                default:
                    throw new Exception($"Unexpected thumbweel code {thumbwheel} in {MemoryName}");
            }
            base.SetMemoryName($"Papertape reader {Numeric.Num2Str(thumbwheel + 1, trim: true)}");
        }
        StatusBits status = StatusBits.ReadyForTransfer;
        byte characterBuffer = 0;
        long _tapePosition = 0;

        override public void Reset()
        {
            // Clear all — ReadyForTransfer stays set
            status = StatusBits.ReadyForTransfer;
            characterBuffer = 0;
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
                    value = characterBuffer;
                    if (peek) break;
                    status &= ~StatusBits.ReadyForTransfer;
#if DEBUG_DETAIL_PLUS_DESCRIPTION
                    Log($"Read DataRegister= 0x{value:X2}");
#endif
                    break;

                case Register.ReadStatusRegister:
                    value = (ushort)status;

#if DEBUG_DETAIL_PLUS_DESCRIPTION
                    string statusDescription = "";

                    if ((status & StatusBits.InterruptEnabled) != 0) statusDescription += "[Interrupt Enabled] ";
                    if ((status & StatusBits.ReadActive) != 0) statusDescription += "[Read Active] ";
                    if ((status & StatusBits.ReadyForTransfer) != 0) statusDescription += "[Ready For Transfer] ";

                    if (!peek) Log($"Read StatusRegister= 0x{value:X2} => {statusDescription}");
#endif

                    break;
            }
#if DEBUG_DETAIL
            if (!peek) Log($"Read from {r} value {Numeric.Num2Str(value)}");
#endif
            return value;
        }
        override public void Write(int address, ushort value)
        {
            Register r = (Register)address;
#if DEBUG_DETAIL
            Log($" Write to {r} value {Numeric.Num2Str(value)}");
#endif

            switch (r)
            {
                case Register.WriteDataBuffer:
                    // Not for PaperTapeReader!!

#if DEBUG_DETAIL_PLUS_DESCRIPTION
                    Log($"Write Databuffer = 0x{value:X2}");
#endif
                    break;
                case Register.WriteControlWord:
                    ControlBits control = (ControlBits)value;

#if DEBUG_DETAIL_PLUS_DESCRIPTION
                    string statusDescription = "";

                    if ((control & ControlBits.InterruptEnable) != 0) statusDescription += "[Interrupt Enabled] ";
                    if ((control & ControlBits.Activate) != 0) statusDescription += "[Read Active] ";
                    if ((control & ControlBits.ReadyForTransfer) != 0) statusDescription += "[Ready For Transfer] ";
                    if ((control & ControlBits.DeviceClear) != 0) statusDescription += "[Device clear] ";

                    Log($"Write ControlWord = 0x{value:X2} => {statusDescription}");
#endif

                    // Set IE bit in status from control
                    if ((control & ControlBits.InterruptEnable) != 0)
                        status |= StatusBits.InterruptEnabled;
                    else
                        status &= ~StatusBits.InterruptEnabled;

                    // Set ReadActive and ReadyForTransfer from control
                    if ((control & ControlBits.Activate) != 0)
                        status |= StatusBits.ReadActive;
                    else
                        status &= ~StatusBits.ReadActive;

                    if ((control & ControlBits.ReadyForTransfer) != 0)
                        status |= StatusBits.ReadyForTransfer;
                    else
                        status &= ~StatusBits.ReadyForTransfer;

                    if ((control & ControlBits.DeviceClear) != 0)
                    {
                        status &= ~StatusBits.ReadActive;
                        characterBuffer = 0;
                        _tapePosition = 0;
                    }

                    SetInterruptBit((status & StatusBits.InterruptEnabled) != 0
                        && (status & StatusBits.ReadyForTransfer) != 0);

                    // Read next byte from tape
                    if ((status & StatusBits.ReadActive) != 0)
                    {
                        status &= ~StatusBits.ReadyForTransfer;

                        int byteRead = ReadCharacterFromStorage(0, _tapePosition);
                        if (byteRead >= 0)
                        {
                            characterBuffer = (byte)byteRead;
                            _tapePosition++;
                            Debug.WriteLine($"R:{characterBuffer:X2}");
                            status |= StatusBits.ReadyForTransfer;

                            SetInterruptBit((status & StatusBits.InterruptEnabled) != 0
                                && (status & StatusBits.ReadyForTransfer) != 0);
                        }
                        else
                        {
#if DEBUG_DETAIL_PLUS_DESCRIPTION || DEBUG_DETAIL
                            Log($"Read from paper-file failed => EOF or no file attached");
                            status &= ~StatusBits.ReadyForTransfer;
#endif
                        }
                        status &= ~StatusBits.ReadActive;
                    }

                    SetInterruptBit((status & StatusBits.InterruptEnabled) != 0
                        && (status & StatusBits.ReadyForTransfer) != 0);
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



/*


Some :BPUN files have no preamble, they start with just the 'Start' and 'Boot' fields, followed by the exclamation mark and the rest. These files obviously can't run stand-alone.
The bootstrap loader used for :BPUN files is as follows. 'ORG' would be 177400 for the example in the hexdump above.

%
% Paper Tape Reader Bootstrap Loader
% The paper tape is a character (byte) storage.
% 'ORG' is a 16-bit word, in octal.
% The rest of the bootstrap loader is also in octal,
% all written as ASCII with parity, each octal value
% terminated with CR or CR/LF.
% Loading of the Boostrap Loader stops when an exclamation
% mark (!) is found on the tape.
%
       ORG/		% Tell hardware loader where to write the following.
ORG,   COPY 0 DD	% 0 =: D % Init checksum register
% Read Address word:
       JPL * 21		% Call GetW
       COPY SA DX	% A =: X % Store address in X
% Read Count word:
       JPL * 17		% Call GetW
       COPY SA DT	% A =: T % Store count in T

% Read Data (program), word by word, decrement T until T is zero:
next,  JPL * 15		% Call GetW
       STA ,X 0		% A =: (X) % Store word in (X) (i.e. at address)
       RADD SA DD	% A+D =: D % Add up checksum
       RADD CM1 0 DT	% T-1 =: T % Decrement T
       SKP IF DT UEQ 0	% IF T != 0 goto cont % Done?
       JMP * 3		% Otherwise goto done (i.e. T has become zero)
cont,  AAX 1		% X+1 =: X % Increment X (which points to address)
       JMP * - 7	% goto next

% Read Checksum word:
done,  JPL * 5		% Call GetW
       RSUB SD DA	% A-D =: D % Check if A = D           % Checksum OK?
       JAZ * 23		% Goto Run		              % Yes
       WAIT 77		% Stop,[1]  show 77 in operator panel % No

tmp,			% Holding space for upper byte of a word

% Function to get a 16-bit word from paper tape reader:
GetW,  COPY SL DA	% L =: A
       STA * 16		% A =: L-reg   % Store L in memory
       JPL * 6		% Call rdbyt   % Get higher byte
       SHA ROT - 10	% A << 8       % (shift 8 bits arithmetic left)
       STA * - 5	% A =: tmp     % Store upper byte of word
       JPL * 3		% Call rdbyt   % Get lower byte
       ADD * - 7	% A + tmp =: A % A now contains 16-bit word
       JMP I * 10	% Goto (L-reg) % Return

rdbyt, SAA 4		% 4 =: A       % Set bit 2: function "Activate"
       IOX 403		% Write control register paper tape reader (activate)
wait,  IOX 402		% STATUS =: A  % Read status register
       BSKP ONE 30 DA	% If bit 3 goto getbyt % Test bit 3: Data ready
       JMP * - 2	% goto wait    % Data not available yet
getbyt,IOX 400		% DATA =: A    % Read data register (8 bits for PTR[2])
       COPY SL DP	% L =: P       % Return (COPY SL DP: Also called EXIT)

L-reg,	    		% L-reg temporary storage

Run    JMP I * 1	% Goto (start)
start  000000		% Start address (hardcoded, may be != 000000)
btldr  177400		% Boot loader address (hardcoded)

[1] WAIT stops CPU if interrupt system is off
[2] PTR: Paper Tape Reader
 */
