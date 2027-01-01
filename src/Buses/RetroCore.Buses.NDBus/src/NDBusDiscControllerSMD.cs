//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using RetroCore.Abstractions.Chips;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using static RetroCore.Buses.NDBus.ControllerRegs;

// N-100 SMD
// PCB 3018 - N-100 SMD Control - http://www.sintran.com/hardware/nd-100/nd-322618.html
// PCB 3019 - N-100 SMD Data - http://www.sintran.com/hardware/nd-100/nd-322619.html

// N-100 15MHz SMD
// CONTROL - PCB 3043 - http://www.sintran.com/hardware/nd-100/nd-322673.html
// DATA - PCB 3044 - http://www.sintran.com/hardware/nd-100/nd-322674.html

// Documentation for SMD controller
// http://www.home.neab.net/ND-library/11-Data%20storage%20equipment/ND-11.020.01%2015MHZ%20SMB%20CONTROLLER-Gandalf-OCR.pdf
//
// ECC Controller
// http://www.home.neab.net/ND-library/11-Data%20storage%20equipment/ND-11.013.01A%20Error%20Correction%20Control%20(ECC)%20Disk%20Controller-Sintran-OCR.pdf

namespace RetroCore.Buses.NDBus
{


    // HAWK = 5
    // SMD = 33,66,38,75
    // CMD = 30,60,90
    // SMD = 288
    // RSD = 80
    // WINCHESTER = 45, 74

    public enum ControllerType
    {
        /// <summary>
        /// BIG DISK CONTROLLER (AT THE MOMENT UN-IMPLEMENTED) For 33 and 66 MB disks		
        /// </summary>
        BIG_DISC_CONTR,

        /// <summary>
        /// ECC DISK CONTROLLER (30/60/90. 38,75,288,150 MBYTE DISK DRIVES.) (SIII J Source code page 111 part 1)
        /// The ND558 ECC disk controller can handle from 1 to 4 disk units. The disk units can be NDS74 (288 Mbytes disk unit), NDS72 (75 Mbytes disk unit) or NDS76 (37 Mbytes disk unit).
        /// </summary>
        ECC_DISC_CONTR,

        /// <summary>
        ///  For backwards compability. All 10MHZ controllers should be replaced by 15MHZ for general performance improvements
        /// </summary>
        SMD_10MHZ_CONTR, // 10 MHZ Interface, Extra big disks, with some different behaviour on the IOX READ and WRITE (for setting bigger value)

        /// <summary>
        ///  15MHz SMD Disk Controller (ND632)
        ///  Extra big disks, with some different behaviour on the IOX READ and WRITE (for setting bigger value)
        /// </summary>
        SMD_15MHZ_CONTR
    }

    public enum DiskError
    {
        NO_DISK_ATTACHED,
        ADDRESS_MISMATCH,
        SEEK_ERROR,
        READ_ERROR,
        COMPARER_ERROR,
        DRIVE_NOT_SELECTED,
        ILLEGAL_WHILE_DRIVE_IS_ACTIVE,
        WRITE_PROTECT_ERROR,
        TIMEOUT,
    }
    internal class SMDDisk
    {
        #region Enum DiskTypes
        internal enum DiskType
        {

            // ***************
            // 10MHZ drives
            // See also page 520 in "SINTRAN III J VSX programlistning Vol2-Gandalf-OCR.PDF"
            // ***************

            // Total number of pages  044066 (oct) 18486 (dec) = 38MB (Block size = 2048 Bytes)
            // Total number of pages  110121 (oct) 36945 (dec) = 75MB
            //	max 5 surfaces
            //  max 18 sectors
            //  max 411 cylinders (0-410)
            //  110176 number of sectors
            //  Table Name: DT037
            Disk_38_MB,

            //	max 5 surfaces
            //  max 18 sectors			
            //  max 823 cylinders (0-822)
            //  220526 number of sectors
            //  Table Name: DT075
            Disk_75_MB,

            //	max 10 surfaces
            //  max 18 sectors
            //  max 823 cylinders
            //  441254 number of sectors
            //  Table Name:  DT140 or DT160 ??
            Disk_150_MB,

            //	max 19 surfaces
            //  max 18 sectors	
            //  max 823 cylinders
            //  1045572 number of sectors
            //  Table Name: DT288
            Disk_288_MB,

            // ***************
            // 15 MHZ drives
            // ***************


            // Fujitsu 474Mb M2351A (EAGLE)
            //	max 20 surfaces
            //  max 24 sectors (+1 spare)
            //  max 842 cylinders
            Disk_474_MB,


            //  CDC 515MB FSD
            //	max 24 surfaces
            //  max 26 sectors (+1 spare)
            //  max 711 cylinders
            Disk_515_MB,

            //  CDC 825MB XMD
            //	max 16 surfaces
            //  max 44 sectors (+1 spare
            //  max 1024 cylinders
            Disk_825_MB
        }
        #endregion Enum DiskTypes

        /* Driver info in source code, page 518
		
		WORD O (BSECW) = WORDS/SECTOR 				default 01000 = d512
			 1 (BSECT) = SECTORS/TRACK				default o22 = d18
			 2 (BSECY) = SECTORS/CYLINDER			default o132 = d90  <=18 (sectors pr track) * 5 (heads pr cyilindr)
			 3 (BMXCY) = MAXIMUM VALUE OF CYLINDER	default o1466 = d822
			 4 FIRST CYL OF SPARE TRACK AREA
			 5 FORMAT IN ECC CONTROL WORD
			 6 FIRST CYL OF EXTRA AREA
			 7 POINTER TO RELATED LAYOUT
		*/

        // Default use 38MB disk configuration
        #region Disk size information
        internal int bytesPrSector = 1024; // 1024bytes / 512 Words		 
        internal int headsPrCylinder = 5; // HPC
        internal int sectorsPrTrack = 18; // SPT
        internal int maxCylinders = 411;
        internal int MAX_WORDCOUNT = 4095; // TODO: Find the correct MAX - is it different pr disk or controller?
        #endregion Disk size information


        #region Disk value
        internal bool diskUnitNotReady;

        /// <summary>
        /// The drive's ON CYLINDER signal (status bit 14, ND-11.020.01 sec 2.5). It is the
        /// DRIVE's state: it drops when the heads start to move (Initiate Seek, Return To Zero,
        /// the seek in a transfer) and comes back when they arrive. A drive that has powered up
        /// and loaded its heads sits on cylinder 0, so it starts true (as nd100x disk_smd.h).
        /// </summary>
        internal bool onCylinder = true;
        internal bool diskIsWriteProtected;

        internal int active_sector;
        internal int active_head;
        internal int active_cylinder;

        /// <summary>
        /// The cylinder the arm is over, or is moving to. The seek time follows from the
        /// distance from here (NDBusDiscControllerSMD.SeekTicks). A drive powers up at
        /// cylinder 0. Port of nd100x 145149a (disk_smd.h armCylinder).
        /// </summary>
        internal int armCylinder;

        /// <summary>
        /// The tracks whose address fields, as last written by Write Format (M5), are not the
        /// natural ones. Every sector carries a two-word address field, written from the format
        /// data during M5 and checked on every transfer (ND-11.020.01 sec 3.3.1, phase 2: "During
        /// formatting, the block address is written onto the disk pack. During read or write, the
        /// block address is checked."). Word 0 is the cylinder, word 1 is head &lt;&lt; 8 | sector
        /// (measured by nd100x from DISC-TEMA J02).
        /// <para>The image file holds data fields only, so only tracks formatted differently from
        /// that natural layout are kept, here, in memory: they last until the emulator stops,
        /// while a real pack would keep them (nd100x BUGS.md S4).</para>
        /// </summary>
        internal readonly List<SMDTrackFormat> formattedTracks = new List<SMDTrackFormat>();

        #endregion

        /// <summary>The largest sectors-per-track an address-field table holds (nd100x SMD_MAX_SECTORS_PER_TRACK).</summary>
        internal const int MaxSectorsPerTrack = 64;

        /// <summary>One track whose address fields are not the natural ones (see <see cref="formattedTracks"/>).</summary>
        internal sealed class SMDTrackFormat
        {
            internal int cylinder;
            internal int head;

            /// <summary>Two words per sector: field[2 * s] and field[2 * s + 1].</summary>
            internal readonly ushort[] field = new ushort[2 * MaxSectorsPerTrack];
        }

        /// <summary>The kept address fields of one track, or null when the track has the natural ones.</summary>
        internal SMDTrackFormat FindTrackFormat(int cylinder, int head)
        {
            for (int i = 0; i < formattedTracks.Count; i++)
            {
                SMDTrackFormat t = formattedTracks[i];
                if (t.cylinder == cylinder && t.head == head)
                {
                    return t;
                }
            }
            return null;
        }

        /// <summary>
        /// Write Format of one track: keep its address fields if they are not the natural ones,
        /// forget the track if they are. <paramref name="words"/> holds two words per sector.
        /// </summary>
        internal void StoreTrackFormat(int cylinder, int head, ushort[] words, int sectors)
        {
            bool natural = true;
            for (int s = 0; s < sectors; s++)
            {
                if (words[2 * s] != (ushort)cylinder || words[2 * s + 1] != (ushort)((head << 8) | s))
                {
                    natural = false;
                    break;
                }
            }

            SMDTrackFormat t = FindTrackFormat(cylinder, head);
            if (natural)
            {
                if (t != null)
                {
                    formattedTracks.Remove(t);
                }
                return;
            }

            if (t == null)
            {
                t = new SMDTrackFormat { cylinder = cylinder, head = head };
                formattedTracks.Add(t);
            }
            for (int s = 0; s < sectors && s < MaxSectorsPerTrack; s++)
            {
                t.field[2 * s] = words[2 * s];
                t.field[2 * s + 1] = words[2 * s + 1];
            }
        }

        /// <summary>
        /// Does every sector of a transfer find its address on the track? A transfer runs over
        /// <paramref name="count"/> sectors from cylinder/head/sector, going on to the next head at
        /// the end of a track. On a track with the natural fields every address is there. On a
        /// reformatted one the controller looks for a sector whose field holds the wanted address
        /// and, finding none, the transfer ends with address mismatch (status bit 8). Port of
        /// nd100x 809719d smd_address_fields_found.
        /// </summary>
        internal bool AddressFieldsFound(int cylinder, int head, int sector, int count)
        {
            if (formattedTracks.Count == 0)
            {
                return true;
            }
            for (int n = 0; n < count; n++)
            {
                SMDTrackFormat t = FindTrackFormat(cylinder, head);
                if (t != null)
                {
                    bool found = false;
                    for (int s = 0; s < sectorsPrTrack && s < MaxSectorsPerTrack; s++)
                    {
                        if (t.field[2 * s] == (ushort)cylinder && t.field[2 * s + 1] == (ushort)((head << 8) | sector))
                        {
                            found = true;
                            break;
                        }
                    }
                    if (!found)
                    {
                        return false;
                    }
                }
                if (++sector >= sectorsPrTrack)
                {
                    sector = 0;
                    if (++head >= headsPrCylinder)
                    {
                        head = 0;
                        cylinder++;
                    }
                }
            }
            return true;
        }

        /// <summary>
        /// Function to set disk data based on the selected disk type 
        /// </summary>
        /// <param name="dt"></param>
        public void SetDiskType(DiskType dt)
        {
            switch (dt)
            {
                case DiskType.Disk_38_MB:
                    headsPrCylinder = 5;
                    sectorsPrTrack = 18;
                    maxCylinders = 411;
                    break;
                case DiskType.Disk_75_MB:
                    headsPrCylinder = 5;
                    sectorsPrTrack = 18;
                    maxCylinders = 823;
                    break;

                case DiskType.Disk_150_MB:
                    headsPrCylinder = 10;
                    sectorsPrTrack = 18;
                    maxCylinders = 823;
                    break;
                case DiskType.Disk_288_MB:
                    headsPrCylinder = 19;
                    sectorsPrTrack = 18;
                    maxCylinders = 823;
                    break;

                case DiskType.Disk_474_MB:
                    headsPrCylinder = 20;
                    sectorsPrTrack = 24;
                    maxCylinders = 842;
                    break;
                case DiskType.Disk_515_MB:
                    headsPrCylinder = 24;
                    sectorsPrTrack = 26;
                    maxCylinders = 711;
                    break;
                case DiskType.Disk_825_MB:
                    headsPrCylinder = 16;
                    sectorsPrTrack = 44;
                    maxCylinders = 1024;
                    break;
                default:
                    break;

                    //Log($"DiskType: CHS [{maxCylinders} {headsPrCylinder} {sectorsPrTrack}]");
            }
            //Logger.Dbg($"Setting disk type '{dt}': BytesPrSector={regs.bytesPrSector}, HeadsPrCylinder={regs.headsPrCylinder}, SectorsPrTrack={regs.sectorsPrTrack}, MaxCylinders={regs.maxCylinders}");
            //Logger.Dbg($"=> Image size: {CalculateImageSize()} bytes, Data size: {CalculateImageDataSize()} bytes");
        }

        internal void SetBlockAddress(int blockAddressI, int blockAddressII)
        {
            active_sector = blockAddressI & 0xFF;      // Sector (0 - 17);
            active_head = (blockAddressI >> 8) & 0xFF; // (0 - maxSurfaces);
            active_cylinder = blockAddressII;           // = Cylinder
        }
    }


    internal class ControllerRegs
    {


        /// <summary>
        /// Disk opeation
        /// </summary>
        public enum DeviceOperation
        {
            /// <summary>
            /// M0 - Read Transfer
            /// 
            /// This operation causes the controller to transfer data from the disk to the computer memory.
            /// The number of blocks transfered depends upon the word count as defined by the word count register
            /// </summary>
            ReadTransfer,

            /// <summary>
            /// M1- Write Transfer
            /// 
            /// Data is transferred from the computer memory to the disk.
            /// </summary>
            WriteTransfer,

            /// <summary>
            /// M2 - Read Parity Transfer
            /// 
            /// The controller will check the parity on the address and data of the sector specified.
            /// Data is transferred to the controller and the cyclic check word, for both the address field and the data field of a sector, is compared with the correct check word as generated by the controller.
            /// No data transfer to the computer memory is performed.
            /// </summary>
            ReadParityTransfer,

            /// <summary>
            /// M3 - Compare Transfer
            ///
            /// This function is included to positively check the data written on the disk. During compare transfer, the controller compares the data read from the disk and the data from the computer memory bit by bit.
            /// A mismatch causes compare error to be set.
            /// </summary>
            CompareTransfer,

            /// <summary>
            /// M4 - Initiate Seek
            /// 
            /// This function is included to enable a unit to position the heads prior to a data transfer. The heads will be positioned according to the content of the Block Address Register.
            /// The sector address must be at least two sectors prior to the one to be read or written. As soon as this function is accepted by the disk, the operation will be completed.
            /// </summary>
            InitiateSeek,

            /// <summary>
            /// M5 - Write Format
            ///
            /// This function will cause the controller to write the address field within each sector. (See section 2.8)
            /// </summary>
            WriteFormat,

            /// <summary>
            /// M6 - Seek Complete Search
            ///
            /// This function will enable the controller to go into a waiting state, until any unit has completed a seek.
            /// This function is independent of the unit select code in the control word.
            /// Note that interrupt will be given when the heads of a unit are positioned at the beginning of the specified sector,
            /// and that this should be (at least) two sectors prior to the first of the sectors to be read or written.
            /// </summary>
            SeekCompleteSearch,

            /// <summary>
            /// M7 - Return To Zero Seek
            ///
            /// This will cause the selected disk to perform a seek to cylinder 0, and will also clear the seek error bit in the unit.
            /// </summary>
            ReturnToZeroSeek,

            /// <summary>
            /// M8 - Run ECC operation
            ///
            /// This function will, when a data error has occurred, initiate the hardware operation that determines if the error is correctable or uncorrectable.
            /// If the error is correctable, the error pattern and its displacement within the data field are computed.
            /// </summary>
            RunECCOperation,

            /// <summary>
            /// M9 - Select Release
            ///
            /// This is implemented for dual channel drives only. All normal Load Control Word instructions from one channel will select the specified unit,
            /// until a Release command is issued. Attempts to select a reserved drive will only cause a delay in access time.
            /// A Priority Select command will unconditionally select, and absolutely reserve, the specified unit (interrupts the other channel during a transfer) until a Release command is issued.
            /// Attempting to select a priority selected drive will cause a astatus error(unit not ready)
            /// </summary>
            SelectRelease

        }


        [Flags]
        internal enum StatusBits : ushort
        {
            InterruptEnabled = 1 << 0,
            ErrorInterruptEnabled = 1 << 1,
            Active = 1 << 2,
            ReadyForTransfer = 1 << 3,
            InclusiveOrErrors = 1 << 4,
            IllegalLoad = 1 << 5,
            Timeout = 1 << 6,
            HardwareError = 1 << 7,
            AddressMismatch = 1 << 8,

            /// <summary>
            /// Data error (CRC/ECC error in the data field), ND-11.020.01 sec 2.5 bit 9. Set by
            /// every test-mode transfer (the generator's stream carries no valid check word, sec
            /// 4.4: status 041030) and by a long-mode read (sec 5.4 BIGFUNC item 11). Port of
            /// nd100x 145149a/809719d (crcError).
            /// </summary>
            DataError = 1 << 9,
            ComparerError = 1 << 10,

            /// <summary>
            /// "FIFO over/underrun or ND-100 Bus error" (sec 2.5 bit 11). Only the bus error half
            /// is raised: a Write Format whose DMA read of the format data gets no answer from
            /// memory. Over/underrun cannot happen, the DMA is done in one go at GO (nd100x
            /// BUGS.md S1).
            /// </summary>
            DMAChannelError = 1 << 11,

            /// <summary>
            /// "Abnormal completion" (sec 2.5 bit 12). Sec 3.7.2 "Abnormal End of Operation (SB 12)"
            /// names five causes: loss of ready (b13) during an operation, address mismatch (b8)
            /// when not formatting, fault / ECC parity error / missing read clocks (b7), illegal
            /// load (b5) while busy, and timeout (b6). It is set at each place the controller
            /// raises one of those causes.
            /// </summary>
            AbnormalCompletion = 1 << 12,
            DiskUnitNotReady = 1 << 13,
            OnCylinder = 1 << 14,
            RegisterMultiplex = 1 << 15,

            // Bit 4 is the "inclusive OR of errors (bits 5-13)" (sec 2.5) and "inclusive OR of
            // status bits 5,6,7,8,9,10,11,12, and 13" (sec 3.7.1), so data error, the DMA channel
            // error and abnormal completion are in it. Bit 13 (not ready) is the drive's signal and
            // is not held in this mask; ReadStatusRegister adds it to the OR after it is computed.
            ErrorMask = IllegalLoad | Timeout | HardwareError | AddressMismatch | DataError | ComparerError | DMAChannelError | AbnormalCompletion,
        }

        #region Register bits
        internal StatusBits status;
        internal bool testMode;
        internal bool marginalRecovery;
        internal byte selectedUnit;
        #endregion Register bits

        #region Register values

        /// <summary>
        /// Block Address Register I
        /// Contains
        ///		Bit 0-7  - Sector number, 18 per track (0-17)
        ///		Bit 8-15 - Surface number
        ///					For 38/75 Mbytes disk, 5 maximum (0-4)
        ///					For 288 Mbytes disk, 19 maximum (0-18)
        /// </summary>
        internal int blockAddressI;

        /// <summary>
        /// Block Address Register II
        /// Contains
        ///		Bit 0-15  - Cylinder
        ///					For 38/75 Mbytes disk, 411 maximum
        ///					For 288 Mbytes disk, 823 maximim
        /// </summary>
        internal int blockAddressII;

        internal ushort coreAddress;
        internal ushort coreAddressHiBits;
        internal ushort wordCounter;
        internal ushort wordCounterHI;
        /// <summary>
        /// ECC control register (ND-11.020.01 sec 2.8), bits 0-6, loaded by ONE write. There used
        /// to be an upper half (eccControlHI) loaded first through a flip-flop of its own, so the
        /// single write that DISC-TEMA and SINTRAN make went to the unused upper half and the long
        /// bit was never seen (nd100x 809719d).
        /// </summary>
        internal ushort eccControl;
        internal ushort eccPatternRegister;

        /// <summary>
        /// ECC COUNT REGISTER (ECR)
        /// When a correctable data error has been detected, this register will contain the bit displacement from the beginning of the data field to the last bit in error of the error burst.
        /// </summary>
        internal ushort eccCount;

        #endregion Register values

        #region Error Bits
        internal bool writeProtectError = false; // Declared but not currently used in status register
        internal bool seekError = false; // Used in SeekCondition register, not status register
        #endregion Error Bits

        #region Seek Condition bits
        internal int seekCompleteBits;

        /// <summary>
        /// One bit per unit: an Initiate Seek was given and no transfer has consumed it since.
        /// The seek-complete condition "will only be set if an initiate seek command for that
        /// unit has first been issued" and "will last until a transfer command is given"
        /// (ND-11.020.01 sec 2.3), so a Seek Complete Search looks only at these units.
        /// </summary>
        internal int seekIssuedBits;

        /// <summary>
        /// Clocks spent in the current Seek Complete Search waiting for a unit's pulse; the search
        /// gives up with the controller timeout after <see cref="NDBusDiscControllerSMD.SMD_TIMEOUT_TICKS"/>.
        /// </summary>
        internal int searchTicks;
        #endregion Seek Condition bits

        #region FlipFlops
        // Used by 15MHZ drives to give 2 word address for WordCounter and ECCcontrol
        // Flip-flop controlling write to DEVNO+7 - After a transfer, the upper/lower Word Count control bit (flip—flop) is reset.
        // A Read Status instruction(DEV.NO. + 4) or a Device Clear will also reset this bit.
        // (Not for the ECC control register, see below; and the word count shares its
        // flip-flop with the memory address, see maWcFlipFlop.)

        /// <summary>
        /// The memory address / word count flip-flop of the 10/15 MHz card (the cards with
        /// HAVE_*_FLIPFLOP set). From the 15 MHz card's logic diagram, card 3044 sheet 3, block
        /// "MEMORY ADDRESS &amp; WORD COUNT" (ND-11.020.01, scan page 118), simulated gate by gate in
        /// Logisim in the nd-120 repository (Logisim/ND-BUS-DEVICES/SMD-3044, readme.md there), and
        /// the same rule as nd100x device_smd.h marWcFlipFlop:
        /// <list type="bullet">
        /// <item><description>ONE flip-flop (4E) serves the memory address (+1 write, +0 read with
        /// CWR=0) AND the word count (+7 write with CWR=0, +0 read with CWR=1), writes and reads
        /// alike. It toggles at the end of each of those four accesses. It does NOT toggle on the
        /// control word (+5), the block address (+3) or the ECC control register (+7 with CWR=1,
        /// a different decoder).</description></item>
        /// <item><description>false = the next access is the FIRST of a pair. The first write loads
        /// all 24 bits: bits 16-23 get A bits 0-7 (through the 11B byte swapper) and bits 0-15 get
        /// A. The second write loads bits 0-15 only. So one write of V leaves V &amp; 0377 in bits
        /// 16-23 and V in bits 0-15 - which is why the ND-120 mass storage load's single +7 write
        /// of 002000 gives a word count of 1024.</description></item>
        /// <item><description>The first read gives bits 0-15, the second bits 16-23.</description></item>
        /// <item><description>Reset by device clear, a status read (+4 with CWR=0) and the end of
        /// a transfer (ClearFlipFlops).</description></item>
        /// </list>
        /// It replaces four separate flip-flops (word count write, word count read, memory address
        /// write, memory address read), so an address write followed by a word count write took
        /// the word count write as the first of its own pair. NOT verified: that the 10 MHz card
        /// (3018/3019) has the same block; only the 15 MHz card's drawing was simulated.
        /// </summary>
        internal bool maWcFlipFlop;

        // No flip-flop for the ECC control register: sec 2.8 says only the word count is
        // "loaded by two successive instructions" (see eccControl).

        /// <summary>
        /// Bit 15 of ControlWord (Register Multiplex Bit)
        /// </summary>
        internal bool CWRBit;
        #endregion FlipFlops


        /// <summary>
        /// Clear all error flags
        /// </summary>
        internal void ClearErrors()
        {
            status &= ~StatusBits.ErrorMask;
            writeProtectError = false;
            seekError = false;
        }


        /// <summary>
        /// Clear all flip-flops and we are redy for read/write twice
        /// </summary>
        internal void ClearFlipFlops()
        {
            maWcFlipFlop = false;
        }

        internal void Reset()
        {
            status = 0;
            seekCompleteBits = 0;
            seekIssuedBits = 0;
            searchTicks = 0;

            ClearErrors();
            ClearFlipFlops();

            selectedDisk = null;
        }



        /// <summary>
        /// The status word as the card reads it.
        /// </summary>
        /// <param name="selectedUnitAttached">Whether the selected unit has a pack mounted right now.
        /// A unit with no pack is a powered-off drive: it is NOT READY (b13) and not ON CYLINDER
        /// (b14) whatever its per-disk flags say. DISC-TEMA checks b13 "by the selection of
        /// specified units and by reading from non-specified units" (ND-11.020.01 sec 5 item 14),
        /// and a pack mounted or removed while the machine runs has to show at once, so the caller
        /// asks the storage manager each time rather than caching.</param>
        internal ushort ReadStatusRegister(bool selectedUnitAttached)
        {
            // Start with controller-owned status bits (0-10)
            StatusBits computed = status;

            // Disk unit state (bits 13-14) from selected disk
            if (selectedDisk != null && selectedUnitAttached)
            {
                if (selectedDisk.diskUnitNotReady) computed |= StatusBits.DiskUnitNotReady;
                if (selectedDisk.onCylinder) computed |= StatusBits.OnCylinder;
            }
            else
            {
                computed |= StatusBits.DiskUnitNotReady;
            }

            // Compute InclusiveOrErrors (bit 4) as the OR of bits 5-13 (sec 2.5, sec 3.7.1): the
            // stored error bits 5-12 plus the drive's not-ready (bit 13), so it is done after
            // bit 13 is known. It used to look at bits 5-11 only.
            if ((computed & (StatusBits.ErrorMask | StatusBits.DiskUnitNotReady)) != 0)
                computed |= StatusBits.InclusiveOrErrors;
            else
                computed &= ~StatusBits.InclusiveOrErrors;

            // Register Multiplex bit (bit 15) from CWR bit 15
            if (CWRBit) computed |= StatusBits.RegisterMultiplex;

            return (ushort)computed;
        }

        internal DeviceOperation deviceOperation;
        internal ControllerType controllerType = ControllerType.ECC_DISC_CONTR;
        internal SMDDisk[] disks;
        internal SMDDisk selectedDisk;


        public ControllerRegs(ControllerType type, int maxunits, SMDDisk.DiskType defaultDiskType = SMDDisk.DiskType.Disk_38_MB)
        {
            controllerType = type;

            disks = new SMDDisk[maxunits];
            for (int i = 0; i < maxunits; i++)
            {
                disks[i] = new SMDDisk();
                disks[i].SetDiskType(defaultDiskType);
            }



            UpdateConfigForController();
        }

        public SMDDisk GetDisk(int unit)
        {
            // NB: was `unit > 0`, which wrongly excluded unit 0 (returned null for
            // the first drive). Units are 0..disks.Length-1. This helper is not on
            // the data path (transfers route regs.selectedUnit through
            // ReadBlockFromStorage/WriteBlockToStorage -> StorageManager per
            // (controllerId, unit), which is already multi-disk correct), but fix
            // the latent off-by-one so it can't bite a future caller.
            if ((unit >= 0) && (unit < disks.Length))
            {
                return disks[unit];
            }
            return null;
        }


        internal void SetSelectedUnit(byte unit)
        {
            selectedDisk = null;

            selectedUnit = unit;
            if (selectedUnit < disks.Length)
            {
                selectedDisk = disks[selectedUnit];
            }
        }

        #region Tuning API specifics for the different controllers
        public bool HAVE_COREMEMORY_FLIPFLOP { get; private set; }
        public bool HAVE_WORDCOUNTRER_FLIPFLOP { get; private set; }
        public bool HAVE_MEMORYADDRESS_FLIPFLOP { get; private set; }
        // (No HAVE_ECC_FLIPFLOP: the ECC control register is one write on every card, sec 2.8.)
        void UpdateConfigForController()
        {
            // Set global CONSTANTS specific for this controller type
            switch (controllerType)
            {
                case ControllerType.BIG_DISC_CONTR: // TODO: Identify whats different in the "none ECC controller"
                    HAVE_COREMEMORY_FLIPFLOP = false;
                    HAVE_WORDCOUNTRER_FLIPFLOP = false;
                    HAVE_MEMORYADDRESS_FLIPFLOP = false;
                    break;
                case ControllerType.ECC_DISC_CONTR:
                    HAVE_COREMEMORY_FLIPFLOP = false;
                    HAVE_WORDCOUNTRER_FLIPFLOP = false;
                    HAVE_MEMORYADDRESS_FLIPFLOP = false;
                    break;

                case ControllerType.SMD_10MHZ_CONTR:
                case ControllerType.SMD_15MHZ_CONTR:
                    HAVE_COREMEMORY_FLIPFLOP = true;
                    HAVE_WORDCOUNTRER_FLIPFLOP = true;
                    HAVE_MEMORYADDRESS_FLIPFLOP = true;
                    break;
                default:
                    break;
            }
        }
        #endregion Tuning API specifics for the different controllers

    }
    /// <summary>
    /// Big Disc Controller
    /// 
    /// </summary>
    ///
    /// At the same address, the disk can be one of 4 different devices
    /// 
    /// SMD 10 MHZ DISC CONTR.   1   1540   1547     17    Overlaps with (Cards 3018 and 3019)
    /// SMD 15 MHZ DISC CONTR.   1   1540   1547     17  &lt;== This is the controller it currently identifies as "NEW" (Cards 3043 and 3044)
    /// ECC DISC CONTR, Nord-10  1   1540   1547     17  &lt;== This is the controller it currently identifies as "OLD"
    /// BIG DISC CONTR, Nord-10  1   1540   1547     17  &lt;== 
    ///
    /// SMD, Storage Module Driver, one of the types of disks used by ND computers.
    /// 
    /// ND-Controller Cards
    ///		3018 is a ECC disk controller SMD - https://www.ndwiki.org/wiki/3018
    ///		3019 is ECC disk controller SMD data. - https://www.ndwiki.org/wiki/3019
    /// Test programs are available here: http://www.ndwiki.org/wiki/ND-211067A
    /// 
    [Chip(0,
        Name = "ND-SMD",
        Description = "Storage module disc controller",
        Manufacturer = "Norsk Data",
        PartNumber = "3043, 3044")]
    [ChipRegisterMap(typeof(NDBusSmdRegister), RegisterWidthBytes = 2)]
    public class NDBusDiscControllerSMD : NDBusDeviceBase
    {
        internal enum Register
        {
            /// <summary>
            /// Read Core Address
            /// IOX 1540
            /// </summary>
            ReadMemoryAddress,

            /// <summary>
            /// Load Core Address
            /// IOX 1541
            /// </summary>
            LoadMemoryAddress,

            /// <summary>
            /// Read Seeek Condition (CWRBit = 0)
            /// Read ECCCount (CWRBit = 1)
            /// IOX 1542
            /// </summary>
            ReadSeekCondition,

            /// <summary>
            /// LOAD BLOCK ADDRESS I (CWRBit =0)
            /// LOAD BLOCK ADDRESS II (CWRBit =1)
            /// IOX 1543
            /// </summary>
            LoadBlockAddress,

            /// <summary>
            /// Read Status Register (CWRBit = 0)
            /// Read ECC pattern (CWRBit = 1)
            /// IOX 1544
            /// </summary>
            ReadStatusRegister,

            /// <summary>
            /// Load Control Word
            /// IOX 1545
            /// </summary>
            LoadControlWord,

            /// <summary>
            /// READ BLOCK ADDRESS I (CWRBit =0)
            /// READ BLOCK ADDRESS II (CWRBit =1)
            /// IOX 1546
            /// </summary>
            ReadBlockAddress,
            /// <summary>
            /// LOAD WORD COUNT (CRWBit = 0)
            /// LOAD ECC CONTROL (CWRBit =1)
            /// IOX 1547
            /// </summary>
            LoadWordCounterRegister
        }

        ControllerRegs regs;

        /// <summary>
        /// The drive on <paramref name="unit"/>, or null when the unit is outside the controller's
        /// range. For the unit tests, which read a unit's geometry to find the block the card
        /// addressed; nothing on the data path uses it.
        /// </summary>
        internal SMDDisk GetDiskForTest(int unit) => regs.GetDisk(unit);

        /// <summary>
        /// The ECC control register as last loaded. The card has no read-back for it (sec 2), so
        /// the unit tests look here, as nd100x test_smd_units.c reads data->regs.eccControl.
        /// </summary>
        internal ushort GetEccControlForTest() => regs.eccControl;

        /// <summary>
        /// Register-level trace of this controller, the twin of nd100x's <c>--log=smd:debug</c>:
        /// every IOX read and write, every GO with its unit, address and word count, every
        /// completion and error, one line each. Written only when the environment variable
        /// <c>RETROCORE_SMD_TRACE</c> names a file; the file is appended to and flushed per line,
        /// so a machine that hangs still leaves the last operation on disk. Not a debug build
        /// define: a driver that stalls on a real pack has to be traceable on the build that stalls.
        /// </summary>
        private static readonly System.IO.StreamWriter s_trace = OpenTrace();

        private static System.IO.StreamWriter OpenTrace()
        {
            string path = Environment.GetEnvironmentVariable("RETROCORE_SMD_TRACE");
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }
            try
            {
                var w = new System.IO.StreamWriter(path, true);
                w.AutoFlush = true;
                return w;
            }
            catch (System.IO.IOException)
            {
                return null;
            }
        }

        private void Trace(string line)
        {
            if (s_trace != null)
            {
                s_trace.WriteLine(MemoryName + ": " + line);
            }
        }

        public NDBusDiscControllerSMD(ControllerType type, byte thumbwheel, byte maxunits = 4) : base("SMD Controller", maxunits)
        {

            switch (thumbwheel)
            {
                case 0:
                    //TH1 (J9) = 8
                    base.NDBusAddressBase = Numeric.ParseIntValue("01540"); // 1540-1547 // ECC/SMD #1
                    base.NDBusAddressLength = 8;

                    base.InterruptLevel = 11; // Disk
                    base.IdentCode = (ushort)Numeric.ParseIntValue("017");
                    break;

                case 1:
                    //TH1 (J9) = 9
                    base.NDBusAddressBase = Numeric.ParseIntValue("01550"); // 1550-1557 // / ECC/SMD #2
                    base.NDBusAddressLength = 8;

                    base.InterruptLevel = 11; // Disk
                    base.IdentCode = (ushort)Numeric.ParseIntValue("o20"); ;
                    break;

                // Controllers #3 and #4 at IOX 540 and 550 - where these addresses come from:
                // - 540-547 / 550-557 were the NORD-10 drum addresses ("Drum I", level 11,
                //   idents 2 and 6): ND-06.008.01 NORD-10-S Reference Manual, md lines 3732, 4101.
                // - The ND-100 standard thumbwheel table keeps setting 4 (540, ident 2) and
                //   setting 5 (550, ident 6) as "reserved for drum 1/2": ND-06.015.02 ND-100
                //   Functional Description, md lines 11972-11977.
                // - ND's hardware device table gives 540/550 to SMD controllers 3 and 4, logical
                //   devices 565/566, marked as overlapping the drum: ND-NDSH02-03-EN, md lines
                //   5991-5996. A real disk mirroring listing shows "565 540 DISC-6-70MB-3-F"
                //   (ND-30.070.1 Disk Mirroring Operator Guide, md line 1737).
                // - SINTRAN's BDISTABLE gives BIGD3 = logical device 565, ident 2 and BIGD4 = 566,
                //   ident 6: s3vs-4.symb lines 17227-17233.
                // - The 15 MHz SMD manual's switch table lists only 1540 and 1550 (ND-11.020.01
                //   sec 6.4.1). Whether a real 3043/3044 card can be set to 540/550 is not known.
                case 2:
                    //TH1 (J9) = 4
                    base.NDBusAddressBase = Numeric.ParseIntValue("o540"); // 540-547 // ECC/SMD #3
                    base.NDBusAddressLength = 8;

                    base.InterruptLevel = 11; // Disk
                    base.IdentCode = (ushort)Numeric.ParseIntValue("o2"); // Ident for #3 is "2"
                    break;
                case 3:
                    //TH1 (J9) = 5
                    base.NDBusAddressBase = Numeric.ParseIntValue("o550"); // 550-557 // ECC/SMD #4
                    base.NDBusAddressLength = 8;

                    base.InterruptLevel = 11; // Disk
                    base.IdentCode = (ushort)Numeric.ParseIntValue("o6"); ; // Ident for #4 is "6" (BDISTABLE BIGD4, thumbwheel setting 5)
                    break;


                default:
                    throw new Exception($"Unexpected thumbweel code {thumbwheel} in {MemoryName}");

            }


            SMDDisk.DiskType dt = SMDDisk.DiskType.Disk_75_MB;


            regs = new ControllerRegs(type, maxunits, dt); //TODO: Implement autodetect of disk size, or something connectect to "ATTACH()"

            string baseName = "";
            switch (type)
            {
                case ControllerType.BIG_DISC_CONTR:
                    baseName = "BigDisk";
                    break;
                case ControllerType.ECC_DISC_CONTR:
                    baseName = "ECC";
                    break;
                case ControllerType.SMD_10MHZ_CONTR:
                    baseName = "SMD 10Mhz";
                    break;
                case ControllerType.SMD_15MHZ_CONTR:
                    baseName = "SMD 15Mhz";
                    break;
                default:
                    baseName = "HDD";
                    break;
            }

            base.SetMemoryName($"{baseName} Controller {Numeric.Num2Str(thumbwheel + 1, trim: true)}");

            //Logger.Dbg($"Setting disk type '{dt}': BytesPrSector={regs.bytesPrSector}, HeadsPrCylinder={regs.headsPrCylinder}, SectorsPrTrack={regs.sectorsPrTrack}, MaxCylinders={regs.maxCylinders}");
            //Logger.Dbg($"=> Image size: {CalculateImageSize()} bytes, Data size: {CalculateImageDataSize()} bytes");


        }

        /// <summary>
        /// Reset controller and all disc state info
        /// </summary>
        public override void Reset()
        {
            regs.Reset();
        }



        internal override ushort IDENT(ushort level)
        {
            if (base.InterruptBits.BIT(level))
            {
                regs.status &= ~ControllerRegs.StatusBits.InterruptEnabled;
                return base.IDENT(level);
            }
            return 0;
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


            // NOTE: reads are NOT gated on a selected disk. The status register, ECC
            // pattern, seek condition, memory address and word counter are CONTROLLER
            // registers - they exist whether or not a drive is selected, and only the
            // drive-sourced bits (on-cylinder b14, unit-not-ready b13) depend on one;
            // the status computation already reports not-ready when selectedDisk is
            // null. Returning 0 here made the status register unreadable exactly when
            // a GO on a not-specified unit had just raised hardware-error b7, so the
            // error it raised could never be observed. DISC-TEMA reports that as
            // "Read (from NOT specified unit), Status Bit 7b is 0 !".


            switch (r)
            {
                case Register.ReadMemoryAddress:
                    if (regs.CWRBit)
                    {
                        // The Word counter register is read the same way as the memory address register.
                        // After a transfer, the upper/lower memory address(or word count) control bit(flip—flop) is reset.
                        // A Read Status instruction(DEV.NO. + 4) or a Device Clear will also reset this bit

                        // First read bits 0-15, second read bits 16-23, on the flip-flop the
                        // memory address shares (maWcFlipFlop).
                        if ((!regs.maWcFlipFlop) || (regs.HAVE_WORDCOUNTRER_FLIPFLOP == false)) // Old device didnt have flip-flop and had only one register (LOW 16 bits)
                        {
                            value = regs.wordCounter;
                            if (regs.HAVE_WORDCOUNTRER_FLIPFLOP && !peek)
                                regs.maWcFlipFlop = true;

#if DEBUG_DETAIL_PLUS_DESCRIPTION
							if (!peek) Log($"Reading WordCounter LO= 0x{value:X4}");
#endif

                        }
                        else
                        {
                            value = regs.wordCounterHI;
                            if (!peek) regs.maWcFlipFlop = false;

#if DEBUG_DETAIL_PLUS_DESCRIPTION
							if (!peek) Log($"Reading WordCounter HI= 0x{value:X4}");
#endif
                        }

                    }
                    else
                    {
                        // The Memory Address regster is read by two successive IOX instructions.
                        // The first one gets the lower 16 bits(Address bits 0—15 into the A - reg. 0—15), and the second one gets the upper bits
                        // (Address bits 16 - 23 into A—reg. 0 - 7). When reading the most significant bits, the upper byte of the A—reg. is undefined and has tobe masked.

                        // The same flip-flop as the word count (maWcFlipFlop).
                        if ((!regs.maWcFlipFlop) || (regs.HAVE_COREMEMORY_FLIPFLOP == false)) // Old device didnt have flip-flop and had only one register (LOW 16 bits)
                        {
                            value = regs.coreAddress;
                            if (regs.HAVE_COREMEMORY_FLIPFLOP && !peek)
                                regs.maWcFlipFlop = true;
                        }
                        else
                        {
                            //value = regs.eccControlHI;
                            value = regs.coreAddressHiBits;
                            if (!peek) regs.maWcFlipFlop = false;
                        }
                    }
                    break;
                case Register.ReadSeekCondition:
                    if (regs.CWRBit)
                    {
                        value = (ushort)regs.eccCount;
                        if (!peek) Log($"Reading ECC Count = 0x{value:X4}");
                    }
                    else
                    {
                        /*
						READ SEEK CONDITION

						Bits 0 - 7: Seek Complete
							Seek complete status for units 0-7. True if the unit has moved the heads to the correct cylinder or a seek error has occured and
							the heads are under the sector number prior to the one specified by the block address loaded before the initiate seek commands for that
							unit has first been issued.

							Thus, after an initiate seek command is given, the Seek Comptete bit for that unit will appear once per revolution after the unit is positioned on the
							correct cylinder, or a seek error has occurred. The condition will last until a transfer command is given.

						Bits 8 - 10: Unit Selected
							The unit number is loaded by the last control word.

						Bit 11: Seek Error
							Seek error for the selected unit.This signal indicates that the unit was unable to complete a move within 600 ms,
							or that the heads have moved to a position outside the recording field, or that an address greater than the maximum number of tracks has been selected.

							This signal will only be cleared by performing a Return to Zero command on the unit,

						Bit 12 Not defined.
							In the docs for the 15 MHZ  Controller, it says "Bit 12 = Always 1" (maybe this is to distingiush 10Mhz vs 15 Mhz drives?)

						Bit 13: ECC Correctable
							After the hardware ECC operation M8 has been performed after a data error, this bit signals that the error is correctable and that the ECC Count and
							ECC Pattern Registers contain valid information for correction of the data.The bit is reset by Reset ECC
							(ECC Control register bit 0) or Device Clear.

						Bit 14: ECC Parity Error(STS bit no. 7)
							This bit signals that a hardwere faut condition exists in the ECC polynomials.
							This condition will also set bit 7 of the status word register and hence tigger an error interrupt if this is enabled.
							The error is reset by the Reset ECC signal (ECC Controt register bit 0) or by Device Clear Signal (CWR bit 4).
							The error is forced set when ECC Control Register bit 1 is active (Force Parity Error).

						Bit 15: Address Field
							This bit indicates that the last field read from the disk was the address field within a sector (used for ECC processing after a data check only).
					*/


                        value = (ushort)(regs.seekCompleteBits & 0xF);  // 0-3
                                                                        //4-7 - Not used
                        value |= (ushort)((regs.selectedUnit & 0x07) << 8);  //8-10 (unit selected). NB: parenthesise - C# precedence made `& 0x03 << 8` = `& 0x300`
                                                                             // 10 - Not used
                        if (regs.seekError) value |= (1 << 11);
                        if ((regs.controllerType == ControllerType.SMD_15MHZ_CONTR) || (regs.controllerType == ControllerType.SMD_10MHZ_CONTR))
                        {
                            value |= (1 << 12);  // 12 = Always 1 for 15Mhz SMD. This bit was always 0 on the NORD—10 controller.
                                                 // If this is 1 then SINTRAN M will not r/w/boot from DISC-75-1
                        }
                        //13: ECC Correctable
                        //14: ECC parity Field
                        //15: Address Field
#if DEBUG_DETAIL_PLUS_DESCRIPTION
						if (!peek) Log($"Reading Seek Condition = 0x{value:X4}");
#endif


                    }
                    break;
                case Register.ReadStatusRegister:
                    if (regs.CWRBit)
                    {

                        ushort pattern = 0;

                        /*

						Read ECC Pattern Register:

						+----+----+----+----+----+--------------+
						| 15 | 14 | 13 | 12 | 11 | 1O    -    O |
						+----+----+----+----+----+--------------+
						| 1  | 0  |  1 |  1 | 1  | Error pattern|
						+----+----+----+----+----+--------------+
						Bits
							0 - 10 Error pattern.
							11—13 Always 1.
							14 Always 0.To distinguish from the old HD—100 SMD controller.
							15 Always 1.Read~back of Control Word bit 15.

						*/

                        // Bits 0-10
                        //eccPatternRegister |= eccErrorPattern & 0x3FF; NOT USED.. yet


                        // Bits 11-13, Always one
                        pattern |= (0b111 << 11);

                        // Bits 14 - Always 0 in the new - To distinguish from the old HD-100 SMD controller
                        if (
                            (regs.controllerType == ControllerType.BIG_DISC_CONTR) ||
                            (regs.controllerType == ControllerType.ECC_DISC_CONTR)
                            ) //TODO: VERIFY

                            pattern |= (1 << 14);


                        // Bit 15 - Always 1. Read back of control word bit 15
                        if (regs.CWRBit) pattern |= (1 << 15);

                        if (!peek) regs.eccPatternRegister = pattern;
                        value = pattern;
#if DEBUG_DETAIL_PLUS_DESCRIPTION
						if (!peek) Log($"Reading ECC PatternRegister = 0x{value:X4}");
#endif
                    }
                    else
                    {
                        value = regs.ReadStatusRegister(regs.selectedDisk != null && IsDeviceAttached(regs.selectedUnit));

#if DEBUG_DETAIL_PLUS_DESCRIPTION
						string statusDescription = "";

						if ((value & 1 << 0) != 0) statusDescription += "[Interrupt Enabled] ";
						if ((value & 1 << 1) != 0) statusDescription += "[Error Interrupt Enabled] ";
						if ((value & 1 << 2) != 0) statusDescription += "[Active] ";
						if ((value & 1 << 3) != 0) statusDescription += "[Ready For Transfer] ";
						if ((value & 1 << 4) != 0) statusDescription += "[Hardware Error] ";
						if ((value & 1 << 5) != 0) statusDescription += "[Illegal Load] ";
						if ((value & 1 << 6) != 0) statusDescription += "[Timeout] ";
						if ((value & 1 << 7) != 0) statusDescription += "[Hardware error] ";
						if ((value & 1 << 8) != 0) statusDescription += "[Address Mismatch] ";
						if ((value & 1 << 9) != 0) statusDescription += "[Data Error] ";
						if ((value & 1 << 10) != 0) statusDescription += "[Comparer Error] ";
						if ((value & 1 << 11) != 0) statusDescription += "[DMA Channel error] ";
						if ((value & 1 << 12) != 0) statusDescription += "[Abnormal completions] ";
						if ((value & 1 << 13) != 0) statusDescription += "[Disk unit not ready] ";
						if ((value & 1 << 14) != 0) statusDescription += "[OnCylinder] ";
						if ((value & 1 << 15) != 0) statusDescription += "[Register Multi] ";

						if (!peek) Log($"Reading StatusRegister = {statusDescription}");
#endif

                        if (!peek) regs.ClearFlipFlops(); //Clear flip flop as stated in documentation
                    }


                    break;


                case Register.ReadBlockAddress:
                    if (regs.CWRBit)
                    {
#if DEBUG_DETAIL_PLUS_DESCRIPTION
						if (!peek) Log($"Reading BlockAddress II = {regs.blockAddressII}");
#endif
                        value = (ushort)regs.blockAddressII;
                    }
                    else
                    {
#if DEBUG_DETAIL_PLUS_DESCRIPTION
						if (!peek) Log($"Reading BlockAddress I = {regs.blockAddressI}");
#endif

                        value = (ushort)regs.blockAddressI;
                    }
                    break;
                default:
                    break;
            }

#if DEBUG_DETAIL
			if (!peek) Log($"> Read from {r} value {Numeric.Num2Str(value)}");
#endif
            if (s_trace != null && !peek)
            {
                Trace($"IOX READ  reg={address} ({r}{(regs.CWRBit ? "/CWR15" : "")}) -> {Convert.ToString(value, 8)}");
            }
            return value;
        }


        /// <summary>
        /// IOX Write command
        /// </summary>
        /// <param name="address"></param>
        /// <param name="value"></param>
        override public void Write(int address, ushort value)
        {
            Register r = (Register)address;
            if (s_trace != null)
            {
                Trace($"IOX WRITE reg={address} ({r}{(regs.CWRBit ? "/CWR15" : "")}) value={Convert.ToString(value, 8)}"
                    + (r == Register.LoadControlWord
                        ? $" unit={(value >> 7) & 7} op={(DeviceOperation)((value >> 11) & 0xF)} active={(value >> 2) & 1} inten={value & 1} clear={(value >> 4) & 1} status={Convert.ToString((int)regs.status, 8)}"
                        : ""));
            }
#if DEBUG_DETAIL
			Log($"Write to {r} value {Numeric.Num2Str(value)}");
#endif

            switch (r)
            {
                case Register.LoadMemoryAddress:
                    if (regs.CWRBit) // Count Memory Address & Word Count
                    {
                        // Count Memory Address & Word Count: This instruction is implemented for maintenance purposes only.

                        // By first loading the control word with 102010, a special test mode, each of these instructions will
                        // * increment the memory address by one
                        // * decrement the word count by one. (Refer to section 3.1, the DMA transfer.)
                        if ((regs.testMode) && (regs.marginalRecovery))
                        {
                            regs.coreAddress++;
                            regs.wordCounter--;
#if DEBUG_DETAIL
							Log($"Write  Count Memory Address in TEST MODE");
#endif

                        }

                    }
                    else // Load Memory Address
                    {
                        if ((regs.status & ControllerRegs.StatusBits.Active) != 0)
                        {
                            // DISC-TEMA item 5: illegal load (register write while active) sets
                            // b5 + discards the write, but the controller stays ACTIVE - do NOT
                            // HandleError (that clears active and aborts the in-flight transfer).
                            // b5 is per-operation (cleared at the next GO in ExecuteGO).
                            regs.status |= ControllerRegs.StatusBits.IllegalLoad | ControllerRegs.StatusBits.AbnormalCompletion; // b5 + b12 (sec 3.7.2 cause 4)
                            return;
                        }

                        // Ihe Load Memory Address Register is loaded by two successive instructions. The first loads the 8 upper bits(A-reg. 0 - 7 into Address bits 16 - 23),
                        // and the second one loads the lower 16 bits(A—reg. 0 - 15 into Address bits 0 - 15).
                        // After a transfer, the upper/ lower memory address control bit(flip—flop) is reset.A Read Status instruction(DEV.NO. +4) or a Device Clear will also reset this bit.

                        // On the 10/15 MHz card the FIRST write of a pair loads all 24 bits (bits
                        // 16-23 from A bits 0-7 through the byte swapper, bits 0-15 from A), and the
                        // second loads bits 0-15 only; the pair is counted on the flip-flop the word
                        // count shares (maWcFlipFlop, card 3044 sheet 3). The upper bits used to be
                        // the only thing the first write loaded.
                        if ((regs.maWcFlipFlop) || (regs.HAVE_MEMORYADDRESS_FLIPFLOP == false)) // Old device didnt have flip-flop and had only one register (LOW 16 bits)
                        {
                            regs.coreAddress = value;
                            if (regs.HAVE_MEMORYADDRESS_FLIPFLOP)
                                regs.maWcFlipFlop = false;

#if DEBUG_DETAIL_PLUS_DESCRIPTION
							Log($"Writing CoreAddress = 0x{value:X4}");
#endif
                        }
                        else
                        {
                            // The first loads the upper 8 bits
                            // (and the lower 16 as well, see above)
                            //regs.eccControlHI = (ushort)(value & 0xFF);
                            regs.maWcFlipFlop = true;
                            regs.coreAddressHiBits = (ushort)(value & 0xFF); ;
                            regs.coreAddress = value;

#if DEBUG_DETAIL_PLUS_DESCRIPTION
							Log($"Writing CoreAddressHI = 0x{regs.coreAddressHiBits:X2}");
#endif

                        }

                    }
                    break;
                case Register.LoadBlockAddress:
                    if ((regs.status & ControllerRegs.StatusBits.Active) != 0)
                    {
                        // DISC-TEMA item 5: illegal load keeps the controller ACTIVE - set b5,
                        // discard the write, do NOT HandleError. See LoadMemoryAddress above.
                        regs.status |= ControllerRegs.StatusBits.IllegalLoad | ControllerRegs.StatusBits.AbnormalCompletion; // b5 + b12 (sec 3.7.2 cause 4)
                        return;
                    }

                    if (regs.CWRBit)
                    {
                        regs.blockAddressII = value;
#if DEBUG_DETAIL_PLUS_DESCRIPTION
						Log($"Writing BlockAddress II = 0x{value}");
#endif

                    }
                    else
                    {
                        regs.blockAddressI = value;

#if DEBUG_DETAIL_PLUS_DESCRIPTION
						Log($"Writing BlockAddress I = 0x{value}");
#endif

                    }
                    break;
                case Register.LoadControlWord:
                    /*
					 Bit:
							0		Enable interrupt on device not active
							1		Enable interrupt on errors
							2		Active
										When control word bit 2 is activated, the content of the block address register II (cylinder number) is transfered to the servo system in the selected unit.
										Logic in the unit will calculate the difference between the current cylinder and the new one. The difference and direction will command the servo to seek the new cylinder.
							3		Test mode
							4		Device clear (clear the active flip-flop) and controller error bas,
							5		Address bit 16 - Extension of core address register
							6		Address bit 17 - Extension of core address register

							7-9		Unit select (maximum 4 units)
							10		Marginal recovery cycle
							11-14	Device operation code
							15		Register multiplex bit					 
					*/

                    // The Control Word is a register like any other, so loading it while
                    // status bit 2 is true is an ILLEGAL LOAD and must raise b5 (manual
                    // ND-11.020.01 sec 2.5: "Load of any register while status bit 2 is
                    // true"). This used to return silently, and DISC-TEMA caught it:
                    // "Error after Illegal Load (Control Word), Bit 5b was 0 !".
                    // Device clear (bit 4) is the exception - it is the programmed master
                    // clear (ND-11.013.01A) and must ALWAYS reach the controller, or an
                    // active controller could never be recovered by software.
                    if ((regs.status & ControllerRegs.StatusBits.Active) != 0 &&
                        (value & (1 << 4)) == 0)
                    {
                        regs.status |= ControllerRegs.StatusBits.IllegalLoad | ControllerRegs.StatusBits.AbnormalCompletion; // b5 + b12 (sec 3.7.2 cause 4)
                        return;
                    }


                    regs.status |= ControllerRegs.StatusBits.ReadyForTransfer;

                    if ((value & (1 << 0)) != 0)
                        regs.status |= ControllerRegs.StatusBits.InterruptEnabled;
                    else
                    {
                        regs.status &= ~ControllerRegs.StatusBits.InterruptEnabled;
                        base.SetInterruptBit(false); // clear interrupt bits (if any..)
                    }

                    if ((value & (1 << 1)) != 0)
                        regs.status |= ControllerRegs.StatusBits.ErrorInterruptEnabled;
                    else
                        regs.status &= ~ControllerRegs.StatusBits.ErrorInterruptEnabled;

                    if ((value & (1 << 2)) != 0)
                        regs.status |= ControllerRegs.StatusBits.Active;
                    else
                        regs.status &= ~ControllerRegs.StatusBits.Active;

                    regs.testMode = (value & 1 << 3) != 0;


                    // Old device didnt load the HI bits through writing to the address-register twice, but had a few bits in the ControlWord
                    //if (deviceType == DeviceType.ECC_DISC_CONTR)
                    if (regs.HAVE_MEMORYADDRESS_FLIPFLOP == false)
                    {
                        regs.coreAddressHiBits = ((ushort)((value >> 5) & 0b11));
                    }

                    regs.SetSelectedUnit((byte)((value >> 7) & 0b111));

                    if ((regs.status & ControllerRegs.StatusBits.Active) != 0)
                    {
                        // When control word bit 2 is activated, the content of block address register II
                        // (cylinder number) is transferred to the servo system in the selected unit.
                        // ND-11.013.01   Revision A 2.2.2 page 2.5



                        if (regs.selectedDisk != null)
                        {
                            regs.selectedDisk.SetBlockAddress(regs.blockAddressI, regs.blockAddressII);
                        }
                    }

                    regs.marginalRecovery = (value & 1 << 10) != 0;
                    regs.deviceOperation = (DeviceOperation)((value >> 11) & 0b1111);


                    // DEVICE CLEAR
                    // TODO: Validate that these are the fields to be cleared.
                    if ((value & 1 << 4) != 0)
                    {
                        if (regs.selectedDisk != null)
                        {
                            //regs.selectedDisk.onCylinder = false;
                            regs.selectedDisk.diskUnitNotReady = false;
                        }

                        // Device clear must NOT raise a seek-complete bit: those belong to real
                        // seek completions. DISC-TEMA section 7 reads the seek condition after a
                        // clear "with no previous Initiate-Seek" and requires bits 0-7 zero. It
                        // does forget which units have a seek outstanding.
                        regs.seekIssuedBits = 0;

                        // Clear active flip-flop and error conditions

                        regs.status &= ~ControllerRegs.StatusBits.Active;

                        // clear selected unit
                        //regs.selectedUnit = 0xFF; // to flag it unselected
                        //regs.selectedDisk = null; // clear pointer to disk registers

                        regs.coreAddress = 0;
                        regs.coreAddressHiBits = 0;

                        regs.blockAddressI = 0;
                        regs.blockAddressII = 0;

                        regs.wordCounter = 0;
                        regs.wordCounterHI = 0;


                        // Clear "ControllerFinishedWithDeviceOperation"
                        regs.status &= ~ControllerRegs.StatusBits.ReadyForTransfer;

                        // Clear flip-flops
                        regs.ClearFlipFlops();

                        // Clear errors
                        regs.ClearErrors();


                    }

                    regs.CWRBit = (value & (1 << 15)) != 0; // Some registers switch depending on this bit					


#if DEBUG_DETAIL_PLUS_DESCRIPTION
					string controlDescription = "";

					if ((value & 1 << 0) != 0) controlDescription += "[Enabled Interrupt] ";
					if ((value & 1 << 1) != 0) controlDescription += "[Enable Error Interrupt] ";
					if ((value & 1 << 2) != 0) controlDescription += "[Active] ";
					if ((value & 1 << 3) != 0) controlDescription += "[Test mode] ";

					if ((value & 1 << 4) != 0) controlDescription += "[Device clear ";

					int hibits = ((value >> 5) & 0b11);
					if (hibits > 0) if ((value & 1 << 5) != 0) controlDescription += $"[HiBits 0x{hibits:X2}] ";


					if (regs.HAVE_MEMORYADDRESS_FLIPFLOP == false)
					{
						controlDescription += "[LOADING HIBITS!]";
						regs.coreAddressHiBits = (ushort)hibits;
					}


					int selUnit = (value >> 7) & 0b111;
					controlDescription += $"[Unit Select {selUnit}] ";

					if ((regs.status & ControllerRegs.StatusBits.Active) != 0) controlDescription += $"[DeviceOperation {regs.deviceOperation}] ";
					if ((value & 1 << 15) != 0) controlDescription += "[Register Multi] ";

					Log($"Writing ControlWord 0x{value:X4}=> {controlDescription}");

#endif
                    // ECC Controller sets OnCylinder
                    //if (
                    //	(regs.controllerType == ControllerType.BIG_DISC_CONTR) ||
                    //	(regs.controllerType == ControllerType.ECC_DISC_CONTR)
                    //	) //TODO: VERIFY
                    //
                    // Not any more: on cylinder (status b14) is the DRIVE's signal, and only the
                    // heads arriving may set it (SeekEnd, RtzEnd). Forcing it to 1 on every
                    // control word write made b14 come back the moment the driver loaded the next
                    // control word after an Initiate Seek, while the heads were still moving.
                    // DISC-TEMA catches that twice: "Bit 16b (on cylinder) remained 1" after RTZ
                    // and "became 1 immediately" after M4 (nd100x device_smd.c, same change).

                    if ((regs.status & ControllerRegs.StatusBits.Active) != 0)
                    {
                        // We cant execute commands if the drive is not selected
                        if (regs.selectedDisk == null)
                        {
                            regs.status |= ControllerRegs.StatusBits.HardwareError | ControllerRegs.StatusBits.AbnormalCompletion; // set bit 7 (+ b12, sec 3.7.2 cause 3)
                            HandleError(DiskError.DRIVE_NOT_SELECTED);
                            return;
                        }

                        // We are "always" on-cylinder ? :)
                        // No: the drive is on cylinder when its heads are there (see above); a GO
                        // does not move them by itself. Only "not ready" is cleared here.
                        regs.selectedDisk.diskUnitNotReady = false;

                        // Status bit 3 is "controller finished with a device operation"
                        // (ND-11.020.01 sec 2.5): it drops at GO and comes back when the
                        // operation ends. SINTRAN's WSEEK (IP-P2-DISK-START.NPL) polls it
                        // after Initiate Seek before giving the Seek Complete Search.
                        regs.status &= ~ControllerRegs.StatusBits.ReadyForTransfer;

                        ExecuteGO();
                    }
                    else
                    {
                        //if (generateInterrupt)
                        //	GenerateInterrupt();

                        bool ie = (regs.status & ControllerRegs.StatusBits.InterruptEnabled) != 0;
                        if (regs.testMode)
                            SetInterruptBit(ie);
                        else
                            SetInterruptBit(ie && (regs.status & ControllerRegs.StatusBits.ReadyForTransfer) != 0);
                    }

                    break;
                case Register.LoadWordCounterRegister:
                    // Illegal load (b5): the word counter is a register too. This check
                    // was missing entirely - DISC-TEMA caught it as "Error after Illegal
                    // Load (Word Count), Bit 5b was 0 !". Set b5, discard the write, and
                    // leave the controller ACTIVE (see LoadMemoryAddress above).
                    if ((regs.status & ControllerRegs.StatusBits.Active) != 0)
                    {
                        regs.status |= ControllerRegs.StatusBits.IllegalLoad | ControllerRegs.StatusBits.AbnormalCompletion; // b5 + b12 (sec 3.7.2 cause 4)
                        return;
                    }

                    if (regs.CWRBit)
                    {
                        // Load ECC Control

                        /*
						ECC CONTROL

						Bit 0: Reset ECC
							This bit wil cause the ECC polynomisis to reset to the zero initial state. Ths function is only used when a dats error has occurred,
							otherwise the polynomials automatically go to the zero state upon completion of a Read or Write. Device Cleer function will also reset ECC.

						Bit 1: TST — Force Parity Error
							Used for maintenance purposes only, This bit will force ECC parity error to be set.

						Bit 2: Long
							Used for maintenance purposes only. When 8 sector is read or writwen, the date field of the sector is extended by 64 bits (
							the length of the ECC appendage plus “end of record” byte). The date and the extra bits sre read into of written from the memory of the CPU.
							This function i¢ used to diagnose the operation of the ECC circuits and can be used with the following Device Operations: MO, M1, M2 and M3.
							Thas bit is “echoed” in ECR bit 14.

						// NEW BITS FOR 15MHZ SMD DISK CONTROLLERS

						Bit 3: Format A
						Bit 4: Format B
						Bit 5: Format C
						Bit 6: Format D

						*/



                        // ONE write loads the whole register (bits 0-6, ND-11.020.01 sec 2.8). Only
                        // the word count is "loaded by two successive instructions", and the card's
                        // flip-flop does not toggle on the ECC control register. This used to take
                        // a flip-flop of its own on the 10/15 MHz cards, so the first write - the
                        // only one DISC-TEMA and SINTRAN make - went to an unused upper half and
                        // the long bit was never seen (nd100x 809719d).
                        {

                            regs.eccControl = value;

                            // Bit 0 - Reset ECC
                            if ((regs.eccControl & 1 << 0) != 0) regs.eccCount = 0;


                            // Bit 1 - Force Parity Error
                            if ((regs.eccControl & 1 << 1) != 0)
                            {
                                // Used for maintenance purposes only. (FILE-SYS-INV uses it!!)
                                // This bit will force ECC parity error to be set.

                                // TODO: WHat does this mean in practice - what now ?
                                // ECC parity error is also an abnormal end cause (b12, sec 3.7.2 cause 3).
                                regs.status |= ControllerRegs.StatusBits.HardwareError | ControllerRegs.StatusBits.AbnormalCompletion; // Set Bit 7 for the Status Register => Disk fault, missing read clocks, missing servoclocks, ECC parity error.
                            }

                            // Bit 2 - Long
                            if ((regs.eccControl & 1 << 2) != 0)
                            {
                                // Used for maintenance purposes only.

                                // When a sector is read or written, the data field of the sector is extended by 64 bits (The length of the ECC pattern plus “End of Record" byte).
                                // The data and the extra bits are read into or written from the memory of the CPU. This function is used to diagnose the
                                // operation of the ECC circuits, and can be used with the following Device operations: M0, M1, M2, M3. This bit is "echoed" in ECR bit 14.

                                // Done in the transfer, not here: StreamWord (516 words per sector)
                                // and status b9 at the end of a long read (ExecuteGO).

                            }

                            // Bit 3-5 - Format A-D. Used when formatting the drive.

#if DEBUG_DETAIL_PLUS_DESCRIPTION
							Log($"Writing ECC Control = 0x{value}");
#endif

                        }
                    }
                    else
                    {

                        // Load Word Count

                        // Load Word Counter; The Word Count register is increased from 16 to 24 bits, and is loaded by two successive instructions.
                        // The first loads the 8 upper bits(A—reg. 0 -? into Word Count bits 16—32), and the second one loads the lower 16 bits(A - reg. 0—15 into Word Count bits 0—15).

                        // After a transfer, the upper/lower Word Count control bit (flip—flop) is reset.A Read Status instruction(DEV.NO. +4) or a Device Clear will also reset this bit.
                        // The controller is able to transfer a whole cylinder, or up to 16M words(24 bits), with a hardware increment of the head and sector addresses.

                        // For the 75 Mb disk, the maximum word count is 132000(45k); starting with the head and cylinder address equal to 0.
                        // The Word Count is set to an integer multiple of the number of words in a sector when device operation is M0—M3.

                        // Same as the memory address, on the same flip-flop (maWcFlipFlop): the
                        // first write loads all 24 bits, the second bits 0-15. The mass storage
                        // load microcode's single +7 write of 002000 therefore leaves 00 002000,
                        // 1024 words. An address write just before makes this write the SECOND of
                        // the pair.
                        if ((regs.maWcFlipFlop) || (regs.HAVE_WORDCOUNTRER_FLIPFLOP == false)) // Old device didnt have flip-flop and had only one register (LOW 16 bits)
                        {
                            regs.wordCounter = value;
                            if (regs.HAVE_WORDCOUNTRER_FLIPFLOP)
                                regs.maWcFlipFlop = false;

#if DEBUG_DETAIL_PLUS_DESCRIPTION
							Log($"Writing WordCounter = 0x{value:X4}");
#endif
                        }
                        else
                        {
                            regs.wordCounterHI = (ushort)(value & 0xFF);
                            regs.wordCounter = value;
                            regs.maWcFlipFlop = true;

#if DEBUG_DETAIL_PLUS_DESCRIPTION
							Log($"Writing WordCounterHI = 0x{value:X2}");
#endif

                        }
                    }

                    break;
            }

        }

        /// <summary>
        /// Map CHS tupple to LBA (Logical Block Address)
        /// </summary>
        /// <param name="cylinder"></param>
        /// <param name="head"></param>
        /// <param name="sector"></param>
        /// <returns></returns>
        /// https://en.m.wikipedia.org/wiki/Cylinder-head-sector
        /// https://en.m.wikipedia.org/wiki/Logical_block_addressing
        long ConvertCHStoLBA(int cylinder, int head, int sector)
        {
            if (regs.selectedDisk is null) return -1;

            // LBA = (C × HPC + H) × SPT + (S − 1)

            if ((cylinder == 0) && (head == 0) && (sector == 0)) return 0; // invalid, but used by SeekToZero

            return (cylinder * regs.selectedDisk.headsPrCylinder + head) * regs.selectedDisk.sectorsPrTrack + (sector); // was (sector-1), but for this BigDisk driver sector 0 is the start sector (not 1)
        }

        private void ExecuteGO()
        {
            int data;

            if (regs.selectedDisk is null) return;

            // DISC-TEMA item 5: illegal-load (b5) is per-operation - clear it at the start
            // of each GO so a prior operation's illegal load does not contaminate this one.
            regs.status &= ~ControllerRegs.StatusBits.IllegalLoad;

            if (!IsDeviceAttached(regs.selectedUnit))
            {
                // A GO against a unit with no pack is the "read from a NOT specified unit" case
                // (DISC-TEMA item 9): hardware error b7 plus not-ready b13, and the operation
                // still terminates (HandleError drops Active). Same as nd100x device_smd.c.
                // Abnormal completion (b12): loss of ready / fault from the selected unit during
                // an operation (sec 3.7.2 causes 1 and 3).
                regs.status |= ControllerRegs.StatusBits.HardwareError | ControllerRegs.StatusBits.AbnormalCompletion;
                HandleError(DiskError.NO_DISK_ATTACHED);
                return;
            }

            // Read out information from disk - is it write protected ?
            regs.selectedDisk.diskIsWriteProtected = IsDeviceReadOnly(regs.selectedUnit);

            int sector = regs.selectedDisk.active_sector;
            int head = regs.selectedDisk.active_head;
            int cylinder = regs.selectedDisk.active_cylinder;

            long lba = ConvertCHStoLBA(cylinder, head, sector);

            long position = lba * regs.selectedDisk.bytesPrSector;

            // Only a transfer (M0-M3) consumes the unit's seek-complete condition: "the condition
            // will last until a transfer command is given" (ND-11.020.01 sec 2.3). Clearing it on
            // every GO, as this used to, made a Seek Complete Search on a unit whose seek had
            // already completed wipe the very bit it was about to search for.
            if (regs.deviceOperation <= DeviceOperation.CompareTransfer)
            {
                regs.seekCompleteBits &= ~(1 << regs.selectedUnit);
                regs.seekIssuedBits &= ~(1 << regs.selectedUnit);
            }

            // Check for addressmismatch
            long maxPosition = ConvertCHStoLBA(regs.selectedDisk.maxCylinders, regs.selectedDisk.headsPrCylinder, regs.selectedDisk.sectorsPrTrack) * regs.selectedDisk.bytesPrSector;
            // Each CHS component is range-checked on its own. The old test compared the HEAD
            // against maxCylinders (a typo) and never looked at the cylinder, so a head past the
            // last one but below the cylinder count read some other block without a word of
            // complaint (caught by NDBusDiscControllerSMDMultiUnitTests; nd100x had the same).
            if (((position > maxPosition) || (cylinder >= regs.selectedDisk.maxCylinders) || (head >= regs.selectedDisk.headsPrCylinder) || (sector >= regs.selectedDisk.sectorsPrTrack)) && (!regs.testMode))
            {
#if DEBUG_DETAIL_PLUS_DESCRIPTION
				Log($"Error: Address mismatch");
#endif
                regs.status |= ControllerRegs.StatusBits.AddressMismatch;
                // Address mismatch is an abnormal end (b12) only "when not formatting" (sec 3.7.2
                // cause 2).
                if (regs.deviceOperation != DeviceOperation.WriteFormat)
                    regs.status |= ControllerRegs.StatusBits.AbnormalCompletion;
                // DISC-TEMA item 6: an illegal (out-of-range) block address is also a
                // seek-error condition (seek-condition b11); cleared only by M7 RTZ.
                regs.seekError = true;
                HandleError(DiskError.ADDRESS_MISMATCH);
                return;
            }

#if DEBUG_HIGH_LEVEL
			string tstTxt = "";
			if (regs.testMode)
				tstTxt = "[TESTMODE]";

			Log($"{tstTxt}[CoreAddress {Numeric.Num2Str(regs.coreAddress | regs.coreAddressHiBits << 16)}] {regs.deviceOperation} on drive {regs.selectedUnit}. WC {regs.wordCounter} CHS [ {cylinder} {head} {sector}] => LBA [{lba}] => Position {position} ");
#endif

            uint wordCounter = (uint)(regs.wordCounterHI << 16 | regs.wordCounter);
            uint coreAddress = (uint)(regs.coreAddressHiBits << 16 | regs.coreAddress);

            // DIAGNOSTIC RING: every transfer this controller performs, with the operation, unit,
            // byte position on the pack and the core address it moves to/from. Added while
            // chasing whether SINTRAN's ND-500 swap-file I/O (LSWPAGE) actually reaches the disk:
            // the pack is mounted from an in-memory copy, so diffing the image FILE can never
            // answer that - the transfer has to be observed as it happens.
            // KEEP THE MOST RECENT, not the first. A plain "stop logging at the cap" ring filled
            // up during SINTRAN's boot and could NEVER contain the ND-500 swap transfer, which
            // happens thousands of transfers later - so an empty result would have looked like
            // "the swap I/O never happened" when it only meant "the log ended long before it".
            RecordTransfer(position,
                $"{regs.deviceOperation} unit={regs.selectedUnit} pos={position} "
                + $"words={wordCounter} core=0x{coreAddress:X6}");
            if (s_trace != null)
            {
                Trace($"GO op={regs.deviceOperation} unit={regs.selectedUnit} C/H/S={cylinder}/{head}/{sector} LBA={lba} WC={wordCounter} core={Convert.ToString(coreAddress, 8)}");
            }

            SMDDisk disk = regs.selectedDisk;
            bool isTransfer = regs.deviceOperation <= DeviceOperation.CompareTransfer;

            // How long the operation keeps the controller active. Taken now: the loops below count
            // wordCounter down to zero. Only a transfer (M0-M3) outside test mode moves the arm
            // here (the implied seek); the seek operations move it themselves, and test mode does
            // not use the drive at all (nd100x 145149a).
            int transferTicks = (isTransfer && !regs.testMode)
                ? TransferTicks(disk, cylinder, sector, wordCounter)
                : IODELAY_HDD_SMD;

            // Every transfer checks the address field of each sector it touches (ND-11.020.01 sec
            // 3.3.1 phase 2). DISC-TEMA FUNCTION test 5 formats a track with its sectors numbered
            // 040-061 and requires the read of sector 0 to end in "Status Bit 10b (address
            // mismatch)" (10b octal = bit 8). The controller searches the track for the field, so
            // the operation ends after the transfer's time, not at once (nd100x 809719d).
            if (isTransfer && !regs.testMode &&
                !disk.AddressFieldsFound(cylinder, head, sector, (int)((wordCounter + 511u) / 512u)))
            {
                Log($"DISK ERROR {DiskError.ADDRESS_MISMATCH} (no sector with that address field)");
                if (s_trace != null)
                {
                    Trace($"ERROR {DiskError.ADDRESS_MISMATCH} C/H/S={cylinder}/{head}/{sector}: no sector with that address field");
                }
                // Only transfers (M0-M3) get here, never a format, so this is an abnormal end
                // (b12, sec 3.7.2 cause 2).
                regs.status |= ControllerRegs.StatusBits.AddressMismatch | ControllerRegs.StatusBits.AbnormalCompletion;
                EndAfter(transferTicks, ErrorEnd, regs.selectedUnit, InterruptLevel);
                return;
            }

            // LONG MODE (ECC control bit 2, sec 2.8), for M0-M3 only and not in test mode: a
            // sector is 512 data words plus 4 more in memory (see LongExtraWords).
            bool longMode = (regs.eccControl & (1 << 2)) != 0 && isTransfer && !regs.testMode;
            int sectorBytes = disk.bytesPrSector;
            uint dataWords = (uint)(sectorBytes / 2);
            uint wordsPerSector = longMode ? dataWords + LongExtraWords : dataWords;

            // Whole sectors: a word count that is not a whole number of sectors still reads (or
            // writes) the last sector it starts. It was the word count times two bytes, so a long
            // read of 516 words read one sector and four words of the next (nd100x 809719d).
            uint sectors = (wordCounter + wordsPerSector - 1u) / wordsPerSector;

            // The Word Count is set to an integer multiple of the number of words in a sector when device operation is M0—M3.
            switch (regs.deviceOperation)
            {
                case DeviceOperation.ReadTransfer:
                {
                    if (regs.testMode)
                    {
                        // TEST MODE (control word bit 3, sec 4.4): the data comes from the card's
                        // own generator, not the disk (see TestPatternWord).
                        for (uint i = 0; wordCounter > 0; i++)
                        {
                            // No memory at the address: the word is lost and status bit 11
                            // tells ("FIFO over/underrun or ND-100 Bus error", ND-11.020.01
                            // sec 2.5). Bit 11 is not among the abnormal ends of sec 3.7.2, so
                            // the transfer runs on.
                            if (!TryDMAWrite(coreAddress, TestPatternWord(i)))
                            {
                                regs.status |= ControllerRegs.StatusBits.DMAChannelError;
                            }
                            coreAddress = IncrementCoreAddress();
                            wordCounter = DecrementWordCounter();
                        }
                        regs.status |= ControllerRegs.StatusBits.DataError;
                        EndAfter(transferTicks, ReadEnd, regs.selectedUnit, InterruptLevel);
                        break;
                    }

                    // Single block read instead of N individual StreamReadWord calls
                    int byteCount = (int)(sectors * (uint)sectorBytes);
                    byte[] block = ReadBlockFromStorage(regs.selectedUnit, position, byteCount);
                    if (block == null)
                    {
                        // No data off the disk means no read clocks: "missing read clocks" is status
                        // b7 (ND-11.020.01 sec 2.5) and ends the operation abnormally, b12 (sec
                        // 3.7.2 cause 3).
                        regs.status |= ControllerRegs.StatusBits.HardwareError | ControllerRegs.StatusBits.AbnormalCompletion;
                        HandleError(DiskError.READ_ERROR);
                        return;
                    }

                    uint at = 0;
                    while (wordCounter > 0)
                    {
                        ushort word = StreamWord(block, at++, longMode, dataWords);
                        // No memory at the address: the word is lost, status bit 11 (sec 2.5),
                        // and the transfer runs on (see the test mode above).
                        if (!TryDMAWrite(coreAddress, word))
                        {
                            regs.status |= ControllerRegs.StatusBits.DMAChannelError;
                        }
                        coreAddress = IncrementCoreAddress();
                        wordCounter = DecrementWordCounter();
                    }
                    ReturnBlockBuffer(block);

                    // A long read ends with data error, status b9: ND-11.020.01 sec 5.4 (BIGFUNC)
                    // item 11, "Status bit 9 is checked by reading with word count 1004B and bit 2
                    // in ECC control loaded (long bit)". The extra 64 bits are read as part of the
                    // data field, so the field no longer divides by the polynomial.
                    if (longMode)
                    {
                        regs.status |= ControllerRegs.StatusBits.DataError;
                    }
                    EndAfter(transferTicks, ReadEnd, regs.selectedUnit, InterruptLevel);
                    break;
                }
                case DeviceOperation.WriteTransfer:
                {
                    if (regs.selectedDisk.diskIsWriteProtected)
                    {
                        Log($"Disk is WRITE PROTECTED");
                        // The operation was activated, so it must still END (not active, b3,
                        // the not-active interrupt); a bare return left the controller active
                        // forever and the driver waiting.
                        regs.selectedDisk.diskUnitNotReady = true;
                        HandleError(DiskError.WRITE_PROTECT_ERROR);
                        return;
                    }

                    // Gather all words from memory into a block, then single block write.
                    // Zeroed (a new array is): sec 2.8 says the word count is a whole number of
                    // sectors for M0-M3, so a shorter count is outside the manual; what the drive
                    // writes after the last word is not described and zero is used (nd100x
                    // BUGS.md S5, not checked against a real controller).
                    int byteCount = (int)(sectors * (uint)sectorBytes);
                    byte[] block = new byte[byteCount];
                    uint at = 0;
                    while (wordCounter > 0)
                    {
                        data = DMAReadOrFail(coreAddress);
                        if (data < 0)
                        {
                            // Memory did not answer: "ND-100 Bus error", status bit 11 (sec
                            // 2.5). There is no word to write, so the operation ends here and
                            // nothing of this transfer goes to the disk. That it ends, with
                            // abnormal completion, is as nd100x does it: the manual names the
                            // bit and not what the card does next.
                            regs.status |= ControllerRegs.StatusBits.DMAChannelError | ControllerRegs.StatusBits.AbnormalCompletion;
                            HandleError(DiskError.READ_ERROR);
                            return;
                        }
                        uint index = at++;
                        bool dataWord = true;
                        if (longMode)
                        {
                            // In long mode the 4 words after each 512 are the ECC and end of
                            // record the program supplies; the image file has nowhere to keep
                            // them (nd100x BUGS.md S3), so only the data is written.
                            uint offset = index % wordsPerSector;
                            dataWord = offset < dataWords;
                            index = (index / wordsPerSector) * dataWords + offset;
                        }
                        if (dataWord)
                        {
                            block[2 * index] = (byte)((data >> 8) & 0xFF);     // big-endian high byte
                            block[2 * index + 1] = (byte)(data & 0xFF);         // big-endian low byte
                        }
                        coreAddress = IncrementCoreAddress();
                        wordCounter = DecrementWordCounter();
                    }

                    if (!WriteBlockToStorage(regs.selectedUnit, position, block, byteCount))
                    {
#if DEBUG_DETAIL_PLUS_DESCRIPTION
						Log($"Error: Comparer Error");
#endif
                        regs.status |= ControllerRegs.StatusBits.ComparerError;
                        HandleError(DiskError.COMPARER_ERROR);
                        return;
                    }
                    EndAfter(transferTicks, ReadEnd, regs.selectedUnit, InterruptLevel);
                    break;
                }
                case DeviceOperation.ReadParityTransfer:
                {
                    // Read parity: read from disk but don't DMA to memory (just advance counters)
                    int byteCount = (int)(sectors * (uint)sectorBytes);
                    byte[] block = ReadBlockFromStorage(regs.selectedUnit, position, byteCount);
                    if (block == null)
                    {
                        // Missing read clocks: b7 and b12, as in the read transfer above.
                        regs.status |= ControllerRegs.StatusBits.HardwareError | ControllerRegs.StatusBits.AbnormalCompletion;
                        HandleError(DiskError.READ_ERROR);
                        return;
                    }

                    while (wordCounter > 0)
                    {
                        coreAddress = IncrementCoreAddress();
                        wordCounter = DecrementWordCounter();
                    }
                    ReturnBlockBuffer(block);

                    // A long read ends with data error, status b9 (sec 5.4 item 11, as M0).
                    if (longMode)
                    {
                        regs.status |= ControllerRegs.StatusBits.DataError;
                    }
                    EndAfter(transferTicks, ReadEnd, regs.selectedUnit, InterruptLevel);
                    break;
                }
                case DeviceOperation.CompareTransfer:
                {
                    if (regs.testMode)
                    {
                        // Compare in test mode (control word 014014, sec 4.4): memory is checked
                        // against the same generator stream a test-mode read delivers, "and the
                        // result in the status register should also be the same" - data error b9.
                        for (uint i = 0; wordCounter > 0; i++)
                        {
                            int memWord = DMAReadOrFail(coreAddress);
                            if (memWord < 0 || (ushort)memWord != TestPatternWord(i))
                            {
                                if (memWord < 0)
                                {
                                    // Memory did not answer: also "ND-100 Bus error", bit 11.
                                    regs.status |= ControllerRegs.StatusBits.DMAChannelError;
                                }
                                regs.status |= ControllerRegs.StatusBits.ComparerError | ControllerRegs.StatusBits.DataError;
                                HandleError(DiskError.COMPARER_ERROR);
                                return;
                            }
                            coreAddress = IncrementCoreAddress();
                            wordCounter = DecrementWordCounter();
                        }
                        regs.status |= ControllerRegs.StatusBits.DataError;
                        EndAfter(transferTicks, ReadEnd, regs.selectedUnit, InterruptLevel);
                        break;
                    }

                    // Block read from disk, compare each word with DMA read from memory
                    int byteCount = (int)(sectors * (uint)sectorBytes);
                    byte[] block = ReadBlockFromStorage(regs.selectedUnit, position, byteCount);
                    if (block == null)
                    {
                        // Missing read clocks: b7 and b12, as in the read transfer above.
                        regs.status |= ControllerRegs.StatusBits.HardwareError | ControllerRegs.StatusBits.AbnormalCompletion;
                        HandleError(DiskError.READ_ERROR);
                        return;
                    }

                    uint at = 0;
                    while (wordCounter > 0)
                    {
                        ushort diskWord = StreamWord(block, at++, longMode, dataWords);
                        int compareData = DMAReadOrFail(coreAddress);

                        if (diskWord != compareData)
                        {
                            ReturnBlockBuffer(block);
                            if (compareData < 0)
                            {
                                // Memory did not answer: also "ND-100 Bus error", bit 11 (sec 2.5).
                                regs.status |= ControllerRegs.StatusBits.DMAChannelError;
                            }
                            // "A mismatch causes compare error to be set" (M3). HandleError does
                            // not set it, and this path used to end without it.
                            regs.status |= ControllerRegs.StatusBits.ComparerError;
                            HandleError(DiskError.COMPARER_ERROR);
                            return;
                        }

                        coreAddress = IncrementCoreAddress();
                        wordCounter = DecrementWordCounter();
                    }
                    ReturnBlockBuffer(block);

                    // A long read ends with data error, status b9 (sec 5.4 item 11, as M0).
                    if (longMode)
                    {
                        regs.status |= ControllerRegs.StatusBits.DataError;
                    }
                    EndAfter(transferTicks, ReadEnd, regs.selectedUnit, InterruptLevel);
                    break;
                }
                // SEEK TIMING (M4/M6/M7): the drive takes its real time, see the "Drive timing"
                // region. What DISC-TEMA checks is the on-cylinder (b14) STATE: b14 must be 0
                // while the heads move and 1 when they are there ("b14 remained 1" / "became 1
                // immediately"). On cylinder drops at M4/M7 and only SeekEnd/RtzEnd set it again.
                case DeviceOperation.InitiateSeek:
                    // Two things happen here, on two timescales:
                    //  - the CONTROLLER is finished with M4 as soon as the drive accepted the
                    //    cylinder: ND-11.020.01 on M4, "as soon as this function is accepted by
                    //    the disk, the operation will be completed". So the operation ends NOW
                    //    (not active, b3 set, the not-active interrupt if enabled);
                    //  - the DRIVE moves its heads on its own ("on cylinder is deactivated upon
                    //    an initiate seek command", sec 2.5 notes) and raises the unit's
                    //    seek-complete pulse later (SeekEnd), which a Seek Complete Search
                    //    (M6) waits for.
                    regs.seekError = false;
                    regs.selectedDisk.onCylinder = false;
                    regs.seekIssuedBits |= 1 << regs.selectedUnit;
                    {
                        // The pulse comes after the drive's seek time. NOT verified: what the
                        // drive does for a seek to the cylinder it is already on; it is given the
                        // old IODELAY_HDD_SMD so on cylinder still drops and the pulse still comes
                        // (EndAfter never waits less than that).
                        int seek = SeekTicks(disk, disk.armCylinder, cylinder);
                        disk.armCylinder = cylinder;
                        EndAfter(seek, SeekEnd, regs.selectedUnit, 0);
                    }
                    if (ReadEnd(regs.selectedUnit))
                    {
                        SetInterruptBit(true);
                    }
                    break;
                case DeviceOperation.WriteFormat:
                {
                    // Each track gets the address fields the program supplied: two words per
                    // sector, track after track with the head going on to the next one (sec 2.8:
                    // "the Word Count is set to twice the number of sectors to be formatted").
                    int spt = disk.sectorsPrTrack;
                    int tracks = spt > 0 ? (int)(wordCounter / (uint)(2 * spt)) : 0;
                    if (spt <= SMDDisk.MaxSectorsPerTrack)
                    {
                        ushort[] words = new ushort[2 * spt];
                        int c = cylinder;
                        int h = head;
                        uint addr = coreAddress;
                        for (int t = 0; t < tracks; t++)
                        {
                            for (int w = 0; w < 2 * spt; w++)
                            {
                                int v = DMAReadOrFail(addr++);
                                if (v < 0)
                                {
                                    // Memory did not answer the DMA read: "ND-100 Bus error",
                                    // status bit 11 (sec 2.5), and the operation ends.
                                    regs.status |= ControllerRegs.StatusBits.DMAChannelError;
                                    HandleError(DiskError.READ_ERROR);
                                    return;
                                }
                                words[w] = (ushort)v;
                            }
                            disk.StoreTrackFormat(c, h, words, spt);
                            if (++h >= disk.headsPrCylinder)
                            {
                                h = 0;
                                c++;
                            }
                        }
                    }

                    // Formatting starts at the index (sector 0) and writes whole revolutions: the
                    // implied seek, the wait for sector 0, then one revolution per track (sec 3.7.2
                    // normal end of operation 3, "completion of formatting one track").
                    int formatSeek = SeekTicks(disk, disk.armCylinder, cylinder);
                    disk.armCylinder = cylinder;
                    long formatTicks = formatSeek + RotationWait(disk, formatSeek, 0) + (long)tracks * RevolutionTicks(disk);
                    EndAfter(formatTicks > int.MaxValue ? int.MaxValue : (int)formatTicks, ReadEnd, regs.selectedUnit, InterruptLevel);
                    break;
                }
                case DeviceOperation.SeekCompleteSearch:
                    // "This function will enable the controller to go into a waiting state,
                    // until any unit has completed a seek. This function is independent of the
                    // unit select code in the control word" (ND-11.020.01 M6). With no seek
                    // outstanding on any unit there is no pulse to find, and the controller runs
                    // into its timeout (status b6; DISC-TEMA section 6 provokes exactly this and
                    // requires the controller to stay active for the whole window first).
                    regs.seekError = false;
                    if (regs.seekIssuedBits == 0)
                    {
                        EndAfter(SMD_TIMEOUT_TICKS, TimeoutEnd, regs.selectedUnit, InterruptLevel);
                        break;
                    }
                    regs.searchTicks = 0;
                    QueueIODelay(2, SearchTick, regs.selectedUnit, InterruptLevel);
                    break;
                case DeviceOperation.ReturnToZeroSeek:
                    // The OPERATION ends now: the formula of ND-11.020.01 sec 3.7.2's fourth
                    // "normal end of operation" is RTZ * (not ON cyl), the moment the drive drops
                    // on cylinder - the same rule as Initiate Seek. (The sentence above that
                    // formula reads "On cylinder on track 0 is reached"; the two disagree, and
                    // DISC-TEMA FUNCTION test 5 decides it: it reads b14 after the operation has
                    // ended and requires 0, "Error after Return-To-Zero Seek, Bit 16b (on
                    // cylinder) remained 1 !".) The ARM then takes the seek time back to cylinder
                    // 0, and on cylinder returns when it is there (RtzEnd). No seek-complete bit:
                    // RtzEnd says why. (nd100x 145149a)
                    regs.seekError = false;
                    regs.selectedDisk.onCylinder = false;
                    {
                        int seek = SeekTicks(disk, disk.armCylinder, 0);
                        disk.armCylinder = 0;
                        EndAfter(seek, RtzEnd, regs.selectedUnit, 0);
                    }
                    if (ReadEnd(regs.selectedUnit))
                    {
                        SetInterruptBit(true);
                    }
                    break;
                case DeviceOperation.RunECCOperation:
                    break;
            }
        }


        /// <summary>
        /// Decrement word counter, and make sure to use HI bit's also
        /// </summary>
        /// <returns></returns>
        uint DecrementWordCounter()
        {
            if (regs.wordCounter == 0xFFFF)
            {
                if (regs.wordCounterHI > 0)
                {
                    regs.wordCounterHI--;
                }
            }

            regs.wordCounter--;

            return (uint)(regs.wordCounterHI << 16 | regs.wordCounter);

        }

        /// <summary>
        /// Increment core address, and make sure to use HI bit's also
        /// </summary>
        /// <returns></returns>
        private uint IncrementCoreAddress()
        {
            if (regs.coreAddress == 0xFFFF)
                regs.coreAddressHiBits++;

            regs.coreAddress++;

            return (uint)(regs.coreAddressHiBits << 16 | regs.coreAddress);
        }

        internal bool ReadEnd(int drive)
        {
            if (s_trace != null)
            {
                Trace($"COMPLETE op={regs.deviceOperation} drive={drive} inten={((regs.status & ControllerRegs.StatusBits.InterruptEnabled) != 0 ? 1 : 0)} status={Convert.ToString((int)regs.status, 8)}");
            }
            regs.status |= ControllerRegs.StatusBits.ReadyForTransfer;
            regs.status &= ~ControllerRegs.StatusBits.Active;
            regs.ClearFlipFlops();
            // The seek-complete bit and on-cylinder of a unit are raised by the DRIVE's own
            // callback (SeekEnd) when its heads arrive, never here: a completed TRANSFER must
            // not touch the seek-condition register (ND-11.020.01 sec 2.3: the condition "will
            // last until a transfer command is given"; DISC-TEMA section 7 reads it after
            // transfers expecting bits 0-7 zero), and a completed Seek Complete Search found the
            // bit already set. The old `seekCompleteBits = 1 << selectedUnit` on EVERY completion
            // erased the other units' pending seeks and invented one for the unit that happened
            // to be selected. Same model as nd100x device_smd.c smd_read_end / smd_seek_end.
            if ((regs.status & ControllerRegs.StatusBits.InterruptEnabled) != 0) return true; // returning true triggers GenerateInterrupt()
            return false;
        }

        /// <summary>
        /// The ending of an operation that found an error after it ran its time (an address field
        /// not on the track): not active, finished (b3), with the interrupt if either the
        /// not-active interrupt (control word bit 0) or the error interrupt (bit 1) is enabled -
        /// the same two reasons <see cref="HandleError"/> interrupts for.
        /// </summary>
        internal bool ErrorEnd(int drive)
        {
            bool notActiveInterrupt = ReadEnd(drive);
            return notActiveInterrupt || (regs.status & ControllerRegs.StatusBits.ErrorInterruptEnabled) != 0;
        }

        /// <summary>
        /// The controller timeout window for a Seek Complete Search with no pulse to find, in
        /// clocks: the card's real 500 ms (the figure nd100x's SMD_TIMEOUT_TICKS gives). It was
        /// 5000 clocks (under 10 ms) while seeks took 10 clocks; with real seek times (up to 55
        /// ms) a search must be able to outlast the longest seek (nd100x 145149a). More than
        /// 65535, so it is queued in pieces (<see cref="EndAfter"/>).
        /// </summary>
        internal static readonly int SMD_TIMEOUT_TICKS = MsX10ToTicks(5000);

        /// <summary>
        /// The drive's heads have arrived: the unit's seek-complete pulse. This is the drive's
        /// event, not the controller's - the controller finished its Initiate Seek when the drive
        /// accepted the cylinder. No interrupt by itself; a Seek Complete Search (M6) is what turns
        /// the pulse into one.
        /// </summary>
        internal bool SeekEnd(int drive)
        {
            SMDDisk disk = regs.GetDisk(drive);
            if (disk == null)
            {
                return false;
            }
            regs.seekCompleteBits |= 1 << drive;
            disk.onCylinder = true;
            return false;
        }

        /// <summary>
        /// The arm is back on cylinder 0 after a Return To Zero Seek: on cylinder again, and no
        /// seek-complete pulse. The manual ties that condition to "the initiate seek commands"
        /// (sec 2.3), and DISC-TEMA section 7 reads the seek condition after an RTZ "With no
        /// previous Initiate-Seek" expecting bits 0-7 zero. (Inferred from that check; the
        /// manuals do not state the RTZ case. nd100x 145149a smd_rtz_end.) The RTZ used to set
        /// the unit's seek-complete bit at GO, which a later Initiate Seek on the same unit would
        /// have taken as its own pulse before its heads arrived.
        /// </summary>
        internal bool RtzEnd(int drive)
        {
            SMDDisk disk = regs.GetDisk(drive);
            if (disk == null)
            {
                return false;
            }
            disk.onCylinder = true;
            return false;
        }

        #region Drive timing

        /*
         * THE DRIVE'S TIMING (port of nd100x 145149a). One tick is one Clock() of the device,
         * which the machine gives once per CPU instruction. RetroCore's real-time clock counts
         * 10150 ticks per 20 ms in deterministic mode (NDBusRTC.TICKS_DETERMINISTIC), so one
         * millisecond is 507.5 ticks. nd100x uses 527.5, which is ITS RTC figure (10550 per 20
         * ms); the rule in both is "the same clock the RTC uses", so the drive and the 20 ms
         * clock interrupt stay in the right proportion. (In wall-clock mode the RTC is paced by
         * host time and there is no fixed figure; the deterministic one is used.)
         *
         * The figures are the CDC SMD family's (DISC-75MB is a CDC 9762), from the CDC 976x
         * brochure of March 1977, which gives them once for the 9760, 9762, 9764 and 9766:
         *   spindle speed 3600 r/min -> one revolution 16.7 ms, average latency 8.3 ms
         *   accessing time: max one track 6 ms, average 30 ms, max full stroke 55 ms
         * Whether the larger drives the card takes (Fujitsu Eagle, CDC FSD/XMD) have the same
         * figures is not known; they get the same ones.
         *
         * NOT in the brochure, and so an assumption: the shape of the seek curve between those
         * three points. It is drawn as two straight lines through (1 cylinder, 6 ms), (one third
         * of the stroke, 30 ms) and (full stroke, 55 ms); "average seek" is conventionally the
         * time for a third of the stroke. A seek to the cylinder the arm is on takes no time.
         *
         * Why the timing has to be real (nd100x, measured 2026-10-29 with DISC-TEMA J02):
         * - with transfers taking a flat 10 ticks, PARITY-CHECK failed about three times per
         *   pass with "Controller not active after activate" (status b2): it reads the status
         *   right after the GO, and when the 20 ms clock interrupt came in between, the 10
         *   ticks were already over;
         * - FUNCTION test 5 requires on cylinder (b14) to be 0 after an Initiate Seek and after
         *   a Return To Zero Seek ends; a 10-tick seek was over before the program looked.
         */

        /// <summary>Device ticks per 20 ms: NDBusRTC's deterministic 20 ms period.</summary>
        internal const int TicksPer20Ms = 10150;

        /// <summary>Milliseconds (times 10) to device ticks: ms_x10 * 10150 / 200.</summary>
        internal static int MsX10ToTicks(int msX10) => (int)((long)msX10 * TicksPer20Ms / 200);

        /// <summary>3600 rpm: one revolution is 16.7 ms.</summary>
        internal static readonly int TicksPerRevolution = MsX10ToTicks(167);
        internal static readonly int SeekOneTrackTicks = MsX10ToTicks(60);    // 6 ms
        internal static readonly int SeekAverageTicks = MsX10ToTicks(300);    // 30 ms
        internal static readonly int SeekFullStrokeTicks = MsX10ToTicks(550); // 55 ms

        /// <summary>
        /// The turning pack's clock: device ticks since the card was made. The pack turns all
        /// the time, so where it is follows from this. nd100x uses the CPU instruction counter
        /// (g_instr_counter); a RetroCore device has no such global, so the card counts its own
        /// Clock() calls, which come at the same rate. Not reset by master clear: the pack keeps
        /// turning.
        /// </summary>
        private long _driveTicks;

        /// <summary>Counts the drive's ticks, then runs the queued completions.</summary>
        public override void Clock()
        {
            _driveTicks++;
            base.Clock();
        }

        /// <summary>Ticks a seek from cylinder <paramref name="from"/> to <paramref name="to"/> takes.</summary>
        internal static int SeekTicks(SMDDisk disk, int from, int to)
        {
            int distance = from > to ? from - to : to - from;
            if (distance == 0)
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
        internal static int SectorTicks(SMDDisk disk)
        {
            int spt = disk.sectorsPrTrack > 0 ? disk.sectorsPrTrack : 1;
            return TicksPerRevolution / spt;
        }

        /// <summary>One revolution in whole sector times (what the rotation position repeats on).</summary>
        internal static int RevolutionTicks(SMDDisk disk)
        {
            int spt = disk.sectorsPrTrack > 0 ? disk.sectorsPrTrack : 1;
            return SectorTicks(disk) * spt;
        }

        /// <summary>
        /// Ticks from <paramref name="later"/> ticks from now until the start of
        /// <paramref name="sector"/> is under the head. Sector 0 passes the head at every
        /// multiple of a revolution.
        /// </summary>
        private int RotationWait(SMDDisk disk, int later, int sector)
        {
            int spt = disk.sectorsPrTrack > 0 ? disk.sectorsPrTrack : 1;
            int rev = RevolutionTicks(disk);
            int phase = (int)((_driveTicks + later) % rev);
            int start = (sector % spt) * SectorTicks(disk);
            return (start + rev - phase) % rev;
        }

        /// <summary>
        /// How long a data transfer keeps the controller ACTIVE: the implied seek to the block
        /// address's cylinder, the wait for the first sector to come round, and one sector time
        /// per sector moved. The arm is left on the new cylinder. Never shorter than the old
        /// flat IODELAY_HDD_SMD.
        /// </summary>
        private int TransferTicks(SMDDisk disk, int cylinder, int sector, uint words)
        {
            int seek = SeekTicks(disk, disk.armCylinder, cylinder);
            disk.armCylinder = cylinder;
            long sectors = (words + 511L) / 512L;
            long ticks = seek + RotationWait(disk, seek, sector) + sectors * SectorTicks(disk);
            if (ticks < IODELAY_HDD_SMD)
                return IODELAY_HDD_SMD;
            return ticks > int.MaxValue ? int.MaxValue : (int)ticks;
        }

        /// <summary>
        /// Runs <paramref name="end"/> after <paramref name="ticks"/> device ticks, never fewer
        /// than IODELAY_HDD_SMD. QueueIODelay takes a ushort, and the times here do not all fit:
        /// the 500 ms search window is 253750 ticks, and a long transfer (the word count is 24
        /// bits) can take many revolutions. A longer time is queued in pieces of at most 65535
        /// ticks, so it is never cut short (nd100x widened its delay queue to 32 bits instead).
        /// </summary>
        private void EndAfter(int ticks, IODelayedDelegate end, int unit, byte level)
        {
            if (ticks < IODELAY_HDD_SMD)
                ticks = IODELAY_HDD_SMD;
            QueueDelayPiece(ticks, end, unit, level);
        }

        private void QueueDelayPiece(int ticks, IODelayedDelegate end, int unit, byte level)
        {
            if (ticks <= ushort.MaxValue)
            {
                QueueIODelay((ushort)ticks, end, unit, level);
                return;
            }
            int rest = ticks - ushort.MaxValue;
            // The piece raises no interrupt (returns false); it only queues the rest.
            QueueIODelay(ushort.MaxValue, (int u) => { QueueDelayPiece(rest, end, u, level); return false; }, unit, level);
        }

        #endregion Drive timing

        #region Test mode generator and long mode

        /// <summary>
        /// TEST MODE (control word bit 3, ND-11.020.01 sec 4.4): the data does not come from the
        /// disk. "Read Data from disk or test mode generator" (sec 4, signal RDD1) - the
        /// controller feeds itself from an internal oscillator. Sec 4.4 gives the result of a
        /// test-mode read: the memory buffer holds 125252, 052525, 125252 ... (octal), and the
        /// status word is 041030 (on cylinder, data error b9, inclusive OR b4, finished b3)
        /// against 040010 for a good disk read - the generator's stream carries no valid check
        /// word, so every test-mode transfer ends with b9.
        /// <para>ORDER (measured by nd100x with DISC-TEMA J02 FUNCTION, test 4): DISC-TEMA expects
        /// word 0 = 052525, word 1 = 125252. The manual's listing says "first location 125252".
        /// The program is what has to pass, so 052525 comes first; the two disagree and the
        /// manual's listing may be about another buffer. NOT verified: whether the stream is fixed
        /// or follows the block address registers (the test loop loads block address I = 125252,
        /// II = 052525, which fits either reading). nd100x 145149a.</para>
        /// </summary>
        internal static ushort TestPatternWord(uint index) => (index & 1u) != 0 ? (ushort)0xAAAA : (ushort)0x5555; // 0125252 : 0052525

        /// <summary>
        /// LONG MODE (ECC control bit 2, sec 2.8): "When a sector is read or written, the data
        /// field of the sector is extended by 64 bits (The length of the ECC pattern plus "End of
        /// Record" byte). The data and the extra bits are read into or written from the memory of
        /// the CPU." A long sector is 516 words in memory: 512 data words, then the 56-bit ECC and
        /// the 8-bit end of record ("8 1's, indicating the end of the sector").
        /// </summary>
        internal const uint LongExtraWords = 4;

        /// <summary>
        /// Word <paramref name="i"/> of what the disk delivers for a transfer: data words straight
        /// from the sectors, or in long mode <paramref name="dataWords"/> + 4 words per sector with
        /// the 4 extra at the end. <paramref name="block"/> holds whole sectors, big-endian.
        /// </summary>
        private static ushort StreamWord(byte[] block, uint i, bool longMode, uint dataWords)
        {
            if (!longMode)
            {
                return (ushort)((block[2 * i] << 8) | block[2 * i + 1]);
            }
            uint perSector = dataWords + LongExtraWords;
            uint sec = i / perSector;
            uint off = i % perSector;
            if (off < dataWords)
            {
                uint at = sec * dataWords + off;
                return (ushort)((block[2 * at] << 8) | block[2 * at + 1]);
            }
            return LongExtraWord(block, sec, dataWords, (int)(off - dataWords));
        }

        /// <summary>
        /// One of the 4 extra words of a long sector: the sector's ECC pattern, bits 55..0, then
        /// the end-of-record byte 377. The ECC is the data field divided by the ECC polynomial of
        /// ND-11.020.01 sec 3.4.1,
        ///   G(X) = X56+X55+X49+X45+X41+X39+X38+X37+X36+X31+X22+X19+X17+X16+X15+X14
        ///          +X12+X11+X9+X5+X+1,
        /// in a plain 56-bit shift register that starts at zero (sec 2.8 bit 0, "reset to the zero
        /// initial state"). NOT VERIFIED (nd100x BUGS.md S2): the order the bits enter (taken here
        /// as each word's bit 15 first), and whether the real network of Fig. 5, with its three
        /// feed points X1/X2/X3 and data fed in differently on write and on read, leaves the same
        /// 56 bits in the same order. DISC-TEMA FUNCTION only checks that the long read ends with
        /// data error (b9), so it says nothing about these four words. Port of nd100x 809719d
        /// smd_long_extra_words.
        /// </summary>
        private static ushort LongExtraWord(byte[] block, uint sector, uint dataWords, int which)
        {
            const ulong mask = (1UL << 56) - 1;
            // G(X) without its X56 term: the feedback taps of the 56-bit register.
            const ulong poly = (1UL << 55) | (1UL << 49) | (1UL << 45) | (1UL << 41) | (1UL << 39) |
                               (1UL << 38) | (1UL << 37) | (1UL << 36) | (1UL << 31) | (1UL << 22) |
                               (1UL << 19) | (1UL << 17) | (1UL << 16) | (1UL << 15) | (1UL << 14) |
                               (1UL << 12) | (1UL << 11) | (1UL << 9) | (1UL << 5) | (1UL << 1) | 1UL;
            ulong reg = 0;
            uint first = sector * dataWords;
            for (uint w = 0; w < dataWords; w++)
            {
                uint at = first + w;
                int v = (block[2 * at] << 8) | block[2 * at + 1];
                for (int b = 15; b >= 0; b--)
                {
                    ulong fb = (ulong)((v >> b) & 1) ^ ((reg >> 55) & 1UL);
                    reg = (reg << 1) & mask;
                    if (fb != 0)
                    {
                        reg ^= poly;
                    }
                }
            }
            // 56 ECC bits + 8 end-of-record bits = 64 bits = 4 words, first bit first.
            ulong all = (reg << 8) | 0xFFUL;
            return (ushort)(all >> (48 - 16 * which));
        }

        #endregion Test mode generator and long mode

        /// <summary>
        /// One step of a Seek Complete Search: the controller "goes into a waiting state, until any
        /// unit has completed a seek" (ND-11.020.01 M6). The search ends, with the interrupt the
        /// driver waits for, as soon as a unit with a seek outstanding shows its pulse; with no
        /// pulse inside the window it is the controller timeout (status b6, DISC-TEMA section 6).
        /// Two clocks per step, never one: Clock() walks the list it is firing from.
        /// </summary>
        internal bool SearchTick(int drive)
        {
            if ((regs.seekCompleteBits & regs.seekIssuedBits) != 0)
            {
                return ReadEnd(drive);
            }
            regs.searchTicks += 2;
            if (regs.searchTicks >= SMD_TIMEOUT_TICKS)
            {
                return TimeoutEnd(drive);
            }
            QueueIODelay(2, SearchTick, drive, InterruptLevel);
            return false;
        }

        /// <summary>
        /// The controller timeout: the operation ends with status b6 set, and the not-active
        /// interrupt if the driver asked for it.
        /// </summary>
        internal bool TimeoutEnd(int drive)
        {
            regs.status |= ControllerRegs.StatusBits.Timeout | ControllerRegs.StatusBits.AbnormalCompletion; // b6 + b12 (sec 3.7.2 cause 5)
            return ReadEnd(drive);
        }

        private void HandleError(DiskError error)
        {
            Log($"DISK ERROR {error}");
            if (s_trace != null)
            {
                Trace($"ERROR {error} op={regs.deviceOperation} unit={regs.selectedUnit} status={Convert.ToString((int)regs.status, 8)}");
            }

            // An operation that ended in error has still ENDED: the controller is not active and
            // has "finished with a device operation" (status b3, ND-11.020.01 sec 2.5), with the
            // error bits left for the driver to read. ReadyForTransfer used to be cleared here,
            // which hid the end of the operation from a driver polling b3.
            regs.status &= ~ControllerRegs.StatusBits.Active;
            regs.status |= ControllerRegs.StatusBits.ReadyForTransfer;
            regs.ClearFlipFlops();

            // On cylinder is left alone: an error does not move the heads, and b14 is the drive's
            // signal (sec 2.5). Dropping it here was harmless only while every control word forced
            // it back to 1; with the drive model it would have stayed 0 until the next seek.
            if (regs.selectedDisk != null)
            {
                regs.selectedDisk.diskUnitNotReady = true;
            }

            // Control word bit 0 is "enable interrupt on device not active" and the device has
            // just gone not active, so that interrupt is due here exactly as after a good
            // completion; bit 1 (interrupt on errors) is the second, independent reason. The old
            // code interrupted on bit 1 only, so with the driver's usual control word (bits 0 and
            // 2 set, bit 1 clear) an operation that failed left SINTRAN waiting in ID11 forever
            // instead of reporting the error - the shape of the @ENTER-DIRECTORY hang on a unit
            // whose operation failed (nd100x device_smd.c finish_operation does the same).
            if ((regs.status & (ControllerRegs.StatusBits.InterruptEnabled | ControllerRegs.StatusBits.ErrorInterruptEnabled)) != 0)
            {
                SetInterruptBit(true);
            }
        }

    }
}
