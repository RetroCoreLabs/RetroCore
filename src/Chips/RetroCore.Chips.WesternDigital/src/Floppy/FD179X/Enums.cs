//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.WesternDigital.Floppy.FD179X
{

    /// <summary>Which line transitioned when the FDC raises <see cref="WD17XXFDC.OnIrqtRequest"/>.</summary>
    public enum InterruptType
    {
        /// <summary>The /INTRQ pin — asserted when a command completes or a Type IV interrupt fires.</summary>
        Interrupt,
        /// <summary>The /DRQ pin — asserted when the Data Register needs attention during a data-transfer command.</summary>
        DataRequest
    }



    /*
	 FROM WD179X-02 PDF:

	 |----------------------+------+------+------+------|
	 | Features             | 1791 | 1793 | 1795 | 1797 |
	 |----------------------+------+------+------+------|
	 | Single Density (FM)	|  X   |  X   |  X   |  X   |
	 | Double Density (MFM)	|  X   |  X   |  X   |  X   |
	 | True Data Bus        |      |  X   |      |  X   |
	 | Inverted Data Bus    |  X   |      |  X   |      |
	 | Write Pecomp         |  X   |  X   |  X   |  X   |
	 | Side Select out      |      |      |  X   |  X   |
	 |----------------------+------+------+------+------|


	 FROM WD279x-02 PDF:

	 The WD279X-02 is software compatible with the WD179X-02 series. Commands, status, and data transfers are performed in the same way

	 |----------------------+------+------+------+------|
	 | Features             | 2791 | 2793 | 2795 | 2797 |
	 |----------------------+------+------+------+------|
	 | Single Density (FM)	|  X   |  X   |  X   |  X   |
	 | Double Density (MFM)	|  X   |  X   |  X   |  X   |
	 | True Data Bus        |      |  X   |      |  X   |
	 | Inverted Data Bus    |  X   |      |  X   |      |
	 | Side Select out      |      |      |  X   |  X   |
	 | Internal CLK Divide  |  X   |  X   |      |      |
	 |----------------------+------+------+------+------|
	*/
    /// <summary>Specific variant of the FD179X / WD279X / WD1772 family — picks chip-specific quirks (bus polarity, SSO pin, stepping rates, internal data separator).</summary>
    public enum ChipType
    {
        /// <summary>
        /// Single Density (SD) or Double density (DD)
        /// </summary>
        FD1791,

        /// <summary>
        /// Single Density ONLY
        /// The FD1792 are single density only versions of the FD1791 
        /// </summary>
        FD1792,

        /// <summary>
        /// Single Density (SD) or Double density (DD)
        /// The FD1793 are identical to the FD1791 excep the DAL lines are true 
        /// for systems that utilize true data buses
        /// </summary>
        FD1793,

        /// <summary>
        /// Single density ONLY
        /// The FD1794 are single density only versions of the FD1793
        /// </summary>        
        FD1794,

        /// <summary>
        /// Single Density (SD) or Double density (DD)        
        /// Double sided (2S)
        /// The FD1795 and FD1797 has a side select output for controlling double sided drives
        /// </summary>
        FD1795,

        /// <summary>
        /// Single Density (SD) or Double density (DD)        
        /// Double sided (2S)
        /// The FD1795 and FD1797 has a side select output for controlling double sided drives
        /// </summary>
        FD1797,

        /// <summary>
        /// 1 or 2 MHz  Internal data separator
        /// </summary>
        WD2791,

        /// <summary>
        /// 
        /// </summary>
        WD2793,

        /// <summary>
        ///
        /// Has SSO
        /// Double sided (2S)
        /// </summary>
        WD2795,

        /// <summary>
        ///
        /// Has SSO
        /// Double sided (2S)
        /// </summary>
        WD2797,

        /// <summary>
        /// WD1772 - Used in Atari ST.
        /// Takes the commands of the FD179X, with faster stepping rates for r1 r0 = 10 and 11: 6, 12, 2 and 3 ms,
        /// against the 6, 12, 20 and 30 ms of the FD179X (WD177X-00 data sheet, 1986, page 1-6; WD1772-02 data
        /// sheet, page 1-32. The WD1770/1772 sheet of 1984, page 48, has 2, 3, 5 and 6 ms).
        /// No READY input (motor-control output instead). Internal digital data
        /// separator + write precompensator (no external components). Supports both
        /// FM and MFM. 15 ms head settle (the same two pages of 1986). 8 MHz clock. 28-pin DIP.
        /// </summary>
        WD1772,

        /// <summary>
        /// WD1770 - the original 28-pin WD177x. Used on the Acorn 1770 DFS / ADFS
        /// upgrade for the BBC Micro (and the Atari STFM, Oric Jasmin, etc.).
        /// Internal digital data separator + write precompensator; supports BOTH
        /// FM single-density (BBC DFS: 10 x 256-byte sectors) and MFM double-density
        /// (ADFS). NO READY input (motor-control output) and NO side-select output —
        /// the host board's drive-control latch selects drive / side / density.
        /// Type I step rates: 6, 12, 20 and 30 ms, those of the FD179X, and 30 ms head settle
        /// (WD1770/1772 data sheet, 1984, page 48; WD177X-00 data sheet, 1986, page 1-6).
        /// 8 MHz clock. 28-pin DIP.
        /// </summary>
        WD1770
    }

    /// <summary>
    /// Available registers to read and write on the FD179X floppy driver
    /// </summary>
    public enum Registers
    {
        /// <summary>
        /// On Write this is the Command register, On read this is the Status register.
        ///  * Command register (CR) - This 8-bit register holds the command presently being executed.
        ///
        ///  * Status register (SR) - This 8-bit register holds device Stats information.
        ///    The meaning of the Status bits is a function of the type of command previously executed.
        ///
        /// </summary>
        [System.ComponentModel.Description("Status (read) / Command (write); the read clears the interrupt request, and bits 6-1 mean one thing after a head movement command and another after a read or write")]
        [ChipRegisterBits(typeof(Wd17xxStatusBits), Access = RegisterAccess.ReadHasSideEffects)]
        StatusCommandRegister = 0b00,

        /// <summary>
        /// Track register
        /// This 8-bit register holds the track number of the current Read/Write head position.
        /// It is incremented by one every time the head is stepped in (towards track 76)
        /// and decremented by one when the head is stepped out (towards trak 00).
        /// </summary>
        [System.ComponentModel.Description("Track: the track the head is over, counted up on a step in and down on a step out")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        TrackRegister = 0b01,

        /// <summary>
        /// Sector register (SR)
        /// This 8-bit register holds the address of the desired sector position.
        /// </summary>
        [System.ComponentModel.Description("Sector: the number of the sector to find")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        SectorRegister = 0b10,

        /// <summary>
        /// Data register
        /// This 8-bit register is used as a holding register during Disk Read and Write operations.
        /// </summary>
        [System.ComponentModel.Description("Data: the byte being read or written, and the target track of a Seek; the read clears the data request")]
        [ChipRegisterBits(Access = RegisterAccess.ReadHasSideEffects)]
        DataRegister = 0b11
    }


    internal enum ExecutingCommand
    {
        Restore,
        Seek,
        Step,
        StepIn,
        StepOut,
        ReadSector,
        WriteSector,
        ReadAddress,
        ReadTrack,
        WriteTrack,
        ForceInterrupt,
        NoActiveCommand
    }


    /// <summary>
    /// Bit status flags for type I commands
    /// </summary>
    [Flags]
    public enum StatusForType1Commands
    {
        /// <summary>
        /// S7 NOT READY - This bit when set indicates the drive is not ready. When reset it indicates that the drive
        /// is ready. This bit is an inverted copy of the Ready input and logically 'ored' with MR
        /// </summary>
        [System.ComponentModel.Description("S7 NOT READY — drive not ready (inverted Ready input OR'd with MR)")]
        NOT_READY = 0x80,

        /// <summary>
        /// S6 PROTECTED - When set, indicates Write Protect is activated. This bit is an inverted copy of the /WRPT input
        /// </summary>
        [System.ComponentModel.Description("S6 PROTECTED — write protect active (inverted /WRPT input)")]
        PROTECTED = 0x40,

        /// <summary>
        /// S5 HEAD LOADED - When set, it indicates the head is loaded and engaged.
        /// This bit is a logcial "and" of HLD and HLT signals
        /// </summary>
        [System.ComponentModel.Description("S5 HEAD LOADED — head loaded and engaged (HLD AND HLT)")]
        HEAD_LOADED = 0x20,

        /// <summary>
        /// S4 SEEK ERROR - When set, the desired track was not verified. This bit is reset to 0 when updated.
        /// </summary>
        [System.ComponentModel.Description("S4 SEEK ERROR — desired track not verified")]
        SEEK_ERROR = 0x10,

        /// <summary>
        /// S3 CRC ERROR - CRC encountered in ID field
        /// </summary>
        [System.ComponentModel.Description("S3 CRC ERROR — CRC error in ID field")]
        CRC_ERROR = 0x08,

        /// <summary>
        /// S2 TRACK 00 - When set, indicates read/write head is in position to track 0.
        /// This bit is an inverted copy of the /TR00 input
        /// </summary>
        [System.ComponentModel.Description("S2 TRACK 00 — head positioned at track 0 (inverted /TR00 input)")]
        TRACK_00 = 0x04,

        /// <summary>
        /// S1 INDEX - When set, indicates index mark detected from drive.
        /// This bit is an inverted copy of the /IP input
        /// </summary>
        [System.ComponentModel.Description("S1 INDEX — index mark detected (inverted /IP input)")]
        INDEX = 0x02,

        /// <summary>
        /// S0 Busy - When set command is in progress. When reset no command is in progress
        /// </summary>
        [System.ComponentModel.Description("S0 BUSY — command in progress")]
        BUSY = 0x01
    }

    /// <summary>
    /// Bit status flags for type 2-3 commands
    /// </summary>
    [Flags]
    public enum StatusForType23Commands
    {
        /// <summary>
        /// S7 NOT READY
        ///
        /// This bit when set indicates the drive is not ready. When reset it indicates that the drive
        /// is ready. This bit is an inverted copy of the Ready input and logically 'ored' with MR
        /// The type II and III commands will not execute unless the drive is ready
        /// </summary>
        [System.ComponentModel.Description("S7 NOT READY — drive not ready (type II/III won't execute)")]
        NOT_READY = 0x80,

        /// <summary>
        /// S6 WRITE PROTECTED
        ///
        /// On Read Record: Not used.
        /// On Read Track: Not used.
        /// On any write: It indiocates a Write Protect.
        /// This bit is reset when updated
        /// </summary>
        [System.ComponentModel.Description("S6 WRITE PROTECTED — write protect (write commands only)")]
        WRITE_PROTECTED = 0x40,

        /// <summary>
        /// S5 RECORD TYPE / WRITE FAULT
        ///
        /// On Read Record: It indicates the record-type code from the data field address mark.
        ///                 1 = Deleted data Mark, 0 = Data mark
        /// On any write: It indicates a write fault.
        /// This bit is reset when updated
        /// </summary>
        [System.ComponentModel.Description("S5 RECORD TYPE (read: 1=deleted mark) / WRITE FAULT (write)")]
        RECORDTYPE_WRITEFAULT = 0x20,

        /// <summary>
        /// S4 RECORD NOT FOUND (RNF)
        ///
        /// When set, it indicates that the desired track, sector, or side where not found
        /// This bit is reset when updated
        /// </summary>
        [System.ComponentModel.Description("S4 RECORD NOT FOUND — desired track/sector/side not found")]
        RECORD_NOT_FOUND = 0x10,

        /// <summary>
        /// S3 CRC ERROR
        ///
        /// If S4 is set, an error is found in one or more ID fields;
        /// otherwhise it indicates error in data field.
        /// This bit is reset when updated
        /// </summary>
        [System.ComponentModel.Description("S3 CRC ERROR — ID field (if S4 set) or data field error")]
        CRC_ERROR = 0x08,

        /// <summary>
        /// S2 LOST DATA
        ///
        /// </summary>
        [System.ComponentModel.Description("S2 LOST DATA — CPU did not service the data register in time")]
        LOST_DATA = 0x04,

        /// <summary>
        /// S1 DATA REQUEST
        ///
        /// This bit is a copy of the DRQ output. When set, it indicates the DR is full on a Read Operation
        /// or the DR is empty on a Write operation.
        /// This bit is reset when updated
        /// </summary>
        [System.ComponentModel.Description("S1 DATA REQUEST — copy of DRQ (DR full on read / empty on write)")]
        DATA_REQUEST = 0x02,

        /// <summary>
        /// S0 BUSY
        ///
        /// When set command is in progress.
        /// When reset no command is in progress
        /// </summary>
        [System.ComponentModel.Description("S0 BUSY — command in progress")]
        BUSY = 0x01
    }
}
