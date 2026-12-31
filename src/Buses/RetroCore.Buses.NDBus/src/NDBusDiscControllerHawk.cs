//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#define DEBUG_HIGH_LEVEL
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using RetroCore.Buses.NDBus.IO;
using RetroCore.Abstractions.Chips;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{

    // Test with D:\TECOD-1451E.BPUN see http://www.ndwiki.org/wiki/ND-10325C

    // ND-100 10 MB Disk Controller
    // Implemented from "ND-11.010.01_NORD-10_HAWK_DISK_CONTROLLER" http://storage.datormuseum.se/u/96935524/Datormusuem/ND10/Manuals/ND-11.010.01_NORD-10_HAWK_DISK_CONTROLLER.pdf


    /*
	 PREPARING FOR A TRANSFER

		A disk system is classified as a Mass Storage Device. Data Transfer takes place over a DMA (Direct Memory Access channel).
		A DMA will, when started, run without CPU supervision, i.e. the transfer is controlled from the DMA interface.

		However, prior to a DMA transfer the various “control” registers must be loaded with start information.

		This information is loaded via the A-register through a P10 "channel".


		The sequence in which the control registers are loaded is of no significance. However, the preparation process is terminated when loading the control word with "Activate device" (CW2) specified.


		Example:
			* Read "Status register" (IOX 504) to check if the unit is Ready(SB3) and Busy (SB2).
			* Load "Block Address Register" (IOX 503) with the block address(disk address).
			* Load “Core Address Register” (1OX 501) with the address of the first memory access.
			* Load “Word Counter" (OX 507) with the number of words to be transferred.  Minimum 200 (oct), Maximum 6000 (oct)
			* Load "Control Word" (OX 505) with unit selection, Device Operation, interrupt enable and “Activate Device’.


		The data transfer will now start and the "word counter" is decremented and the "core address register" incremented by one for each word transferred.

		The DMA transfer is normally terminated by a word count of zero (WC= 0).


	 DISK ADDRESSING

		The disk surface is divided into 408 (406) tracks (cylinders). Four recording surfaces require four recording heads. Each track is divided into 24 (dec) (30 (oct) sectors.

		The disk address referred to as “Block Address’ is thus composed of:
			* Head Number (2 bits)
			* Cylinder Number (9 bits)
			* Sector Number (5 bits)
			
		which is a total of 16 bits.


	 BLOCK ADDRESS FORMAT

		Figure 3.1 illustrates the “Block Address Format’:

		+----+--------------+---+-----------+
		| 15 | 14   -    6  | 5 |  4  -  0  |
		+----+--------------+---+-----------+
		| D  |  Cylinder #  | S |  Sector # |
		+----+--------------+---+-----------+

		Bits	0-4		:	Designates the sector within a track.
		Bit		5		:	Surface of the (by Bit 15) selected disk (S = 0 upper surface; S = 1 lower surface).
		Bit		6-14	:	Designates the cylinder number.
		Bit		15		:	Designates the fixed (D = 1} or the removable {D = 0) disk.

		The Block Address is loaded by an IOX 503

		The unit will perform a seek operation to the addressed cylinder when an "Activate" is performed.

		SAA 4 % Activate
		1OX 505 % Device


	 ERROR INTERRUPTS

		The “Error Interrupt” is activated as a function of Status Bit number 4 (SB4) being set.

		SB4 will set if any of SB5 — SB11 become active. Refer to "Status Generation”.

		General Comments:

		We notice that SB5, SB6, SB7, and SBS will generate “Device Interrupt” and “Error Interrupt’.

		An Ident instruction will thus reset “Error Interrupt Enable’ and “Device Interrupt Enable’ if one of the above Status Bits caused the interrupt condition,


		************************
		TODO:
			Extend NDBus funtion that resets Interrupt bit to alse call base class (overridble function) so that devices can do some internal registry cleanup (like disable Errror and Device interrupt bits)
			Implement bit clearing in Hawk controller
		************************


		NOT IMPLEMENTED:
			* TEST MODE
	 */

    [Chip(0,
        Name = "ND-HAWK",
        Description = "10 megabyte cartridge disc controller",
        Manufacturer = "Norsk Data")]
    [ChipRegisterMap(typeof(NDBusHawkRegister), RegisterWidthBytes = 2)]
    public class NDBusDiscControllerHawk : NDBusDeviceBase
    {
        internal enum Register
        {
            /// <summary>
            /// IOX 500
            /// </summary>
            ReadCoreAddress,
            /// <summary>
            /// IOX 501
            /// </summary>
            LoadCoreAddress,

            /// <summary>
            /// IOX 52
            /// </summary>
            ReadSectorCounter,

            /// <summary>
            /// IOX 503
            /// </summary>
            LoadBlockAddress,

            /// <summary>
            /// IOX 504
            /// </summary>
            ReadStatusRegister,

            /// <summary>
            /// IOX 505
            /// </summary>
            LoadControlWord,

            /// <summary>
            /// IOX 506
            /// SeekInstruction (Read Block Address)
            /// </summary>
            ReadBlockAddress,

            /// <summary>
            ///  IOX 507
            /// </summary>
            LoadWordCounterRegister
        }

        /// <summary>
        /// Status Register bits (IOX +4, Read)
        /// Read by CPU to check state of the Hawk disk controller.
        /// </summary>
        [Flags]
        internal enum StatusBits : ushort
        {
            /// <summary>Bit 0: Ready for transfer, interrupt enabled</summary>
            InterruptOnDeviceReady = 1 << 0,
            /// <summary>Bit 1: Error interrupt enabled</summary>
            InterruptOnError = 1 << 1,
            /// <summary>Bit 2: Device active</summary>
            DeviceActive = 1 << 2,
            /// <summary>Bit 3: Device ready for transfer</summary>
            ReadyForTransfer = 1 << 3,
            /// <summary>Bit 4: Inclusive OR of errors (status bits 5-11)</summary>
            InclusiveOrErrors = 1 << 4,
            /// <summary>Bit 5: Write protect violation</summary>
            WriteProtectViolation = 1 << 5,
            /// <summary>Bit 6: Timeout</summary>
            Timeout = 1 << 6,
            /// <summary>Bit 7: Hardware error</summary>
            HardwareError = 1 << 7,
            /// <summary>Bit 8: Address mismatch</summary>
            AddressMismatch = 1 << 8,
            /// <summary>Bit 9: Parity error</summary>
            ParityError = 1 << 9,
            /// <summary>Bit 10: Compare error</summary>
            CompareError = 1 << 10,
            /// <summary>Bit 11: Missing clock(s)</summary>
            MissingClocks = 1 << 11,
            /// <summary>Bit 12: Transfer complete (WC clocked down to 0)</summary>
            TransferComplete = 1 << 12,
            /// <summary>Bit 13: Transfer on (read/write gate active)</summary>
            TransferOn = 1 << 13,
            /// <summary>Bit 14: On cylinder (heads reached addressed cylinder)</summary>
            OnCylinder = 1 << 14,
            /// <summary>Bit 15: Loaded by previous control word (WriteFormat)</summary>
            WriteFormat = 1 << 15,

            /// <summary>Mask of all error bits (5-11) used for InclusiveOrErrors computation</summary>
            ErrorMask = WriteProtectViolation | Timeout | HardwareError | AddressMismatch
                | ParityError | CompareError | MissingClocks,
        }

        /// <summary>
        /// Control Word bits (IOX +5, Write)
        /// Written by CPU to configure the Hawk disk controller.
        /// </summary>
        [Flags]
        internal enum ControlBits : ushort
        {
            /// <summary>Bit 0: Enable interrupt on device ready for transfer</summary>
            InterruptOnReady = 1 << 0,
            /// <summary>Bit 1: Enable interrupt on errors</summary>
            InterruptOnError = 1 << 1,
            /// <summary>Bit 2: Activate device</summary>
            Activate = 1 << 2,
            /// <summary>Bit 3: Test mode</summary>
            TestMode = 1 << 3,
            /// <summary>Bit 4: Device clear</summary>
            DeviceClear = 1 << 4,
            /// <summary>Bit 5: Address bit 16</summary>
            AddressBit16 = 1 << 5,
            /// <summary>Bit 6: Address bit 17</summary>
            AddressBit17 = 1 << 6,
            // Bits 7-8: Not assigned
            /// <summary>Bit 14: Marginal recovery</summary>
            MarginalRecovery = 1 << 14,
            /// <summary>Bit 15: Write Format</summary>
            WriteFormat = 1 << 15,
        }

        /// <summary>
        /// Device operation. Set by bit 11-12 in control word.
        /// </summary>
        internal enum DeviceOperation
        {
            ReadTransfer,
            WriteTransfer,
            ReadParity,
            Compare
        }
        public NDBusDiscControllerHawk(byte thumbwheel, byte maxunits = 4) : base("Disk", maxunits)
        {

            switch (thumbwheel)
            {
                case 0:

                    base.NDBusAddressBase = Numeric.ParseIntValue("0500"); // HDD Disk from o500-0507
                    base.NDBusAddressLength = 8;

                    base.InterruptLevel = 11; // Disk
                    base.IdentCode = (ushort)Numeric.ParseIntValue("01");

                    // ND Logical DeviceNo = 502
                    break;

                case 1:

                    base.NDBusAddressBase = Numeric.ParseIntValue("0510"); // HDD Disk from o510-0517
                    base.NDBusAddressLength = 8;

                    base.InterruptLevel = 11; // Disk
                    base.IdentCode = (ushort)Numeric.ParseIntValue("05"); ;

                    // ND Logical DeviceNo = 1104
                    break;

                default:
                    throw new Exception($"Unexpected thumbweel code {thumbwheel} in {MemoryName}");
            }

            base.SetMemoryName($"Hawk Disk Controller {Numeric.Num2Str(thumbwheel + 1, trim: true)}");

        }

        override public void Reset()
        {
            coreAddress = 0;
            blockAddress = 0;
            blockAddressHiBits = 0;
            wordCounter = 0;
            status &= ~(StatusBits.CompareError | StatusBits.HardwareError | StatusBits.InclusiveOrErrors);
            status |= StatusBits.ReadyForTransfer;
        }



        internal override ushort IDENT(ushort level)
        {
            status &= ~(StatusBits.InterruptOnDeviceReady | StatusBits.InterruptOnError);
            return base.IDENT(level);
        }


        StatusBits status = StatusBits.OnCylinder;
        bool fixedDrive = false;

        private uint coreAddress;
        private ushort wordCounter;
        private long sectorCounter; // wtf is this ?

        uint blockAddress = 0;
        uint blockAddressHiBits = 0;
        byte selectedUnit = 0;
        DeviceOperation deviceOperation;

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
                case Register.ReadCoreAddress:
                    value = (ushort)coreAddress;
                    break;
                case Register.ReadSectorCounter:
                    value = (ushort)sectorCounter;
                    break;
                case Register.ReadStatusRegister:

                    /*
					Status Word
						O	Ready for transfer, interrupt enabled
						1	Error interrupt enabled
						2	Device active
						3	Device reacty for transfer
						4	Inclusive OR of errors (status bits 5 - 11)
						5	Write protect viotate
						6	Time out
						7	Hardware error
						8	Address mismatch
						9	Parity error
						10	Compare error
						11	Missing clock(s)
						12	Transfer complete - When all words have been transfered (WC clocks down to 0) this will be set
						13	Transfer on  - Is active when performin a Read or a Write transfer. Indicated by the Read or Write gate being active. Any data transfter to/from HAWK will set bit 13.
						14	On cylinder - It means that the read/write heads have reached the cylinger address last issued from the controllwe. It will be inactive when the read/write heads are moving.
						15	Bit 15 loaded by previous control word
					*/
                    // Compute InclusiveOrErrors (bit 4) from error bits (5-11)
                    StatusBits computed = status;
                    if ((computed & StatusBits.ErrorMask) != 0)
                        computed |= StatusBits.InclusiveOrErrors;
                    else
                        computed &= ~StatusBits.InclusiveOrErrors;
                    value = (ushort)computed;
                    break;
                case Register.ReadBlockAddress:

                    value = (ushort)blockAddress;
                    break;
                default:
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
			Log($"Write to {r} value {Numeric.Num2Str(value)}");
#endif
            switch (r)
            {
                case Register.LoadCoreAddress:
                    coreAddress = value;
                    break;
                case Register.LoadBlockAddress:
                    /*
						+----+--------------+---+-----------+
						| 15 | 14   -    6  | 5 |  4  -  0  |
						+----+--------------+---+-----------+
						| D  |  Cylinder #  | S |  Sector # |
						+----+--------------+---+-----------+

						Bits	0-4		:	Designates the sector within a track.
						Bit		5		:	Surface of the (by Bit 15) selected disk (S = 0 upper surface; S = 1 lower surface).
						Bit		6-14	:	Designates the cylinder number.
						Bit		15		:	Designates the fixed (D = 1) or the removable (D = 0) disk

						The disk surface is divided into 408 (406) tracks (cylinders). Four recording surfaces require four recording heads.
						Each track is divided into 24 (dec) (30 oct) sectors.
					 */
                    blockAddress = ((uint)(value & 0x7FFF));
                    fixedDrive = (value & 1 << 15) != 0;
                    break;
                case Register.LoadControlWord:
                    /*
					  Control Word
						0	Enable interrupt on device ready for transfer
						1	Enable interrupt on errors
						2	Activate device
						3	Test mode
						4	Device clear
						5	Address bit 16
						6	Address bit 17
						7-8 Not assigned
						9	Unit select
						10	Unit select
						11	Device operation
						12	Device operation
						13	Not assigned
						14	Marginal recovery
						15	Write Format


						Unit Select Code:
							Bit Number	10	9
										0	0	Unit 0
										0	1	Unit 1
										1	0	Unit 2
										1	1	Unit 3

						Device Oneration Code:
							Bit Number  12	11
										0	0	Read Transfer
										0	1	Write Transfer
										1	0	Read Parity
										1	1	Compare

						To format a disk the formatting switch must be turned on. Write transfer and Write Format must be specified.
					 */

                    ControlBits control = (ControlBits)value;

                    bool wasInterruptOnReady = (status & StatusBits.InterruptOnDeviceReady) != 0;

                    // Set interrupt enable bits in status from control
                    if ((control & ControlBits.InterruptOnReady) != 0)
                        status |= StatusBits.InterruptOnDeviceReady;
                    else
                        status &= ~StatusBits.InterruptOnDeviceReady;

                    if ((control & ControlBits.InterruptOnError) != 0)
                        status |= StatusBits.InterruptOnError;
                    else
                        status &= ~StatusBits.InterruptOnError;

                    // Activate sets DeviceActive
                    if ((control & ControlBits.Activate) != 0)
                        status |= StatusBits.DeviceActive;
                    else
                        status &= ~StatusBits.DeviceActive;

                    if (!wasInterruptOnReady && (status & StatusBits.InterruptOnDeviceReady) != 0)
                    {
                        SetInterruptBit(InterruptLevel);
                    }

                    // Device clear
                    if ((control & ControlBits.DeviceClear) != 0)
                    {
                        coreAddress = 0;
                        blockAddress = 0;
                        blockAddressHiBits = 0;
                        wordCounter = 0;
                        status &= ~(StatusBits.CompareError | StatusBits.HardwareError | StatusBits.InclusiveOrErrors);
                        status |= StatusBits.ReadyForTransfer;
                    }

                    blockAddressHiBits = ((uint)((value >> 5) & 0x3)); // Bit 16 and 17 for the address is stored in bit 5-6 bit in the ControlWord

                    selectedUnit = ((byte)((value >> 5) & 0x3));
                    deviceOperation = (DeviceOperation)((value >> 11) & 0b11);

                    // WriteFormat (bit 15)
                    if ((control & ControlBits.WriteFormat) != 0)
                        status |= StatusBits.WriteFormat;
                    else
                        status &= ~StatusBits.WriteFormat;

                    // We are "always" on-cylinder :)
                    status |= StatusBits.OnCylinder;

                    if ((status & StatusBits.DeviceActive) != 0)
                    {
                        ExecuteGo();
                    }
                    break;
                case Register.LoadWordCounterRegister:
                    wordCounter = value;
                    break;
            }


        }

        int sectorsPrTrack = 30;
        int headsPrCylinder = 1;
        /// <summary>
        /// Map CHS tupple to LBA (Logical Block Address)
        /// </summary>
        /// <param name="cylinder"></param>
        /// <param name="head"></param>
        /// <param name="sector"></param>
        /// <returns></returns>
        /// https://en.m.wikipedia.org/wiki/Cylinder-head-sector
        /// https://en.m.wikipedia.org/wiki/Logical_block_addressing
        long ConvertCHStoLBA(uint cylinder, uint head, uint sector)
        {
            // LBA = (C × HPC + H) × SPT + (S − 1)

            if ((cylinder == 0) && (head == 0) && (sector == 0)) return 0; // invalid, but used by SeekToZero

            return (cylinder * headsPrCylinder + head) * sectorsPrTrack + (sector); // was (sector-1), but for this BigDisk driver sector 0 is the start sector (not 1)
        }

        private void ExecuteGo()
        {



            /*
			+----+--------------+---+-----------+
			| 15 | 14   -    6  | 5 |  4  -  0  |
			+----+--------------+---+-----------+
			| D  |  Cylinder #  | S |  Sector # |
			+----+--------------+---+-----------+
			
			Bits	0-4		:	Designates the sector within a track.
			Bit		5		:	Surface of the (by Bit 15) selected disk (S = 0 upper surface; S = 1 lower surface).
			Bit		6-14	:	Designates the cylinder number.
			Bit		15		:	Designates the fixed (D = 1) or the removable (D = 0) disk

			*/

            uint sector = blockAddress & 0b11111;
            uint surface = (blockAddress >> 5) & 0x01;
            uint cylinder = (blockAddress >> 8) & 0x7F;

            bool isFixed = ((blockAddress >> 15) & 0x01) != 0;


            long lba = ConvertCHStoLBA(cylinder, surface, sector);

            /*
			 block  # - blockAddrrss
			DUMP PAGE i file-sys-inv

0 = 0  = 00000000
1 = 8  = 00001000
2= 16  = 00010000
3=32   = 00100000
4=40   = 00101000
5=48   = 00110000
6=64   = 01000000
7=72   = 01001000
8=80   = 01010000
9=96   = 01100000
10=104 = 01101000
			 
			 */



            // Seems like the sector size for HAWK is 256bytes/128Word  (which matches SIntran dump to HAWK)
            // 7.2 MO READ TRANSFER... If the word count specified is greater then 128 (one sector) the data read operation will resume the following sector unil the wc is zero
            // Note: a maximum of 24 (decimal) sectors can be read in one operation

            // However.. IN 3.1.1 Sector format in the ND-11.010.01 NORD-10 HAWK DISK Controller it shows secotr data size of 2048
            //long position = (blockAddress * 256);

            long position = lba * 256;

            int wordsToRead = wordCounter;


            status &= ~(StatusBits.TransferComplete | StatusBits.HardwareError);

            if (!IsDeviceAttached(selectedUnit))
            {
                Log($"No disk attached to {selectedUnit}");
                return;
            }
#if DEBUG_HIGH_LEVEL
            Log($"Executing command {deviceOperation} on drive {selectedUnit} blockAddress {blockAddress:X4]} lba {lba} wc {wordsToRead} [MEM: {Numeric.Num2Str(coreAddress | blockAddressHiBits << 16)}] [sector {sector} cylinder {cylinder} surface {surface}] => position {position}");
#endif

            status |= StatusBits.OnCylinder;
            switch (deviceOperation)
            {
                case DeviceOperation.ReadTransfer:
                {
                    status |= StatusBits.TransferOn;
                    int byteCount = wordsToRead * 2;
                    byte[] block = ReadBlockFromStorage(selectedUnit, position, byteCount);
                    if (block == null)
                    {
                        status |= StatusBits.HardwareError;
                        if ((status & StatusBits.InterruptOnError) != 0)
                            base.SetInterruptBit(InterruptLevel);
                        return;
                    }

                    int offset = 0;
                    while (wordsToRead > 0)
                    {
                        ushort word = (ushort)((block[offset] << 8) | block[offset + 1]);
                        DMAWrite(coreAddress | blockAddressHiBits << 16, word);
                        coreAddress++;
                        wordsToRead--;
                        offset += 2;
                    }
                    ReturnBlockBuffer(block);
                    QueueIODelay(IODELAY_HDD, ReadEnd, selectedUnit, InterruptLevel);
                    break;
                }
                case DeviceOperation.WriteTransfer:
                {
                    if ((status & StatusBits.WriteFormat) != 0)
                    {
                        Log($"Starting WRITE FORMAT on drive position {position}");
                    }
                    else
                    {
                        status |= StatusBits.TransferOn;
                        int byteCount = wordsToRead * 2;
                        byte[] block = new byte[byteCount];
                        int offset = 0;
                        while (wordsToRead > 0)
                        {
                            int data = DMARead(coreAddress | blockAddressHiBits << 16);
                            block[offset] = (byte)((data >> 8) & 0xFF);
                            block[offset + 1] = (byte)(data & 0xFF);
                            coreAddress++;
                            wordsToRead--;
                            offset += 2;
                        }

                        if (!WriteBlockToStorage(selectedUnit, position, block, byteCount))
                        {
                            status |= StatusBits.HardwareError;
                            if ((status & StatusBits.InterruptOnError) != 0)
                                base.SetInterruptBit(InterruptLevel);
                            return;
                        }

                        QueueIODelay(IODELAY_HDD, ReadEnd, selectedUnit, InterruptLevel);
                    }
                    break;
                }
                case DeviceOperation.ReadParity:
                    Log($"Starting READ PARITY on drive position {position}");
                    QueueIODelay(IODELAY_HDD, ReadEnd, selectedUnit, InterruptLevel);
                    break;

                case DeviceOperation.Compare:
                {
                    Log($"Starting COMPARE on drive position {position}");
                    status &= ~StatusBits.CompareError;

                    int byteCount = wordsToRead * 2;
                    byte[] block = ReadBlockFromStorage(selectedUnit, position, byteCount);
                    if (block == null)
                    {
                        status |= StatusBits.HardwareError;
                        if ((status & StatusBits.InterruptOnError) != 0)
                            base.SetInterruptBit(InterruptLevel);
                        return;
                    }

                    int offset = 0;
                    while (wordsToRead > 0)
                    {
                        ushort diskWord = (ushort)((block[offset] << 8) | block[offset + 1]);
                        int memData = DMARead(coreAddress);

                        if (memData != diskWord)
                        {
                            ReturnBlockBuffer(block);
                            status |= StatusBits.CompareError;
                            if ((status & StatusBits.InterruptOnError) != 0)
                                base.SetInterruptBit(InterruptLevel);
                            return;
                        }

                        coreAddress++;
                        wordsToRead--;
                        offset += 2;
                    }
                    ReturnBlockBuffer(block);
                    QueueIODelay(IODELAY_HDD, ReadEnd, selectedUnit, InterruptLevel);
                    break;
                }
            }
        }

        internal bool ReadEnd(int drive)
        {
            status |= StatusBits.TransferComplete;
            status &= ~(StatusBits.TransferOn | StatusBits.DeviceActive);
            return (status & StatusBits.InterruptOnDeviceReady) != 0;
        }
    }
}
