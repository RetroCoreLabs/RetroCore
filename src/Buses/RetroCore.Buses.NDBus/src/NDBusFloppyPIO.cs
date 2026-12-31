//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Net.Http;
using RetroCore.Buses.NDBus.IO;
using RetroCore.Abstractions.Chips;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

/*
 * 
 * Driver passes all testes in FLOPPY-FU-1986F
 * 18.04.2023
 * 
 * Not really sure which controller card this PIO (ie none-DMA) card maps to, but I am guessing one of these for NORD-10: 
 *  PCB 1111 - http://www.sintran.com/hardware/nd-10/nd-322368.html
 *  PCB 1118 - http://sintran.com/norsk-data/hardware/nd-10/nd-322373.html
 *  
 *  
 * TODO:
 *  Add: Permanent solution for "deleted sector"

https://www.ndwiki.org/wiki/ND_floppy_disks

Format	Identification	Sector size			Sectors/t	Tracks/s	Sides/Density	Capacity pages
0b		IBM SYS-32-II	512 bytes/sector	8			77			SS/SD			154

 The 8" Norsk Data format 0b was 512 bytes/sector, single sided/single density, 8 sectors per track, 77 tracks. 
 The total capacity was 154 pages of 2048 bytes per page. Of this 148 pages could be allocated for files.

*/
namespace RetroCore.Buses.NDBus
{

    /// <summary>
    /// Floppy Disk Controller
    /// This is NOT the Device 3027
    /// 
    /// Implemented in according to the "ND-11.012.01 FLOPPY DISK SYSTEM"
    /// </summary>
    /// 
    /// See ND-06.015.02 100 - Functional Description - Chapter B-4 (ND-100 Floppy Disk Programmin Specificaion) - Page 286

    [Chip(0,
        Name = "ND floppy controller",
        Description = "Floppy controller with programmed I/O",
        Manufacturer = "Norsk Data",
        PartNumber = "3010")]
    [ChipRegisterMap(typeof(NDBusFloppyPioRegister), RegisterWidthBytes = 2)]
    public class NDBusFloppyPIO : NDBusDeviceBase
    {
        internal enum Register
        {
            /// <summary>
            /// Read data buffer
            ///
            /// IOX +0
            /// Reads one 16-bit word from the interface buffer.
            /// Buffer address is automatically incremented after execution of the instruction
            /// </summary>
            ReadDataBuffer,

            /// <summary>
            /// Write data buffer
            /// 
            /// IOX +1
            /// 
            /// Writew one 16-bit word to the interface buffer.
            /// Buffer address is automatically incremented after execution of the instruction
            /// </summary>
            WriteDataBuffer,

            /// <summary>
            /// Read status register No. 1
            /// RSR1
            ///
            /// IOX +2
            /// </summary>
            ReadStatusRegister1,

            /// <summary>
            /// Write control word
            /// WCWD
            /// IOX +3
            /// </summary>
            WriteControlWord,

            /// <summary>
            /// Read status register No. 2
            /// IOX +4
            /// </summary>
            ReadStatusRegister2,

            /// <summary>
            /// Write Drive Address/ Write Difference
            /// IOX +5
            /// </summary>
            WriteDriveAddress,

            /// <summary>
            /// Read test
            /// IOX +6
            /// </summary>
            ReadTestData,

            /// <summary>
            /// Write Sector/ Write Test Byte
            /// IOX +7
            /// </summary>
            WriteSector

        }

        internal enum DriveCommand
        {
            FormatTrack,
            WriteData,
            WriteDeletedData,
            ReadID,
            ReadData,
            Seek,
            Recalibrate,
            ControlReset,
            None
        }

        /// <summary>
        /// Status Register 1 bits (RSR1, IOX +2, Read)
        /// Read by CPU to check state of the floppy controller.
        /// </summary>
        [Flags]
        internal enum StatusRegister1Bits : ushort
        {
            // Bit 0: not used
            /// <summary>
            /// Bit 1: Interrupt enabled
            /// </summary>
            InterruptEnabled = 1 << 1,
            /// <summary>
            /// Bit 2: Device busy
            /// </summary>
            DeviceBusy = 1 << 2,
            /// <summary>
            /// Bit 3: Device ready for transfer
            /// </summary>
            ReadyForTransfer = 1 << 3,
            /// <summary>
            /// Bit 4: Inclusive OR of bits in status register 2 (error occurred)
            /// </summary>
            InclusiveOrReg2 = 1 << 4,
            /// <summary>
            /// Bit 5: Sector contained a deleted data address mark
            /// </summary>
            DeleteRecord = 1 << 5,
            /// <summary>
            /// Bit 6: Read or write operation completed
            /// </summary>
            ReadWriteComplete = 1 << 6,
            /// <summary>
            /// Bit 7: Seek or recalibrate completed
            /// </summary>
            SeekComplete = 1 << 7,
            /// <summary>
            /// Bit 8: Timeout (~1.5 seconds)
            /// </summary>
            TimeOut = 1 << 8,
        }

        /// <summary>
        /// Control Word bits (WCWD, IOX +3, Write)
        /// Written by CPU to configure the floppy controller and issue commands.
        /// </summary>
        [Flags]
        internal enum ControlWordBits : ushort
        {
            // Bit 0: not used
            /// <summary>
            /// Bit 1: Enable interrupt
            /// </summary>
            EnableInterrupt = 1 << 1,
            /// <summary>
            /// Bit 2: Autoload
            /// </summary>
            Autoload = 1 << 2,
            /// <summary>
            /// Bit 3: Test mode
            /// </summary>
            TestMode = 1 << 3,
            /// <summary>
            /// Bit 4: Device clear (deselects drive)
            /// </summary>
            DeviceClear = 1 << 4,
            /// <summary>
            /// Bit 5: Clear interface buffer address
            /// </summary>
            ClearBufferAddress = 1 << 5,
            /// <summary>
            /// Bit 6: Enable timeout
            /// </summary>
            EnableTimeout = 1 << 6,
            // Bit 7: not used
            /// <summary>
            /// Bit 8: Format track command
            /// </summary>
            FormatTrack = 1 << 8,
            /// <summary>
            /// Bit 9: Write data command
            /// </summary>
            WriteData = 1 << 9,
            /// <summary>
            /// Bit 10: Write deleted data command
            /// </summary>
            WriteDeletedData = 1 << 10,
            /// <summary>
            /// Bit 11: Read ID command
            /// </summary>
            ReadID = 1 << 11,
            /// <summary>
            /// Bit 12: Read data command
            /// </summary>
            ReadData = 1 << 12,
            /// <summary>
            /// Bit 13: Seek command
            /// </summary>
            Seek = 1 << 13,
            /// <summary>
            /// Bit 14: Recalibrate command
            /// </summary>
            Recalibrate = 1 << 14,
            /// <summary>
            /// Bit 15: Control reset
            /// </summary>
            ControlReset = 1 << 15,

            /// <summary>
            /// Mask for command bits (bits 8-15)
            /// </summary>
            CommandMask = 0xFF00,
        }

        /// <summary>
        /// Status Register 2 bits (RSR2, IOX +4, Read)
        /// Error status register.
        /// </summary>
        [Flags]
        internal enum StatusRegister2Bits : ushort
        {
            // Bits 0-7: not used
            /// <summary>
            /// Bit 8: Drive not ready (not powered, door open, no diskette, invalid address)
            /// </summary>
            DriveNotReady = 1 << 8,
            /// <summary>
            /// Bit 9: Write protected diskette
            /// </summary>
            WriteProtect = 1 << 9,
            // Bit 10: not used
            /// <summary>
            /// Bit 11: Sector missing (cannot locate desired sector)
            /// </summary>
            SectorMissing = 1 << 11,
            /// <summary>
            /// Bit 12: CRC error
            /// </summary>
            CRCError = 1 << 12,
            // Bit 13: not used
            /// <summary>
            /// Bit 14: Data overrun (byte lost in transfer)
            /// </summary>
            DataOverrun = 1 << 14,
        }

        #region  Bit defintion for WriteDriveAddress/WDAD
        /*
		 * These are 2 instructions, depending on bit 0 in the A register.

		 A) Bit 0=1: Write drive address

				This instruction selects drive and format.

				Bits 1-7		:	Not used
				Bits 8-10		:	Drive address(unit number) 0, 1 or 2
				Bit 11			:	Deselect drives
				Bits 12-13		:	Not used
				Bits 14-15		:	Format select

				Bit 15. Bit 14	:	Format(all numbers decimal)
				------	-------		-----------------------------------------
					0	x			IBM 3740 128 bytes/sector 26 sectors/track
					1	0			IBM 3600 256 bytes/sector 15 sectors/track
					1	1			IGM System 32-11 512 bytes/sector & sectors/track

		B) Bit 0=0: Write difference


			This is the difference between current track and desired track. It is used as an argument for the seek command.

				Bits 1-7		:	Not used
				Bits 8-14		:	Difference between current and desired track
				Bit 15			:	Direction select
					Bit 15=0	:	Access ‘out’ to a lower track address”
					Bit 15=1	:	 Access ‘in’ to 3 higher track address

		*/

        #endregion  Bit defintion for WriteDriveAddress/WDAD

        #region  Bit defintion for ReadTestData/RTST

        /*

			This instruction is used for simulation of a data transfer between the floppy disk system and the NORD-10/S interface.

			It does not transfer data from the NORD-10/S interface to the A register, but puts one 8-bit byte into the interface buffer each time the instruction is executed.
			The bytes are packed to 16-bit words in the buffer, and may later be read by IOX RDAT instructions.

			The byte may be chosen by using the IOX WSCT instruction(see description of IOX WSCT).

			IOX RTST is used for test purposes only, and does not generate interrupt and busy signals.
			The instruction is only active when the interface is set in test mode by the following instructions:

				SAA 10
				IOX WCWD

			To reset test mode, the following instructions must be used:

				SAA 0
				IOX WCWD % reset test mode bit
				SAA 20
				IOX WCWD % device clear
		*/
        #endregion Bit defintion for ReadTestData/RTST


        #region Bit defintion for WriteSector/WSCT

        /*
			Write Sector/Write Test Byte (IOX WSCT}

			When the interface is set in tast mode, this instruction loads the test byte which is wansterred by the IOX RTST command.

			If not in test mode, this instruction loads the sector number to be used in a subsequent read/write commend.

			A) Not in test mode:

				Bits 0-7	:	Not used
				Bits 8-14	:	Sector to be used in a subsequent read/write command.
								Sector range (octal) for different formats:

								1-32 for IBM 3740
								1-17 for IBM 3600
								1-10 for IBM System 32-II

								NB: 0 must not be used.

				Bit 15		:	Sector auto increment

								lf this bit is true, the sector register is sutomaticalty incremented after each read/write command.
								Note: This auto increment is not valid past the last sectar of a track.
		 * 
		 */
        #endregion Bit defintion for WriteSector/WSCT


        ushort[] DataBuffer;
        int bufferPointer = 0;


        const int DataBufferSize = 1024; // 2KByte = 1K Word
        private readonly int BUFFER_MAX = DataBufferSize - 1; //0x3FF
        private int loadDriveAddress;
        private int selectedDrive;
        private int selectedFormat;
        private int sector;
        private int track;
        private bool sectorAutoIncrement;

        StatusRegister1Bits rsr1;
        StatusRegister2Bits rsr2;
        private bool testmodeEnabled;
        private int testmodeByte = 0; //which part of word are we now writing
        private byte testByte;
        private DriveCommand command;

        private int bytes_pr_sector = 0;
        private int sectors_pr_track = 0;
        private const int max_tracks = 77; // Track 0 to 76

        // Todo: add some way to configure if the floppy is ro or rw, p.t. its read only
        bool floppyIsWriteProtected = true;




        public NDBusFloppyPIO(byte thumbwheel, byte maxunits = 4) : base("Floppy", maxunits)
        {

            DataBuffer = new ushort[DataBufferSize];

            switch (thumbwheel)
            {
                case 0:
                    base.NDBusAddressBase = Numeric.ParseIntValue("01560"); // Floppy from o1560-1567
                    base.NDBusAddressLength = 8;
                    base.IdentCode = (ushort)Numeric.ParseIntValue("o21");
                    base.InterruptLevel = 11;
                    break;
                case 1:
                    base.NDBusAddressBase = Numeric.ParseIntValue("01570"); // Floppy from o1570-1577
                    base.NDBusAddressLength = 8;
                    base.IdentCode = (ushort)Numeric.ParseIntValue("o22");
                    base.InterruptLevel = 11;
                    break;

                default:
                    throw new Exception($"Unexpected thumbwheel code {thumbwheel} in {MemoryName}");
            }

            base.SetMemoryName($"Floppy PIO {Numeric.Num2Str(thumbwheel, trim: true)}");

        }
        override public void Reset()
        {
            bufferPointer = 0;
            rsr1 |= StatusRegister1Bits.ReadyForTransfer;
            testmodeByte = 0;
        }

        /// <summary>
        /// Set the controller state for boot.
        /// Called by the boot path after loading the BPUN bootstrapper into memory.
        /// Sets the selected drive so the bootstrap code can use the controller.
        /// </summary>
        public void InitializeForBoot(byte unit)
        {
            selectedDrive = unit;
            rsr1 |= StatusRegister1Bits.ReadyForTransfer;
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
                case Register.ReadDataBuffer:
                    value = DataBuffer[bufferPointer];
                    if (peek) break;
#if DEBUG_DATATRANSFER
					Log($"{base.MemoryName}: Read offset {bufferPointer} value = {value:X4}");
#endif
                    bufferPointer = (bufferPointer + 1) & BUFFER_MAX;

                    break;
                case Register.ReadStatusRegister1:
                    value = (ushort)rsr1;

                    if (rsr2 != 0) value |= (ushort)StatusRegister1Bits.InclusiveOrReg2;

                    // According to doc Bit 9-11 are only used when formatting, but FLOPPY-FU-1986F test these stat-bits also when doing other functions
                    int w = bufferPointer;
                    if (((w & 1 << 1) != 0) && ((w & 1 << 6) != 0)) value |= (1 << 9);
                    if (((w & 1 << 1) != 0) && ((w & 1 << 7) != 0)) value |= (1 << 10);
                    if (((w & 1 << 1) != 0) && ((w & 1 << 8) != 0)) value |= (1 << 11);

                    break;
                case Register.ReadStatusRegister2:
                    value = (ushort)rsr2;
                    break;
                case Register.ReadTestData:
                    /*
					 This instruction is used for simulation of data transfer between the Floppy Disk System and N-10 interface.
					 It does not transfer data from the N-10 interface to the A register, but puts one 8 bit byte into the interface buffer,
					 each time the instruction is executed.

					 The bytes are packed to 16 bit words in the buffer and may later be read by IOX RDAT instruction.
					 The byte may be chosen by using the IOX WSCT instruction (see description of IOX WSCT).

					 IOX RTST is used for test purposes only and does not generate interrupt and busy signals.
					 The instruction is only active when the interface is set in test mode by the following instruction:

						SAA 10
						IOX WCWD
					 */

                    if (testmodeEnabled && !peek)
                    {

                        // Calculate word pointer
                        int wbufptr = bufferPointer; // >>1 ??

                        // Read 16-bit buffer to be updated
                        ushort val = DataBuffer[wbufptr];

                        // Set LSB or MSB
                        if (testmodeByte > 0)
                        {
                            val = (ushort)((val & 0xFF00) | testByte);
                            DataBuffer[bufferPointer] = val;
                            bufferPointer = (bufferPointer + 1) & BUFFER_MAX;

                            // Reset counter for LSB/MSB
                            testmodeByte = 0;

                        }
                        else
                        {
                            val = (ushort)((val & 0x00FF) | testByte << 8);
                            DataBuffer[bufferPointer] = val;

                            // Increase counter
                            testmodeByte++;

                        }
                    }

                    break;
                default:
                    break;
            }

#if DEBUG_DETAIL
			if (!peek && r != Register.ReadDataBuffer)
				Logger.Log($"{base.MemoryName}: Read from {r} value {Numeric.Num2Str(value)}", Logger.LogLevel.Device);
#endif

            return value;
        }

        private void ClearAllErrorFlags()
        {
            rsr2 = 0;
        }


        override public void Write(int address, ushort value)
        {
            Register r = (Register)address;

#if DEBUG_DETAIL
			if (r != Register.WriteDataBuffer)
				Logger.Log($"{base.MemoryName}: Write to {r} value {Numeric.Num2Str(value)}", Logger.LogLevel.Device);
#endif

            switch (r)
            {
                case Register.WriteDataBuffer:

#if DEBUG_DATATRANSFER
					Logger.Log($"{base.MemoryName}: Write offset {bufferPointer} value = {value:X4}", Logger.LogLevel.Device);
#endif


                    DataBuffer[bufferPointer] = value;
                    bufferPointer = (bufferPointer + 1) & BUFFER_MAX;

                    break;
                case Register.WriteControlWord:
                    ControlWordBits control = (ControlWordBits)value;

                    // Set IE bit in status from control
                    if ((control & ControlWordBits.EnableInterrupt) != 0)
                        rsr1 |= StatusRegister1Bits.InterruptEnabled;
                    else
                        rsr1 &= ~StatusRegister1Bits.InterruptEnabled;

                    testmodeEnabled = (control & ControlWordBits.TestMode) != 0;

                    if ((control & ControlWordBits.Autoload) != 0)
                    {
                        // HACK HACK HACK
                        // Correct is to read track 0, sector 1
                        // Check ND-11.015.01_Floppy_Disk_Controller_3027_May_1982_ocr.PDF physical page 64

                        // FLO-MON (FLOppy-MONitor-2010F or newer) must be dumped to the diskette.

                        track = 0;
                        sector = 1;
                        bufferPointer = 0;
                        rsr1 |= StatusRegister1Bits.ReadyForTransfer;

                        /* Copy ROM into DataBuffer */
                        for (int i = 0; i < floppy_boot.Length; i++)
                        {
                            DataBuffer[i] = floppy_boot[i];
                        }
                    }


                    if ((control & ControlWordBits.DeviceClear) != 0)
                    {
                        selectedDrive = -1;

                        bufferPointer = 0;
                        rsr1 |= StatusRegister1Bits.ReadyForTransfer;
                        ClearAllErrorFlags();
                    }

                    if ((control & ControlWordBits.ClearBufferAddress) != 0)
                    {
                        bufferPointer = 0;
                        rsr1 |= StatusRegister1Bits.ReadyForTransfer;


                        // Clear buffer
                        //for (int i = 0; i < DataBufferSize; i++)
                        //	DataBuffer[i] = 0;

                        //command = DriveCommand.None;
                        //selectedFormat = 0;
                        //sector = 0;
                        //sectorAutoIncrement = false;
                        //bytes_pr_sector = 0;
                        //sectors_pr_track = 0;

                    }


                    if ((control & ControlWordBits.CommandMask) != 0)
                    {
                        rsr1 |= StatusRegister1Bits.DeviceBusy;
                        int tmp = ((value >> 8) & 0xFF);
                        for (int i = 0; i < 8; i++)
                        {
                            if ((tmp & (1 << i)) != 0)
                                command = (DriveCommand)i;
                        }

                        ExecuteGo(command);
                    }

                    SetInterruptBit((rsr1 & StatusRegister1Bits.ReadyForTransfer) != 0
                        && (rsr1 & StatusRegister1Bits.InterruptEnabled) != 0);
                    //if (readyForTransfer & interruptEnabled)
                    //{
                    //	base.GenerateInterrupt();
                    //}

                    break;
                case Register.WriteDriveAddress:
                    if ((value & 0x01) != 0)
                    {
                        // Bit 0 = 1, Write Drive Address

                        // Bit 1-2
                        loadDriveAddress = (value >> 1) & 0b11; // This instruction selects drive and format. But what does it really do ?

                        selectedDrive = (value >> 8) & 0b11;
                        selectedFormat = (value >> 14) & 0b11;

                        if ((value & (1 << 11)) != 0)
                            selectedDrive = -1; // Deselect drive

                        switch (selectedFormat)
                        {
                            case 0:
                            case 1:
                                // IBM 3740
                                bytes_pr_sector = 128;
                                sectors_pr_track = 26;
                                break;
                            case 2:
                                // IBM 3600
                                bytes_pr_sector = 256;
                                sectors_pr_track = 15;
                                break;
                            case 3:
                                // IBM System 32-II
                                bytes_pr_sector = 512;
                                sectors_pr_track = 8;
                                break;
                        }

                    }
                    else
                    {
                        // Bit 0 = 0, Write Difference
                        int difference = (value >> 8) & 0x7f; // 7 bits difference setting
                        int move_in = (value >> 15) & 0x01; ; // in means "Higher address"


                        if (move_in == 1)
                        {
                            // Move "IN" to a higher track address
                            track += difference;
                        }
                        else
                        {
                            // Move "OUT" to a lower track address
                            track -= difference;
                        }

                        if (track < 0) track = 0;
                        if (track > 76) track = 76;
                    }
                    break;
                case Register.WriteSector:

                    if (testmodeEnabled)
                    {
                        // Bites 8-15
                        testByte = (byte)((value >> 8) & 0xFF);
                    }
                    else
                    {
                        // Bits 0-7 not used

                        sector = (value >> 8) & 0x7F; // Bit 8-14 Setor to be used in subsequent Read/write command
                                                      // Sector ranges (octal)
                                                      // 1-32 for UBM 3740
                                                      // 1-17 for IBM 3600
                                                      // 1-10 for IBM System 32I1
                                                      // Sector 0 must not be used

                        // If this bit is true the sector register is automatically incremented after each read/write command.
                        // NB! This autoincrement is not valid past the last sector of a track
                        sectorAutoIncrement = (value >> 15) != 0;
                    }
#if DEBUG_DETAIL
					Logger.Log($"WriteSector: Sector = {sector} AutoIncrement = {sectorAutoIncrement}", Logger.LogLevel.Device);
#endif

                    break;
                default:
                    break;
            }
        }

        /// <summary>
        /// Set Bit 9,10 or 11 depending on rules
        /// </summary>
        /// <param name="value"></param>
        /// <param name="bufferPointer"></param>
        /// <returns></returns>
        private ushort SetBit911(ushort value, int bufferPointer)
        {
            // Big thanks to Carl-Victor for helping me fix this.

            /*	Bit  9 is active when buffer address bits 1 and 6 are active.
				Bit 10 is active when buffer address bits 1 and 7 are active.
				Bit 11 is active when buffer address bits 1 and 8 are active.

				According to doc only used when formatting, but flop-fu test
				these statbits also when doing other functions
			*/

            if ((bufferPointer & 1 << 1) != 0) // only when buffer address bits 1 are active
            {
                if ((bufferPointer & 1 << 6) != 0) value |= 1 << 9;
                if ((bufferPointer & 1 << 7) != 0) value |= 1 << 10;
                if ((bufferPointer & 1 << 8) != 0) value |= 1 << 11;

            }

            return value;

        }

        private void ExecuteGo(DriveCommand command)
        {


            ClearAllErrorFlags();

            try
            {

                int data;
                int transferWordCount = bytes_pr_sector >> 1;
                int wordsRead = 0;
                rsr1 &= ~StatusRegister1Bits.ReadyForTransfer;
                rsr1 &= ~StatusRegister1Bits.ReadWriteComplete;
                rsr1 &= ~StatusRegister1Bits.SeekComplete;
                rsr1 &= ~StatusRegister1Bits.DeleteRecord;


                // Validat that we have a selected drive, that the drive is ready and we have valid inputdata. And check if its write-protected
                if (sector <= 0)
                {
                    sector = 1; // Set valid sector
                }

                if (sector > sectors_pr_track)
                {
                    rsr2 |= StatusRegister2Bits.SectorMissing;
                    rsr1 |= StatusRegister1Bits.ReadyForTransfer;
                    rsr1 &= ~StatusRegister1Bits.DeviceBusy;
                    return;
                }

                byte unit = (byte)selectedDrive;

                if (!IsDeviceAttached(unit) || selectedDrive < 0)
                {
                    rsr2 |= StatusRegister2Bits.DriveNotReady;
                    rsr1 &= ~StatusRegister1Bits.DeviceBusy;
                    return;
                }

                floppyIsWriteProtected = IsDeviceReadOnly(unit);

                // Ok, seems like all is ok - now calculate file offset for read/write operations				
                int position = ((sector - 1) * bytes_pr_sector) + (track * bytes_pr_sector * sectors_pr_track);

#if DEBUG_HIGH_LEVEL
				Logger.Log($"Executing command {command} on drive {selectedDrive} position {position} [Sector {sector} Track {track} DataBufAddr {bufferPointer}]", Logger.LogLevel.Device);
#endif


                switch (command)
                {
                    case DriveCommand.FormatTrack:
                        if (floppyIsWriteProtected)
                        {
                            rsr2 |= StatusRegister2Bits.WriteProtect;
                            rsr1 &= ~StatusRegister1Bits.DeviceBusy;
                            rsr1 |= StatusRegister1Bits.ReadyForTransfer;
                            return;
                        }

                        Debug.Assert(false); // this is not tested..

                        // Write dummy data to all sectors on the track
                        for (int s = 1; s <= sectors_pr_track; s++)
                        {
                            int fmtPosition = ((s - 1) * bytes_pr_sector) + (track * bytes_pr_sector * sectors_pr_track);
                            byte[] fmtBlock = new byte[bytes_pr_sector];
                            // Fill with 0xDEAD pattern (big-endian words)
                            for (int i = 0; i < bytes_pr_sector; i += 2)
                            {
                                fmtBlock[i] = 0xDE;
                                fmtBlock[i + 1] = 0xAD;
                            }

                            if (!WriteBlockToStorage(unit, fmtPosition, fmtBlock, bytes_pr_sector))
                            {
                                Logger.Log($"IO error during [FORMAT] Track={track} Sector={s}", Logger.LogLevel.Device);
                                rsr2 |= StatusRegister2Bits.DriveNotReady;
                                rsr1 &= ~StatusRegister1Bits.DeviceBusy;
                                return;
                            }

                            SetSectorAsDeleted(s, track, false);
                        }

                        Debug.Assert(false);
                        QueueIODelay(IODELAY_FLOPPY, ReadEnd, unit, InterruptLevel);
                        break;

                    case DriveCommand.WriteData:
                    {
                        if (floppyIsWriteProtected)
                        {
                            rsr2 |= StatusRegister2Bits.WriteProtect;
                            rsr1 &= ~StatusRegister1Bits.DeviceBusy;
                            return;
                        }

                        if (sector <= 0)
                        {
                            rsr2 |= StatusRegister2Bits.SectorMissing;
                            rsr1 &= ~StatusRegister1Bits.DeviceBusy;
                            return;
                        }

                        byte[] wrBlock = new byte[bytes_pr_sector];
                        int wrOffset = 0;
                        while (transferWordCount > 0)
                        {
                            ushort word = DataBuffer[bufferPointer];
                            bufferPointer = (bufferPointer + 1) & BUFFER_MAX;
                            wrBlock[wrOffset] = (byte)((word >> 8) & 0xFF);
                            wrBlock[wrOffset + 1] = (byte)(word & 0xFF);
                            wordsRead++;
                            transferWordCount--;
                            wrOffset += 2;
                        }

                        if (!WriteBlockToStorage(unit, position, wrBlock, bytes_pr_sector))
                        {
                            Logger.Log($"IO error during write", Logger.LogLevel.Device);
                            rsr2 |= StatusRegister2Bits.DriveNotReady;
                            rsr1 &= ~StatusRegister1Bits.DeviceBusy;
                            return;
                        }

                        SetSectorAsDeleted(sector, track, false);
#if DEBUG_DETAIL
						Logger.Log($"WriteData: Wrote {wordsRead} WORDs", Logger.LogLevel.Device);
#endif
                        QueueIODelay(IODELAY_FLOPPY, ReadEnd, unit, InterruptLevel);
                        break;
                    }

                    case DriveCommand.WriteDeletedData:
                    {
                        if (floppyIsWriteProtected)
                        {
                            rsr2 |= StatusRegister2Bits.WriteProtect;
                            rsr1 &= ~StatusRegister1Bits.DeviceBusy;
                            return;
                        }

                        if (sector <= 0)
                        {
                            rsr2 |= StatusRegister2Bits.SectorMissing;
                            rsr1 &= ~StatusRegister1Bits.DeviceBusy;
                            return;
                        }

                        SetSectorAsDeleted(sector, track);

                        byte[] wdBlock = new byte[bytes_pr_sector];
                        int wdOffset = 0;
                        while (transferWordCount > 0)
                        {
                            ushort word = DataBuffer[bufferPointer];
                            bufferPointer = (bufferPointer + 1) & BUFFER_MAX;
                            wdBlock[wdOffset] = (byte)((word >> 8) & 0xFF);
                            wdBlock[wdOffset + 1] = (byte)(word & 0xFF);
                            transferWordCount--;
                            wdOffset += 2;
                        }

                        if (!WriteBlockToStorage(unit, position, wdBlock, bytes_pr_sector))
                        {
                            Logger.Log($"IO error during write", Logger.LogLevel.Device);
                            rsr2 |= StatusRegister2Bits.DriveNotReady;
                            rsr1 &= ~StatusRegister1Bits.DeviceBusy;
                            return;
                        }
#if DEBUG_DETAIL
						Logger.Log($"[WriteDeletedSector] Deleted sector", Logger.LogLevel.Device);
#endif
                        QueueIODelay(IODELAY_FLOPPY, ReadEnd, unit, InterruptLevel);
                        break;
                    }
                    case DriveCommand.ReadID:

                        // ND-11.012.01 Floppy Disk System.PDF - Page III-6-2
                        // The READ ID command causes the Formatter to transfer the first ID field encountered by the Read/Write head from the selected drive.
                        // The four bytes of data contained in the ID field are transferred to the interface via the X-fer bus.
                        // The contents of the bytes are shown below, in the order of transfer.
                        //
                        // Byte no	Content
                        // -------	----------------------------------------------
                        //  00		Track address represented in binary (0-76)
                        //  01		Binary zero
                        //  02		Sector address represented in binary (1-8)
                        //  03      Hex 02

                        if (SectorIsDeleted(sector, track))
                        {
                            DataBuffer[0] = 0xFF00;
                            DataBuffer[1] = 0xFF02;

                        }
                        else
                        {
                            DataBuffer[0] = (ushort)((track << 8) | 0x00);
                            DataBuffer[1] = (ushort)((sector << 8)); // | (0x02)); // Removed 0x02 in position 3 as FLOPPY-FU-1986F complained then
                        }


                        bufferPointer = 0;

                        QueueIODelay(IODELAY_FLOPPY, ReadEnd, unit, InterruptLevel);
                        break;


                    case DriveCommand.ReadData:
                    {
                        if (sector <= 0)
                        {
                            rsr2 |= StatusRegister2Bits.SectorMissing;
                            rsr1 &= ~StatusRegister1Bits.DeviceBusy;
                            return;
                        }

                        if (SectorIsDeleted(sector, track))
                        {
                            rsr1 |= StatusRegister1Bits.DeleteRecord;
                        }

                        byte[] rdBlock = ReadBlockFromStorage(unit, position, bytes_pr_sector);
                        if (rdBlock == null)
                        {
                            Logger.Log($"IO error during read", Logger.LogLevel.Device);
                            rsr2 |= StatusRegister2Bits.DriveNotReady;
                            rsr1 &= ~StatusRegister1Bits.DeviceBusy;
                            return;
                        }

                        int rdOffset = 0;
                        while (transferWordCount > 0)
                        {
                            DataBuffer[bufferPointer] = (ushort)((rdBlock[rdOffset] << 8) | rdBlock[rdOffset + 1]);
                            bufferPointer = (bufferPointer + 1) & BUFFER_MAX;
                            wordsRead++;
                            transferWordCount--;
                            rdOffset += 2;
                        }
                        ReturnBlockBuffer(rdBlock);
#if DEBUG_DETAIL
						Logger.Log($"Read {wordsRead} WORDs", Logger.LogLevel.Device);
#endif
                        QueueIODelay(IODELAY_FLOPPY, ReadEnd, unit, InterruptLevel);
                        break;
                    }

                    case DriveCommand.Seek:

                        if (sector <= 0)
                        {
                            rsr2 |= StatusRegister2Bits.SectorMissing;
                        }

                        // Block I/O handles positioning — just validate and complete
                        QueueIODelay(IODELAY_FLOPPY, SeekEnd, unit, InterruptLevel);
                        break;

                    case DriveCommand.Recalibrate:

                        // Move head to track 0
                        track = 0;
                        sector = 1;
                        QueueIODelay(IODELAY_FLOPPY, RecalibrateEnd, unit, InterruptLevel);

                        break;
                    case DriveCommand.ControlReset: // what does this ?
                        Debug.Assert(false);
                        rsr1 &= ~StatusRegister1Bits.DeviceBusy;
                        //NO INTERRUPT acording to documentatation
                        break;
                    default:
                        break;
                }
            }
            catch (Exception ex)
            {

                Logger.Log(ex.ToString(), Logger.LogLevel.Device);
            }

#if DEBUG_HIGH_LEVEL
			Logger.Log($"Executed command {command} [DataBufAddr {bufferPointer}]", Logger.LogLevel.Device);
#endif


        }



        bool[,] DeletedSector = new bool[100, 100];
        private void SetSectorAsDeleted(int sector, int track, bool flag = true)
        {
            // TODO: Implement. Problem: There is no room in the image file on disk to store this information
            // Temp solution: Write 0xFFFF to the sector. But then

            // Hacketiy hackety hack
            DeletedSector[sector, track] = flag;
        }


        private bool SectorIsDeleted(int sector, int track)
        {
            // Hacketiy hackety hack
            return DeletedSector[sector, track];
        }

        internal bool ReadEnd(int drive)
        {
            rsr1 &= ~StatusRegister1Bits.DeviceBusy;
            rsr1 |= StatusRegister1Bits.ReadyForTransfer;
            rsr1 |= StatusRegister1Bits.ReadWriteComplete;
            if (sectorAutoIncrement)
            {
                if (sector <= sectors_pr_track)
                    sector++;
            }

            return (rsr1 & StatusRegister1Bits.InterruptEnabled) != 0;
        }

        internal bool RecalibrateEnd(int drive)
        {
            rsr1 &= ~StatusRegister1Bits.DeviceBusy;
            rsr1 |= StatusRegister1Bits.ReadyForTransfer;
            rsr1 |= StatusRegister1Bits.SeekComplete;

            return (rsr1 & StatusRegister1Bits.InterruptEnabled) != 0;
        }

        internal bool SeekEnd(int drive)
        {
            rsr1 &= ~StatusRegister1Bits.DeviceBusy;
            rsr1 |= StatusRegister1Bits.ReadyForTransfer;
            rsr1 |= StatusRegister1Bits.SeekComplete;

            return (rsr1 & StatusRegister1Bits.InterruptEnabled) != 0;
        }


        internal override ushort IDENT(ushort level)
        {
            rsr1 &= ~StatusRegister1Bits.InterruptEnabled;
            return base.IDENT(level);
        }

        /// <summary>
        /// BOOTSTRAP PROM TEST N-100
        ///
        /// </summary>
        /// 
        /// Data "fished" out via error messages in testprogram: "FLOPPY-FU-1986"
        /// 
        /// CONTENT ERROR: Expected ... 000261... read 177777
        /// CONTENT ERROR: Expected ... 000215... read 177777
        /// ...

        byte[] floppy_boot = new byte[]
        {
            0xb1,0x8d,0x0a,0x30,0x30,0x36,0x30,0x30,0x30,0x8d,0x0a,0xb1,0x36,0xb4,0x33,0xb1,
            0x36,0x21,0x0c,0x00,0x00,0xb3,0xf1,0x00,0xb2,0x03,0xd2,0x40,0xa8,0x00,0xf1,0xff,
            0x08,0x1b,0x40,0x1a,0xa8,0x02,0xa8,0x03,0xf3,0x31,0xa8,0x1a,0x48,0x16,0xcc,0x69,
            0xf1,0x00,0xf2,0x03,0xc3,0xb0,0x68,0x12,0xb2,0x03,0xf3,0x32,0xa8,0x11,0xcc,0x4d,
            0x68,0x0e,0xb3,0xfc,0xf3,0x00,0x4c,0x00,0x0c,0x00,0xcd,0x07,0xcc,0x7d,0xb3,0xfc,
            0xd0,0x05,0xd0,0x0d,0xa8,0x23,0x00,0x00,0x00,0x11,0x00,0x05,0x00,0x02,0x48,0x1d,
            0xe8,0xc3,0xf2,0x0d,0xb8,0x14,0xf2,0x0a,0xb8,0x12,0xf2,0x45,0xb8,0x10,0xf2,0x52,
            0xb8,0x0e,0xb8,0x0d,0xf2,0x4f,0xb8,0x0b,0xf2,0x52,0xb8,0x09,0xf2,0x20,0xb8,0x07,
            0xcc,0x7e,0xb8,0x05,0xf2,0x20,0xb8,0x03,0xd2,0x08,0xa8,0xc6,0xe8,0xc6,0xfa,0x9d,
            0xa8,0xfe,0xcc,0x75,0xe8,0xc5,0xcc,0x62,0x48,0x04,0xf1,0xfb,0x08,0x49,0xf1,0x30,
            0xeb,0x73,0x48,0x4e,0xeb,0x75,0x00,0x00,0x00,0x00,0xeb,0x72,0xfa,0x9d,0xa8,0xfe,
            0xfa,0xa5,0xa8,0x0a,0x08,0x07,0xeb,0x74,0xfa,0x45,0xa8,0xf2,0x08,0x04,0xf3,0x33,
            0xa8,0xcf,0x00,0x00,0x00,0x00,0x48,0x3d,0xeb,0x73,0xeb,0x72,0xfa,0x9d,0xa8,0xfe,
            0x48,0x39,0xeb,0x77,0x48,0x38,0xeb,0x73,0xeb,0x72,0xfa,0x15,0xa8,0xfe,0xfa,0x25,
            0xa8,0x20,0xf1,0x20,0xeb,0x73,0xb8,0x32,0xf2,0x21,0x70,0x2e,0xc4,0x2e,0xa8,0x04,
            0xcc,0x4d,0x08,0x16,0xa8,0xf9,0xb8,0x1d,0xcc,0x6b,0xb8,0x1b,0xcc,0x6f,0xcc,0x41,
            0xb8,0x18,0xcc,0x29,0x09,0x00,0xcd,0x03,0xcc,0x87,0xc0,0x07,0xa8,0xfa,0xb8,0x11,
            0xcd,0x8d,0xb3,0x07,0xeb,0x70,0x70,0x19,0xc0,0x05,0xd2,0x00,0xaa,0x01,0x00,0x00,
            0x08,0xd1,0xeb,0x74,0x08,0xd0,0x40,0x04,0xa8,0xbb,0xf3,0x34,0xa8,0x99,0x00,0x00,
            0xeb,0x70,0xdd,0x08,0xcc,0x6e,0xeb,0x70,0x70,0x08,0xcb,0x35,0xcc,0x62,0xc0,0x01,
            0x40,0x00,0x01,0x00,0x10,0x00,0x00,0x7f,0x00,0xff,0x10,0x14,0xcc,0x41,0x50,0x13,
            0xeb,0x70,0x70,0x12,0xc4,0x35,0xa8,0xfd,0x08,0x0c,0x68,0x0f,0xb1,0x07,0x68,0x0e,
            0xb0,0x05,0x60,0x0c,0xdc,0x83,0xcb,0x29,0xa8,0xf4,0x48,0x03,0x50,0x02,0xcc,0x62,
            0x00,0x00,0x00,0x00,0x00,0x0a,0x00,0x7f,0x00,0x30,0x00,0x08,0x54,0xd4,0x00,0x00,
            0xf1,0x00,0x00,00
        };
    }
}


/* TEST RESULT 07.08.2022

nd
debugtrace 2 5
attach fd0 s/test.img
bpun BPUN/FLOPPY-FU-1986F.BPUN


FLOPPY FUNCTION TEST
IS IT A N-100 SYSTEM ? :Y
DEVICE NO. (1560 OR 1570):1560
DO YOU KNOW FORMAT  NUMBERS : Y
FORMAT (0,1 OR 2): 2
UNIT NO (0,1 OR 2): 0
TEST 1 : INTERFACE BUFFER TEST
TEST 2: FORMAT DECODER TEST
TEST 3 : TEST MODE TEST
TEST 3B, BOOTSTRAP PROM TEST N-100.
TEST 4 : DISK OPERATIONS TEST
DO YOU WANT TO RUN TESTS IN LOOP ?


   
 */
