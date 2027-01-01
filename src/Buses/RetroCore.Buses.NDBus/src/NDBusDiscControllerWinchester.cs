//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#define DEBUG_HIGH_LEVEL

using System;
using System.Collections.Generic;
using RetroCore.Buses.NDBus.IO;
using RetroCore.Abstractions.Chips;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using static RetroCore.Buses.NDBus.Regs;


/*
 
 N-100 WINCHESTER controller

 ND HW Document: ND–11.016 8 INCH WINCHESTER DISK CONTROLLER ST506 & FINCH (no scan available..)

 PCB 3041 - https://www.ndwiki.org/wiki/3041 (5.25 inch Disk Controller)
   		    http://www.sintran.com/hardware/nd-100/nd-322671.html

 PCB 3038 - https://www.ndwiki.org/wiki/3038 (8 inch Disk Controller.)


 NDWIKI - https://www.ndwiki.org/wiki/3041



3041
====
The ST506 15 1/4 inch Disk Controller, card 3041, controls one or two Winchester Disk drives with the standard 5 1/4 inch interface connection ST506.
This card is also prepared for the Enhanced Small Disk Interface, ESDI (10 Mb/s). 

The 5 1/4 inch Winchester Disk Controller, card 4041, is intended to control one or two Winchester disk drives.
They can be:
	* CDC-9418-5 Wren 
	* Micropolis 1304 
	* Rodime RO208 
	* CMI CM6640 

ND was using Micropolis 1304 formated as 23MB or 45MB and Micropolis 1325 formated as 28MB, 45MB or 74MB.

The different disk sizes for this controller is
* 14/16/21/39/45/74 MB DISK


3038
====

The 8 inch Winchester Disk Controller, card 3038, is intended to control one or two Winchester disk drives with an 8 inch 'floppy like" connection. 
They can be:
	* Control Data 9410-3F FINCH
	* Memorex 101/10E. 
	* Fujitsu M2301/M2302 B 
	* Shugart 1000/1100 series or compatible drives. 
	 


DISK Layout
===========

The disk drive consists of one or more disk plates with a number of circular TRACKS on each surface.
A CYLINDER includes all tracks (one on each surface) with the same distance from the centre.
		
Each surface is divided into a number of SECTORS, which is normally the smallest data block to transfer.
Each sector contains 512 words (1 Kbytes) of data.
		
Number of sectors, tracks and cylinders will differ from drive to drive.


Handling of BAD tracks (in the original HW, in the emulated driver this is not implemented)
===========================================================================================

As bit density grows and production cost is moving down, errors on the media must be tolerated.
The bad spots (flaws, media defects) may be handled in different ways.
As no error correction (ECC) is available on this controller, a track re-allocation method is used.
During formatting of the disk pack, each track is tested for correct data validity. 

If errors occur, the (bad) track is given a dedicated new track in an area being reserved for this purpose only.
The new (alternative) track address is written in the data fields of all sectors on the bad track, after a flag bit has been written in the address fields.
Thus, when trying to read or write a sector on this track, an error (status bit 8 • address mismatch) is given due to the flag bit in the address field.

During the next attempt(s), accepting the flag bit, the first error free sector is read, containing the alternative track address.
A seek to this track is then performed and the read or write operation will be carried out. 



FROM SINTRAN-J SOURCE CODE


%  DISK LAYOUT:
%      SECWO, SECTR, SECSY, MAXCY, POLSY, REFOR, RESCY, DISPN
%          SECWO = WORDS   / SECTOR.
%          SECTR = SECTORS / TRACK.
%          SECSY = SECTORS / CYLINDER.
%          MAXCY = VALUE OF MAX CYLINDER.
%          POLSY = VALUE OF FIRST CYLINDER IN POOL.
%          REFOR = FORMAT TYPE:
%                     0 = TRACK OR NO REALLOCATION.
%                    10 = TRACK OR NO REALLOCATION + TEST SECTOR ADDRESS
%                    20 = SECTOR REALLOCATION.
%          RESCY = VALUE OF FIRST RESERVED CYLINDER.
%          ALTFO = ALTERNATIVE FORMAT (ADDRESS OF DTxxx OR 0)
%          DISPN = INDEX FOR THIS ENTRY(FORMAT).
%

DT014, 1000; 14;   44;  577; 1124;  0;    0;     0; 10 % DISC-14MB
DT021, 1000; 14;   44; 1134; 1124;  0;    0;     0; 11 % DISC-21MB
DT023, 1000; 11;   33; 1475; 1462;  0;    0;     0; 12 % DISC-23MB
DT045, 1000; 11;   66; 1475; 1462;  0;    0;     0; 13 % DISC-45MB
DT028, 1000; 11;   33; 1775; 1763;  0; 1776;     0; 14 % DISC-28MB
DT074, 1000; 11;  110; 1775; 1763;  0; 1776;     0; 15 % DISC-74MB



*/

// DOC:
//       ND-11.015.01 - 5 1/4 INCH (ST506) & 8 INCH WINCHESTER DISK CONTROLLER DESCRIPTION

//       ND-06.016.1 EN Chapter B.4, page B-20 (173 in PDF) (<= Somewhat invalid?)
// NOT IMPLEMENTED ? (14,21,23 and 45 MB) 

namespace RetroCore.Buses.NDBus
{

    public enum WDControllerType
    {

        /// <summary>
        /// 5.25 Inch Winchester Disk Controller
        /// https://www.ndwiki.org/wiki/3041
        /// </summary>
        Controller_3041,

        /// <summary>
        /// 8 Inch Winchester Disk Controller
        /// https://www.ndwiki.org/wiki/3038
        /// </summary>
        Controller_3038
    }

    [Chip(0,
        Name = "ND-WINCHESTER",
        Description = "Winchester disc controller",
        Manufacturer = "Norsk Data",
        PartNumber = "3041, 3038")]
    [ChipRegisterMap(typeof(NDBusWinchesterRegister), RegisterWidthBytes = 2)]
    public class NDBusDiscControllerWinchester : NDBusDeviceBase
    {

        internal enum Register
        {
            /// <summary>
            /// Read Memory Address (*)
            /// IOX 500
            /// 
            /// The 24 bits memory address has to be read by two consecutive IOX 500s.
            /// The least 16 bits are read first IOX500.
            /// The most significant 8 bits are read by next IOX 500
            /// </summary>
            ReadMemoryAddress,


            /// <summary>
            /// Load Memory Address (*)
            /// IOX 501
            /// 
            /// The 24 bits memory address has to be loaded by two consecutive IOX 501s.
            /// The most significant 8 bits are loaded by the first IOX 501
            /// The least 16 significant bits are loaded by the next IOX 501
            /// </summary>
            LoadMemoryAddress,

            /// <summary>
            /// Read Sector Counter
            /// IOX 502
            /// </summary>
            ReadSectorCounter,

            /// <summary>
            /// Load Block Address
            /// IOX 503
            /// </summary>
            LoadBlockAddress,

            /// <summary>
            /// Read Status Register
            /// IOX 504
            /// </summary>
            ReadStatusRegister,

            /// <summary>
            /// Load Control Word
            /// IOX 505
            /// </summary>
            LoadControlWord,

            /// <summary>
            /// Read Block Address
            /// IOX 506
            /// 
            /// This instruction is implemented for maintenance purposes only.
            /// By first loading a control word with bit 3 (test mode) the instruction "IOX 506" will return the previosly loaded block address to the A register
            /// </summary>
            ReadBlockAddress,


            /// <summary>
            /// Load Word Counter Register
            /// IOX 507
            /// The minimum number of words to be transferred is one sector, ie 200 (oct) words.
            /// The maximum number of words is one track, ie 25 sectors
            /// </summary>
            LoadWordCounterRegister,

        }


        // Internal variables/registers
        // Internal variables/registers. Built in the constructor: it needs the unit count.
        Regs regs;

        // Note * : The LoadMemoryAddress and ReadMemoryAddress sequence is initialized by a "Master Clear", programmed device clear or a read status.
        //			During transfers it is only possible to read the 16 least significant address bits



        // maxunits defaults to 2: ND-11.015.01 sec 3.1 - "Each disk system may
        // consist of 2 disk units" - and the control word carries the unit in a
        // SINGLE bit (bit 9), so two is the hardware maximum, not a choice.
        // Defaulting to 1 silently made the second drive unreachable.
        public NDBusDiscControllerWinchester(byte thumbwheel, byte maxunits = 2, WDControllerType wdcontroller = WDControllerType.Controller_3041) : base("Winchester Bus", maxunits)
        {
            switch (thumbwheel)
            {
                case 0:
                    base.NDBusAddressBase = Numeric.ParseIntValue("o500");
                    base.NDBusAddressLength = 8;

                    base.InterruptLevel = 11; // Output channel interrupt = 11 (disk)
                    base.IdentCode = (ushort)Numeric.ParseIntValue("o1"); // First disk system ident is 1
                                                                         // Logical Device number 1224 (oct)

                    break;
                case 1:
                    base.NDBusAddressBase = Numeric.ParseIntValue("o510");
                    base.NDBusAddressLength = 8;

                    base.InterruptLevel = 11; // Output channel interrupt = 11 (disk)
                    base.IdentCode = (ushort)Numeric.ParseIntValue("o5"); // Second disk system ident is 5
                                                                         // Logical Device number 1231 (oct)
                    break;

                default:
                    throw new Exception($"Unexpected thumbwheel code {thumbwheel} in {MemoryName}");
            }
            base.SetMemoryName($"Winchester Bus {Numeric.Num2Str(thumbwheel + 1, trim: true)}");

            // One arm and one geometry PER UNIT. A single shared arm made a seek on
            // unit 0 move unit 1 too, and a single geometry gave both drives the same
            // layout even when the packs were different sizes.
            regs = new Regs(maxunits);

            // Every unit starts as a Micropolis 1325 (the DISC-74MB layout SINTRAN
            // boots from). This is NOT a forced type: once a pack is mounted, its
            // image size picks the layout (see DiskTypeForSize). SetDiskType forces one.
            for (int u = 0; u < regs.disks.Length; u++)
            {
                ApplyDiskType(regs.disks[u], DiskTypes.MicroPolis1325);
            }
            regs.WDController = wdcontroller;
        }

        /// <summary>
        /// Master clear.
        /// </summary>
        override public void Reset()
        {
            regs.Clear();

            // Master clear returns every drive's heads to cylinder 0: sec 3.4.8,
            // "Return to zero by pushing the master clear button", and sec 5.5,
            // "Pushing Master Clear will position the heads to cylinder 0". With a
            // transfer now needing the arm on its cylinder, this is the position a
            // boot loader or a driver starts from.
            for (int u = 0; u < regs.disks.Length; u++)
            {
                regs.disks[u].cylinder = 0;
                regs.disks[u].onCylinder = true;
                // Heads that were on their way have no arrival to come.
                regs.disks[u].seek++;
                regs.disks[u].settledAt = 0;
            }
            _operation++;

            SetInterruptBit(false);
        }

        internal override ushort IDENT(ushort level)
        {
            // Identing clears the interrupt and the enable, as on the other ND disc controllers.
            regs.status &= ~Regs.StatusBits.InterruptEnabled;
            return base.IDENT(level);
        }

        /// <summary>
        /// Image size of unit 0's layout (the unit a machine boots from).
        /// </summary>
        public override long CalculateImageSize()
        {
            WDDisk d = regs.disks[0];
            long imageSize =
              (long)d.bytesPrSector  // Normal= 1024 bytes / 512 Words
            * d.headsPrCylinder // HPC (Heads Pr Cylinder)
            * d.sectorsPrTrack  // SPT (Sectors Pr Track)
            * d.maxCylinders;

            return imageSize;
            //regs.badTracks (not used for image calculation, but tells something on how much data can be actually stored on drive because badTrack allocation takes some amount of data
        }

        /// <summary>
        /// Reduce image size with data
        /// </summary>
        /// <returns></returns>
        public override long CalculateImageDataSize()
        {
            long imageSize = CalculateImageSize();

            if (imageSize <= 0) return -1;

            WDDisk d = regs.disks[0];
            long badTrackAllocation =
              (long)d.bytesPrSector  // Normal= 1024 bytes / 512 Words
            * d.headsPrCylinder // HPC (Heads Pr Cylinder)
            * d.sectorsPrTrack  // SPT (Sectors Pr Track)
            * d.badTracks;

            return imageSize - badTrackAllocation;
        }

        public enum DiskTypes
        {
            /// <summary>
            /// 31.19 MB Usable capacity
            /// </summary>
            CDC_9415_5_WREN,

            /// <summary>
            /// Formatted as 23MB or 45MB
            /// 44.78 MB Usable capacity
            /// http://www.bk0010.narod.ru/DRIVESPECS/MICROPOLIS/2329.txt
            /// This is also the SINTRAN DISC-45MB layout (DT045: 6 heads, 9 sectors, 830 cylinders).
            /// </summary>
            MicroPolis1304,

            /// <summary>
            /// 41.2 MB Usable capacity
            /// </summary>
            Rodmi_RO208,

            /// <summary>
            /// 35.22 MB Usable capacity
            /// </summary>
            CMI_CM6640,

            /// <summary>
            /// Formatted as 28MB, 45MB or 74MB
            /// http://www.bk0010.narod.ru/DRIVESPECS/MICROPOLIS/2334.txt
            /// This is the SINTRAN DISC-74MB layout (DT074: 8 heads, 9 sectors).
            /// </summary>
            MicroPolis1325,

            // Formats from the SINTRAN disk layout table (DT014, DT021, DT023, DT028, see
            // the table at the top of this file) that no drive above has: 3 heads.
            // Heads = SECSY/SECTR, cylinders = MAXCY+1.

            /// <summary>DISC-14MB: 3 heads, 12 sectors, 384 cylinders.</summary>
            DT014,

            /// <summary>DISC-21MB: 3 heads, 12 sectors, 605 cylinders.</summary>
            DT021,

            /// <summary>DISC-23MB: 3 heads, 9 sectors, 830 cylinders.</summary>
            DT023,

            /// <summary>DISC-28MB: 3 heads, 9 sectors, 1022 cylinders.</summary>
            DT028
        }

        /// <summary>
        /// Force the disk layout of BOTH units. A forced layout is kept whatever the
        /// size of the image mounted later.
        /// </summary>
        /// <param name="dt"></param>
        /// <exception cref="Exception"></exception>
        public void SetDiskType(DiskTypes dt)
        {
            for (int u = 0; u < regs.disks.Length; u++)
            {
                SetDiskType((byte)u, dt);
            }
        }

        /// <summary>
        /// Force the disk layout of one unit. Each unit is a drive of its own, so the
        /// two units may be different drive types.
        /// </summary>
        /// <param name="unit">Unit number, 0 or 1 (control word bit 9).</param>
        /// <param name="dt">Drive type.</param>
        public void SetDiskType(byte unit, DiskTypes dt)
        {
            if (unit >= regs.disks.Length)
                throw new ArgumentOutOfRangeException(nameof(unit), $"{MemoryName} has {regs.disks.Length} unit(s)");

            WDDisk d = regs.disks[unit];
            ApplyDiskType(d, dt);
            d.typeForced = true;

            Logger.Dbg($"Setting disk type '{dt}' on unit {unit}: BytesPrSector={d.bytesPrSector}, HeadsPrCylinder={d.headsPrCylinder}, SectorsPrTrack={d.sectorsPrTrack}, MaxCylinders={d.maxCylinders}");
            Logger.Dbg($"=> Image size: {CalculateImageSize()} bytes, Data size: {CalculateImageDataSize()} bytes");
        }

        /// <summary>
        /// Set Disk layout
        /// </summary>
        private static void ApplyDiskType(WDDisk disk, DiskTypes dt)
        {
            // Page 4 in ND-11.015.01 - 5 1/4 INCH (ST506) & 8 INCH WINCHESTER DISK CONTROLLER DESCRIPTION

            disk.diskType = dt;

            switch (dt)
            {
                case DiskTypes.CDC_9415_5_WREN:
                    disk.bytesPrSector = 1024; // 1024bytes / 512 Words
                    disk.headsPrCylinder = 5; // HPC (Heads Pr Cylinder)
                    disk.sectorsPrTrack = 9; // SPT (Sectors Pr Track)
                    disk.maxCylinders = 697; //
                    disk.badTracks = 90;
                    break;
                case DiskTypes.MicroPolis1304:
                    disk.bytesPrSector = 1024; // 1024bytes / 512 Words
                    disk.headsPrCylinder = 6; // HPC (Heads Pr Cylinder)
                    disk.sectorsPrTrack = 9; // SPT (Sectors Pr Track)
                    disk.maxCylinders = 830; //
                    disk.badTracks = 120;
                    break;
                case DiskTypes.Rodmi_RO208:
                    disk.bytesPrSector = 1024; // 1024bytes / 512 Words
                    disk.headsPrCylinder = 8; // HPC (Heads Pr Cylinder)
                    disk.sectorsPrTrack = 9; // SPT (Sectors Pr Track)
                    disk.maxCylinders = 640; //
                    disk.badTracks = 0;
                    break;
                case DiskTypes.CMI_CM6640:
                    disk.bytesPrSector = 1024; // 1024bytes / 512 Words
                    disk.headsPrCylinder = 6; // HPC (Heads Pr Cylinder)
                    disk.sectorsPrTrack = 9; // SPT (Sectors Pr Track)
                    disk.maxCylinders = 640; //
                    disk.badTracks = 18;
                    break;

                case DiskTypes.MicroPolis1325:
                    disk.bytesPrSector = 1024; // 1024bytes / 512 Words
                    disk.headsPrCylinder = 8; // HPC (Heads Pr Cylinder)
                    disk.sectorsPrTrack = 9; // SPT (Sectors Pr Track)
                    disk.maxCylinders = 1024; //
                    disk.badTracks = 14;
                    break;

                // The SINTRAN-only layouts. The layout table gives no bad-track count for them.
                case DiskTypes.DT014:
                    disk.bytesPrSector = 1024;
                    disk.headsPrCylinder = 3;
                    disk.sectorsPrTrack = 12;
                    disk.maxCylinders = 384;
                    disk.badTracks = 0;
                    break;
                case DiskTypes.DT021:
                    disk.bytesPrSector = 1024;
                    disk.headsPrCylinder = 3;
                    disk.sectorsPrTrack = 12;
                    disk.maxCylinders = 605;
                    disk.badTracks = 0;
                    break;
                case DiskTypes.DT023:
                    disk.bytesPrSector = 1024;
                    disk.headsPrCylinder = 3;
                    disk.sectorsPrTrack = 9;
                    disk.maxCylinders = 830;
                    disk.badTracks = 0;
                    break;
                case DiskTypes.DT028:
                    disk.bytesPrSector = 1024;
                    disk.headsPrCylinder = 3;
                    disk.sectorsPrTrack = 9;
                    disk.maxCylinders = 1022;
                    disk.badTracks = 0;
                    break;
                default:
                    throw new Exception("Invalid disk type");
            }
        }

        // The SINTRAN disk layouts (DT014 ... DT074) with heads, sectors per track and
        // cylinders, in the order DiskTypeForSize walks them. DT045 is the 1304 and DT074
        // the 1325 (8 heads, 9 sectors, 1022 cylinders = MAXCY 1775 octal + 1).
        private static readonly DiskTypes[] LayoutTypes =
        {
            DiskTypes.DT014, DiskTypes.DT021, DiskTypes.DT023, DiskTypes.DT028,
            DiskTypes.MicroPolis1304, DiskTypes.MicroPolis1325
        };
        private static readonly int[] LayoutHeads = { 3, 3, 3, 3, 6, 8 };
        private static readonly int[] LayoutSectors = { 12, 12, 9, 9, 9, 9 };
        private static readonly int[] LayoutCylinders = { 384, 605, 830, 1022, 830, 1022 };

        /// <summary>
        /// Choose the drive type for an image file from its size in bytes.
        ///
        /// The file size cannot tell the SINTRAN layouts apart by name, so the layout whose
        /// full size (cylinders * heads * sectors * 1024) is the largest one not more than 2%
        /// above the file size is used (a real 74 MB image is 1.2% shorter than its layout).
        /// A file smaller than every layout gets the Micropolis 1325. Same rule as nd100x
        /// (disk_winchester.c, wd_disk_type_for_size).
        /// </summary>
        internal static DiskTypes DiskTypeForSize(long fileSize)
        {
            DiskTypes best = DiskTypes.MicroPolis1325;
            long bestSize = 0;
            for (int i = 0; i < LayoutTypes.Length; i++)
            {
                long size = (long)LayoutCylinders[i] * LayoutHeads[i] * LayoutSectors[i] * 1024L;
                // at most 2% above the file
                if (size <= fileSize + fileSize / 50 && size > bestSize)
                {
                    best = LayoutTypes[i];
                    bestSize = size;
                }
            }
            return best;
        }

        /// <summary>
        /// Is a disk pack mounted on this unit? A unit with no image is a powered-off
        /// drive. The storage manager is asked every time, so a pack mounted late or
        /// removed is seen at once. When the image size changes and the unit's type is
        /// not forced, the layout is chosen again from the size.
        /// </summary>
        private bool UnitAttached(WDDisk disk)
        {
            if (!IsDeviceAttached(disk.unit))
                return false;

            long size = GetDeviceFileLength(disk.unit);
            if (size > 0 && size != disk.imageSize && !disk.typeForced)
            {
                ApplyDiskType(disk, DiskTypeForSize(size));
            }
            disk.imageSize = size;
            return true;
        }

        /// <summary>The state of one unit, for the unit tests.</summary>
        internal WDDisk GetDiskForTest(int unit) => regs.disks[unit];



        /// <summary>
        /// Read IOX (even numbers)
        /// </summary>
        /// <param name="address"></param>
        /// <returns></returns>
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
                case Register.ReadMemoryAddress:


                    value = regs.ReadMemoryAddress(peek);
                    break;

                case Register.ReadSectorCounter:
                    value = regs.sectorCounter;
                    break;

                case Register.ReadStatusRegister:
                    value = regs.ReadStatusRegister(SelectedUnitOnCylinder(), SelectedUnitTrack0(), peek);

#if DEBUG_DETAIL_PLUS_DESCRIPTION
					/*
					Status Word
					Bit 0: Ready for transfer, interrupt enabled
					Bit 1: Error interrupt enabled
					Bit 2: Device active
					Bit 3: Device ready for transfer
					Bit 4: inclusive OR of errors (status bits 5-1 1)
					Bit 5: Write protect violate
					Bit 6: Time out
					Bit 7: Missing clock/ Disk fault/Seek error
					Bit 8: Address mismatch
					Bit 9: Parity error
					Bit 10: Compare error
					Bit 11: DMA error
					Bit 12: Not used
					Bit 13: 3038-Read or write gate active. 3041: Always 1 (Used to distinguish betweeen 3038 from the 3041)
					Bit 14: On cylinder 
					Bit 15: 0, Used to distinguish from the 10MB controller
				 */

					string statusDescription = "";

					if ((value & 1 << 0) != 0) statusDescription += "[Interrupt Enabled] ";
					if ((value & 1 << 1) != 0) statusDescription += "[Error Interrupt Enabled] ";
					if ((value & 1 << 2) != 0) statusDescription += "[Active] ";
					if ((value & 1 << 3) != 0) statusDescription += "[Ready For Transfer] ";
					if ((value & 1 << 4) != 0) statusDescription += "[Hardware Error] ";
					if ((value & 1 << 5) != 0) statusDescription += "[Write protect violate] ";
					if ((value & 1 << 6) != 0) statusDescription += "[Timeout] ";
					if ((value & 1 << 7) != 0) statusDescription += "[Hardware error] ";
					if ((value & 1 << 8) != 0) statusDescription += "[Address Mismatch] ";
					if ((value & 1 << 9) != 0) statusDescription += "[Parity errror] ";
					if ((value & 1 << 10) != 0) statusDescription += "[Comparer Error] ";
					if ((value & 1 << 11) != 0) statusDescription += "[DMA Channel error] ";
					if ((value & 1 << 12) != 0) statusDescription += "[Not used 12] ";
					if ((value & 1 << 13) != 0) statusDescription += "[3041 Ctrl] ";
					if ((value & 1 << 14) != 0) statusDescription += "[OnCylinder] ";
					if ((value & 1 << 15) != 0) statusDescription += "[OLD 10MB Ctrl] ";

					if (!peek) Log($"Reading StatusRegister = {statusDescription}");
#endif

                    break;

                case Register.ReadBlockAddress:
                    // Sec 3.1 IOX table: "IOX 506  Read Block (disk) address register", with
                    // NO test-mode qualifier. It returns the register as it stands: an
                    // operation moves its sector field one past each sector handled
                    // (Regs.AdvanceBlockAddress). It used to be rebuilt from the loaded
                    // sector and cylinder, so the driver's IERR could never see the failing sector.
                    value = regs.blockAddress;
                    break;

                default:
                    break;
            }

#if DEBUG_DETAIL
			if (!peek) Logger.Log($"{base.MemoryName}: Read from {r} value {Numeric.Num2Str(value)}", Logger.LogLevel.Device);
#endif
            return value;
        }


        /// <summary>
        /// Load/Write IOX (odd numbers)
        /// </summary>
        /// <param name="address"></param>
        /// <param name="value"></param>
        public override void Write(int address, ushort value)
        {
            Register r = (Register)address;
#if DEBUG_DETAIL
			Logger.Log($"{base.MemoryName}: Write to {r} value {Numeric.Num2Str(value)}", Logger.LogLevel.Device);
#endif

            switch (r)
            {
                case Register.LoadMemoryAddress:
                    regs.LoadMemoryAddress(value);
                    break;

                case Register.LoadBlockAddress:
                    regs.LoadBlockAddress(value);

#if DEBUG_DETAIL_PLUS_DESCRIPTION
					Log($"Load BlockAddress Sector={regs.sector} Cylinder={regs.cylinder}");
#endif
                    break;

                case Register.LoadControlWord: // IOX 505
                    regs.transferComplete = false;

                    // Decodes the fields (sec 3.4) and does the device clear (bit 4) INLINE:
                    // a single control word may carry device clear AND the interrupt enable
                    // AND the unit select together (the SINTRAN driver selects the unit and
                    // clears with one word, WINCHESTER:NPL CONT1 "SELECT UNIT, CLEAR DISC
                    // UNIT"), so the clear must not skip the ready/interrupt update below.
                    regs.LoadControlWord(value);

                    if ((value & (1 << 4)) != 0)
                    {
                        // Device clear drops the interrupt; the update below raises it again
                        // if the same word enables it.
                        SetInterruptBit(false);

                        // The operation is over. Heads that are moving go on: they arrive when
                        // their time is up (HeadsSettle).
                        _operation++;
                    }

#if DEBUG_DETAIL_PLUS_DESCRIPTION
					string statusDescription = "";

					if ((value & 1 << 0) != 0) statusDescription += "[Enable interrupt] ";
					if ((value & 1 << 1) != 0) statusDescription += "[Enable interrupt on errors] ";
					if ((value & 1 << 2) != 0) statusDescription += "[Activate device] ";
					if ((value & 1 << 3) != 0) statusDescription += "[Test mode] ";
					if ((value & 1 << 4) != 0) statusDescription += "[Device clear] ";

					// bit 5-8
					statusDescription += $"[Head:{regs.head}] ";

					if ((value & 1 << 9) != 0) statusDescription += "[Unit select] ";
					if ((value & 1 << 10) != 0) statusDescription += "[Not used 10] ";

					if ((value & 1 << 2) != 0)
						statusDescription += $"[Device operation {regs.deviceOperation}]";

					if (regs.deviceOperation == Regs.DeviceOperation.Seek)
					{
						if ((value & 1 << 14) == 0)
							statusDescription += "[Seek Direction 0 (In)] ";
						else 
							statusDescription += "[Seek Direction 1 (Out)] ";

					}

					// Bit 15, the bad track bit, must be used to read a reallocated track in order to find the new track address.
					if ((value & 1 << 15) != 0) statusDescription += "[Bad track] ";

					Log($"Load ControlWord = {statusDescription}");
#endif

                    // Activation (bit 2). Sec 3.4: "All device operation codes will be
                    // activated when the code and bit 3 (activate device) is loaded, except
                    // for M6 where no activation should be made." (The bit table in the same
                    // section gives bit 2 for "Activate device operation"; bit 3 is test mode.)
                    //
                    // That is guidance to the PROGRAMMER; the manual never says what the
                    // hardware does if you activate M6 anyway. M6 only sets additional
                    // control bits (3038 only) - it is a control-bit load, not an operation -
                    // so a control word carrying it takes the NON-activating path below,
                    // leaving the card ready.
                    if ((value & (1 << 2)) != 0 && regs.deviceOperation != Regs.DeviceOperation.LoadAdditionalControlBits)
                    {
                        regs.ClearFlipFlops(); // Activation will clear the readMemory FlipFlp (sec 3.2)

                        regs.status |= Regs.StatusBits.Active;
                        regs.status &= ~Regs.StatusBits.ReadyForTransfer;
                        regs.ClearErrors();
                        _operation++;

                        // Sec 4.1 states BINT11 as a condition on the CURRENT status - ready
                        // (bit 3) AND interrupt enabled (bit 0) - not as a pulse. Activation
                        // drops bit 3, so the interrupt line drops with it and comes back at
                        // completion (ReadEnd).
                        SetInterruptBit(false);

                        ExecuteGO();
                        break;
                    }

                    // Control word WITHOUT the activate bit: the controller stays idle and is
                    // by definition ready for an operation, so status bit 3 goes to 1. The
                    // disc-tema trace at the end of this file (a real 3041 with a 1325) shows
                    // it: control word 0 or 100000 reads back status 070010, bit 3 set.
                    //
                    // Sec 4.1: "If the controller is ready for an operation (status bit 3 = 1),
                    // and interrupt is enabled (status bit 0 has been set by control bit 0 =
                    // 1), the interrupt signal BINT11 will be active". The test mode bit does
                    // not change that (it used to raise the interrupt on bit 0 alone).
                    regs.status |= Regs.StatusBits.ReadyForTransfer;
                    SetInterruptBit((regs.status & Regs.StatusBits.InterruptEnabled) != 0 && (regs.status & Regs.StatusBits.ReadyForTransfer) != 0);
                    break;

                case Register.LoadWordCounterRegister:
                    regs.wordCounter = value;
                    break;

                default:
                    break;
            }
        }


        /// <summary>
        /// Map CHS tupple to LBA (Logical Block Address) on one unit's own geometry
        /// </summary>
        /// <param name="disk">The unit whose layout is used</param>
        /// <param name="cylinder"></param>
        /// <param name="head"></param>
        /// <param name="sector"></param>
        /// <returns></returns>
        /// https://en.m.wikipedia.org/wiki/Cylinder-head-sector
        /// https://en.m.wikipedia.org/wiki/Logical_block_addressing
        static long ConvertCHStoLBA(WDDisk disk, int cylinder, int head, int sector)
        {
            // LBA = (C × HPC + H) × SPT + (S − 1)

            if ((cylinder == 0) && (head == 0) && (sector == 0)) return 0; // invalid, but used by SeekToZero

            return ((long)cylinder * disk.headsPrCylinder + head) * disk.sectorsPrTrack + (sector); // was (sector-1), but for this BigDisk driver sector 0 is the start sector (not 1)
        }

        /// <summary>
        /// Is the selected unit there and on cylinder? Status bit 14 comes from the drive
        /// (sec 3.5), so a unit with no pack - a drive that is switched off - is NOT on
        /// cylinder. It used to be forced on by every control word.
        /// </summary>
        private bool SelectedUnitOnCylinder()
        {
            if (regs.selectedUnit >= regs.disks.Length)
                return false;
            WDDisk disk = regs.disks[regs.selectedUnit];
            return UnitAttached(disk) && disk.onCylinder;
        }

        /// <summary>
        /// The selected drive's Track 000 line, TR00: status bit 12 on the 3041.
        /// </summary>
        /// <remarks>
        /// <para>Sec 3.5 of ND-11.015.01 calls bit 12 "not used", but the logic diagrams wire
        /// it: sec 7.11 (PDF page 39), 74LS244 11F pin 13 is TR00 (active high) and drives
        /// DB12 (pin 7); the bit-12 latch in 11E is not connected. Sec 7.9 (PDF page 37):
        /// TR00 comes from drive cable pin Ra5 through receiver 25A, and a drive answers only
        /// while it is selected - US0 = NOT CR9 AND TEST, US1 = CR9 AND TEST - so control bit 3
        /// (test mode) selects no drive and the line reads 0.</para>
        /// <para>The real 3041 trace at the end of this file (Micropolis 1325 on unit 0):
        /// control 000011 gives 060011 (test mode, no drive), 100000 gives 070010, 000000
        /// gives 070010, 177600 (unit 1, no drive there) gives 020010. TR00 gives all four.</para>
        /// <para>The drive raises TR00 once its heads are settled on cylinder 0, so this
        /// follows <c>cylinder</c> (set to the target when a seek starts) and <c>onCylinder</c>
        /// (false while the heads travel). A unit with no pack is a drive that is not there:
        /// no TR00.</para>
        /// <para>The 3038 (8 inch) card takes bit 12 from a latch (sec 7.4, PDF page 32) whose
        /// source is not traced (nd100x BUGS.md W10); it stays 0 there.</para>
        /// </remarks>
        private bool SelectedUnitTrack0()
        {
            if (regs.WDController != WDControllerType.Controller_3041 || regs.testMode)
                return false;
            if (regs.selectedUnit >= regs.disks.Length)
                return false;
            WDDisk disk = regs.disks[regs.selectedUnit];
            return UnitAttached(disk) && disk.cylinder == 0 && disk.onCylinder;
        }

        /// <summary>
        /// End an activated operation the way the card does: LATER, through the queued
        /// completion, never inside the IOX that activated it. The card goes active at
        /// activation and only finds out about an error while it works (the address
        /// compare of sec 4.4 phase 2 happens as the sectors pass under the head). The
        /// SINTRAN driver reads status straight after activating and takes "not active" as
        /// an error of its own (WINCHESTER:NPL, WDACT: "IF A NBIT ACTIV GO CNACT % ERROR,
        /// NOT BUSY", CNACT: "CONTROLLER NOT ACTIVE AFTER ACTIVATE"); an error that ended
        /// the operation at once sends SINTRAN to its error exit instead of into its retry
        /// and recalibrate path (IERR, RETZ). The error bits are set by the caller and stay
        /// set; ReadEnd only ends the operation.
        /// </summary>
        private void EndLater()
        {
            QueueIODelay(IODELAY_HDD, ReadEnd, _operation, InterruptLevel);
        }

        #region Drive timing

        /*
         * DRIVE TIMING. An operation keeps the controller ACTIVE for as long as the drive
         * needs, counted in device ticks: one Clock() call, which the machine makes once per
         * CPU clock-out (CpuBase.ExecuteClockOut -> ND100Machine.Cpu_OnClockOut ->
         * NDBusMaster.Clock). QueueIODelay counts the same ticks.
         *
         * Ticks per millisecond: RetroCore's RTC fires its 20 ms pulse every 10150 of these
         * ticks in its deterministic mode (NDBusRTC.TICKS_DETERMINISTIC), so one ms is 507.5
         * ticks. nd100x uses 527.5, which is ITS RTC figure (10550 per 20 ms, device_rtc.c
         * TICKS_20MS); the rule in both is "the same clock the RTC uses", so the drive and
         * the 20 ms clock interrupt stay in the right proportion. (In wall-clock mode the RTC
         * is paced by host time and there is no fixed figure; the deterministic one is used.)
         *
         * The figures are the Micropolis 1320 series', which the maker gives once for every
         * member, the 1325 (DISC-74MB) included: track-to-track seek 6 ms, average seek 28 ms
         * "including settling time", maximum seek 62 ms, 3600 rpm (average latency 8.33 ms,
         * so one revolution is 16.7 ms).
         *
         * NOT in the data sheet, and so an assumption (nd100x BUGS.md W9): the shape of the
         * seek curve between those three points. It is drawn as two straight lines through
         * (1 cylinder, 6 ms), (one third of the stroke, 28 ms) and (full stroke, 62 ms), as
         * nd100x does. Whether the other drive types the card accepts (the CDC Finch of
         * DISC-14MB/21MB) share the figures is not known; they get the same ones.
         *
         * Why the timing has to be real (nd100x, measured 2026-10-30, DISC-TEMA J02
         * PARITY-CHECK on DISC-74MB-1): with every operation ending after a flat 10 ticks, 10
         * of 8088 track reads failed with "Controller not active after activate" - the
         * program reads the status right after the activate, and when the 20 ms clock
         * interrupt came in between, the 10 ticks were already over.
         */

        /// <summary>Device ticks per 20 ms: NDBusRTC's deterministic 20 ms period.</summary>
        internal const int TicksPer20Ms = 10150;

        /// <summary>Milliseconds (times 10) to device ticks: ms_x10 * 10150 / 200.</summary>
        internal static int MsX10ToTicks(int msX10) => (int)((long)msX10 * TicksPer20Ms / 200);

        /// <summary>3600 rpm: one revolution is 16.7 ms.</summary>
        internal static readonly int TicksPerRevolution = MsX10ToTicks(167);
        internal static readonly int SeekOneTrackTicks = MsX10ToTicks(60);    // 6 ms
        internal static readonly int SeekAverageTicks = MsX10ToTicks(280);    // 28 ms
        internal static readonly int SeekFullStrokeTicks = MsX10ToTicks(620); // 62 ms

        /// <summary>
        /// The turning disk's clock: device ticks since the card was made. The disk turns all
        /// the time, so where it is follows from this. nd100x uses the CPU instruction counter
        /// (g_instr_counter); a RetroCore device has no such global, so the card counts its
        /// own Clock() calls, which come at the same rate. It is not reset by master clear:
        /// the disk keeps turning.
        /// </summary>
        private long _driveTicks;

        // The number of the operation now going on. Each activation gets a new number, and a device
        // clear or master clear takes the number away. The end of an operation is queued with its
        // number, and shows only if that is still the number here: "clears the drive & controller"
        // (sec 3.4, bit 4) ends the operation at once, so its end must not come again later and end
        // the next operation, raise an interrupt or reset the flip-flop of sec 3.2.
        private int _operation;

        /// <summary>Counts the drive's ticks, then runs the queued completions.</summary>
        public override void Clock()
        {
            _driveTicks++;
            base.Clock();
        }

        /// <summary>Ticks a seek of <paramref name="distance"/> cylinders takes, settling included.</summary>
        internal static int SeekTicks(WDDisk disk, int distance)
        {
            if (distance <= 0)
                return 0;

            int full = disk.maxCylinders - 1;
            int third = full / 3;
            if (full < 3 || third < 2)
                return SeekOneTrackTicks;

            if (distance <= third)
                return SeekOneTrackTicks + (int)((long)(SeekAverageTicks - SeekOneTrackTicks) * (distance - 1) / (third - 1));

            if (distance > full)
                distance = full;
            return SeekAverageTicks + (int)((long)(SeekFullStrokeTicks - SeekAverageTicks) * (distance - third) / (full - third));
        }

        /// <summary>Ticks a sector takes to pass under the head.</summary>
        internal static int SectorTicks(WDDisk disk)
        {
            int spt = disk.sectorsPrTrack > 0 ? disk.sectorsPrTrack : 1;
            return TicksPerRevolution / spt;
        }

        /// <summary>
        /// Ticks until the heads of the drive are settled: 0, except after a device clear in the
        /// middle of a seek, which leaves the heads moving.
        /// </summary>
        private int HeadsWait(WDDisk disk)
        {
            long wait = disk.settledAt - _driveTicks;
            return wait > 0 ? (int)wait : 0;
        }

        /// <summary>
        /// Ticks from <paramref name="after"/> ticks from now until the start of
        /// <paramref name="sector"/> is under the head.
        /// Sector 0 passes the head at every multiple of a revolution.
        /// </summary>
        private int RotationWait(WDDisk disk, int sector, int after)
        {
            int spt = disk.sectorsPrTrack > 0 ? disk.sectorsPrTrack : 1;
            int rev = SectorTicks(disk) * spt;
            int phase = (int)((_driveTicks + after) % rev);
            int start = (sector % spt) * SectorTicks(disk);
            return (start + rev - phase) % rev;
        }

        /// <summary>
        /// How long a transfer of <paramref name="sectors"/> sectors starting at
        /// <paramref name="sector"/> keeps the controller active: the wait for the first sector
        /// to come round and one sector time per sector. The arm does not move; the driver
        /// seeks first (sec 2.2). Heads still on their way settle first. Never shorter than the
        /// old flat delay.
        /// </summary>
        private int TransferTicks(WDDisk disk, int sector, int sectors)
        {
            int settle = HeadsWait(disk);
            long ticks = settle + RotationWait(disk, sector, settle) + (long)sectors * SectorTicks(disk);
            if (ticks < IODELAY_HDD)
                return IODELAY_HDD;
            return ticks > int.MaxValue ? int.MaxValue : (int)ticks;
        }

        /// <summary>
        /// Ends the operation after <paramref name="ticks"/> device ticks, never fewer than
        /// IODELAY_HDD. QueueIODelay takes a ushort. The longest seek is about 31500 ticks and
        /// a one-track transfer at most about two revolutions (about 17000), which fit; but
        /// the word count register allows up to 128 sectors (65535 words), which does not. A
        /// longer time is queued in pieces of at most 65535 ticks, so it is never cut short.
        /// </summary>
        private void EndAfter(int ticks)
        {
            if (ticks < IODELAY_HDD)
                ticks = IODELAY_HDD;
            QueueDelayPiece(ticks, ReadEnd, _operation);
        }

        /// <summary>
        /// Ends a positioning operation (M4, M7) when the heads have settled:
        /// <paramref name="ticks"/> from now, or from the moment they arrive if a device clear left
        /// them moving. On cylinder comes with the heads; the end of the operation comes with them
        /// too, if it is still the one going on.
        /// </summary>
        private void HeadsSettle(WDDisk disk, int ticks)
        {
            ticks += HeadsWait(disk);
            if (ticks < IODELAY_HDD)
                ticks = IODELAY_HDD;
            disk.onCylinder = false;
            disk.settledAt = _driveTicks + ticks;
            int seek = ++disk.seek;
            QueueDelayPiece(ticks, (int operation) =>
            {
                // A later seek, or a master clear, has taken the heads over.
                if (disk.seek == seek)
                    disk.onCylinder = true;
                return ReadEnd(operation);
            }, _operation);
        }

        private void QueueDelayPiece(int ticks, IODelayedDelegate end, int operation)
        {
            if (ticks <= ushort.MaxValue)
            {
                QueueIODelay((ushort)ticks, end, operation, InterruptLevel);
                return;
            }
            int rest = ticks - ushort.MaxValue;
            // The piece raises no interrupt (returns false); it only queues the rest.
            QueueIODelay(ushort.MaxValue, (int o) => { QueueDelayPiece(rest, end, o); return false; }, operation, InterruptLevel);
        }

        #endregion Drive timing

        /// <summary>
        /// Do the DISK commans
        /// </summary>
        private void ExecuteGO()
        {
            if (regs.selectedUnit >= regs.disks.Length)
            {
                // No such unit (control word bit 9 set on a card built with one unit).
                // Report a disk fault and end the operation - never leave it active.
                regs.status |= Regs.StatusBits.DiskFault;
                EndLater();
                return;
            }

            WDDisk disk = regs.disks[regs.selectedUnit];

            // Test mode: the pattern generator, no drive (sec 5.4).
            if (regs.testMode && regs.deviceOperation <= Regs.DeviceOperation.Compare)
            {
                ExecuteTestModeTransfer();
                return;
            }

            // A unit with no pack is a drive that is switched off or not there: no ready,
            // no clocks, no seek complete. Every operation, positioning ones too, ends with
            // "Disk fault or missing clocks" (sec 3.5 bit 7). The manual does not name the
            // bit for a seek on an absent drive (nd100x BUGS.md W4).
            if (!UnitAttached(disk))
            {
                Log($"{regs.deviceOperation} on unit {regs.selectedUnit}: no pack mounted -> DISK FAULT");
                regs.status |= Regs.StatusBits.DiskFault;
                EndLater();
                return;
            }

            switch (regs.deviceOperation)
            {
                case Regs.DeviceOperation.Seek:
                    // Sec 3.4.5: a RELATIVE step seek - "The heads will travel the number of
                    // cylinders as specified in the word count register, and the direction
                    // is specified in control word bit 14." The arm is the selected UNIT's.
                    Log($"Starting 'Seek' on unit {regs.selectedUnit} from cylinder {disk.cylinder}. Direction {regs.seekDirection} Count {regs.wordCounter}");
                    int fromCylinder = disk.cylinder;
                    if (regs.seekDirection == Regs.SeekDirection.SeekIn)
                    {
                        // Step inwards #regs.WordCounter
                        disk.cylinder -= regs.wordCounter;
                        if (disk.cylinder < 0) disk.cylinder = 0;
                    }
                    else
                    {
                        // Step outwards #regs.WordCounter
                        disk.cylinder += regs.wordCounter;
                        // WAS `regs.head = regs.maxCylinders;` - the clamp wrote
                        // the cylinder limit into the HEAD register, corrupting
                        // the head on any seek past the last cylinder while
                        // leaving the cylinder out of range.
                        // maxCylinders is the number of cylinders (sec 2.1 "Cylinders
                        // total"; the layout table's MAXCY+1), so the last one is
                        // maxCylinders - 1. What a real drive does when stepped past either
                        // end is not in the manual (nd100x BUGS.md W5); the arm stops there.
                        if (disk.cylinder > disk.maxCylinders - 1) disk.cylinder = disk.maxCylinders - 1;
                    }

                    // Sec 3.4.5: "The operation is completed when the heads are settled over
                    // the correct tracks." Status bit 14 "On cylinder" reads 0 while the heads
                    // travel; HeadsSettle puts it back after the seek time.
                    {
                        int moved = disk.cylinder - fromCylinder;
                        HeadsSettle(disk, SeekTicks(disk, moved < 0 ? -moved : moved));
                    }
                    break;

                case Regs.DeviceOperation.ReturnToZeroSeek:
                {
                    // Sec 3.4.8: "The selected disc seeks to cylinder 0". The head and the
                    // block address are registers of the controller, not of the arm, and
                    // are left alone. It takes the seek time from where the arm is, and is
                    // not on cylinder until it has settled.
                    int ticks = SeekTicks(disk, disk.cylinder);
                    disk.cylinder = 0;
                    HeadsSettle(disk, ticks);
                    break;
                }

                case Regs.DeviceOperation.ReadTransfer:
                case Regs.DeviceOperation.WriteTransfer:
                case Regs.DeviceOperation.ReadParity:
                case Regs.DeviceOperation.Compare:
                case Regs.DeviceOperation.WriteFormat:
                    ExecuteTransfer(disk);
                    break;

                case Regs.DeviceOperation.LoadAdditionalControlBits:
                    // M6 is never activated; Write() takes the non-activating path for it.
                    EndLater();
                    break;

                default:
                    EndLater();
                    break;
            }
        }

        /// <summary>
        /// The test mode pattern generator. Sec 5.4, "DMA Transfer In Test Mode": with
        /// control word 100254 "the disk drive need not be connected", the data comes "from
        /// a test pattern generator on the controller", and memory then holds
        ///     1000/052525  125252  052525 ... 1776/052525  1777/125252
        /// i.e. 052525 first, then the two words in turn.
        /// </summary>
        private static ushort TestPatternWord(int i)
        {
            return (i & 1) != 0 ? (ushort)0xAAAA /* 125252 */ : (ushort)0x5555 /* 052525 */;
        }

        /// <summary>
        /// M0-M3 with the test bit (sec 5.4): the data path runs with no drive. M0 writes
        /// the pattern to memory, M1 reads memory, M2 moves nothing, M3 compares memory with
        /// the pattern ("change one word in the memory data area. Status should then change
        /// to 43030" - compare error, bit 10).
        /// </summary>
        private void ExecuteTestModeTransfer()
        {
            uint coreAddress = ((uint)regs.memoryAddressHiBits << 16) | regs.memoryAddress;
            int wordCounter = regs.wordCounter;

            Log($"[TESTMODE][CoreAddress {Numeric.Num2Str((int)coreAddress)}] {regs.deviceOperation} WC {wordCounter}");

            for (int i = 0; i < wordCounter; i++)
            {
                ushort p = TestPatternWord(i);
                if (regs.deviceOperation == Regs.DeviceOperation.ReadTransfer)
                {
                    // A memory write that nobody answers: the word is lost and status bit 11
                    // tells (sec 3.5, "FIFO over/under-run or dma channel error"). The manual
                    // does not say that the transfer stops, so it runs on, as in nd100x.
                    if (!TryDMAWrite(coreAddress, p))
                    {
                        regs.status |= Regs.StatusBits.DMAError;
                    }
                }
                else if (regs.deviceOperation != Regs.DeviceOperation.ReadParity)
                {
                    int m = DMAReadOrFail(coreAddress);
                    if (m < 0)
                    {
                        // A failed memory cycle (sec 3.5 bit 11).
                        regs.status |= Regs.StatusBits.DMAError;
                        break;
                    }
                    // The write path (control word 114254 in the manual is M3) is checked
                    // the same way.
                    if (regs.deviceOperation == Regs.DeviceOperation.Compare && (ushort)m != p)
                    {
                        regs.status |= Regs.StatusBits.CompareError;
                    }
                }
                coreAddress++;
            }

            // Sec 5.4: "The status register (in X) should be: 41030" - finished, error OR,
            // CRC error (bit 9) and on cylinder. The generator's words carry no valid check
            // word, so every test mode transfer ends with CRC error. (41030 has bit 13 clear;
            // on a 3041 bit 13 always reads 1, so a 3041 reads 61030.)
            regs.status |= Regs.StatusBits.ParityError;
            regs.memoryAddress = (ushort)(coreAddress & 0xFFFF);
            regs.memoryAddressHiBits = (ushort)((coreAddress >> 16) & 0xFF);
            regs.wordCounter = 0;
            EndLater();
        }

        /// <summary>
        /// M0, M1, M2, M3 and M5 on a unit that has a pack.
        /// </summary>
        private void ExecuteTransfer(WDDisk disk)
        {
            uint dma_address;
            bool writeProtected = IsDeviceReadOnly(regs.selectedUnit);

            long lba = ConvertCHStoLBA(disk, regs.cylinder, regs.head, regs.sector);

            long position = lba * disk.bytesPrSector;

            // Check for addressmismatch
            // Per FIELD, against the selected unit's own layout. No sector on the pack
            // carries a cylinder, head or sector number outside it, so the compare of sec
            // 4.4 phase 2 finds none: address mismatch (sec 10.3, illegal cylinders give
            // address mismatch). maxCylinders is a count, so cylinder maxCylinders is
            // already past the end. The old check was on the total position only, so a
            // head or sector number too big for the drive was read from the next track.
            if (regs.cylinder >= disk.maxCylinders || regs.head >= disk.headsPrCylinder || regs.sector >= disk.sectorsPrTrack)
            {
#if DEBUG_DETAIL_PLUS_DESCRIPTION
                Log($"Error: Address mismatch. CHS [{regs.cylinder} {regs.head} {regs.sector}] outside the layout of unit {regs.selectedUnit}");
#endif
                regs.status |= Regs.StatusBits.AddressMismatch;
                EndLater();
                return;
            }

            // A write to a protected unit. The manual has no write protect status bit
            // (bit 5 on a 3041 is the RTZ violation, sec 3.5), so it is reported as disk
            // fault, bit 7, like nd100x does. Write Format writes too, so it is covered,
            // and the check comes before the format block below.
            if (writeProtected && (regs.deviceOperation == Regs.DeviceOperation.WriteTransfer || regs.deviceOperation == Regs.DeviceOperation.WriteFormat))
            {
                Log($"Disk is WRITE PROTECTED");
                regs.status |= Regs.StatusBits.DiskFault;
                EndLater();
                return;
            }

#if DEBUG_HIGH_LEVEL
            Log($"[CoreAddress {Numeric.Num2Str(regs.memoryAddress | regs.memoryAddressHiBits << 16)}] {regs.deviceOperation} on drive {regs.selectedUnit} arm at {disk.cylinder}. WC {regs.wordCounter} CHS [ {regs.cylinder} {regs.head} {regs.sector}] => LBA [{lba}] => Position {position} ");
#endif

            // Write Format: the address fields of one track on the arm's cylinder and the
            // control word's head, two words per sector from memory (sec 3.4.6). Phase 5 of
            // a formatted sector is "write dummy data"; what that data is, the manual does
            // not say, so the image's data fields are left as they were (nd100x BUGS.md W2).
            if (regs.deviceOperation == Regs.DeviceOperation.WriteFormat)
            {
                ExecuteWriteFormat(disk);
                return;
            }

            int wordsPerSector = disk.bytesPrSector / 2;

            // Whole sectors: a word count that ends inside a sector still handles the
            // sector it ends in. (Sec 2.8 asks the driver for whole sectors; the old code
            // moved exactly the word count and read a partial sector.)
            int blockCounter = (regs.wordCounter + wordsPerSector - 1) / wordsPerSector;

            // The first sector, kept for the timing: AdvanceBlockAddress moves regs.sector on.
            int startSector = regs.sector;

            // Every sector's address field must be found on the arm's cylinder.
            if (!AddressFieldsFound(disk, regs.cylinder, regs.head, regs.sector, blockCounter, regs.badTrack, out int found))
            {
                regs.AdvanceBlockAddress(found + 1);
                Log($"{regs.deviceOperation} unit {regs.selectedUnit} CHS [{regs.cylinder} {regs.head} {regs.sector}] arm at {disk.cylinder}: address not found -> ADDRESS MISMATCH");
                regs.status |= Regs.StatusBits.AddressMismatch;
                // The card finds the mismatch as the failing sector passes the head: the
                // wait for the first sector, then the sectors found and the failing one.
                EndAfter(TransferTicks(disk, startSector, found + 1));
                return;
            }

            if (blockCounter == 0)
            {
                // Nothing to move: the operation ends without touching the disk.
                EndLater();
                return;
            }

            int byteCount = blockCounter * disk.bytesPrSector;

            switch (regs.deviceOperation)
            {
                case Regs.DeviceOperation.WriteTransfer:
                {
                    Log($"Starting WRITE data on drive position {position}");

                    // Zeroed: what the card writes after the last word of a count that ends
                    // inside a sector is not in the manual (nd100x BUGS.md W6); zero is used.
                    byte[] block = new byte[byteCount];
                    int offset = 0;
                    while (regs.wordCounter > 0)
                    {
                        dma_address = (uint)(regs.memoryAddressHiBits << 16);
                        dma_address |= regs.memoryAddress;

                        int data = DMAReadOrFail(dma_address);
                        if (data < 0)
                        {
                            // A failed memory cycle is a DMA channel error (sec 3.5 bit 11).
                            // It used to be cast to a word and written to the disk.
                            regs.status |= Regs.StatusBits.DMAError;
                            EndLater();
                            return;
                        }
                        block[offset] = (byte)((data >> 8) & 0xFF);
                        block[offset + 1] = (byte)(data & 0xFF);

                        if (regs.memoryAddress == 0xFFFF)
                            regs.memoryAddressHiBits++;

                        regs.memoryAddress++;
                        regs.wordCounter--;
                        offset += 2;
                    }

                    if (!WriteBlockToStorage(regs.selectedUnit, position, block, byteCount))
                    {
#if DEBUG_DETAIL_PLUS_DESCRIPTION
                        Log($"Error: WriteTransfer Error");
#endif
                        // The backing file did not take the data: a drive fault (bit 7).
                        // It used to set COMPARE error, which is the M3 result.
                        regs.status |= Regs.StatusBits.DiskFault;
                        EndLater();
                        return;
                    }
                    break;
                }

                case Regs.DeviceOperation.ReadTransfer:
                case Regs.DeviceOperation.ReadParity:
                case Regs.DeviceOperation.Compare:
                {
#if DEBUG_DETAIL
                    Log($"Starting {regs.deviceOperation} on drive position {position}, WordCount {regs.wordCounter}");
#endif
                    byte[] block = ReadBlockFromStorage(regs.selectedUnit, position, byteCount);
                    if (block == null)
                    {
                        Log($"{regs.deviceOperation}, disk read failed. Position {position}, WordCount {regs.wordCounter}");
                        regs.status |= Regs.StatusBits.DiskFault;
                        EndLater();
                        return;
                    }

                    int offset = 0;
                    if (regs.deviceOperation == Regs.DeviceOperation.ReadTransfer)
                    {
                        while (regs.wordCounter > 0)
                        {
                            ushort word = (ushort)((block[offset] << 8) | block[offset + 1]);

                            dma_address = (uint)regs.memoryAddressHiBits << 16;
                            dma_address |= regs.memoryAddress;

                            // No memory at the address: the word is lost, status bit 11
                            // (sec 3.5), and the transfer runs on (see the test mode above).
                            if (!TryDMAWrite(dma_address, word))
                            {
                                regs.status |= Regs.StatusBits.DMAError;
                            }

                            if (regs.memoryAddress == 0xFFFF)
                                regs.memoryAddressHiBits++;

                            regs.memoryAddress++;
                            regs.wordCounter--;
                            offset += 2;
                        }
                    }
                    else if (regs.deviceOperation == Regs.DeviceOperation.ReadParity)
                    {
                        // Read parity: read from disk but don't DMA to memory (just advance counters)
                        // Sec 3.4.3: "No data transfer to the computer memory is performed."
                        // The memory address and word count still count through the
                        // transfer. INFERRED from the SINTRAN driver, not the manual: after
                        // every transfer it reads the memory address back and goes to MEMER
                        // ("CORE ADDRESS REGISTER NOT AS EXPECTED") unless it equals the
                        // start address plus the word count (WINCHESTER:NPL, "MAR = OLDMAR +
                        // OLDWORDC"), and M2 is one of the four transfer codes it issues.
                        // nd100x leaves both registers unchanged on M2.
                        while (regs.wordCounter > 0)
                        {
                            // TODO: Calculate Parity and return it in a register ??
                            if (regs.memoryAddress == 0xFFFF)
                                regs.memoryAddressHiBits++;
                            regs.memoryAddress++;
                            regs.wordCounter--;
                        }
                    }
                    else
                    {
                        // Sec 3.4.4: compare "bit by bit". Mismatch causes compare error,
                        // status bit 10. The transfer stops at the first different word.
                        while (regs.wordCounter > 0)
                        {
                            ushort diskWord = (ushort)((block[offset] << 8) | block[offset + 1]);
                            uint dmaAddr = (uint)(regs.memoryAddress | regs.memoryAddressHiBits << 16);
                            int compareData = DMAReadOrFail(dmaAddr);

                            if (compareData < 0)
                            {
                                regs.status |= Regs.StatusBits.DMAError;
                                break;
                            }

                            if (diskWord != (ushort)compareData)
                            {
                                regs.status |= Regs.StatusBits.CompareError;
                                break;
                            }

                            if (regs.memoryAddress == 0xFFFF)
                                regs.memoryAddressHiBits++;

                            regs.memoryAddress++;
                            regs.wordCounter--;
                            offset += 2;
                        }
                    }
                    ReturnBlockBuffer(block);
                    break;
                }
            }

            // The block address register moves one sector past each sector handled.
            regs.AdvanceBlockAddress(blockCounter);

#if DEBUG_DETAIL
            Log($"{regs.deviceOperation} finished, queueing completion {(regs.status & Regs.StatusBits.InterruptEnabled) != 0}");
#endif
            // The drive's time: the wait for the first sector and one sector time each.
            // (The data has already moved; only the end of the operation waits. The FIFO
            // timing of sec 4.2 is not modelled, nd100x BUGS.md W1.)
            EndAfter(TransferTicks(disk, startSector, blockCounter));
        }

        /// <summary>
        /// M5, Write Format (sec 3.4.6): "The word count is twice the number of sectors to
        /// format", two words per sector,
        ///     first word:  bits 15-5 zero, bit 4 bad track flag, bits 3-0 head
        ///     second word: bits 15-5 cylinder, bits 4-0 sector.
        /// The fields go on the track under the ARM (the selected unit's cylinder) at the
        /// head in the control word.
        /// </summary>
        private void ExecuteWriteFormat(WDDisk disk)
        {
            uint addr = ((uint)regs.memoryAddressHiBits << 16) | regs.memoryAddress;
            int spt = disk.sectorsPrTrack;
            int sectors = regs.wordCounter / 2;
            if (sectors > spt)
            {
                // More fields than the track has sectors: not described (nd100x BUGS.md
                // W2); the first track's worth is used.
                sectors = spt;
            }
            if (sectors > WDDisk.MaxSectorsPerTrack)
            {
                sectors = WDDisk.MaxSectorsPerTrack;
            }

            Span<ushort> words = stackalloc ushort[2 * WDDisk.MaxSectorsPerTrack];
            for (int w = 0; w < 2 * sectors; w++)
            {
                int v = DMAReadOrFail(addr++);
                if (v < 0)
                {
                    regs.status |= Regs.StatusBits.DMAError;
                    EndLater();
                    return;
                }
                words[w] = (ushort)v;
            }

            disk.StoreTrackFormat(disk.cylinder, regs.head, words, sectors);
            regs.memoryAddress = (ushort)(addr & 0xFFFF);
            regs.memoryAddressHiBits = (ushort)((addr >> 16) & 0xFF);
            regs.wordCounter = (ushort)(regs.wordCounter - 2 * sectors);

            Log($"WriteFormat unit {regs.selectedUnit} C/H {disk.cylinder}/{regs.head} sectors {sectors}");
            // A format writes the whole track from sector 0 round.
            EndAfter(TransferTicks(disk, 0, disk.sectorsPrTrack));
        }

        /// <summary>
        /// Does the controller find the address of every sector of a transfer?
        ///
        /// Sec 4.4 phase 2: "read and compare address bit for bit". The heads read the
        /// address fields of the track UNDER THE ARM, so a block address with another
        /// cylinder finds nothing: sec 2.2, "The software driver must do a seek to the
        /// correct cylinder prior to a read or write operation", sec 5.5, "To read or write
        /// on other cylinders, a seek command must be carried out", and sec 10.3, illegal
        /// cylinders give address mismatch.
        ///
        /// A field carrying the bad track flag is a mismatch too, unless control word bit 15
        /// is set (sec 2.3: "an error (status bit 8 = address mismatch) is given due to the
        /// flag bit in the address field. During the next attempt(s), accepting the flag
        /// bit, the first error free sector is read"; sec 3.4: "Bit 15, the bad track bit,
        /// must be used to read a reallocated track").
        ///
        /// A transfer of several sectors goes on to the next sector and, at the end of a
        /// track, to the next head (the same layout the image file has, see
        /// ConvertCHStoLBA). The manual does not say whether the card does that (nd100x
        /// BUGS.md W3); it cannot go on to the next cylinder without a seek, so a transfer
        /// that runs off the arm's cylinder ends in address mismatch.
        /// </summary>
        /// <param name="disk">The disk to look on.</param>
        /// <param name="cylinder">Cylinder of the first sector.</param>
        /// <param name="head">Head of the first sector.</param>
        /// <param name="sector">The first sector.</param>
        /// <param name="count">Number of sectors in the transfer.</param>
        /// <param name="acceptBadTrackFlag">True when control word bit 15 is set: an address field with the bad track flag is accepted.</param>
        /// <param name="found">How many sectors were found before the first one that was not.</param>
        private static bool AddressFieldsFound(WDDisk disk, int cylinder, int head, int sector, int count, bool acceptBadTrackFlag, out int found)
        {
            found = 0;
            for (int n = 0; n < count; n++, found++)
            {
                if (cylinder != disk.cylinder)
                    return false;

                WDTrackFormat? t = disk.FindTrackFormat(cylinder, head);
                if (t != null)
                {
                    ushort want0 = WDDisk.NaturalField0(head);
                    ushort want1 = WDDisk.NaturalField1(cylinder, sector);
                    bool hit = false;
                    int slots = disk.sectorsPrTrack < WDDisk.MaxSectorsPerTrack ? disk.sectorsPrTrack : WDDisk.MaxSectorsPerTrack;
                    for (int s = 0; s < slots; s++)
                    {
                        ushort w0 = t.field[2 * s];
                        if ((ushort)(w0 & ~WDDisk.BadTrackFlag) == want0 && t.field[2 * s + 1] == want1)
                        {
                            if ((w0 & WDDisk.BadTrackFlag) != 0 && !acceptBadTrackFlag)
                                return false;
                            hit = true;
                            break;
                        }
                    }
                    if (!hit)
                        return false;
                }

                if (++sector >= disk.sectorsPrTrack)
                {
                    sector = 0;
                    if (++head >= disk.headsPrCylinder)
                    {
                        head = 0;
                        cylinder++;
                    }
                }
            }
            return true;
        }

        /// <summary>
        /// Completion: the operation has finished, so the controller goes not active and
        /// raises the interrupt if enabled. Status bit 2 is set by the activation and only a
        /// completion clears it, so every activated operation - the ones that end in error
        /// too - is ended here, or the controller stays active for ever. Sec 3.5: bit 2
        /// "Controller active", bit 3 "Controller finished with a device operation"; an
        /// operation that ended in error has still finished.
        ///
        /// Sec 4.1: BINT11 is active when status bit 3 = 1 AND status bit 0 (control word
        /// bit 0, "Enable interrupt on device not active") = 1. The SINTRAN driver activates
        /// with bits 0 and 2 ("+5", WINCHESTER:NPL WDACT) and waits for that interrupt, for a
        /// failed operation as well. The old error path interrupted only on control bit 1
        /// and ended the operation inside the IOX, so SINTRAN waited for ever.
        /// </summary>
        /// <param name="operation">The operation that ends (<see cref="_operation"/>).</param>
        internal bool ReadEnd(int operation)
        {
            // A device clear or master clear has ended this operation already.
            if (operation != _operation)
                return false;

            regs.status |= Regs.StatusBits.ReadyForTransfer;
            regs.status &= ~Regs.StatusBits.Active;
            regs.ClearFlipFlops();
            if ((regs.status & Regs.StatusBits.InterruptEnabled) != 0) return true; // returning true triggers GenerateInterrupt()
            return false;
        }
    }

    /// <summary>
    /// One track whose address fields, as last written by Write Format (M5), are not the
    /// natural ones (sec 3.4.6). The image file holds data fields only, so only tracks
    /// formatted differently from the natural layout (no flag, the track's own cylinder and
    /// head, sector n in slot n) are kept, in memory: they last until the emulator stops
    /// (nd100x BUGS.md W2).
    /// </summary>
    internal sealed class WDTrackFormat
    {
        internal int cylinder;
        internal int head;

        /// <summary>Two words per sector slot: [2*s] = first word, [2*s+1] = second word.</summary>
        internal readonly ushort[] field = new ushort[2 * WDDisk.MaxSectorsPerTrack];
    }

    /// <summary>
    /// One Winchester drive (unit). Each unit has its own arm and its own geometry: the two
    /// units of a disk system are two drives (sec 3.1, "Each disk system may consist of 2
    /// disk units").
    /// </summary>
    internal sealed class WDDisk
    {
        /// <summary>The sector field is 5 bits (sec 3.3).</summary>
        internal const int MaxSectorsPerTrack = 32;

        /// <summary>First address word, bit 4: bad track flag (sec 3.4.6).</summary>
        internal const ushort BadTrackFlag = 1 << 4;

        internal readonly byte unit;

        internal NDBusDiscControllerWinchester.DiskTypes diskType;

        /// <summary>True when SetDiskType chose the layout; the image size then does not.</summary>
        internal bool typeForced;

        /// <summary>The image size last seen, to notice a pack swapped for one of another size.</summary>
        internal long imageSize;

        // Default use 74MB disk configuration, Micropolis 1325
        #region Disk size information
        internal int bytesPrSector = 1024; // 1024bytes / 512 Words
        internal int headsPrCylinder = 8; // HPC (Heads Pr Cylinder)
        internal int sectorsPrTrack = 9; // SPT (Sectors Pr Track). Was 17; the 1325 has 9 (sec 2.1 table, DT074 SECTR 11 octal).
        internal int maxCylinders = 1024; // TODO: Verift
        internal int badTracks = 0;
        #endregion Disk size information

        /// <summary>
        /// Current arm position. The Winchester's M4 is a RELATIVE step seek (step count in
        /// the word-count register, direction in control-word bit 14), so the controller
        /// has to remember where each arm is.
        /// </summary>
        internal int cylinder;

        /// <summary>The drive's on-cylinder line (status bit 14 when this unit is selected).</summary>
        internal bool onCylinder = true;

        /// <summary>The drive time when the heads are settled after the last seek.</summary>
        internal long settledAt;

        /// <summary>Counts the seeks, so the arrival of an earlier one is not taken for the last one's.</summary>
        internal int seek;

        /// <summary>Tracks formatted with address fields other than the natural ones.</summary>
        internal readonly List<WDTrackFormat> formattedTracks = new List<WDTrackFormat>();

        internal WDDisk(byte unit)
        {
            this.unit = unit;
        }

        /// <summary>The natural first address word of a sector on this head: the head number.</summary>
        internal static ushort NaturalField0(int head) => (ushort)(head & 0xF);

        /// <summary>The natural second address word: cylinder in bits 15-5, sector in bits 4-0.</summary>
        internal static ushort NaturalField1(int cylinder, int sector) => (ushort)(((cylinder & 0x7FF) << 5) | (sector & 0x1F));

        internal WDTrackFormat? FindTrackFormat(int cylinder, int head)
        {
            for (int i = 0; i < formattedTracks.Count; i++)
            {
                WDTrackFormat t = formattedTracks[i];
                if (t.cylinder == cylinder && t.head == head)
                    return t;
            }
            return null;
        }

        /// <summary>
        /// Write Format of the track at cylinder/head: keep the fields when they are not the
        /// natural ones, forget the track when they are.
        /// </summary>
        internal void StoreTrackFormat(int cylinder, int head, ReadOnlySpan<ushort> words, int sectors)
        {
            bool natural = true;
            for (int s = 0; s < sectors; s++)
            {
                if (words[2 * s] != NaturalField0(head) || words[2 * s + 1] != NaturalField1(cylinder, s))
                {
                    natural = false;
                    break;
                }
            }

            WDTrackFormat? t = FindTrackFormat(cylinder, head);
            if (natural)
            {
                if (t != null)
                    formattedTracks.Remove(t);
                return;
            }

            if (t == null)
            {
                t = new WDTrackFormat { cylinder = cylinder, head = head };
                formattedTracks.Add(t);
            }

            for (int s = 0; s < MaxSectorsPerTrack; s++)
            {
                if (s < sectors)
                {
                    t.field[2 * s] = words[2 * s];
                    t.field[2 * s + 1] = words[2 * s + 1];
                }
                else
                {
                    // A slot M5 did not reach keeps no address the compare can match.
                    t.field[2 * s] = 0xFFFF;
                    t.field[2 * s + 1] = 0xFFFF;
                }
            }
        }
    }

    internal class Regs
    {

        /// <summary>
        /// All device operation codes will be activated when the code and bit 3 (activate device) is loaded, except for M6 where no activation should be made.
        ///
        /// Before activation, except for MS,M6 &amp; M7, the following parameters must be loaded:
        ///		The memory address register, the block address register and the word count.
        ///
        /// Unit and head numbers are given with the command.
        ///
        /// For M4, only Word count(= step count) and unit number is necessary, and for M7, only unit number.
        /// </summary>
        internal enum DeviceOperation
        {
            /// <summary>
            /// M0: Read Transfer
            ///
            /// This operation causes the controller to transfer data from the disk to the computer memory.
            /// The number of blocks transferred depends upon the word count as defined by the word count register.
            /// </summary>
            ReadTransfer,

            /// <summary>
            /// M1: Write Transfer
            ///
            /// As read (M0), but transfer of data from computer memory to disk.
            /// </summary>
            WriteTransfer,

            /// <summary>
            /// M2: Read Parity
            ///
            /// The controller will check the parity (CRC) on the address and data of the sectors specified.
            /// Data is transfered to the controller and the check word, CRC, for both the address field and the data
            /// field of a sector is compared with the correct check word as generated by the controller.
            ///
            /// No data transfer to the computer memory is performed. If error status bit 9 is set.
            /// Note that this check will always be performed during NO, M1 and M3.
            /// </summary>
            ReadParity,

            /// <summary>
            /// M3: Compare
            ///
            /// This function is included to positively check the data written on the disk.
            /// During compare transfer the controller compares the data read from the disc and data from the computer memory bit by bit.
            ///
            /// Mismatch causes compare error, status bit 10, to be set,
            /// </summary>
            Compare,

            /// <summary>
            /// M4: Seek
            ///
            /// This function is included to enable a unit to position the heads prior to data transfer.
            /// The heads will travel the number of cylinders as specified in the word count register, and the direction ia specified in control word bit 14.
            /// If bit is is zero, the heads will move towards cylinder O (innermost cylinder for the Finch)
            ///
            /// The operation is completed when the heads are settled over the correct tracks.
            /// </summary>
            Seek,

            /// <summary>
            /// M5: Write Format
            ///
            /// This causes the controller to write also the address field within each sector.
            ///
            /// The word count is twice the number of sectors to format.
            /// </summary>
            WriteFormat,

            /// <summary>
            /// M6: Load additional Control Bits
            ///
            /// Loading of additional control bits (3038 only, 3041 not used)
            /// </summary>
            LoadAdditionalControlBits,

            /// <summary>
            /// M7: Return to Zero Seek
            ///
            /// The selected disc seeks to cylinder 0 and clears the seek error bit in the unit.
            /// Return to zero by pushing the master clear button.
            /// </summary>
            ReturnToZeroSeek

        }


        internal enum SeekDirection
        {
            /// <summary>
            /// Seek inwards on the disk.
            /// The heads will move towards cylinder 0
            /// </summary>
            SeekIn,

            /// <summary>
            /// Seek outwards on the disk
            /// </summary>
            SeekOut
        }

        // The disk size information that used to sit here (ONE geometry for both units)
        // now lives in WDDisk, one per unit.
        internal int MAX_WORDCOUNT = 5000; // 200 oct=minimum,  max=one track, 25 sectors

        /// <summary>The units of this disk system (sec 3.1: "Each disk system may consist of 2 disk units").</summary>
        internal readonly WDDisk[] disks;

        [Flags]
        internal enum StatusBits : ushort
        {
            InterruptEnabled = 1 << 0,
            ErrorInterruptEnabled = 1 << 1,
            Active = 1 << 2,
            ReadyForTransfer = 1 << 3,
            InclusiveOrErrors = 1 << 4,
            // Bit 5. Sec 3.5: "3038: 0 (not used), 3041: Trying to read or write while
            // performing RTZ." It was named WriteProtectViolation, which the manual does not
            // have. The emulator never sets it (an operation given while another is active
            // is not modelled).
            RtzViolation = 1 << 5,
            Timeout = 1 << 6,
            // Bit 7. Sec 3.5: "Disk fault or missing clocks".
            DiskFault = 1 << 7,
            AddressMismatch = 1 << 8,
            ParityError = 1 << 9,
            CompareError = 1 << 10,
            DMAError = 1 << 11,
            // Bit 12. Sec 3.5 says "not used"; on the 3041 it is the selected drive's Track
            // 000 line, TR00 (sec 7.9/7.11), computed on read.
            Track0 = 1 << 12,
            // Bit 13: Controller type (3041 always 1, computed on read)
            OnCylinder = 1 << 14,
            // Bit 15: Always 0 (distinguishes from 10MB controller)

            ErrorMask = RtzViolation | Timeout | DiskFault | AddressMismatch
                | ParityError | CompareError | DMAError,
        }

        internal StatusBits status;

        // internal registers

        // Control Word (non-status fields)
        internal bool testMode = false; // Control Word, bit 3
        internal bool badTrack; // bit 15

        internal byte selectedUnit = 0; // Control Word, bit 9, Unit select

        internal DeviceOperation deviceOperation = DeviceOperation.ReadTransfer; // Control Word, bit 11-12-13



        // Word Counter regiser
        internal ushort wordCounter = 0;



        internal bool memoryAddressWriteFF = false;
        internal bool memoryAddressReadFF = false;
        internal ushort memoryAddress = 0;
        internal ushort memoryAddressHiBits = 0;
        internal ushort blockAddress = 0;
        internal ushort sectorCounter = 0;

        //sector and cylinder set during WriteBlockAddress. Head is set during WriteControlWord
        internal int sector = 0;
        internal int cylinder = 0;
        internal int head = 0;

        internal bool transferComplete; //used to trigger iRQ
        internal SeekDirection seekDirection;

        public WDControllerType WDController { get; internal set; } = WDControllerType.Controller_3038;

        public Regs(int units)
        {
            disks = new WDDisk[units];
            for (int u = 0; u < units; u++)
            {
                disks[u] = new WDDisk((byte)u);
            }
            Clear();
        }

        /// <summary>
        /// Clear registers to default value (master clear). The arms are moved by the
        /// controller's Reset.
        /// </summary>
        internal void Clear()
        {
            // Clear all
            status = 0;
            testMode = false;
            badTrack = false;
            wordCounter = 0;

            selectedUnit = 0;
            deviceOperation = DeviceOperation.ReadTransfer;
            seekDirection = SeekDirection.SeekIn;

            memoryAddress = 0; // WTF? 0x7537; // 072467  (should be 0??, but real hw says something else)
            memoryAddressHiBits = 0;
            blockAddress = 0;
            sector = 0;
            cylinder = 0;
            head = 0;


            sectorCounter = 0;

            // Master clear is one of the four flip-flop reset conditions (sec 3.2).
            ClearFlipFlops();
        }

        /// <summary>
        /// The upper/lower selection flip-flop. ND-11.015.01 sec 3.2 lists FOUR things that
        /// set it: master clear, programmed device clear (control word bit 4), read status
        /// register, and ACTIVATION (control word bit 2).
        /// </summary>
        internal void ClearFlipFlops()
        {
            memoryAddressWriteFF = false;
            memoryAddressReadFF = false;

        }

        /// <summary>
        /// Programmed device clear, control word bit 4 (sec 3.4: "clears the drive &amp;
        /// controller"). Called from LoadControlWord AFTER the word's own fields are taken,
        /// so the unit, head and operation in the same word stand.
        /// </summary>
        internal void DeviceClear()
        {
            // TODO: Validate that these are the fields to be cleared.
            // (The manual says only "clears the drive & controller", sec 3.4. What is kept
            // below comes from the SINTRAN driver; see the notes at each field.)

            // Clear active flip-flop and error conditions
            status &= ~StatusBits.Active;
            //status &= ~StatusBits.OnCylinder;

            // The unit selection is NOT cleared. The SINTRAN driver selects the unit WITH
            // the device clear (WINCHESTER:NPL, CONT1 "SELECT UNIT, CLEAR DISC UNIT": the
            // unit bit and bit 4 in one word) and then reads status for that unit; clearing
            // the selection here made the status that follows the status of unit 0.

            memoryAddress = 0;
            memoryAddressHiBits = 0;
            wordCounter = 0;
            sectorCounter = 0;

            // The block address (and the sector/cylinder decoded from it) is NOT cleared.
            // The SINTRAN driver's error routine gives a device clear and then reads the
            // block address register to find the failing sector (WINCHESTER:NPL, IERR:
            // "IOXIN LCON % DEVICE CLEAR" ... "IOXIN RDAD % READ LAST DISK ADDRESS"); a
            // register cleared by the device clear would always give it sector 0 of
            // cylinder 0. Master clear (Clear) does clear it. Inferred from the driver, not
            // stated in the manual (nd100x BUGS.md W7).

            // Ready (bit 3) is set by the caller: a control word without activation leaves
            // the controller ready (see NDBusDiscControllerWinchester.Write).

            // Clear flip-flops
            ClearFlipFlops();

            // Clear errors
            ClearErrors();
        }


        internal void ClearErrors()
        {
            status &= ~StatusBits.ErrorMask;
        }


        internal void LoadMemoryAddress(ushort value)
        {

            if (!memoryAddressWriteFF)
                memoryAddressHiBits = (byte)(value & 0xFF); // the most significant 8 bits are written first
            else
            {
                memoryAddress = value; // The least 16 significant bits are written next
            }

            // flip flip-flop
            memoryAddressWriteFF = !memoryAddressWriteFF;
        }


        /// <summary>
        /// Load block address
        /// </summary>
        /// <param name="value"></param>
        internal void LoadBlockAddress(ushort value)
        {
            blockAddress = value;

            // Bit 0-4 = SECTOR
            sector = blockAddress & 0x1F;

            // Bit 15-5 = CYLINDER
            cylinder = (blockAddress >> 5) & 0x7FF;

        }

        /// <summary>
        /// The block address register after an operation. INFERRED from the SINTRAN driver,
        /// not stated in ND-11.015.01 (nd100x BUGS.md W7): after an address mismatch the
        /// driver reads the register and takes "register - 1" as the failing sector
        /// (WINCHESTER:NPL, IERR: "A-1=:ADMIA % SAVE FAILING BLOCK ADDRESS"); that is only
        /// right if the card has moved the register one sector past each sector it dealt
        /// with, the failing one included. The sector field (bits 4-0) is advanced; the
        /// cylinder field is left alone, as the head is in the control word and the driver
        /// never runs a transfer past the end of a track.
        /// </summary>
        /// <param name="sectors">Sectors handled.</param>
        internal void AdvanceBlockAddress(int sectors)
        {
            int sec = (blockAddress + sectors) & 0x1F;
            blockAddress = (ushort)((blockAddress & ~0x1F) | sec);
            sector = sec;
        }


        /// <summary>
        /// Load Control Word
        /// </summary>
        /// <param name="value"></param>
        internal void LoadControlWord(ushort value)
        {
            /*
			 *
			 *  NEW AND CORRECT
			 *
					Bit   0: Enable interrupt on device ready for transfer
					Bit   1: Enable interrupt on errors
					Bit   2: Activate device
					Bit   3: Test mode  (when running in test mode, the control word should be 100254. Add bit 0 if interrupt is wanted)
					Bit   4: Device clear
					Bit 5-8: Head number
					Bit   9: Unit number (max 2 units)
				    Bit  10: Not used
					Bits 11—14: Device operation code
					Bit  13: Not assigned
					Bit  14: Direction (active during seek, M4, only)
					Bit  15: Bad track (The bad track bit mist be used to read a reallocated trac in order to find the new track address)

					Unit Select Code:
					Bit 9
					Bit 0 Unit 0
					Bit 1 Unit 1

					Device Operation Code:

					Bit 13 12 11
					Bit  0  0  0    Read transfer
					Bit  0  0  1    Write transfer
					Bit  0  1  0    Read parity
					Bit  0  1  1    Compare
					Bit  1  0  0    Seek
					Bit  1  0  1    Write format
					Bit  1  1  0    Loading of additional control bits (3038 only, 3041 not used)
					Bit  1  1  1    ReturnToZero Seek


					*/

            // Ready (bit 3) and Active (bit 2) are NOT set here: they follow from whether
            // the word activates an operation, which the controller decides
            // (NDBusDiscControllerWinchester.Write). Setting Active straight from bit 2
            // made an "activated" M6 look busy for ever, and setting ready on every word
            // made the card ready in the middle of an operation.

            if ((value & (1 << 0)) != 0)
                status |= StatusBits.InterruptEnabled;
            else
                status &= ~StatusBits.InterruptEnabled;

            if ((value & (1 << 1)) != 0)
                status |= StatusBits.ErrorInterruptEnabled;
            else
                status &= ~StatusBits.ErrorInterruptEnabled;

            testMode = (value & 1 << 3) != 0;

            head = (byte)((value >> 5) & 0xF); //bit 5-8

            selectedUnit = (byte)((value >> 9) & 0x1); // bit 9=Unit number (max 2 units)

            deviceOperation = (Regs.DeviceOperation)((value >> 11) & 0x07); // bits 11-13

            // Control word bit 14 = seek direction (ND-11.015.01 sec 3.4: "the
            // direction is specified in control word bit 14. If bit 14 is zero,
            // the heads will move towards cylinder 0").
            // WAS `(value & 14 << 0)`: C# shifts before AND, so `14 << 0` is 14
            // and the test read bits 1-3 (error-int-enable / activate / test
            // mode) instead of bit 14 - seek direction was driven by unrelated
            // control bits.
            if ((value & (1 << 14)) == 0)
                seekDirection = SeekDirection.SeekIn; // If bit 14 is 0, move towards cylinder 0
            else
                seekDirection = SeekDirection.SeekOut;

            badTrack = (value & 1 << 15) != 0;

            // On cylinder (status bit 14) is NOT set here any more: it is the selected
            // drive's own line and is read from the unit on every status read.

            // DEVICE CLEAR
            if ((value & 1 << 4) != 0)
            {
                DeviceClear();
            }

            //ClearFlipFlops();
        }

        /// <summary>
        /// Read the status register.
        /// </summary>
        /// <param name="selectedUnitOnCylinder">The selected drive's on-cylinder line: false
        /// for a unit with no pack.</param>
        /// <param name="selectedUnitTrack0">The selected drive's Track 000 line (TR00), status
        /// bit 12 on the 3041; see <c>SelectedUnitTrack0</c>.</param>
        /// <param name="peek">True for a look: the flip-flops stay as they are.</param>
        internal ushort ReadStatusRegister(bool selectedUnitOnCylinder, bool selectedUnitTrack0, bool peek = false)
        {
            /*
					Status Word
					Bit 0: Ready for transfer, interrupt enabled
					Bit 1: Error interrupt enabled
					Bit 2: Device active
					Bit 3: Device ready for transfer
					Bit 4: inclusive OR of errors (status bits 5-11)
					Bit 5: Write protect violate
					Bit 6: Time out
					Bit 7: Missing clock/ Disk fault/Seek error
					Bit 8: Address mismatch
					Bit 9: Parity error
					Bit 10: Compare error
					Bit 11: DMA error
					Bit 12: Not used (sec 3.5) - but on the 3041 it is the drive's TR00 line (sec 7.11)
					Bit 13: 3038-Read or write gate active. 3041: Always 1 (Used to distinguish between 3038 from the 3041)
					Bit 14: On cylinder
					Bit 15: 0, Used to distinguish from the 10MB controller
				 */
            // (Bit 5 in the list above: the manual's sec 3.5 says "3038: 0 (not used),
            // 3041: Trying to read or write while performing RTZ" - not write protect.)

            // Start with controller-owned status bits (0-11)
            StatusBits computed = status;

            // Compute InclusiveOrErrors from ErrorMask (bits 5-11). Bit 13 is excluded even
            // though the manual's wording says "bits 5-13": on a 3041 bit 13 is always 1, so
            // including it would make the error OR permanently set.
            if ((status & StatusBits.ErrorMask) != 0)
                computed |= StatusBits.InclusiveOrErrors;
            else
                computed &= ~StatusBits.InclusiveOrErrors;

            // Bit 12: the selected drive's Track 000 line on the 3041 (sec 7.9/7.11).
            if (selectedUnitTrack0)
                computed |= StatusBits.Track0;
            else
                computed &= ~StatusBits.Track0;

            if (WDController == WDControllerType.Controller_3041)
                computed |= (StatusBits)(1 << 13); // Always 1 in the 3041

            // Bit 14 comes from the selected drive.
            if (selectedUnitOnCylinder)
                computed |= StatusBits.OnCylinder;
            else
                computed &= ~StatusBits.OnCylinder;

            // Bit 15 is always 0 (Used to distinguish from the 10MB controller)

            // Clear ReadMemoryAddress flip-flop (as stated in document)
            if (!peek)
            {
                memoryAddressReadFF = false;
                memoryAddressWriteFF = false;
            }
            return (ushort)computed;
        }

        /// <summary>
        /// Read the memory address, the low 16 bits first and the high 8 bits next.
        /// </summary>
        /// <param name="peek">True for a look: the half the next read gives, and the next read still gives it.</param>
        /// <returns>The half that is next.</returns>
        internal ushort ReadMemoryAddress(bool peek = false)
        {
            ushort value = 0;
            if (!memoryAddressReadFF)
                value = memoryAddress; // The least 16 significant bits are read first
            else
                value = memoryAddressHiBits; // the most significant 8 bits are read next

            if (!peek) memoryAddressReadFF = !memoryAddressReadFF;

            return value;
        }
    }
}


/*

Device initialization from disc-tema for DISC-74MB-1
=====================================================
(tested on a real 3041 controller with an Micropolis 1325 disk connected)


READ 500 => 500IO/ => 072467 
Device; Winchester Bus 1: Read from ReadMemoryAddress value 000000


WRITE 505 (from OPR) =  OPR/ 11  505IO/ 
Device; Winchester Bus 1: Write to LoadControlWord value 000011

READ 504  => 504IO/ => 060011 
Device; Winchester Bus 1: Read from ReadStatusRegister value 040001
Device; [IDENT] Found device with active interrupt on  Lvl 11, Ident=000001 , Name=Winchester Bus 1

READ 500 => 500IO/ =>  072467
Device; Winchester Bus 1: Read from ReadMemoryAddress value 000000

WRITE 505 => OPR/ 100000  505IO/ => 100000
Device; Winchester Bus 1: Write to LoadControlWord value 100000

READ 504 => 504IO/ = > 070010
Device; Winchester Bus 1: Read from ReadStatusRegister value 140000

WRITE 505  => OPR/ 0, 505IO/ => 0
Device; Winchester Bus 1: Write to LoadControlWord value 000000

READ 504 => 504IO/ => 070010

Device; Winchester Bus 1: Read from ReadStatusRegister value 040000



-----


nd
DEBUGTRACE 2 5
attach fd0 S/211067a02-xx-01d.img
attach hd0 d:\wd.img
bpun S/211067a02-xx-01d.img
run
-------------

## 210523E00-XX-01D.image

nd
DEBUGTRACE 2 5
attach fd0 S/210523E00-XX-01D.image
attach hd0 d:\wd.img
bpun S/210523E00-XX-01D.image
run


DISC-74MB-1

bpun BPUN/FILSYS-INV-Q04.BPUN


READ 500 => 500IO/ => 072467 
Device; Winchester Bus 1: Read from ReadMemoryAddress value 000000


WRITE 505 (from OPR) =  OPR/ 11  505IO/ 
Device; Winchester Bus 1: Write to LoadControlWord value 000011

READ 504  => 504IO/ => 060011 
Device; Winchester Bus 1: Read from ReadStatusRegister value 040001
Device; [IDENT] Found device with active interrupt on  Lvl 11, Ident=000001 , Name=Winchester Bus 1

READ 500 => 500IO/ =>  072467
Device; Winchester Bus 1: Read from ReadMemoryAddress value 000000

WRITE 505 => OPR/ 100000  505IO/ => 100000
Device; Winchester Bus 1: Write to LoadControlWord value 100000 (set bit 15)

READ 504 => 504IO/ = > 070010 (bit 14,13,12,3; bit 12 is TR00, unit 0 on cylinder 0 - sec 7.11)
Device; Winchester Bus 1: Read from ReadStatusRegister value 140000  (Bt 15, On cylinder)

WRITE 505  => OPR/ 0, 505IO/ => 0
Device; Winchester Bus 1: Write to LoadControlWord value 000000 

READ 504 => 504IO/ => 070010

Device; Winchester Bus 1: Read from ReadStatusRegister value 040000 (on cylinder)



Write:LoadControlWord 177600

Read: 020010 ReadStatusRegister

*/


#if _WINCHESTER_DESCRIPTION_FROM_SINTRAN_SOURCE_CODE

073345 % WDISC:
073345 %  >>>>>>>>>>>> V
073345 % V
073345 % V
073345 % -----------V---------------- - YES
073345 % *IS IOX STAT1 OR IOX CONT4 >>>>>>>>>>>>>>>>>>>V
073345 %   * WRONG                     *                  V
073345 %   -----------V-----------------          --------V------------
073345 %              V NO                        * GENERATE AL IOX'S *
073345 %              V                           --------V------------
073345 %              V                                   V
073345 %              V<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<
073345 %              V
073345 %   -----------V---------------------
073345 %   * READ STATUS. SAVE IT IN SSTAT *
073345 %   -----------V---------------------
073345 %              V
073345 %         -----V---- YES
073345 %         * BUSY ? >>>>>>>> WBUSY:
073345 % -----V----
073345 % V NO
073345 % -----V-------- - YES
073345 % *ON CYLINDER ? >>>>>>>> RETZ :
073345 % -----V-------- -
073345 % V NO
073345 % NO---- - V-------- YES
073345 %    <<<<<< BUSFL >< 0 ? >>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>
073345 % V--------------                                  V
073345 % V                                                    V
073345 % --V------------------------------------ - ------------V------------
073345 % *SELECT UNIT AND READ STATUS AND SAVE *   * INCLUSIVE OR OF ERROR * YES
073345   %  * RESET SEEKF, BADTR, RTZFL AND TRTZ   *   * IN STATUS ?           >>>>>>>> IERR:
073345 % --V------------------------------------ - ------------V------------
073345 % V                                                    V NO
073345   %    V                                             -------V----- YES
073345   %  --V-------------                                * TRTZ><0 ? >>>>>>>> DSEEK:
073345 % *IS OPERATION * -------V---- -
073345 % *READ STATUS* YES                                   V NO
073345   %  * (20) ?       >>>>>>>>>> DFIN:                 -------V------ YES
073345 % --V------------ - *SEEKF >< O ? >>>>>>> RWDIS :
073345 % V NO------ - V------
073345 % --V------------ - V NO
073345 % *IS OPERATION* YES                         ----------V-------------- NO
073345   %  * >=4 ?        >>>>>>> DILLC:                *MAR = OLDMAR + OLDWORDC ? >>>>>>> MEMER :
073345 % --V------------ - ----------V--------------
073345 % V NO V YES
073345   %    V                                                ----V--------- YES
073345   %    V                                                * BADTR><0 ? >>>>>>>> DBAD:
073345 % V----V-------- -
073345 % V                                                    V NO
073345   %    V>>>>>>>>>>>>>>>>V<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<<V
073345   %                     V
073345   %                 ----V---- YES
073345   %                 * X=0 ? >>>>>>> DFIN:
073345 % ----V----
073345 % V NO
073345 % V >>>>>>>>>> DSEEK:
073345

#endif
