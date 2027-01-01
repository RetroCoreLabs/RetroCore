//
// SPDX-License-Identifier: BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/nscsi_bus.cpp
//   license:BSD-3-Clause, copyright-holders:Olivier Galibert
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/nscsi_bus.h
//   license:BSD-3-Clause, copyright-holders:Olivier Galibert
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RetroCore.Buses.SCSI
{
    // 
    // 

    /// <summary>
    /// Standard SCSI message codes exchanged during the MESSAGE phase between an initiator and a target.
    /// </summary>
    /// <remarks>
    /// These bytes drive the message system (SAM/SPC): connection control, disconnection, error handling and tagged queuing. Some host bus adapters interpret them directly.
    /// </remarks>
    public enum SCSIMessages : byte
    {
        /// <summary>
        /// Sent by the target to the initiator to signal that the current command (or the whole I/O process) has finished; the target then releases the bus. Value <c>0x00</c>.
        /// </summary>
        SM_COMMAND_COMPLETE = 0x00,
        /// <summary>
        /// Introduces a multi-byte extended message (SDTR, WDTR, modify-data-pointer, etc.); the following byte gives the extended length. Value <c>0x01</c>.
        /// </summary>
        SM_EXTENDED_MESSAGE = 0x01,
        /// <summary>
        /// Tells the initiator to save its current active data pointer; normally sent before the target disconnects so the transfer can later resume. Value <c>0x02</c>.
        /// </summary>
        SM_SAVE_DATA_POINTER = 0x02,
        /// <summary>
        /// Tells the initiator to restore the command, data and status pointers to their last saved values (used after reselection to resume a transfer). Value <c>0x03</c>.
        /// </summary>
        SM_RESTORE_POINTERS = 0x03,
        /// <summary>
        /// Target announces it is about to free the bus while it services a slow operation (e.g. a seek); a reselection will reconnect later. Value <c>0x04</c>.
        /// </summary>
        SM_DISCONNECT = 0x04,
        /// <summary>
        /// Initiator informs the target that it detected an error (e.g. parity) but wants the target to attempt recovery rather than abort. Value <c>0x05</c>.
        /// </summary>
        SM_INITIATOR_DETECTED_ERROR = 0x05,
        /// <summary>
        /// Initiator orders the target to abort the current I/O process for the addressed logical unit and go to BUS FREE without status. Value <c>0x06</c>.
        /// </summary>
        SM_ABORT = 0x06,
        /// <summary>
        /// Sender indicates that the last message received was inappropriate or not implemented and has been rejected. Value <c>0x07</c>.
        /// </summary>
        SM_MESSAGE_REJECT = 0x07,
        /// <summary>
        /// Filler message sent when the initiator has nothing meaningful to send but the protocol requires a MESSAGE OUT byte. Value <c>0x08</c>.
        /// </summary>
        SM_NO_OPERATION = 0x08,
        /// <summary>
        /// Initiator reports that a parity error occurred while receiving the previous message byte and requests retransmission. Value <c>0x09</c>.
        /// </summary>
        SM_MESSAGE_PARITY_ERROR = 0x09,
        /// <summary>
        /// Target reports that a linked command completed and the next command in the chain may begin (no I_T_L nexus change). Value <c>0x0a</c>.
        /// </summary>
        SM_LINKED_COMMAND_COMPLETE = 0x0a,
        /// <summary>
        /// As LINKED COMMAND COMPLETE, but the command carried the FLAG bit so the initiator is also interrupted. Value <c>0x0b</c>.
        /// </summary>
        SM_LINKED_COMMAND_COMPLETE_WITH_FLAG = 0x0b,
        /// <summary>
        /// Initiator forces the target to a hard, power-on-like reset: abort all I/O, clear reservations and unit attentions for every initiator. Value <c>0x0c</c>.
        /// </summary>
        SM_BUS_DEVICE_RESET = 0x0c,
        /// <summary>
        /// Aborts only the single tagged I/O process identified by the current queue tag, leaving the rest of the queue intact. Value <c>0x0d</c>.
        /// </summary>
        SM_ABORT_TAG = 0x0d,
        /// <summary>
        /// Initiator clears all I/O processes (tagged and untagged) for the logical unit from every initiator, as if each were aborted. Value <c>0x0e</c>.
        /// </summary>
        SM_CLEAR_QUEUE = 0x0e,
        /// <summary>
        /// Begins an extended-contingent-allegiance recovery sequence so the initiator can run recovery commands before the condition is cleared. Value <c>0x0f</c>.
        /// </summary>
        SM_INITIATE_RECOVERY = 0x0f,
        /// <summary>
        /// Ends the extended-contingent-allegiance recovery state started by INITIATE RECOVERY. Value <c>0x10</c>.
        /// </summary>
        SM_RELEASE_RECOVERY = 0x10,
        /// <summary>
        /// Asks the target to terminate the current I/O process early but still return status and sense (graceful, unlike ABORT). Value <c>0x11</c>.
        /// </summary>
        SM_TERMINATE_IO_PROCESS = 0x11,
        /// <summary>
        /// Two-byte queue-tag message tagging a command for SIMPLE (unordered) queuing; the target may reorder it freely. Value <c>0x20</c>.
        /// </summary>
        SM_SIMPLE_QUEUE_TAG = 0x20,
        /// <summary>
        /// Two-byte queue-tag message that places the tagged command at the head of the device queue, ahead of existing commands. Value <c>0x21</c>.
        /// </summary>
        SM_HEAD_OF_QUEUE_TAG = 0x21,
        /// <summary>
        /// Two-byte queue-tag message requiring the tagged command to execute in order relative to other ORDERED commands. Value <c>0x22</c>.
        /// </summary>
        SM_ORDERED_QUEUE_TAG = 0x22,
        /// <summary>
        /// On a wide (16-bit) bus, tells the initiator to ignore the indicated number of pad bytes in the last wide transfer. Value <c>0x23</c>.
        /// </summary>
        SM_IGNORE_WIDE_RESIDUE = 0x23
    };

    /// <summary>
    /// SCSI command operation codes (the first byte of the CDB).
    /// </summary>
    /// <remarks>
    /// Covers the SPC commands common to all device types plus the SBC (block), SSC (sequential), MMC (CD/DVD), SMC (medium changer) and printer/scanner class commands. Some opcodes are shared between device classes.
    /// </remarks>
    public enum SCSICommands : byte
    {
        /// <summary>
        /// Checks whether the logical unit is ready to accept media-access commands; no data is transferred. Mandatory for all device types. Value <c>0x00</c>.
        /// </summary>
        SC_TEST_UNIT_READY = 0x00,
        /// <summary>
        /// Rewinds the tape to beginning-of-medium; no data transfer. Sequential-access (tape) devices. Value <c>0x01</c>.
        /// </summary>
        SC_REWIND = 0x01,
        /// <summary>
        /// Seeks the heads to logical block zero / track zero; no data transfer. Direct-access devices (obsolete). Value <c>0x01</c>.
        /// </summary>
        SC_REZERO_UNIT = 0x01,
        /// <summary>
        /// Returns the current logical position on the medium to the initiator. Sequential-access devices. Value <c>0x02</c>.
        /// </summary>
        SC_REQUEST_BLOCK_ADDRESS = 0x02,
        /// <summary>
        /// Returns sense data describing the most recent CHECK CONDITION to the initiator. Mandatory for all device types. Value <c>0x03</c>.
        /// </summary>
        SC_REQUEST_SENSE = 0x03,
        /// <summary>
        /// Formats the medium (printer/processor variant of FORMAT UNIT). Device-class specific. Value <c>0x04</c>.
        /// </summary>
        SC_FORMAT = 0x04,
        /// <summary>
        /// Formats the medium into addressable logical blocks and builds the defect map; data-out carries the optional defect/parameter list. Mandatory for direct-access devices. Value <c>0x04</c>.
        /// </summary>
        SC_FORMAT_UNIT = 0x04,
        /// <summary>
        /// Returns the maximum and minimum block lengths the device supports to the initiator. Sequential-access devices. Value <c>0x05</c>.
        /// </summary>
        SC_READ_BLOCK_LIMITS = 0x05,
        /// <summary>
        /// Causes a medium changer to inventory all of its elements; no data transfer. Medium-changer devices. Value <c>0x07</c>.
        /// </summary>
        SC_INITIALIZE_ELEMENT_STATUS = 0x07,
        /// <summary>
        /// Reassigns defective logical blocks to spare locations; the data-out list names the blocks. Direct-access devices. Value <c>0x07</c>.
        /// </summary>
        SC_REASSIGN_BLOCKS = 0x07,
        /// <summary>
        /// Transfers logical blocks to the initiator using the 6-byte CDB (21-bit LBA, 8-bit length). Mandatory for direct-access devices. Value <c>0x08</c>.
        /// </summary>
        SC_READ_6 = 0x08,
        //SC_GET_MESSAGE_6 = 0x08,		// Not known commands ?? same ID as SC_READ_&
        //SC_RECEIVE = 0x08,            // Not known commands ?? same ID as SC_READ_&
        /// <summary>
        /// Sends data to be printed to a printer device. Printer devices. Value <c>0x0a</c>.
        /// </summary>
        SC_PRINT = 0x0a,
        //SC_SEND_MESSAGE_6 = 0x0a,    //  Not known commands ?? same ID as SC_WRITE_6&
        //SC_SEND_6 = 0x0a,            //  Not known commands ?? same ID as SC_WRITE_6&
        /// <summary>
        /// Transfers logical blocks from the initiator using the 6-byte CDB (21-bit LBA, 8-bit length). Direct-access / sequential devices. Value <c>0x0a</c>.
        /// </summary>
        SC_WRITE_6 = 0x0a,
        /// <summary>
        /// Positions the heads to the specified logical block using the 6-byte CDB; no data transfer. Direct-access devices. Value <c>0x0b</c>.
        /// </summary>
        SC_SEEK_6 = 0x0b,
        /// <summary>
        /// Advances the printer form by a number of lines and prints. Printer devices. Value <c>0x0b</c>.
        /// </summary>
        SC_SLEW_AND_PRINT = 0x0b,
        /// <summary>
        /// Positions a sequential device to the specified block. Sequential-access devices. Value <c>0x0c</c>.
        /// </summary>
        SC_SEEK_BLOCK = 0x0c,
        /// <summary>
        /// Reads blocks from tape in the reverse direction toward beginning-of-medium, returning data to the initiator. Sequential-access devices. Value <c>0x0f</c>.
        /// </summary>
        SC_READ_REVERSE = 0x0f,
        /// <summary>
        /// Forces buffered write data held in the device to be committed to the medium; no data transfer. Sequential/printer devices. Value <c>0x10</c>.
        /// </summary>
        SC_SYNCHRONIZE_BUFFER = 0x10,
        /// <summary>
        /// Writes the requested number of filemarks (or setmarks) to tape. Sequential-access devices. Value <c>0x10</c>.
        /// </summary>
        SC_WRITE_FILEMARKS = 0x10,
        /// <summary>
        /// Positions the tape forward or backward over blocks, filemarks or setmarks; no data transfer. Sequential-access devices. Value <c>0x11</c>.
        /// </summary>
        SC_SPACE = 0x11,
        /// <summary>
        /// Returns device identification, type and capability data to the initiator. Mandatory for all device types. Value <c>0x12</c>.
        /// </summary>
        SC_INQUIRY = 0x12,
        /// <summary>
        /// Verifies blocks on the medium (6-byte CDB) without returning data, optionally comparing against transferred data. Sequential devices. Value <c>0x13</c>.
        /// </summary>
        SC_VERIFY_6 = 0x13,
        /// <summary>
        /// Reads data still held in the device buffer back to the initiator after a write failure. Sequential/printer devices. Value <c>0x14</c>.
        /// </summary>
        SC_RECOVER_BUFFERED_DATA = 0x14,
        /// <summary>
        /// Sends mode-page parameters from the initiator to the device using the 6-byte CDB. Common to most device types. Value <c>0x15</c>.
        /// </summary>
        SC_MODE_SELECT_6 = 0x15,
        /// <summary>
        /// Reserves the logical unit (or extents) for the issuing initiator using the 6-byte CDB. Common to most device types. Value <c>0x16</c>.
        /// </summary>
        SC_RESERVE_6 = 0x16,
        /// <summary>
        /// Reserves the whole logical unit for the issuing initiator. Common to most device types. Value <c>0x16</c>.
        /// </summary>
        SC_RESERVE_UNIT = 0x16,
        /// <summary>
        /// Releases a reservation previously made with RESERVE using the 6-byte CDB. Common to most device types. Value <c>0x17</c>.
        /// </summary>
        SC_RELEASE_6 = 0x17,
        /// <summary>
        /// Releases a logical-unit reservation previously made with RESERVE UNIT. Common to most device types. Value <c>0x17</c>.
        /// </summary>
        SC_RELEASE_UNIT = 0x17,
        /// <summary>
        /// Copies data between two logical units without routing it through the initiator. Optional, all device types. Value <c>0x18</c>.
        /// </summary>
        SC_COPY = 0x18,
        /// <summary>
        /// Erases part or all of the medium ahead of the current position; no data transfer. Sequential/optical devices. Value <c>0x19</c>.
        /// </summary>
        SC_ERASE = 0x19,
        /// <summary>
        /// Returns mode-page parameters to the initiator using the 6-byte CDB. Common to most device types. Value <c>0x1a</c>.
        /// </summary>
        SC_MODE_SENSE_6 = 0x1a,
        /// <summary>
        /// Loads, unloads, tensions or retensions the tape; no data transfer. Sequential-access devices. Value <c>0x1b</c>.
        /// </summary>
        SC_LOAD_UNLOAD = 0x1b,
        /// <summary>
        /// Initiates a scan operation on a scanner device. Scanner devices. Value <c>0x1b</c>.
        /// </summary>
        SC_SCAN = 0x1b,
        /// <summary>
        /// Stops the current print operation. Printer devices. Value <c>0x1b</c>.
        /// </summary>
        SC_STOP_PRINT = 0x1b,
        /// <summary>
        /// Spins the medium up or down and controls load/eject; no data transfer. Direct-access / CD devices. Value <c>0x1b</c>.
        /// </summary>
        SC_START_STOP_UNIT = 0x1b,
        /// <summary>
        /// Returns the results of a previous SEND DIAGNOSTIC to the initiator. Common to most device types. Value <c>0x1c</c>.
        /// </summary>
        SC_RECEIVE_DIAGNOSTIC_RESULTS = 0x1c,
        /// <summary>
        /// Asks the device to run self-test or diagnostic pages supplied in the data-out buffer. Mandatory for most device types. Value <c>0x1d</c>.
        /// </summary>
        SC_SEND_DIAGNOSTIC = 0x1d,
        /// <summary>
        /// Locks or unlocks the medium against operator/eject removal; no data transfer. Removable-media devices. Value <c>0x1e</c>.
        /// </summary>
        SC_PREVENT_ALLOW_MEDIUM_REMOVAL = 0x1e,
        /// <summary>
        /// Returns the current and formattable capacities of the medium to the initiator. MMC/removable devices. Value <c>0x23</c>.
        /// </summary>
        SC_READ_FORMAT_CAPACITIES = 0x23,
        /// <summary>
        /// Defines the scan window/parameters for a scanner. Scanner devices. Value <c>0x24</c>.
        /// </summary>
        SC_SET_WINDOW = 0x24,
        /// <summary>
        /// Returns the last logical block address and block length of the device to the initiator. Mandatory for direct-access devices. Value <c>0x25</c>.
        /// </summary>
        SC_READ_CAPACITY = 0x25,
        /// <summary>
        /// Returns the current scan window parameters to the initiator. Scanner devices. Value <c>0x25</c>.
        /// </summary>
        SC_GET_WINDOW = 0x25,
        /// <summary>
        /// Returns the recorded capacity of a CD to the initiator. CD-ROM/MMC devices. Value <c>0x25</c>.
        /// </summary>
        SC_READ_CD_RECORDED_CAPACITY = 0x25,
        /// <summary>
        /// Receives a message-system message from the device (10-byte CDB). Communication/processor devices. Value <c>0x28</c>.
        /// </summary>
        SC_GET_MESSAGE_10 = 0x28,
        /// <summary>
        /// Transfers logical blocks to the initiator using the 10-byte CDB (32-bit LBA, 16-bit length). Mandatory for direct-access devices. Value <c>0x28</c>.
        /// </summary>
        SC_READ_10 = 0x28,
        /// <summary>
        /// Returns the maximum generation address of an updated block to the initiator. Optical-memory devices. Value <c>0x29</c>.
        /// </summary>
        SC_READ_GENERATION = 0x29,
        /// <summary>
        /// Sends a message-system message to the device (10-byte CDB). Communication/processor devices. Value <c>0x2a</c>.
        /// </summary>
        SC_SEND_MESSAGE_10 = 0x2a,
        /// <summary>
        /// Sends data to the device using the 10-byte CDB. Scanner/processor devices. Value <c>0x2a</c>.
        /// </summary>
        SC_SEND_10 = 0x2a,
        /// <summary>
        /// Transfers logical blocks from the initiator using the 10-byte CDB (32-bit LBA, 16-bit length). Mandatory for direct-access devices. Value <c>0x2a</c>.
        /// </summary>
        SC_WRITE_10 = 0x2a,
        /// <summary>
        /// Positions a sequential device to a specified logical block address; no data transfer. Sequential-access devices. Value <c>0x2b</c>.
        /// </summary>
        SC_LOCATE = 0x2b,
        /// <summary>
        /// Moves a medium changer's transport to the specified element. Medium-changer devices. Value <c>0x2b</c>.
        /// </summary>
        SC_POSITION_TO_ELEMENT = 0x2b,
        /// <summary>
        /// Positions the heads to the specified logical block using the 10-byte CDB; no data transfer. Direct-access devices. Value <c>0x2b</c>.
        /// </summary>
        SC_SEEK_10 = 0x2b,
        /// <summary>
        /// Erases blocks starting at a 32-bit LBA (10-byte CDB); no data transfer. Optical devices. Value <c>0x2c</c>.
        /// </summary>
        SC_ERASE_10 = 0x2c,
        /// <summary>
        /// Reads a specific generation of an updated block back to the initiator. Optical-memory devices. Value <c>0x2d</c>.
        /// </summary>
        SC_READ_UPDATED_BLOCK = 0x2d,
        /// <summary>
        /// Writes blocks from the initiator then verifies them on the medium (10-byte CDB). Direct-access devices. Value <c>0x2e</c>.
        /// </summary>
        SC_WRITE_AND_VERIFY_10 = 0x2e,
        /// <summary>
        /// Verifies blocks on the medium (10-byte CDB), optionally byte-comparing against transferred data. Direct-access devices. Value <c>0x2f</c>.
        /// </summary>
        SC_VERIFY_10 = 0x2f,
        /// <summary>
        /// Searches the medium for a block whose data is greater than the supplied pattern (10-byte CDB). Direct-access (obsolete). Value <c>0x30</c>.
        /// </summary>
        SC_SEARCH_DATA_HIGH_10 = 0x30,
        /// <summary>
        /// Positions an optical/object device to the specified object. Optical devices. Value <c>0x31</c>.
        /// </summary>
        SC_OBJECT_POSITION = 0x31,
        /// <summary>
        /// Searches the medium for a block whose data equals the supplied pattern (10-byte CDB). Direct-access (obsolete). Value <c>0x31</c>.
        /// </summary>
        SC_SEARCH_DATA_EQUAL_10 = 0x31,
        /// <summary>
        /// Searches the medium for a block whose data is less than the supplied pattern (10-byte CDB). Direct-access (obsolete). Value <c>0x32</c>.
        /// </summary>
        SC_SEARCH_DATA_LOW_10 = 0x32,
        /// <summary>
        /// Defines the logical-block boundaries within which subsequent commands may operate (10-byte CDB). Direct-access (obsolete). Value <c>0x33</c>.
        /// </summary>
        SC_SET_LIMITS_10 = 0x33,
        /// <summary>
        /// Requests the device to pre-read blocks into its cache without returning them to the initiator. Direct-access devices. Value <c>0x34</c>.
        /// </summary>
        SC_PREFETCH = 0x34,
        /// <summary>
        /// Returns the current logical/physical tape position to the initiator. Sequential-access devices. Value <c>0x34</c>.
        /// </summary>
        SC_READ_POSITION = 0x34,
        /// <summary>
        /// Forces cached write data for the given LBA range to be committed to the medium; no data transfer. Direct-access devices. Value <c>0x35</c>.
        /// </summary>
        SC_SYNCHRONIZE_CACHE = 0x35,
        /// <summary>
        /// Locks or unlocks a range of logical blocks in the device cache. Direct-access devices. Value <c>0x36</c>.
        /// </summary>
        SC_LOCK_UNLOCK_CACHE = 0x36,
        /// <summary>
        /// Returns the primary and/or grown defect list to the initiator (10-byte CDB). Direct-access devices. Value <c>0x37</c>.
        /// </summary>
        SC_READ_DEFECT_DATA_10 = 0x37,
        /// <summary>
        /// Scans the medium for written/blank areas and reports their boundaries. Optical/WORM devices. Value <c>0x38</c>.
        /// </summary>
        SC_MEDIUM_SCAN = 0x38,
        /// <summary>
        /// Compares data from two logical units (extended-copy family) without involving the initiator. Optional. Value <c>0x39</c>.
        /// </summary>
        SC_COMPARE = 0x39,
        /// <summary>
        /// As COPY, but the copied data is verified after writing. Optional. Value <c>0x3a</c>.
        /// </summary>
        SC_COPY_AND_VERIFY = 0x3a,
        /// <summary>
        /// Writes data (often microcode or buffer test patterns) into the device's data buffer. Common to most device types. Value <c>0x3b</c>.
        /// </summary>
        SC_WRITE_BUFFER = 0x3b,
        /// <summary>
        /// Reads the device's data buffer (or its descriptor) back to the initiator, mainly for diagnostics. Common to most device types. Value <c>0x3c</c>.
        /// </summary>
        SC_READ_BUFFER = 0x3c,
        /// <summary>
        /// Writes a new generation of a previously written block. Optical-memory devices. Value <c>0x3d</c>.
        /// </summary>
        SC_UPDATE_BLOCK = 0x3d,
        /// <summary>
        /// Reads a block together with its ECC bytes to the initiator for diagnostics. Direct-access devices. Value <c>0x3e</c>.
        /// </summary>
        SC_READ_LONG = 0x3e,
        /// <summary>
        /// Writes a block together with supplied ECC bytes, used to create deliberate defects for testing. Direct-access devices. Value <c>0x3f</c>.
        /// </summary>
        SC_WRITE_LONG = 0x3f,
        /// <summary>
        /// Changes the SCSI protocol level/operating definition the device presents. Common to most device types. Value <c>0x40</c>.
        /// </summary>
        SC_CHANGE_DEFINITION = 0x40,
        /// <summary>
        /// Writes a single block of data repeatedly across a range of LBAs. Direct-access devices. Value <c>0x41</c>.
        /// </summary>
        SC_WRITE_SAME = 0x41,
        /// <summary>
        /// Returns CD sub-channel data (current audio position, Q sub-channel) to the initiator. CD-ROM devices. Value <c>0x42</c>.
        /// </summary>
        SC_READ_SUB_CHANNEL = 0x42,
        /// <summary>
        /// Returns the CD table of contents, PMA or ATIP information to the initiator. CD-ROM/MMC devices. Value <c>0x43</c>.
        /// </summary>
        SC_READ_TOC_PMA_ATIP = 0x43,
        /// <summary>
        /// Returns the header of the addressed CD block (mode and absolute address) to the initiator. CD-ROM devices. Value <c>0x44</c>.
        /// </summary>
        SC_READ_HEADER = 0x44,
        /// <summary>
        /// Begins audio playback over a range of CD blocks (10-byte CDB); no data transfer to the initiator. CD-ROM devices. Value <c>0x45</c>.
        /// </summary>
        SC_PLAY_AUDIO_10 = 0x45,
        /// <summary>
        /// Returns the supported feature/profile descriptors of an MMC device to the initiator. MMC devices. Value <c>0x46</c>.
        /// </summary>
        SC_GET_CONFIGURATION = 0x46,
        /// <summary>
        /// Begins audio playback between two MSF (minute-second-frame) addresses. CD-ROM devices. Value <c>0x47</c>.
        /// </summary>
        SC_PLAY_AUDIO_MSF = 0x47,
        /// <summary>
        /// Begins audio playback from a starting track/index to an ending track/index. CD-ROM devices (obsolete). Value <c>0x48</c>.
        /// </summary>
        SC_PLAY_AUDIO_TRACK_INDEX = 0x48,
        /// <summary>
        /// Begins audio playback relative to the start of a track (10-byte CDB). CD-ROM devices (obsolete). Value <c>0x49</c>.
        /// </summary>
        SC_PLAY_TRACK_RELATIVE_10 = 0x49,
        /// <summary>
        /// Returns asynchronous event status (media change, etc.) to the initiator. MMC devices. Value <c>0x4a</c>.
        /// </summary>
        SC_GET_EVENT_STATUS_NOTIFICATION = 0x4a,
        /// <summary>
        /// Pauses or resumes an in-progress audio play/scan operation. CD-ROM devices. Value <c>0x4b</c>.
        /// </summary>
        SC_PAUSE_RESUME = 0x4b,
        /// <summary>
        /// Sends log-page parameters (or clears log counters) from the initiator to the device. Common to most device types. Value <c>0x4c</c>.
        /// </summary>
        SC_LOG_SELECT = 0x4c,
        /// <summary>
        /// Returns log-page statistics/counters to the initiator. Common to most device types. Value <c>0x4d</c>.
        /// </summary>
        SC_LOG_SENSE = 0x4d,
        /// <summary>
        /// Stops an audio play or scan operation on a CD. CD-ROM/MMC devices. Value <c>0x4e</c>.
        /// </summary>
        SC_STOP_PLAY_SCAN = 0x4e,
        /// <summary>
        /// Writes data while the device XORs it with existing data, for RAID parity update. Direct-access (storage-array) devices. Value <c>0x50</c>.
        /// </summary>
        SC_XDWRITE = 0x50,
        /// <summary>
        /// Reads a block, XORs it with supplied data and writes the result back, for RAID parity. Direct-access (storage-array) devices. Value <c>0x51</c>.
        /// </summary>
        SC_XPWRITE = 0x51,
        /// <summary>
        /// Returns recordable-disc status and structure to the initiator. MMC devices. Value <c>0x51</c>.
        /// </summary>
        SC_READ_DISC_INFORMATION = 0x51,
        /// <summary>
        /// Returns information about a track or border of a recordable disc to the initiator. MMC devices. Value <c>0x52</c>.
        /// </summary>
        SC_READ_TRACK_INFORMATION = 0x52,
        /// <summary>
        /// Reads back the XOR data generated by a prior XDWRITE. Direct-access (storage-array) devices. Value <c>0x52</c>.
        /// </summary>
        SC_XDREAD = 0x52,
        /// <summary>
        /// Reserves space on a recordable disc for a track to be written later. MMC devices. Value <c>0x53</c>.
        /// </summary>
        SC_RESERVE_TRACK = 0x53,
        /// <summary>
        /// Sends optimum-power-calibration data to a recorder. MMC devices. Value <c>0x54</c>.
        /// </summary>
        SC_SEND_OPC_INFORMATION = 0x54,
        /// <summary>
        /// Sends mode-page parameters from the initiator to the device using the 10-byte CDB. Common to most device types. Value <c>0x55</c>.
        /// </summary>
        SC_MODE_SELECT_10 = 0x55,
        /// <summary>
        /// Reserves the logical unit (or extents) for the issuing initiator using the 10-byte CDB. Common to most device types. Value <c>0x56</c>.
        /// </summary>
        SC_RESERVE_10 = 0x56,
        /// <summary>
        /// Releases a reservation previously made with RESERVE using the 10-byte CDB. Common to most device types. Value <c>0x57</c>.
        /// </summary>
        SC_RELEASE_10 = 0x57,
        /// <summary>
        /// Repairs a partially-written track on a recordable disc. MMC devices. Value <c>0x58</c>.
        /// </summary>
        SC_REPAIR_TRACK = 0x58,
        /// <summary>
        /// Reads master cue-sheet information from a recorder. MMC devices (obsolete). Value <c>0x59</c>.
        /// </summary>
        SC_READ_MASTER_CUE = 0x59,
        /// <summary>
        /// Returns mode-page parameters to the initiator using the 10-byte CDB. Common to most device types. Value <c>0x5a</c>.
        /// </summary>
        SC_MODE_SENSE_10 = 0x5a,
        /// <summary>
        /// Closes a track, session or border on a recordable disc. MMC devices. Value <c>0x5b</c>.
        /// </summary>
        SC_CLOSE_TRACK_SESSION = 0x5b,
        /// <summary>
        /// Returns the size and free space of a recorder's write buffer to the initiator. MMC devices. Value <c>0x5c</c>.
        /// </summary>
        SC_READ_BUFFER_CAPACITY = 0x5c,
        /// <summary>
        /// Sends a cue sheet describing the disc layout for session-at-once recording. MMC devices. Value <c>0x5d</c>.
        /// </summary>
        SC_SEND_CUE_SHEET = 0x5d,
        /// <summary>
        /// Returns persistent-reservation registration and reservation state to the initiator. Common to most device types. Value <c>0x5e</c>.
        /// </summary>
        SC_PERSISTENT_RESERVE_IN = 0x5e,
        /// <summary>
        /// Registers, reserves, releases or pre-empts persistent reservations from the initiator. Common to most device types. Value <c>0x5f</c>.
        /// </summary>
        SC_PERSISTENT_RESERVE_OUT = 0x5f,
        /// <summary>
        /// Extended XDWRITE (16-byte CDB) for RAID parity-update transfers. Direct-access (storage-array) devices. Value <c>0x80</c>.
        /// </summary>
        SC_XDWRITE_EXTENDED = 0x80,
        /// <summary>
        /// Regenerates data onto a replacement device from the remaining members of a redundancy group. Storage-array devices. Value <c>0x81</c>.
        /// </summary>
        SC_REBUILD = 0x81,
        /// <summary>
        /// Recomputes data from the other members of a redundancy group without writing a replacement. Storage-array devices. Value <c>0x82</c>.
        /// </summary>
        SC_REGENERATE = 0x82,
        /// <summary>
        /// Copies data between multiple source and destination devices under a copy-manager segment descriptor list. Optional, all device types. Value <c>0x83</c>.
        /// </summary>
        SC_EXTENDED_COPY = 0x83,
        /// <summary>
        /// Returns the status/parameters of a prior EXTENDED COPY to the initiator. Optional. Value <c>0x84</c>.
        /// </summary>
        SC_RECEIVE_COPY_RESULTS = 0x84,
        /// <summary>
        /// Returns the list of logical unit numbers accessible through the target to the initiator. Mandatory in SCSI-3. Value <c>0xa0</c>.
        /// </summary>
        SC_REPORT_LUNS = 0xa0,
        /// <summary>
        /// Erases (blanks) all or part of a rewritable CD/DVD. MMC devices. Value <c>0xa1</c>.
        /// </summary>
        SC_BLANK = 0xa1,
        /// <summary>
        /// Sends an event/notification to the device. MMC devices. Value <c>0xa2</c>.
        /// </summary>
        SC_SEND_EVENT = 0xa2,
        /// <summary>
        /// Returns the device's stored identifier to the initiator. Common to most device types. Value <c>0xa3</c>.
        /// </summary>
        SC_REPORT_DEVICE_IDENTIFIER = 0xa3,
        /// <summary>
        /// Sends a copy-protection (CSS/CPRM) key or challenge to the device. DVD/MMC devices. Value <c>0xa3</c>.
        /// </summary>
        SC_SEND_KEY = 0xa3,
        /// <summary>
        /// Returns a copy-protection (CSS/CPRM) key or challenge to the initiator. DVD/MMC devices. Value <c>0xa4</c>.
        /// </summary>
        SC_REPORT_KEY = 0xa4,
        /// <summary>
        /// Stores a device identifier supplied by the initiator. Common to most device types. Value <c>0xa4</c>.
        /// </summary>
        SC_SET_DEVICE_IDENTIFIER = 0xa4,
        /// <summary>
        /// Begins audio playback over a range of CD blocks (12-byte CDB). CD-ROM devices (obsolete). Value <c>0xa5</c>.
        /// </summary>
        SC_PLAY_AUDIO_12 = 0xa5,
        /// <summary>
        /// Loads or unloads medium in a changer-attached drive. Medium-changer devices. Value <c>0xa6</c>.
        /// </summary>
        SC_LOAD_UNLOAD_MEDIUM = 0xa6,
        /// <summary>
        /// Moves medium between elements of a changer attached to this device. Medium-changer devices. Value <c>0xa7</c>.
        /// </summary>
        SC_MOVE_MEDIUM_ATTACHED = 0xa7,
        /// <summary>
        /// Sets the read-ahead/cache position hint for the device. Direct-access devices (obsolete). Value <c>0xa7</c>.
        /// </summary>
        SC_SET_READ_AHEAD = 0xa7,
        /// <summary>
        /// Transfers logical blocks to the initiator using the 12-byte CDB (32-bit LBA, 32-bit length). Direct-access devices. Value <c>0xa8</c>.
        /// </summary>
        SC_READ_12 = 0xa8,
        /// <summary>
        /// Begins audio playback relative to the start of a track (12-byte CDB). CD-ROM devices (obsolete). Value <c>0xa9</c>.
        /// </summary>
        SC_PLAY_RELATIVE_12 = 0xa9,
        /// <summary>
        /// Transfers logical blocks from the initiator using the 12-byte CDB (32-bit LBA, 32-bit length). Direct-access devices. Value <c>0xaa</c>.
        /// </summary>
        SC_WRITE_12 = 0xaa,
        /// <summary>
        /// Erases blocks starting at a 32-bit LBA (12-byte CDB). Optical devices. Value <c>0xac</c>.
        /// </summary>
        SC_ERASE_12 = 0xac,
        /// <summary>
        /// Returns performance and write-speed descriptors of an MMC device to the initiator. MMC devices. Value <c>0xac</c>.
        /// </summary>
        SC_GET_PERFORMANCE = 0xac,
        /// <summary>
        /// Returns physical/format structure data of a DVD to the initiator. DVD/MMC devices. Value <c>0xad</c>.
        /// </summary>
        SC_READ_DVD_STRUCTURE = 0xad,
        /// <summary>
        /// Writes blocks from the initiator then verifies them on the medium (12-byte CDB). Direct-access devices. Value <c>0xae</c>.
        /// </summary>
        SC_WRITE_AND_VERIFY_12 = 0xae,
        /// <summary>
        /// Verifies blocks on the medium (12-byte CDB), optionally byte-comparing against transferred data. Direct-access devices. Value <c>0xaf</c>.
        /// </summary>
        SC_VERIFY_12 = 0xaf,
        /// <summary>
        /// Searches the medium for a block whose data is greater than the supplied pattern (12-byte CDB). Direct-access (obsolete). Value <c>0xb0</c>.
        /// </summary>
        SC_SEARCH_DATA_HIGH_12 = 0xb0,
        /// <summary>
        /// Searches the medium for a block whose data equals the supplied pattern (12-byte CDB). Direct-access (obsolete). Value <c>0xb1</c>.
        /// </summary>
        SC_SEARCH_DATA_EQUAL_12 = 0xb1,
        /// <summary>
        /// Searches the medium for a block whose data is less than the supplied pattern (12-byte CDB). Direct-access (obsolete). Value <c>0xb2</c>.
        /// </summary>
        SC_SEARCH_DATA_LOW_12 = 0xb2,
        /// <summary>
        /// Defines the logical-block boundaries within which subsequent commands may operate (12-byte CDB). Direct-access (obsolete). Value <c>0xb3</c>.
        /// </summary>
        SC_SET_LIMITS_12 = 0xb3,
        /// <summary>
        /// Returns the status of elements in a changer attached to this device. Medium-changer devices. Value <c>0xb4</c>.
        /// </summary>
        SC_READ_ELEMENT_STATUS_ATTACHED = 0xb4,
        /// <summary>
        /// Sets streaming performance parameters for real-time read/write. MMC devices. Value <c>0xb6</c>.
        /// </summary>
        SC_SET_STREAMING = 0xb6,
        /// <summary>
        /// Returns the primary and/or grown defect list to the initiator (12-byte CDB). Direct-access devices. Value <c>0xb7</c>.
        /// </summary>
        SC_READ_DEFECT_DATA_12 = 0xb7,
        /// <summary>
        /// Reads CD sectors addressed by MSF range, returning user data and selected sub-data. CD-ROM/MMC devices. Value <c>0xb9</c>.
        /// </summary>
        SC_READ_CD_MSF = 0xb9,
        /// <summary>
        /// Performs a fast audio scan (forward/back) on an MMC device. MMC devices. Value <c>0xba</c>.
        /// </summary>
        SC_SCAN_MMC = 0xba,
        /// <summary>
        /// Sets the rotational/read speed of a CD/DVD drive. MMC devices. Value <c>0xbb</c>.
        /// </summary>
        SC_SET_CD_SPEED = 0xbb,
        /// <summary>
        /// Begins CD audio playback (12-byte CDB). CD-ROM devices (obsolete). Value <c>0xbc</c>.
        /// </summary>
        SC_PLAY_CD = 0xbc,
        /// <summary>
        /// Returns the state of the drive's changer/loading mechanism to the initiator. MMC devices. Value <c>0xbd</c>.
        /// </summary>
        SC_MECHANISM_STATUS = 0xbd,
        /// <summary>
        /// Reads CD sectors by LBA, returning user data plus selectable headers/sub-channel/C2 data. CD-ROM/MMC devices. Value <c>0xbe</c>.
        /// </summary>
        SC_READ_CD = 0xbe,
        /// <summary>
        /// Sends DVD format/structure data (e.g. for recordable DVD) to the device. DVD/MMC devices. Value <c>0xbf</c>.
        /// </summary>
        SC_SEND_DVD_STRUCTURE = 0xbf
    };

    /// <summary>
    /// SCSI parallel-bus control signal bit flags and the derived bus-phase encodings.
    /// </summary>
    /// <remarks>
    /// The first nine values are the physical control lines; the S_PHASE_* values combine MSG, C/D and I/O to name the eight information-transfer phases.
    /// </remarks>
    public enum SCSIControl : uint
    {

        /// <summary>
        /// I/O (INPUT=1 OR OUTPUT=0): Driven by the Target to indicate the Bus Phase. In general,
        /// I/O indicates the bus information transfer direction.
        /// I/O also determines SELECTION and RESELECTION phases.
        ///
        /// "True/Asserted" indicates the direction is from the Target to the Initiator
        /// </summary>
        S_INP = 0x0001,

        /// <summary>
        /// C/D (COMMAND OR DATA): Driven by the Target to indicate the Bus Phase. In general,
        /// indicates whether data is being transfered or "other information" (COMMAND, STATUS, or MESSAGE).
        ///
        /// "True/Asserted" indicates other information is being transferred. 
        /// </summary>
        S_CTL = 0x0002,

        /// <summary>
        /// MSG (MESSAGE): driven by the target during the MESSAGE phase to indicate whether the information being transferred is a message rather than command, data or status. Value <c>0x0004</c>.
        /// </summary>
        S_MSG = 0x0004,

        /// <summary>
        /// BSY (BUSY): asserted to show the bus is in use; also driven by devices during ARBITRATION to contend for the bus. Value <c>0x0008</c>.
        /// </summary>
        S_BSY = 0x0008,

        /// <summary>
        /// SEL (SELECT DEVICE): Driven by:
        ///		* an Initiator to select a Target
        ///		* a Target to reselect an Initiator.
        ///
        /// (OR-tied: SEL is not actively driven false)
        /// </summary>
        S_SEL = 0x0010,

        /// <summary>
        /// REQ (REQUEST): driven by the target to request a single byte of an information transfer; the REQ/ACK pair forms the asynchronous handshake. Value <c>0x0020</c>.
        /// </summary>
        S_REQ = 0x0020,

        /// <summary>
        /// ACK (ACKNOWLEDGE): driven by the initiator to acknowledge a target REQ during an information-transfer handshake. Value <c>0x0040</c>.
        /// </summary>
        S_ACK = 0x0040,

        /// <summary>
        /// ATN (ATTENTION): driven by the initiator to request that the target enter the MESSAGE OUT phase so the initiator can send a message. Value <c>0x0080</c>.
        /// </summary>
        S_ATN = 0x0080,

        /// <summary>
        /// RST (BUS RESET): Driven by any device to clear all devices from the bus.
        /// May cause "power on reset" type condition on many devices.
        ///
        /// (OR-tied: RST is not actively driven false) 
        /// </summary>
        S_RST = 0x0100,

        /// <summary>
        /// Bit mask covering every defined SCSI control signal. Value <c>0x01ff</c>.
        /// </summary>
        S_ALL = 0x01ff,


        // Helper mappers for combined control signals
        /// <summary>
        /// Phase encoding for DATA OUT (initiator-to-target data): C/D, I/O and MSG all false. Value <c>0</c>.
        /// </summary>
        S_PHASE_DATA_OUT = 0,
        /// <summary>
        /// Phase encoding for DATA IN (target-to-initiator data): only I/O asserted. Value <c>S_INP</c>.
        /// </summary>
        S_PHASE_DATA_IN = S_INP,
        /// <summary>
        /// Phase encoding for the COMMAND phase (initiator sends the CDB): only C/D asserted. Value <c>S_CTL</c>.
        /// </summary>
        S_PHASE_COMMAND = S_CTL,
        /// <summary>
        /// Phase encoding for the STATUS phase (target returns the status byte): C/D and I/O asserted. Value <c>S_CTL | S_INP</c>.
        /// </summary>
        S_PHASE_STATUS = S_CTL | S_INP,
        /// <summary>
        /// Phase encoding for MESSAGE OUT (initiator sends a message): MSG and C/D asserted. Value <c>S_MSG | S_CTL</c>.
        /// </summary>
        S_PHASE_MSG_OUT = S_MSG | S_CTL,
        /// <summary>
        /// Phase encoding for MESSAGE IN (target sends a message): MSG, C/D and I/O asserted. Value <c>S_MSG | S_CTL | S_INP</c>.
        /// </summary>
        S_PHASE_MSG_IN = S_MSG | S_CTL | S_INP,
        /// <summary>
        /// Mask of the three phase-defining signals (MSG, C/D, I/O) used to decode the current bus phase. Value <c>S_MSG | S_CTL | S_INP</c>.
        /// </summary>
        S_PHASE_MASK = S_MSG | S_CTL | S_INP
    };


    /// <summary>
    /// SCSI status byte values returned by a target at command completion.
    /// </summary>
    /// <remarks>
    /// Defined by SAM/SPC; the status byte is delivered during the STATUS phase.
    /// </remarks>
    public enum SCSIStatus : byte
    {
        /// <summary>
        /// Command completed successfully with no error or exceptional condition. Value <c>0x00</c>.
        /// </summary>
        SS_GOOD = 0x00,
        /// <summary>
        /// An error, exception or other condition occurred; the initiator should issue REQUEST SENSE to obtain sense data. Value <c>0x02</c>.
        /// </summary>
        SS_CHECK_CONDITION = 0x02,
        /// <summary>
        /// The requested operation is satisfied (e.g. a SEARCH DATA hit or PREFETCH that fits in cache). Value <c>0x04</c>.
        /// </summary>
        SS_CONDITION_MET = 0x04,
        /// <summary>
        /// The logical unit is temporarily unable to accept a command; the initiator should retry later. Value <c>0x08</c>.
        /// </summary>
        SS_BUSY = 0x08,
        /// <summary>
        /// Intermediate GOOD status returned for a command in a linked chain that completed successfully. Value <c>0x10</c>.
        /// </summary>
        SS_INT_GOOD = 0x10,
        /// <summary>
        /// Intermediate CONDITION MET status for a linked command whose condition was satisfied. Value <c>0x14</c>.
        /// </summary>
        SS_INT_CONDITION_MET = 0x14,
        /// <summary>
        /// The logical unit or an extent is reserved by another initiator, so the command cannot run (RESERVATION CONFLICT). Value <c>0x18</c>.
        /// </summary>
        SS_RESV_CONFLICT = 0x18,
        /// <summary>
        /// The command was terminated by a TERMINATE I/O PROCESS message before normal completion. Value <c>0x22</c>.
        /// </summary>
        SS_TERMINATED = 0x22,
        /// <summary>
        /// The command queue for the logical unit is full and the tagged command was not accepted; retry later. Value <c>0x28</c>.
        /// </summary>
        SS_QUEUE_FULL = 0x28
    };

    /// <summary>
    /// SCSI sense keys - the top-level error/condition class in the sense data.
    /// </summary>
    /// <remarks>
    /// Returned in byte 2 of the sense data (SPC) and qualified further by the additional sense code/qualifier.
    /// </remarks>
    public enum SCSISenseKeys : byte
    {
        /// <summary>
        /// No specific sense information; usually GOOD completion, or a filemark/EOM with no error. Value <c>0x00</c>.
        /// </summary>
        SK_NO_SENSE = 0x00,
        /// <summary>
        /// The command succeeded but only after the device performed error recovery (retries, ECC, reallocation). Value <c>0x01</c>.
        /// </summary>
        SK_RECOVERED_ERROR = 0x01,
        /// <summary>
        /// The addressed logical unit cannot be accessed yet (spinning up, no medium, format in progress). Value <c>0x02</c>.
        /// </summary>
        SK_NOT_READY = 0x02,
        /// <summary>
        /// A non-recoverable error attributed to a flaw in the medium or recorded data. Value <c>0x03</c>.
        /// </summary>
        SK_MEDIUM_ERROR = 0x03,
        /// <summary>
        /// A non-recoverable hardware failure in the device (controller, mechanism, interface). Value <c>0x04</c>.
        /// </summary>
        SK_HARDWARE_ERROR = 0x04,
        /// <summary>
        /// An illegal parameter in the CDB or parameter list, or an unsupported command. Value <c>0x05</c>.
        /// </summary>
        SK_ILLEGAL_REQUEST = 0x05,
        /// <summary>
        /// A unit-attention condition (reset, medium change, mode-parameters changed) the initiator must acknowledge. Value <c>0x06</c>.
        /// </summary>
        SK_UNIT_ATTENTION = 0x06,
        /// <summary>
        /// Access to the addressed block was denied because the medium or block is write/read protected. Value <c>0x07</c>.
        /// </summary>
        SK_DATA_PROTECT = 0x07,
        /// <summary>
        /// A blank (unwritten) region was encountered during read or a write found unexpected non-blank data (sequential/optical). Value <c>0x08</c>.
        /// </summary>
        SK_BLANK_CHECK = 0x08,
        /// <summary>
        /// Vendor-specific sense condition. Value <c>0x09</c>.
        /// </summary>
        SK_VENDOR_SPECIFIC = 0x09,
        /// <summary>
        /// A COPY, COMPARE or COPY AND VERIFY command was aborted; sense data localises the failing segment. Value <c>0x0a</c>.
        /// </summary>
        SK_COPY_ABORTED = 0x0a,
        /// <summary>
        /// The target aborted the command; the initiator may be able to recover by retrying. Value <c>0x0b</c>.
        /// </summary>
        SK_ABORTED_COMMAND = 0x0b,
        /// <summary>
        /// A SEARCH DATA comparison reported an EQUAL match. Value <c>0x0c</c>.
        /// </summary>
        SK_EQUAL = 0x0c,
        /// <summary>
        /// A buffered write reached the end of the medium with data still unwritten (volume overflow). Value <c>0x0d</c>.
        /// </summary>
        SK_VOLUME_OVERFLOW = 0x0d,
        /// <summary>
        /// Source and read-back data did not match during a VERIFY/COMPARE byte-compare operation. Value <c>0x0e</c>.
        /// </summary>
        SK_MISCOMPARE = 0x0e,
        /// <summary>
        /// Reserved/obsolete sense key value reported as COMPLETED. Value <c>0x0f</c>.
        /// </summary>
        SK_COMPLETED = 0x0f
    };

    // SCSI SPACE type codes; SCSI-2 table 189
    /// <summary>
    /// SPACE command code values selecting what a sequential-access device positions over.
    /// </summary>
    /// <remarks>
    /// SCSI-2 SSC, table 189.
    /// </remarks>
    public enum SCSISpace : byte
    {
        /// <summary>
        /// SPACE over logical blocks (records) on a sequential-access device. Value <c>0x00</c>.
        /// </summary>
        STC_BLOCKS = 0x00,
        /// <summary>
        /// SPACE over filemarks on a sequential-access device. Value <c>0x01</c>.
        /// </summary>
        STC_FILEMARKS = 0x01,
        /// <summary>
        /// SPACE forward to a run of consecutive filemarks (end-of-data style positioning). Value <c>0x02</c>.
        /// </summary>
        STC_SEQUENTIAL_FILEMARKS = 0x02,
        /// <summary>
        /// SPACE to the end-of-data position on the medium. Value <c>0x03</c>.
        /// </summary>
        STC_END_OF_DATA = 0x03,
        /// <summary>
        /// SPACE over setmarks (groups of filemarks) on a sequential-access device. Value <c>0x04</c>.
        /// </summary>
        STC_SETMARKS = 0x04,
        /// <summary>
        /// SPACE forward to a run of consecutive setmarks. Value <c>0x05</c>.
        /// </summary>
        STC_SEQUENTIAL_SETMARKS = 0x05
    };

    // SCSI MODE SENSE page controls; SCSI-2 table 55
    /// <summary>
    /// MODE SENSE page-control (PC) field values selecting which copy of the mode parameters is returned.
    /// </summary>
    /// <remarks>
    /// SCSI-2 SPC, table 55.
    /// </remarks>
    public enum SCSIModeSense : byte
    {
        /// <summary>
        /// MODE SENSE PC field selecting the currently active mode-page parameter values. Value <c>0x00</c>.
        /// </summary>
        SPC_CURRENT_VALUES = 0x00,
        /// <summary>
        /// MODE SENSE PC field selecting a bit-mask of which parameters are changeable. Value <c>0x01</c>.
        /// </summary>
        SPC_CHANGEABLE_VALUES = 0x01,
        /// <summary>
        /// MODE SENSE PC field selecting the manufacturer default parameter values. Value <c>0x02</c>.
        /// </summary>
        SPC_DEFAULT_VALUES = 0x02,
        /// <summary>
        /// MODE SENSE PC field selecting the saved (non-volatile) parameter values. Value <c>0x03</c>.
        /// </summary>
        SPC_SAVED_VALUES = 0x03
    };

    // SCSI MODE SELECT/SENSE page codes; SCSI-2 tables 95, 155, 199, 216, 267, 296, 324, 350, 363; extra SCSI-3 codes from "The SCSI Bench Reference"
    /// <summary>
    /// MODE SELECT / MODE SENSE page codes identifying the mode page being read or written.
    /// </summary>
    /// <remarks>
    /// SCSI-2 SPC and device-class standards; some codes are shared between device types.
    /// </remarks>
    public enum SCSIModeSelectSense : byte
    {
        /// <summary>
        /// Vendor Specific. Value <c>0x00</c>.
        /// </summary>
        SPC_VENDOR_SPECIFIC = 0x00,
        /// <summary>
        /// Read Write Error Recovery Page. Value <c>0x01</c>.
        /// </summary>
        SPC_READ_WRITE_ERROR_RECOVERY_PAGE = 0x01,
        /// <summary>
        /// Read Error Recovery Page. Value <c>0x01</c>.
        /// </summary>
        SPC_READ_ERROR_RECOVERY_PAGE = 0x01,
        /// <summary>
        /// Disconnect Reconnect Page. Value <c>0x02</c>.
        /// </summary>
        SPC_DISCONNECT_RECONNECT_PAGE = 0x02,
        /// <summary>
        /// Format Device Page. Value <c>0x03</c>.
        /// </summary>
        SPC_FORMAT_DEVICE_PAGE = 0x03,
        /// <summary>
        /// Parallel Printer Interface Page. Value <c>0x03</c>.
        /// </summary>
        SPC_PARALLEL_PRINTER_INTERFACE_PAGE = 0x03,
        /// <summary>
        /// Measurement Units Page. Value <c>0x03</c>.
        /// </summary>
        SPC_MEASUREMENT_UNITS_PAGE = 0x03,
        /// <summary>
        /// Rigid Disk Geometry Page. Value <c>0x04</c>.
        /// </summary>
        SPC_RIGID_DISK_GEOMETRY_PAGE = 0x04,
        /// <summary>
        /// Serial Printer Interface Page. Value <c>0x04</c>.
        /// </summary>
        SPC_SERIAL_PRINTER_INTERFACE_PAGE = 0x04,
        /// <summary>
        /// Flexible Disk Page. Value <c>0x05</c>.
        /// </summary>
        SPC_FLEXIBLE_DISK_PAGE = 0x05,
        /// <summary>
        /// Printer Options Page. Value <c>0x05</c>.
        /// </summary>
        SPC_PRINTER_OPTIONS_PAGE = 0x05,
        /// <summary>
        /// Optical Memory Page. Value <c>0x06</c>.
        /// </summary>
        SPC_OPTICAL_MEMORY_PAGE = 0x06,
        /// <summary>
        /// Verify Error Recovery Page. Value <c>0x07</c>.
        /// </summary>
        SPC_VERIFY_ERROR_RECOVERY_PAGE = 0x07,
        /// <summary>
        /// Caching Page. Value <c>0x08</c>.
        /// </summary>
        SPC_CACHING_PAGE = 0x08,
        /// <summary>
        /// Peripheral Device Page. Value <c>0x09</c>.
        /// </summary>
        SPC_PERIPHERAL_DEVICE_PAGE = 0x09,
        /// <summary>
        /// Control Mode Page. Value <c>0x0a</c>.
        /// </summary>
        SPC_CONTROL_MODE_PAGE = 0x0a,
        /// <summary>
        /// Medium Types Supported Page. Value <c>0x0b</c>.
        /// </summary>
        SPC_MEDIUM_TYPES_SUPPORTED_PAGE = 0x0b,
        /// <summary>
        /// Notch And Partition Page. Value <c>0x0c</c>.
        /// </summary>
        SPC_NOTCH_AND_PARTITION_PAGE = 0x0c,
        /// <summary>
        /// Direct Access Power Condition Page. Value <c>0x0d</c>. Note: direct access device only.
        /// </summary>
        SPC_DIRECT_ACCESS_POWER_CONDITION_PAGE = 0x0d, // direct access device only
        /// <summary>
        /// CD ROM Page. Value <c>0x0d</c>.
        /// </summary>
        SPC_CD_ROM_PAGE = 0x0d,
        /// <summary>
        /// CD ROM Audio Control Page. Value <c>0x0e</c>.
        /// </summary>
        SPC_CD_ROM_AUDIO_CONTROL_PAGE = 0x0e,
        /// <summary>
        /// Data Compression Page. Value <c>0x0f</c>.
        /// </summary>
        SPC_DATA_COMPRESSION_PAGE = 0x0f,
        /// <summary>
        /// Xor Control Mode Page. Value <c>0x10</c>.
        /// </summary>
        SPC_XOR_CONTROL_MODE_PAGE = 0x10,
        /// <summary>
        /// Device Configuration Page. Value <c>0x10</c>.
        /// </summary>
        SPC_DEVICE_CONFIGURATION_PAGE = 0x10,
        /// <summary>
        /// Medium Partition Page 1. Value <c>0x11</c>.
        /// </summary>
        SPC_MEDIUM_PARTITION_PAGE_1 = 0x11,
        /// <summary>
        /// Medium Partition Page 2. Value <c>0x12</c>.
        /// </summary>
        SPC_MEDIUM_PARTITION_PAGE_2 = 0x12,
        /// <summary>
        /// Medium Partition Page 3. Value <c>0x13</c>.
        /// </summary>
        SPC_MEDIUM_PARTITION_PAGE_3 = 0x13,
        /// <summary>
        /// Medium Partition Page 4. Value <c>0x14</c>.
        /// </summary>
        SPC_MEDIUM_PARTITION_PAGE_4 = 0x14,
        /// <summary>
        /// Power Condition Page. Value <c>0x1a</c>. Note: all other device types.
        /// </summary>
        SPC_POWER_CONDITION_PAGE = 0x1a, // all other device types
        /// <summary>
        /// Informational Exceptions Control Page. Value <c>0x1c</c>.
        /// </summary>
        SPC_INFORMATIONAL_EXCEPTIONS_CONTROL_PAGE = 0x1c,
        /// <summary>
        /// Element Address Assignment Page. Value <c>0x1d</c>.
        /// </summary>
        SPC_ELEMENT_ADDRESS_ASSIGNMENT_PAGE = 0x1d,
        /// <summary>
        /// Transport Geometry Parameters Page. Value <c>0x1e</c>.
        /// </summary>
        SPC_TRANSPORT_GEOMETRY_PARAMETERS_PAGE = 0x1e,
        /// <summary>
        /// Device Capabilities Page. Value <c>0x1f</c>.
        /// </summary>
        SPC_DEVICE_CAPABILITIES_PAGE = 0x1f,
        /// <summary>
        /// Return All Mode Pages. Value <c>0x3f</c>.
        /// </summary>
        SPC_RETURN_ALL_MODE_PAGES = 0x3f
    };

    // SCSI additional sense codes and additional sense code qualifiers, packaged together as additional qualified sense key codes; SCSI-2 table 71; extra SCSI-3 codes from "The SCSI Bench Reference"
    /// <summary>
    /// Combined additional sense code and additional sense code qualifier (ASC/ASCQ) values.
    /// </summary>
    /// <remarks>
    /// Packed as ((ASC &lt;&lt; 8) | ASCQ); these refine the sense key into a specific condition. SCSI-2 SPC table 71 plus later SCSI-3 additions.
    /// </remarks>
    public enum SCSIAdditionalSenseCodes : uint
    {
        /// <summary>
        /// No Additional Sense Information. Value <c>0x0000</c>.
        /// </summary>
        SKC_NO_ADDITIONAL_SENSE_INFORMATION = 0x0000,
        /// <summary>
        /// Filemark Detected. Value <c>0x0001</c>.
        /// </summary>
        SKC_FILEMARK_DETECTED = 0x0001,
        /// <summary>
        /// End Of Partition Medium Detected. Value <c>0x0002</c>.
        /// </summary>
        SKC_END_OF_PARTITION_MEDIUM_DETECTED = 0x0002,
        /// <summary>
        /// Setmark Detected. Value <c>0x0003</c>.
        /// </summary>
        SKC_SETMARK_DETECTED = 0x0003,
        /// <summary>
        /// Beginning Of Partition Medium Detected. Value <c>0x0004</c>.
        /// </summary>
        SKC_BEGINNING_OF_PARTITION_MEDIUM_DETECTED = 0x0004,
        /// <summary>
        /// End Of Data Detected. Value <c>0x0005</c>.
        /// </summary>
        SKC_END_OF_DATA_DETECTED = 0x0005,
        /// <summary>
        /// I/O Process Terminated. Value <c>0x0006</c>.
        /// </summary>
        SKC_IO_PROCESS_TERMINATED = 0x0006,
        /// <summary>
        /// Audio Play Operation In Progress. Value <c>0x0011</c>.
        /// </summary>
        SKC_AUDIO_PLAY_OPERATION_IN_PROGRESS = 0x0011,
        /// <summary>
        /// Audio Play Operation Paused. Value <c>0x0012</c>.
        /// </summary>
        SKC_AUDIO_PLAY_OPERATION_PAUSED = 0x0012,
        /// <summary>
        /// Audio Play Operation Successfully Completed. Value <c>0x0013</c>.
        /// </summary>
        SKC_AUDIO_PLAY_OPERATION_SUCCESSFULLY_COMPLETED = 0x0013,
        /// <summary>
        /// Audio Play Operation Stopped Due To Error. Value <c>0x0014</c>.
        /// </summary>
        SKC_AUDIO_PLAY_OPERATION_STOPPED_DUE_TO_ERROR = 0x0014,
        /// <summary>
        /// No Current Audio Status To Return. Value <c>0x0015</c>.
        /// </summary>
        SKC_NO_CURRENT_AUDIO_STATUS_TO_RETURN = 0x0015,
        /// <summary>
        /// Operation In Progress. Value <c>0x0016</c>.
        /// </summary>
        SKC_OPERATION_IN_PROGRESS = 0x0016,
        /// <summary>
        /// Cleaning Requested. Value <c>0x0017</c>.
        /// </summary>
        SKC_CLEANING_REQUESTED = 0x0017,
        /// <summary>
        /// No Index Sector Signal. Value <c>0x0100</c>.
        /// </summary>
        SKC_NO_INDEX_SECTOR_SIGNAL = 0x0100,
        /// <summary>
        /// No Seek Complete. Value <c>0x0200</c>.
        /// </summary>
        SKC_NO_SEEK_COMPLETE = 0x0200,
        /// <summary>
        /// Peripheral Device Write Fault. Value <c>0x0300</c>.
        /// </summary>
        SKC_PERIPHERAL_DEVICE_WRITE_FAULT = 0x0300,
        /// <summary>
        /// No Write Current. Value <c>0x0301</c>.
        /// </summary>
        SKC_NO_WRITE_CURRENT = 0x0301,
        /// <summary>
        /// Excessive Write Errors. Value <c>0x0302</c>.
        /// </summary>
        SKC_EXCESSIVE_WRITE_ERRORS = 0x0302,
        /// <summary>
        /// Logical Unit Not Ready Cause Not Reportable. Value <c>0x0400</c>.
        /// </summary>
        SKC_LOGICAL_UNIT_NOT_READY_CAUSE_NOT_REPORTABLE = 0x0400,
        /// <summary>
        /// Logical Unit Is In Process Of Becoming Ready. Value <c>0x0401</c>.
        /// </summary>
        SKC_LOGICAL_UNIT_IS_IN_PROCESS_OF_BECOMING_READY = 0x0401,
        /// <summary>
        /// Logical Unit Not Ready Initializing Command Required. Value <c>0x0402</c>.
        /// </summary>
        SKC_LOGICAL_UNIT_NOT_READY_INITIALIZING_COMMAND_REQUIRED = 0x0402,
        /// <summary>
        /// Logical Unit Not Ready Manual Intervention Required. Value <c>0x0403</c>.
        /// </summary>
        SKC_LOGICAL_UNIT_NOT_READY_MANUAL_INTERVENTION_REQUIRED = 0x0403,
        /// <summary>
        /// Logical Unit Not Ready Format In Progress. Value <c>0x0404</c>.
        /// </summary>
        SKC_LOGICAL_UNIT_NOT_READY_FORMAT_IN_PROGRESS = 0x0404,
        /// <summary>
        /// Logical Unit Not Ready Operation In Progress. Value <c>0x0407</c>.
        /// </summary>
        SKC_LOGICAL_UNIT_NOT_READY_OPERATION_IN_PROGRESS = 0x0407,
        /// <summary>
        /// Logical Unit Does Not Respond To Selection. Value <c>0x0500</c>.
        /// </summary>
        SKC_LOGICAL_UNIT_DOES_NOT_RESPOND_TO_SELECTION = 0x0500,
        /// <summary>
        /// No Reference Position Found. Value <c>0x0600</c>.
        /// </summary>
        SKC_NO_REFERENCE_POSITION_FOUND = 0x0600,
        /// <summary>
        /// Multiple Peripheral Devices Selected. Value <c>0x0700</c>.
        /// </summary>
        SKC_MULTIPLE_PERIPHERAL_DEVICES_SELECTED = 0x0700,
        /// <summary>
        /// Logical Unit Communication Failure. Value <c>0x0800</c>.
        /// </summary>
        SKC_LOGICAL_UNIT_COMMUNICATION_FAILURE = 0x0800,
        /// <summary>
        /// Logical Unit Communication Time Out. Value <c>0x0801</c>.
        /// </summary>
        SKC_LOGICAL_UNIT_COMMUNICATION_TIME_OUT = 0x0801,
        /// <summary>
        /// Logical Unit Communication Parity Error. Value <c>0x0802</c>.
        /// </summary>
        SKC_LOGICAL_UNIT_COMMUNICATION_PARITY_ERROR = 0x0802,
        /// <summary>
        /// Track Following Error. Value <c>0x0900</c>.
        /// </summary>
        SKC_TRACK_FOLLOWING_ERROR = 0x0900,
        /// <summary>
        /// Tracking Servo Failure. Value <c>0x0901</c>.
        /// </summary>
        SKC_TRACKING_SERVO_FAILURE = 0x0901,
        /// <summary>
        /// Focus Servo Failure. Value <c>0x0902</c>.
        /// </summary>
        SKC_FOCUS_SERVO_FAILURE = 0x0902,
        /// <summary>
        /// Spindle Servo Failure. Value <c>0x0903</c>.
        /// </summary>
        SKC_SPINDLE_SERVO_FAILURE = 0x0903,
        /// <summary>
        /// Head Select Fault. Value <c>0x0904</c>.
        /// </summary>
        SKC_HEAD_SELECT_FAULT = 0x0904,
        /// <summary>
        /// Error Log Overflow. Value <c>0x0a00</c>.
        /// </summary>
        SKC_ERROR_LOG_OVERFLOW = 0x0a00,
        /// <summary>
        /// Warning. Value <c>0x0b00</c>.
        /// </summary>
        SKC_WARNING = 0x0b00,
        /// <summary>
        /// Warning Specific Temperature Exceeded. Value <c>0x0b01</c>.
        /// </summary>
        SKC_WARNING_SPECIFIC_TEMPERATURE_EXCEEDED = 0x0b01,
        /// <summary>
        /// Write Error. Value <c>0x0c00</c>.
        /// </summary>
        SKC_WRITE_ERROR = 0x0c00,
        /// <summary>
        /// Write Error Recovered With Auto Reallocation. Value <c>0x0c01</c>.
        /// </summary>
        SKC_WRITE_ERROR_RECOVERED_WITH_AUTO_REALLOCATION = 0x0c01,
        /// <summary>
        /// Write Error Auto Reallocation Failed. Value <c>0x0c02</c>.
        /// </summary>
        SKC_WRITE_ERROR_AUTO_REALLOCATION_FAILED = 0x0c02,
        /// <summary>
        /// Write Error Recommend Reassignment. Value <c>0x0c03</c>.
        /// </summary>
        SKC_WRITE_ERROR_RECOMMEND_REASSIGNMENT = 0x0c03,
        /// <summary>
        /// Compression Check Miscompare Error. Value <c>0x0c04</c>.
        /// </summary>
        SKC_COMPRESSION_CHECK_MISCOMPARE_ERROR = 0x0c04,
        /// <summary>
        /// Data Expansion Occurred During Compression. Value <c>0x0c05</c>.
        /// </summary>
        SKC_DATA_EXPANSION_OCCURRED_DURING_COMPRESSION = 0x0c05,
        /// <summary>
        /// Block Not Compressable. Value <c>0x0c06</c>.
        /// </summary>
        SKC_BLOCK_NOT_COMPRESSABLE = 0x0c06,
        /// <summary>
        /// ID CRC or ECC Error. Value <c>0x1000</c>.
        /// </summary>
        SKC_ID_CRC_OR_ECC_ERROR = 0x1000,
        /// <summary>
        /// Unrecovered Read Error. Value <c>0x1100</c>.
        /// </summary>
        SKC_UNRECOVERED_READ_ERROR = 0x1100,
        /// <summary>
        /// Read Retries Exhausted. Value <c>0x1101</c>.
        /// </summary>
        SKC_READ_RETRIES_EXHAUSTED = 0x1101,
        /// <summary>
        /// Error Too Long To Correct. Value <c>0x1102</c>.
        /// </summary>
        SKC_ERROR_TOO_LONG_TO_CORRECT = 0x1102,
        /// <summary>
        /// Multiple Read Errors. Value <c>0x1103</c>.
        /// </summary>
        SKC_MULTIPLE_READ_ERRORS = 0x1103,
        /// <summary>
        /// Unrecovered Read Error Auto Reallocate Failed. Value <c>0x1104</c>.
        /// </summary>
        SKC_UNRECOVERED_READ_ERROR_AUTO_REALLOCATE_FAILED = 0x1104,
        /// <summary>
        /// L Ec Uncorrectable Error. Value <c>0x1105</c>.
        /// </summary>
        SKC_L_EC_UNCORRECTABLE_ERROR = 0x1105,
        /// <summary>
        /// CIRC Unrecovered Error. Value <c>0x1106</c>.
        /// </summary>
        SKC_CIRC_UNRECOVERED_ERROR = 0x1106,
        /// <summary>
        /// Data Resynchronization Error. Value <c>0x1107</c>.
        /// </summary>
        SKC_DATA_RESYNCHRONIZATION_ERROR = 0x1107,
        /// <summary>
        /// Incomplete Block Read. Value <c>0x1108</c>.
        /// </summary>
        SKC_INCOMPLETE_BLOCK_READ = 0x1108,
        /// <summary>
        /// No Gap Found. Value <c>0x1109</c>.
        /// </summary>
        SKC_NO_GAP_FOUND = 0x1109,
        /// <summary>
        /// Miscorrected Error. Value <c>0x110a</c>.
        /// </summary>
        SKC_MISCORRECTED_ERROR = 0x110a,
        /// <summary>
        /// Unrecovered Read Error Recommend Reassignment. Value <c>0x110b</c>.
        /// </summary>
        SKC_UNRECOVERED_READ_ERROR_RECOMMEND_REASSIGNMENT = 0x110b,
        /// <summary>
        /// Unrecovered Read Error Recommend Rewrite. Value <c>0x110c</c>.
        /// </summary>
        SKC_UNRECOVERED_READ_ERROR_RECOMMEND_REWRITE = 0x110c,
        /// <summary>
        /// Decompression CRC Error. Value <c>0x110d</c>.
        /// </summary>
        SKC_DECOMPRESSION_CRC_ERROR = 0x110d,
        /// <summary>
        /// Cannot Decompress Using Declared Algorithm. Value <c>0x100e</c>.
        /// </summary>
        SKC_CANNOT_DECOMPRESS_USING_DECLARED_ALGORITHM = 0x100e,
        /// <summary>
        /// Address Mark Not Found For ID Field. Value <c>0x1200</c>.
        /// </summary>
        SKC_ADDRESS_MARK_NOT_FOUND_FOR_ID_FIELD = 0x1200,
        /// <summary>
        /// Address Mark Not Found For Data Field. Value <c>0x1300</c>.
        /// </summary>
        SKC_ADDRESS_MARK_NOT_FOUND_FOR_DATA_FIELD = 0x1300,
        /// <summary>
        /// Recorded Entity Not Found. Value <c>0x1400</c>.
        /// </summary>
        SKC_RECORDED_ENTITY_NOT_FOUND = 0x1400,
        /// <summary>
        /// Record Not Found. Value <c>0x1401</c>.
        /// </summary>
        SKC_RECORD_NOT_FOUND = 0x1401,
        /// <summary>
        /// Filemark or Setmark Not Found. Value <c>0x1402</c>.
        /// </summary>
        SKC_FILEMARK_OR_SETMARK_NOT_FOUND = 0x1402,
        /// <summary>
        /// End Of Data Not Found. Value <c>0x1403</c>.
        /// </summary>
        SKC_END_OF_DATA_NOT_FOUND = 0x1403,
        /// <summary>
        /// Block Sequence Error. Value <c>0x1404</c>.
        /// </summary>
        SKC_BLOCK_SEQUENCE_ERROR = 0x1404,
        /// <summary>
        /// Record Not Found Recommend Reassignment. Value <c>0x1405</c>.
        /// </summary>
        SKC_RECORD_NOT_FOUND_RECOMMEND_REASSIGNMENT = 0x1405,
        /// <summary>
        /// Record Not Found Data Auto Reallocated. Value <c>0x1406</c>.
        /// </summary>
        SKC_RECORD_NOT_FOUND_DATA_AUTO_REALLOCATED = 0x1406,
        /// <summary>
        /// Random Positioning Error. Value <c>0x1500</c>.
        /// </summary>
        SKC_RANDOM_POSITIONING_ERROR = 0x1500,
        /// <summary>
        /// Mechanical Positioning Error. Value <c>0x1501</c>.
        /// </summary>
        SKC_MECHANICAL_POSITIONING_ERROR = 0x1501,
        /// <summary>
        /// Positioning Error Detected By Read Of Medium. Value <c>0x1502</c>.
        /// </summary>
        SKC_POSITIONING_ERROR_DETECTED_BY_READ_OF_MEDIUM = 0x1502,
        /// <summary>
        /// Data Synchronization Mark Error. Value <c>0x1600</c>.
        /// </summary>
        SKC_DATA_SYNCHRONIZATION_MARK_ERROR = 0x1600,
        /// <summary>
        /// Data Synchronization Error Data Rewritten. Value <c>0x1601</c>.
        /// </summary>
        SKC_DATA_SYNCHRONIZATION_ERROR_DATA_REWRITTEN = 0x1601,
        /// <summary>
        /// Data Synchronization Error Recommend Rewrite. Value <c>0x1602</c>.
        /// </summary>
        SKC_DATA_SYNCHRONIZATION_ERROR_RECOMMEND_REWRITE = 0x1602,
        /// <summary>
        /// Data Synchronization Error Data Auto Reallocated. Value <c>0x1603</c>.
        /// </summary>
        SKC_DATA_SYNCHRONIZATION_ERROR_DATA_AUTO_REALLOCATED = 0x1603,
        /// <summary>
        /// Data Synchronization Error Recommend Reassignment. Value <c>0x1604</c>.
        /// </summary>
        SKC_DATA_SYNCHRONIZATION_ERROR_RECOMMEND_REASSIGNMENT = 0x1604,
        /// <summary>
        /// Recovered Data With No Error Correction Applied. Value <c>0x1700</c>.
        /// </summary>
        SKC_RECOVERED_DATA_WITH_NO_ERROR_CORRECTION_APPLIED = 0x1700,
        /// <summary>
        /// Recovered Data With Retries. Value <c>0x1701</c>.
        /// </summary>
        SKC_RECOVERED_DATA_WITH_RETRIES = 0x1701,
        /// <summary>
        /// Recovered Data With Positive Head Offset. Value <c>0x1702</c>.
        /// </summary>
        SKC_RECOVERED_DATA_WITH_POSITIVE_HEAD_OFFSET = 0x1702,
        /// <summary>
        /// Recovered Data With Negative Head Offset. Value <c>0x1703</c>.
        /// </summary>
        SKC_RECOVERED_DATA_WITH_NEGATIVE_HEAD_OFFSET = 0x1703,
        /// <summary>
        /// Recovered Data With Retries And or CIRC Applied. Value <c>0x1704</c>.
        /// </summary>
        SKC_RECOVERED_DATA_WITH_RETRIES_AND_OR_CIRC_APPLIED = 0x1704,
        /// <summary>
        /// Recovered Data Using Previous Sector ID. Value <c>0x1705</c>.
        /// </summary>
        SKC_RECOVERED_DATA_USING_PREVIOUS_SECTOR_ID = 0x1705,
        /// <summary>
        /// Recovered Data Without ECC Data Auto Reallocated. Value <c>0x1706</c>.
        /// </summary>
        SKC_RECOVERED_DATA_WITHOUT_ECC_DATA_AUTO_REALLOCATED = 0x1706,
        /// <summary>
        /// Recovered Data Without ECC Recommend Reassignment. Value <c>0x1707</c>.
        /// </summary>
        SKC_RECOVERED_DATA_WITHOUT_ECC_RECOMMEND_REASSIGNMENT = 0x1707,
        /// <summary>
        /// Recovered Data Without ECC Recommend Rewrite. Value <c>0x1708</c>.
        /// </summary>
        SKC_RECOVERED_DATA_WITHOUT_ECC_RECOMMEND_REWRITE = 0x1708,
        /// <summary>
        /// Recovered Data Without ECC Data Rewritten. Value <c>0x1809</c>.
        /// </summary>
        SKC_RECOVERED_DATA_WITHOUT_ECC_DATA_REWRITTEN = 0x1809,
        /// <summary>
        /// Recovered Data With Error Correction Applied. Value <c>0x1800</c>.
        /// </summary>
        SKC_RECOVERED_DATA_WITH_ERROR_CORRECTION_APPLIED = 0x1800,
        /// <summary>
        /// Recovered Data With Error Correction Retries Applied. Value <c>0x1801</c>.
        /// </summary>
        SKC_RECOVERED_DATA_WITH_ERROR_CORRECTION_RETRIES_APPLIED = 0x1801,
        /// <summary>
        /// Recovered Data Data Auto Reallocated. Value <c>0x1802</c>.
        /// </summary>
        SKC_RECOVERED_DATA_DATA_AUTO_REALLOCATED = 0x1802,
        /// <summary>
        /// Recovered Data With CIRC. Value <c>0x1803</c>.
        /// </summary>
        SKC_RECOVERED_DATA_WITH_CIRC = 0x1803,
        /// <summary>
        /// Recovered Data With L Ec. Value <c>0x1804</c>.
        /// </summary>
        SKC_RECOVERED_DATA_WITH_L_EC = 0x1804,
        /// <summary>
        /// Recovered Data Recommend Reassignment. Value <c>0x1805</c>.
        /// </summary>
        SKC_RECOVERED_DATA_RECOMMEND_REASSIGNMENT = 0x1805,
        /// <summary>
        /// Recovered Data Recommend Rewrite. Value <c>0x1806</c>.
        /// </summary>
        SKC_RECOVERED_DATA_RECOMMEND_REWRITE = 0x1806,
        /// <summary>
        /// Recovered Data With ECC Data Rewritten. Value <c>0x1807</c>.
        /// </summary>
        SKC_RECOVERED_DATA_WITH_ECC_DATA_REWRITTEN = 0x1807,
        /// <summary>
        /// Defect List Error. Value <c>0x1900</c>.
        /// </summary>
        SKC_DEFECT_LIST_ERROR = 0x1900,
        /// <summary>
        /// Defect List Not Available. Value <c>0x1901</c>.
        /// </summary>
        SKC_DEFECT_LIST_NOT_AVAILABLE = 0x1901,
        /// <summary>
        /// Defect List Error In Primary List. Value <c>0x1902</c>.
        /// </summary>
        SKC_DEFECT_LIST_ERROR_IN_PRIMARY_LIST = 0x1902,
        /// <summary>
        /// Defect List Error In Grown List. Value <c>0x1903</c>.
        /// </summary>
        SKC_DEFECT_LIST_ERROR_IN_GROWN_LIST = 0x1903,
        /// <summary>
        /// Parameter List Length Error. Value <c>0x1a00</c>.
        /// </summary>
        SKC_PARAMETER_LIST_LENGTH_ERROR = 0x1a00,
        /// <summary>
        /// Synchronous Data Transfer Error. Value <c>0x1b00</c>.
        /// </summary>
        SKC_SYNCHRONOUS_DATA_TRANSFER_ERROR = 0x1b00,
        /// <summary>
        /// Defect List Not Found. Value <c>0x1c00</c>.
        /// </summary>
        SKC_DEFECT_LIST_NOT_FOUND = 0x1c00,
        /// <summary>
        /// Primary Defect List Not Found. Value <c>0x1c01</c>.
        /// </summary>
        SKC_PRIMARY_DEFECT_LIST_NOT_FOUND = 0x1c01,
        /// <summary>
        /// Grown Defect List Not Found. Value <c>0x1c02</c>.
        /// </summary>
        SKC_GROWN_DEFECT_LIST_NOT_FOUND = 0x1c02,
        /// <summary>
        /// Miscompare During Verify Operation. Value <c>0x1d00</c>.
        /// </summary>
        SKC_MISCOMPARE_DURING_VERIFY_OPERATION = 0x1d00,
        /// <summary>
        /// Recovered ID With ECC Correction. Value <c>0x1e00</c>.
        /// </summary>
        SKC_RECOVERED_ID_WITH_ECC_CORRECTION = 0x1e00,
        /// <summary>
        /// Partial Defect List Transfer. Value <c>0x1f00</c>.
        /// </summary>
        SKC_PARTIAL_DEFECT_LIST_TRANSFER = 0x1f00,
        /// <summary>
        /// Invalid Command Operation Code. Value <c>0x2000</c>.
        /// </summary>
        SKC_INVALID_COMMAND_OPERATION_CODE = 0x2000,
        /// <summary>
        /// Logical Block Address Out Of Range. Value <c>0x2100</c>.
        /// </summary>
        SKC_LOGICAL_BLOCK_ADDRESS_OUT_OF_RANGE = 0x2100,
        /// <summary>
        /// Invalid Element Address. Value <c>0x2101</c>.
        /// </summary>
        SKC_INVALID_ELEMENT_ADDRESS = 0x2101,
        /// <summary>
        /// Illegal Function. Value <c>0x2200</c>. Note: "should use 0x2000, 0x2400, or 0x2600".
        /// </summary>
        SKC_ILLEGAL_FUNCTION = 0x2200, // "should use 0x2000, 0x2400, or 0x2600"
        /// <summary>
        /// Invalid Field In CDB. Value <c>0x2400</c>.
        /// </summary>
        SKC_INVALID_FIELD_IN_CDB = 0x2400,
        /// <summary>
        /// Logical Unit Not Supported. Value <c>0x2500</c>.
        /// </summary>
        SKC_LOGICAL_UNIT_NOT_SUPPORTED = 0x2500,
        /// <summary>
        /// Invalid Field In Parameter List. Value <c>0x2600</c>.
        /// </summary>
        SKC_INVALID_FIELD_IN_PARAMETER_LIST = 0x2600,
        /// <summary>
        /// Parameter Not Supported. Value <c>0x2601</c>.
        /// </summary>
        SKC_PARAMETER_NOT_SUPPORTED = 0x2601,
        /// <summary>
        /// Parameter Value Invalid. Value <c>0x2602</c>.
        /// </summary>
        SKC_PARAMETER_VALUE_INVALID = 0x2602,
        /// <summary>
        /// Threshold Parameters Not Supported. Value <c>0x2603</c>.
        /// </summary>
        SKC_THRESHOLD_PARAMETERS_NOT_SUPPORTED = 0x2603,
        /// <summary>
        /// Invalid Release Of Active Persistent Reservation. Value <c>0x2604</c>.
        /// </summary>
        SKC_INVALID_RELEASE_OF_ACTIVE_PERSISTENT_RESERVATION = 0x2604,
        /// <summary>
        /// Write Protected. Value <c>0x2700</c>.
        /// </summary>
        SKC_WRITE_PROTECTED = 0x2700,
        /// <summary>
        /// Not Ready To Ready Transition Medium May Have Changed. Value <c>0x2800</c>.
        /// </summary>
        SKC_NOT_READY_TO_READY_TRANSITION_MEDIUM_MAY_HAVE_CHANGED = 0x2800,
        /// <summary>
        /// Import or Export Element Accessed. Value <c>0x2801</c>.
        /// </summary>
        SKC_IMPORT_OR_EXPORT_ELEMENT_ACCESSED = 0x2801,
        /// <summary>
        /// Power On Reset or Bus Device Reset Occurred. Value <c>0x2900</c>.
        /// </summary>
        SKC_POWER_ON_RESET_OR_BUS_DEVICE_RESET_OCCURRED = 0x2900,
        /// <summary>
        /// Power On Occurred. Value <c>0x2901</c>.
        /// </summary>
        SKC_POWER_ON_OCCURRED = 0x2901,
        /// <summary>
        /// SCSI Bus Reset Occurred. Value <c>0x2902</c>.
        /// </summary>
        SKC_SCSI_BUS_RESET_OCCURRED = 0x2902,
        /// <summary>
        /// SCSI Bus Device Reset Function Occurred. Value <c>0x2903</c>.
        /// </summary>
        SKC_SCSI_BUS_DEVICE_RESET_FUNCTION_OCCURRED = 0x2903,
        /// <summary>
        /// Parameters Changed. Value <c>0x2a00</c>.
        /// </summary>
        SKC_PARAMETERS_CHANGED = 0x2a00,
        /// <summary>
        /// Mode Parameters Changed. Value <c>0x2a01</c>.
        /// </summary>
        SKC_MODE_PARAMETERS_CHANGED = 0x2a01,
        /// <summary>
        /// Log Parameters Changed. Value <c>0x2a02</c>.
        /// </summary>
        SKC_LOG_PARAMETERS_CHANGED = 0x2a02,
        /// <summary>
        /// Reservations Preempted. Value <c>0x2a03</c>.
        /// </summary>
        SKC_RESERVATIONS_PREEMPTED = 0x2a03,
        /// <summary>
        /// Copy Cannot Execute Since Host Cannot Disconnect. Value <c>0x2b00</c>.
        /// </summary>
        SKC_COPY_CANNOT_EXECUTE_SINCE_HOST_CANNOT_DISCONNECT = 0x2b00,
        /// <summary>
        /// Command Sequence Error. Value <c>0x2c00</c>.
        /// </summary>
        SKC_COMMAND_SEQUENCE_ERROR = 0x2c00,
        /// <summary>
        /// Too Many Windows Specified. Value <c>0x2c01</c>.
        /// </summary>
        SKC_TOO_MANY_WINDOWS_SPECIFIED = 0x2c01,
        /// <summary>
        /// Invalid Combination Of Windows Specified. Value <c>0x2c02</c>.
        /// </summary>
        SKC_INVALID_COMBINATION_OF_WINDOWS_SPECIFIED = 0x2c02,
        /// <summary>
        /// Overwrite Error On Update In Place. Value <c>0x2d00</c>.
        /// </summary>
        SKC_OVERWRITE_ERROR_ON_UPDATE_IN_PLACE = 0x2d00,
        /// <summary>
        /// Commands Cleared By Another Initiator. Value <c>0x2f00</c>.
        /// </summary>
        SKC_COMMANDS_CLEARED_BY_ANOTHER_INITIATOR = 0x2f00,
        /// <summary>
        /// Incompatible Medium Installed. Value <c>0x3000</c>.
        /// </summary>
        SKC_INCOMPATIBLE_MEDIUM_INSTALLED = 0x3000,
        /// <summary>
        /// Cannot Read Medium Unknown Format. Value <c>0x3001</c>.
        /// </summary>
        SKC_CANNOT_READ_MEDIUM_UNKNOWN_FORMAT = 0x3001,
        /// <summary>
        /// Cannot Read Medium Incompatible Format. Value <c>0x3002</c>.
        /// </summary>
        SKC_CANNOT_READ_MEDIUM_INCOMPATIBLE_FORMAT = 0x3002,
        /// <summary>
        /// Cleaning Cartridge Installed. Value <c>0x3003</c>.
        /// </summary>
        SKC_CLEANING_CARTRIDGE_INSTALLED = 0x3003,
        /// <summary>
        /// Cannot Write Medium Unknown Format. Value <c>0x3004</c>.
        /// </summary>
        SKC_CANNOT_WRITE_MEDIUM_UNKNOWN_FORMAT = 0x3004,
        /// <summary>
        /// Cannot Write Medium Incompatible Format. Value <c>0x3005</c>.
        /// </summary>
        SKC_CANNOT_WRITE_MEDIUM_INCOMPATIBLE_FORMAT = 0x3005,
        /// <summary>
        /// Cannot Format Medium Incompatible Medium. Value <c>0x3006</c>.
        /// </summary>
        SKC_CANNOT_FORMAT_MEDIUM_INCOMPATIBLE_MEDIUM = 0x3006,
        /// <summary>
        /// Cleaning Failure. Value <c>0x3007</c>.
        /// </summary>
        SKC_CLEANING_FAILURE = 0x3007,
        /// <summary>
        /// Medium Format Corrupted. Value <c>0x3100</c>.
        /// </summary>
        SKC_MEDIUM_FORMAT_CORRUPTED = 0x3100,
        /// <summary>
        /// Format Command Failed. Value <c>0x3101</c>.
        /// </summary>
        SKC_FORMAT_COMMAND_FAILED = 0x3101,
        /// <summary>
        /// No Defect Spare Location Available. Value <c>0x3200</c>.
        /// </summary>
        SKC_NO_DEFECT_SPARE_LOCATION_AVAILABLE = 0x3200,
        /// <summary>
        /// Defect List Update Failure. Value <c>0x3201</c>.
        /// </summary>
        SKC_DEFECT_LIST_UPDATE_FAILURE = 0x3201,
        /// <summary>
        /// Tape Length Error. Value <c>0x3300</c>.
        /// </summary>
        SKC_TAPE_LENGTH_ERROR = 0x3300,
        /// <summary>
        /// Ribbon Ink or Toner Failure. Value <c>0x3600</c>.
        /// </summary>
        SKC_RIBBON_INK_OR_TONER_FAILURE = 0x3600,
        /// <summary>
        /// Rounded Parameter. Value <c>0x3700</c>.
        /// </summary>
        SKC_ROUNDED_PARAMETER = 0x3700,
        /// <summary>
        /// Saving Parameters Not Supported. Value <c>0x3900</c>.
        /// </summary>
        SKC_SAVING_PARAMETERS_NOT_SUPPORTED = 0x3900,
        /// <summary>
        /// Medium Not Present. Value <c>0x3a00</c>.
        /// </summary>
        SKC_MEDIUM_NOT_PRESENT = 0x3a00,
        /// <summary>
        /// Sequential Positioning Error. Value <c>0x3b00</c>.
        /// </summary>
        SKC_SEQUENTIAL_POSITIONING_ERROR = 0x3b00,
        /// <summary>
        /// Tape Position Error At Beginning Of Medium. Value <c>0x3b01</c>.
        /// </summary>
        SKC_TAPE_POSITION_ERROR_AT_BEGINNING_OF_MEDIUM = 0x3b01,
        /// <summary>
        /// Tape Position Error At End Of Medium. Value <c>0x3b02</c>.
        /// </summary>
        SKC_TAPE_POSITION_ERROR_AT_END_OF_MEDIUM = 0x3b02,
        /// <summary>
        /// Tape or Electronic Vertical Forms Unit Not Ready. Value <c>0x3b03</c>.
        /// </summary>
        SKC_TAPE_OR_ELECTRONIC_VERTICAL_FORMS_UNIT_NOT_READY = 0x3b03,
        /// <summary>
        /// Slew Failure. Value <c>0x3b04</c>.
        /// </summary>
        SKC_SLEW_FAILURE = 0x3b04,
        /// <summary>
        /// Paper Jam. Value <c>0x3b05</c>.
        /// </summary>
        SKC_PAPER_JAM = 0x3b05,
        /// <summary>
        /// Failed To Sense Top Of Form. Value <c>0x3b06</c>.
        /// </summary>
        SKC_FAILED_TO_SENSE_TOP_OF_FORM = 0x3b06,
        /// <summary>
        /// Failed To Sense Bottom Of Form. Value <c>0x3b07</c>.
        /// </summary>
        SKC_FAILED_TO_SENSE_BOTTOM_OF_FORM = 0x3b07,
        /// <summary>
        /// Reposition Error. Value <c>0x3b08</c>.
        /// </summary>
        SKC_REPOSITION_ERROR = 0x3b08,
        /// <summary>
        /// Read Past End Of Medium. Value <c>0x3b09</c>.
        /// </summary>
        SKC_READ_PAST_END_OF_MEDIUM = 0x3b09,
        /// <summary>
        /// Read Past Beginning Of Medium. Value <c>0x3b0a</c>.
        /// </summary>
        SKC_READ_PAST_BEGINNING_OF_MEDIUM = 0x3b0a,
        /// <summary>
        /// Position Past End Of Medium. Value <c>0x3b0b</c>.
        /// </summary>
        SKC_POSITION_PAST_END_OF_MEDIUM = 0x3b0b,
        /// <summary>
        /// Position Past Beginning Of Medium. Value <c>0x3b0c</c>.
        /// </summary>
        SKC_POSITION_PAST_BEGINNING_OF_MEDIUM = 0x3b0c,
        /// <summary>
        /// Medium Destination Element Full. Value <c>0x3b0d</c>.
        /// </summary>
        SKC_MEDIUM_DESTINATION_ELEMENT_FULL = 0x3b0d,
        /// <summary>
        /// Medium Source Element Empty. Value <c>0x3b0e</c>.
        /// </summary>
        SKC_MEDIUM_SOURCE_ELEMENT_EMPTY = 0x3b0e,
        /// <summary>
        /// Medium Magazine Not Accessible. Value <c>0x3b11</c>.
        /// </summary>
        SKC_MEDIUM_MAGAZINE_NOT_ACCESSIBLE = 0x3b11,
        /// <summary>
        /// Medium Magazine Removed. Value <c>0x3b12</c>.
        /// </summary>
        SKC_MEDIUM_MAGAZINE_REMOVED = 0x3b12,
        /// <summary>
        /// Medium Magazine Inserted. Value <c>0x3b13</c>.
        /// </summary>
        SKC_MEDIUM_MAGAZINE_INSERTED = 0x3b13,
        /// <summary>
        /// Medium Magazine Locked. Value <c>0x3b14</c>.
        /// </summary>
        SKC_MEDIUM_MAGAZINE_LOCKED = 0x3b14,
        /// <summary>
        /// Medium Magazine Unlocked. Value <c>0x3b15</c>.
        /// </summary>
        SKC_MEDIUM_MAGAZINE_UNLOCKED = 0x3b15,
        /// <summary>
        /// Invalid Bits In Identify Message. Value <c>0x3d00</c>.
        /// </summary>
        SKC_INVALID_BITS_IN_IDENTIFY_MESSAGE = 0x3d00,
        /// <summary>
        /// Logical Unit Has Not Self Configured Yet. Value <c>0x3e00</c>.
        /// </summary>
        SKC_LOGICAL_UNIT_HAS_NOT_SELF_CONFIGURED_YET = 0x3e00,
        /// <summary>
        /// Target Operating Conditions Have Changed. Value <c>0x3f00</c>.
        /// </summary>
        SKC_TARGET_OPERATING_CONDITIONS_HAVE_CHANGED = 0x3f00,
        /// <summary>
        /// Microcode Has Been Changed. Value <c>0x3f01</c>.
        /// </summary>
        SKC_MICROCODE_HAS_BEEN_CHANGED = 0x3f01,
        /// <summary>
        /// Changed Operating Definition. Value <c>0x3f02</c>.
        /// </summary>
        SKC_CHANGED_OPERATING_DEFINITION = 0x3f02,
        /// <summary>
        /// Inquiry Data Has Changed. Value <c>0x3f03</c>.
        /// </summary>
        SKC_INQUIRY_DATA_HAS_CHANGED = 0x3f03,
        /// <summary>
        /// RAM Failure. Value <c>0x4000</c>. Note: "should use 0x40nn".
        /// </summary>
        SKC_RAM_FAILURE = 0x4000, // "should use 0x40nn"
        /// <summary>
        /// Diagnostic Failure On Component nn. Value <c>0x4000</c>. Note: LSB is nn (0x80-0xff).
        /// </summary>
        SKC_DIAGNOSTIC_FAILURE_ON_COMPONENT_NN = 0x4000, // LSB is nn (0x80-0xff)
        /// <summary>
        /// Data Path Failure. Value <c>0x4100</c>. Note: "should use 0x40nn".
        /// </summary>
        SKC_DATA_PATH_FAILURE = 0x4100, // "should use 0x40nn"
        /// <summary>
        /// Power On or Self Test Failure. Value <c>0x4200</c>. Note: "should use 0x40nn".
        /// </summary>
        SKC_POWER_ON_OR_SELF_TEST_FAILURE = 0x4200, // "should use 0x40nn"
        /// <summary>
        /// Message Error. Value <c>0x4300</c>.
        /// </summary>
        SKC_MESSAGE_ERROR = 0x4300,
        /// <summary>
        /// Internal Target Failure. Value <c>0x4400</c>.
        /// </summary>
        SKC_INTERNAL_TARGET_FAILURE = 0x4400,
        /// <summary>
        /// Select or Reselect Failure. Value <c>0x4500</c>.
        /// </summary>
        SKC_SELECT_OR_RESELECT_FAILURE = 0x4500,
        /// <summary>
        /// Unsuccessful Soft Reset. Value <c>0x4600</c>.
        /// </summary>
        SKC_UNSUCCESSFUL_SOFT_RESET = 0x4600,
        /// <summary>
        /// SCSI Parity Error. Value <c>0x4700</c>.
        /// </summary>
        SKC_SCSI_PARITY_ERROR = 0x4700,
        /// <summary>
        /// Initiator Detected Error Message Received. Value <c>0x4800</c>.
        /// </summary>
        SKC_INITIATOR_DETECTED_ERROR_MESSAGE_RECEIVED = 0x4800,
        /// <summary>
        /// Invalid Message Error. Value <c>0x4900</c>.
        /// </summary>
        SKC_INVALID_MESSAGE_ERROR = 0x4900,
        /// <summary>
        /// Command Phase Error. Value <c>0x4a00</c>.
        /// </summary>
        SKC_COMMAND_PHASE_ERROR = 0x4a00,
        /// <summary>
        /// Data Phase Error. Value <c>0x4b00</c>.
        /// </summary>
        SKC_DATA_PHASE_ERROR = 0x4b00,
        /// <summary>
        /// Logical Unit Failed Self Configuration. Value <c>0x4c00</c>.
        /// </summary>
        SKC_LOGICAL_UNIT_FAILED_SELF_CONFIGURATION = 0x4c00,
        /// <summary>
        /// Tagged Overlapped Commands nn. Value <c>0x4d00</c>. Note: "queue tag"; LSB is nn.
        /// </summary>
        SKC_TAGGED_OVERLAPPED_COMMANDS_NN = 0x4d00, // "queue tag"; LSB is nn
        /// <summary>
        /// Overlapped Commands Attempted. Value <c>0x4e00</c>.
        /// </summary>
        SKC_OVERLAPPED_COMMANDS_ATTEMPTED = 0x4e00,
        /// <summary>
        /// Write Append Error. Value <c>0x5000</c>.
        /// </summary>
        SKC_WRITE_APPEND_ERROR = 0x5000,
        /// <summary>
        /// Write Append Position Error. Value <c>0x5001</c>.
        /// </summary>
        SKC_WRITE_APPEND_POSITION_ERROR = 0x5001,
        /// <summary>
        /// Position Error Related To Timing. Value <c>0x5002</c>.
        /// </summary>
        SKC_POSITION_ERROR_RELATED_TO_TIMING = 0x5002,
        /// <summary>
        /// Erase Failure. Value <c>0x5100</c>.
        /// </summary>
        SKC_ERASE_FAILURE = 0x5100,
        /// <summary>
        /// Cartridge Fault. Value <c>0x5200</c>.
        /// </summary>
        SKC_CARTRIDGE_FAULT = 0x5200,
        /// <summary>
        /// Media Load or Eject Failed. Value <c>0x5300</c>.
        /// </summary>
        SKC_MEDIA_LOAD_OR_EJECT_FAILED = 0x5300,
        /// <summary>
        /// Unload Tape Failure. Value <c>0x5301</c>.
        /// </summary>
        SKC_UNLOAD_TAPE_FAILURE = 0x5301,
        /// <summary>
        /// Medium Removal Prevented. Value <c>0x5302</c>.
        /// </summary>
        SKC_MEDIUM_REMOVAL_PREVENTED = 0x5302,
        /// <summary>
        /// SCSI To Host System Interface Failure. Value <c>0x5400</c>.
        /// </summary>
        SKC_SCSI_TO_HOST_SYSTEM_INTERFACE_FAILURE = 0x5400,
        /// <summary>
        /// System Resource Failure. Value <c>0x5500</c>.
        /// </summary>
        SKC_SYSTEM_RESOURCE_FAILURE = 0x5500,
        /// <summary>
        /// System Buffer Full. Value <c>0x5501</c>.
        /// </summary>
        SKC_SYSTEM_BUFFER_FULL = 0x5501,
        /// <summary>
        /// Unable To Recover Table Of Contents. Value <c>0x5700</c>.
        /// </summary>
        SKC_UNABLE_TO_RECOVER_TABLE_OF_CONTENTS = 0x5700,
        /// <summary>
        /// Generation Does Not Exist. Value <c>0x5800</c>.
        /// </summary>
        SKC_GENERATION_DOES_NOT_EXIST = 0x5800,
        /// <summary>
        /// Updated Block Read. Value <c>0x5900</c>.
        /// </summary>
        SKC_UPDATED_BLOCK_READ = 0x5900,
        /// <summary>
        /// Operator Request or State Change Input. Value <c>0x5a00</c>. Note: "unspecified".
        /// </summary>
        SKC_OPERATOR_REQUEST_OR_STATE_CHANGE_INPUT = 0x5a00, // "unspecified"
        /// <summary>
        /// Operator Medium Removal Request. Value <c>0x5a01</c>.
        /// </summary>
        SKC_OPERATOR_MEDIUM_REMOVAL_REQUEST = 0x5a01,
        /// <summary>
        /// Operator Selected Write Protect. Value <c>0x5a02</c>.
        /// </summary>
        SKC_OPERATOR_SELECTED_WRITE_PROTECT = 0x5a02,
        /// <summary>
        /// Operator Selected Write Permit. Value <c>0x5a03</c>.
        /// </summary>
        SKC_OPERATOR_SELECTED_WRITE_PERMIT = 0x5a03,
        /// <summary>
        /// Log Exception. Value <c>0x5b00</c>.
        /// </summary>
        SKC_LOG_EXCEPTION = 0x5b00,
        /// <summary>
        /// Threshold Condition Met. Value <c>0x5b01</c>.
        /// </summary>
        SKC_THRESHOLD_CONDITION_MET = 0x5b01,
        /// <summary>
        /// Log Counter At Maximum. Value <c>0x5b02</c>.
        /// </summary>
        SKC_LOG_COUNTER_AT_MAXIMUM = 0x5b02,
        /// <summary>
        /// Log List Codes Exhausted. Value <c>0x5b03</c>.
        /// </summary>
        SKC_LOG_LIST_CODES_EXHAUSTED = 0x5b03,
        /// <summary>
        /// RPL Status Change. Value <c>0x5c00</c>.
        /// </summary>
        SKC_RPL_STATUS_CHANGE = 0x5c00,
        /// <summary>
        /// Spindles Synchronized. Value <c>0x5c01</c>.
        /// </summary>
        SKC_SPINDLES_SYNCHRONIZED = 0x5c01,
        /// <summary>
        /// Spindles Not Synchronized. Value <c>0x5c02</c>.
        /// </summary>
        SKC_SPINDLES_NOT_SYNCHRONIZED = 0x5c02,
        /// <summary>
        /// Failure Prediction Threshold Exceeded. Value <c>0x5d00</c>.
        /// </summary>
        SKC_FAILURE_PREDICTION_THRESHOLD_EXCEEDED = 0x5d00,
        /// <summary>
        /// Failure Prediction Threshold Exceeded False. Value <c>0x5dff</c>. Note: what?!.
        /// </summary>
        SKC_FAILURE_PREDICTION_THRESHOLD_EXCEEDED_FALSE = 0x5dff, // what?!
        /// <summary>
        /// Low Power Condition On. Value <c>0x5e00</c>.
        /// </summary>
        SKC_LOW_POWER_CONDITION_ON = 0x5e00,
        /// <summary>
        /// Idle Condition Activated By Timer. Value <c>0x5e01</c>.
        /// </summary>
        SKC_IDLE_CONDITION_ACTIVATED_BY_TIMER = 0x5e01,
        /// <summary>
        /// Standby Condition Activated By Timer. Value <c>0x5e02</c>.
        /// </summary>
        SKC_STANDBY_CONDITION_ACTIVATED_BY_TIMER = 0x5e02,
        /// <summary>
        /// Idle Condition Activated By Command. Value <c>0x5e03</c>.
        /// </summary>
        SKC_IDLE_CONDITION_ACTIVATED_BY_COMMAND = 0x5e03,
        /// <summary>
        /// Standby Condition Activated By Command. Value <c>0x5e04</c>.
        /// </summary>
        SKC_STANDBY_CONDITION_ACTIVATED_BY_COMMAND = 0x5e04,
        /// <summary>
        /// Lamp Failure. Value <c>0x6000</c>.
        /// </summary>
        SKC_LAMP_FAILURE = 0x6000,
        /// <summary>
        /// Video Acquisition Error. Value <c>0x6100</c>.
        /// </summary>
        SKC_VIDEO_ACQUISITION_ERROR = 0x6100,
        /// <summary>
        /// Unable To Acquire Video. Value <c>0x6101</c>.
        /// </summary>
        SKC_UNABLE_TO_ACQUIRE_VIDEO = 0x6101,
        /// <summary>
        /// Out Of Focus. Value <c>0x6102</c>.
        /// </summary>
        SKC_OUT_OF_FOCUS = 0x6102,
        /// <summary>
        /// Scan Head Positioning Error. Value <c>0x6200</c>.
        /// </summary>
        SKC_SCAN_HEAD_POSITIONING_ERROR = 0x6200,
        /// <summary>
        /// End Of User Area Encountered On This Track. Value <c>0x6300</c>.
        /// </summary>
        SKC_END_OF_USER_AREA_ENCOUNTERED_ON_THIS_TRACK = 0x6300,
        /// <summary>
        /// Illegal Mode For This Track. Value <c>0x6400</c>.
        /// </summary>
        SKC_ILLEGAL_MODE_FOR_THIS_TRACK = 0x6400,
        /// <summary>
        /// Voltage Fault. Value <c>0x6500</c>.
        /// </summary>
        SKC_VOLTAGE_FAULT = 0x6500,
        /// <summary>
        /// Decompression Exception Short Algorithm ID Of nn. Value <c>0x7000</c>. Note: LSB is nn.
        /// </summary>
        SKC_DECOMPRESSION_EXCEPTION_SHORT_ALGORITHM_ID_OF_NN = 0x7000, // LSB is nn
        /// <summary>
        /// Decompression Exception Long Algorithm ID. Value <c>0x7100</c>.
        /// </summary>
        SKC_DECOMPRESSION_EXCEPTION_LONG_ALGORITHM_ID = 0x7100
    };

    // SCSI additional sense code qualifiers
    /// <summary>
    /// A small subset of ASC/ASCQ values used directly by the emulator.
    /// </summary>
    /// <remarks>
    /// See SCSIAdditionalSenseCodes for the full table.
    /// </remarks>
    public enum SCSIAdditionalSenseCodeQualifiers : byte
    {
        /// <summary>
        /// Additional sense code 0x24 - an invalid field was found in the command descriptor block.
        /// </summary>
        SK_ASC_INVALID_FIELD_IN_CDB = 0x24,
        /// <summary>
        /// Additional sense code 0x25 - the addressed logical unit is not supported.
        /// </summary>
        SK_ASC_LOGICAL_UNIT_NOT_SUPPORTED = 0x25,
        /// <summary>
        /// Additional sense code 0x3A - no medium is present in the device. Value <c>0x3a</c>.
        /// </summary>
        SK_ASC_MEDIUM_NOT_PRESENT = 0x3a
    };


    #region SCSI FULL DEVICE ENUMS
    // SCSI status returns
    /// <summary>
    /// Legacy duplicate of SCSIStatus retained for the SCSI full-device model; see SCSIStatus.
    /// </summary>
    public enum SCSI_STATUS_RETURNS
    {
        /// <summary>
        /// Command completed successfully with no error or exceptional condition. Value <c>0x00</c>.
        /// </summary>
        SS_GOOD = 0x00,
        /// <summary>
        /// An error, exception or other condition occurred; the initiator should issue REQUEST SENSE to obtain sense data. Value <c>0x02</c>.
        /// </summary>
        SS_CHECK_CONDITION = 0x02,
        /// <summary>
        /// The requested operation is satisfied (e.g. a SEARCH DATA hit or PREFETCH that fits in cache). Value <c>0x04</c>.
        /// </summary>
        SS_CONDITION_MET = 0x04,
        /// <summary>
        /// The logical unit is temporarily unable to accept a command; the initiator should retry later. Value <c>0x08</c>.
        /// </summary>
        SS_BUSY = 0x08,
        /// <summary>
        /// Intermediate GOOD status returned for a command in a linked chain that completed successfully. Value <c>0x10</c>.
        /// </summary>
        SS_INT_GOOD = 0x10,
        /// <summary>
        /// Intermediate CONDITION MET status for a linked command whose condition was satisfied. Value <c>0x14</c>.
        /// </summary>
        SS_INT_CONDITION_MET = 0x14,
        /// <summary>
        /// The logical unit or an extent is reserved by another initiator, so the command cannot run (RESERVATION CONFLICT). Value <c>0x18</c>.
        /// </summary>
        SS_RESV_CONFLICT = 0x18,
        /// <summary>
        /// The command was terminated by a TERMINATE I/O PROCESS message before normal completion. Value <c>0x22</c>.
        /// </summary>
        SS_TERMINATED = 0x22,
        /// <summary>
        /// The command queue for the logical unit is full and the tagged command was not accepted; retry later. Value <c>0x28</c>.
        /// </summary>
        SS_QUEUE_FULL = 0x28
    };

    // SCSI sense keys
    /// <summary>
    /// Legacy duplicate of SCSISenseKeys retained for the SCSI full-device model; see SCSISenseKeys.
    /// </summary>
    public enum SCSI_SK
    {
        /// <summary>
        /// No specific sense information; usually GOOD completion, or a filemark/EOM with no error. Value <c>0x00</c>.
        /// </summary>
        SK_NO_SENSE = 0x00,
        /// <summary>
        /// The command succeeded but only after the device performed error recovery (retries, ECC, reallocation). Value <c>0x01</c>.
        /// </summary>
        SK_RECOVERED_ERROR = 0x01,
        /// <summary>
        /// The addressed logical unit cannot be accessed yet (spinning up, no medium, format in progress). Value <c>0x02</c>.
        /// </summary>
        SK_NOT_READY = 0x02,
        /// <summary>
        /// A non-recoverable error attributed to a flaw in the medium or recorded data. Value <c>0x03</c>.
        /// </summary>
        SK_MEDIUM_ERROR = 0x03,
        /// <summary>
        /// A non-recoverable hardware failure in the device (controller, mechanism, interface). Value <c>0x04</c>.
        /// </summary>
        SK_HARDWARE_ERROR = 0x04,
        /// <summary>
        /// An illegal parameter in the CDB or parameter list, or an unsupported command. Value <c>0x05</c>.
        /// </summary>
        SK_ILLEGAL_REQUEST = 0x05,
        /// <summary>
        /// A unit-attention condition (reset, medium change, mode-parameters changed) the initiator must acknowledge. Value <c>0x06</c>.
        /// </summary>
        SK_UNIT_ATTENTION = 0x06,
        /// <summary>
        /// Access to the addressed block was denied because the medium or block is write/read protected. Value <c>0x07</c>.
        /// </summary>
        SK_DATA_PROTECT = 0x07,
        /// <summary>
        /// A blank (unwritten) region was encountered during read or a write found unexpected non-blank data (sequential/optical). Value <c>0x08</c>.
        /// </summary>
        SK_BLANK_CHECK = 0x08,
        /// <summary>
        /// Vendor-specific sense condition. Value <c>0x09</c>.
        /// </summary>
        SK_VENDOR_SPECIFIC = 0x09,
        /// <summary>
        /// A COPY, COMPARE or COPY AND VERIFY command was aborted; sense data localises the failing segment. Value <c>0x0a</c>.
        /// </summary>
        SK_COPY_ABORTED = 0x0a,
        /// <summary>
        /// The target aborted the command; the initiator may be able to recover by retrying. Value <c>0x0b</c>.
        /// </summary>
        SK_ABORTED_COMMAND = 0x0b,
        /// <summary>
        /// A SEARCH DATA comparison reported an EQUAL match. Value <c>0x0c</c>.
        /// </summary>
        SK_EQUAL = 0x0c,
        /// <summary>
        /// A buffered write reached the end of the medium with data still unwritten (volume overflow). Value <c>0x0d</c>.
        /// </summary>
        SK_VOLUME_OVERFLOW = 0x0d,
        /// <summary>
        /// Source and read-back data did not match during a VERIFY/COMPARE byte-compare operation. Value <c>0x0e</c>.
        /// </summary>
        SK_MISCOMPARE = 0x0e,
        /// <summary>
        /// Reserved/obsolete sense key value reported as COMPLETED. Value <c>0x0f</c>.
        /// </summary>
        SK_COMPLETED = 0x0f
    };

    // SCSI SPACE type codes; SCSI-2 table 189
    /// <summary>
    /// Legacy duplicate of SCSISpace retained for the SCSI full-device model; see SCSISpace.
    /// </summary>
    public enum SCSI_SPACE
    {
        /// <summary>
        /// SPACE over logical blocks (records) on a sequential-access device. Value <c>0x00</c>.
        /// </summary>
        STC_BLOCKS = 0x00,
        /// <summary>
        /// SPACE over filemarks on a sequential-access device. Value <c>0x01</c>.
        /// </summary>
        STC_FILEMARKS = 0x01,
        /// <summary>
        /// SPACE forward to a run of consecutive filemarks (end-of-data style positioning). Value <c>0x02</c>.
        /// </summary>
        STC_SEQUENTIAL_FILEMARKS = 0x02,
        /// <summary>
        /// SPACE to the end-of-data position on the medium. Value <c>0x03</c>.
        /// </summary>
        STC_END_OF_DATA = 0x03,
        /// <summary>
        /// SPACE over setmarks (groups of filemarks) on a sequential-access device. Value <c>0x04</c>.
        /// </summary>
        STC_SETMARKS = 0x04,
        /// <summary>
        /// SPACE forward to a run of consecutive setmarks. Value <c>0x05</c>.
        /// </summary>
        STC_SEQUENTIAL_SETMARKS = 0x05
    };

    // SCSI MODE SENSE page controls; SCSI-2 table 55
    /// <summary>
    /// Legacy duplicate of SCSIModeSense retained for the SCSI full-device model; see SCSIModeSense.
    /// </summary>
    public enum SCSI_MODE_SENSE
    {
        /// <summary>
        /// MODE SENSE PC field selecting the currently active mode-page parameter values. Value <c>0x00</c>.
        /// </summary>
        SPC_CURRENT_VALUES = 0x00,
        /// <summary>
        /// MODE SENSE PC field selecting a bit-mask of which parameters are changeable. Value <c>0x01</c>.
        /// </summary>
        SPC_CHANGEABLE_VALUES = 0x01,
        /// <summary>
        /// MODE SENSE PC field selecting the manufacturer default parameter values. Value <c>0x02</c>.
        /// </summary>
        SPC_DEFAULT_VALUES = 0x02,
        /// <summary>
        /// MODE SENSE PC field selecting the saved (non-volatile) parameter values. Value <c>0x03</c>.
        /// </summary>
        SPC_SAVED_VALUES = 0x03
    };

    // SCSI MODE SELECT/SENSE page codes; SCSI-2 tables 95, 155, 199, 216, 267, 296, 324, 350, 363; extra SCSI-3 codes from "The SCSI Bench Reference"
    /// <summary>
    /// Legacy duplicate of SCSIModeSelectSense retained for the SCSI full-device model; see SCSIModeSelectSense.
    /// </summary>
    public enum SCSI_MODE_SELECT
    {
        /// <summary>
        /// Vendor Specific. Value <c>0x00</c>.
        /// </summary>
        SPC_VENDOR_SPECIFIC = 0x00,
        /// <summary>
        /// Read Write Error Recovery Page. Value <c>0x01</c>.
        /// </summary>
        SPC_READ_WRITE_ERROR_RECOVERY_PAGE = 0x01,
        /// <summary>
        /// Read Error Recovery Page. Value <c>0x01</c>.
        /// </summary>
        SPC_READ_ERROR_RECOVERY_PAGE = 0x01,
        /// <summary>
        /// Disconnect Reconnect Page. Value <c>0x02</c>.
        /// </summary>
        SPC_DISCONNECT_RECONNECT_PAGE = 0x02,
        /// <summary>
        /// Format Device Page. Value <c>0x03</c>.
        /// </summary>
        SPC_FORMAT_DEVICE_PAGE = 0x03,
        /// <summary>
        /// Parallel Printer Interface Page. Value <c>0x03</c>.
        /// </summary>
        SPC_PARALLEL_PRINTER_INTERFACE_PAGE = 0x03,
        /// <summary>
        /// Measurement Units Page. Value <c>0x03</c>.
        /// </summary>
        SPC_MEASUREMENT_UNITS_PAGE = 0x03,
        /// <summary>
        /// Rigid Disk Geometry Page. Value <c>0x04</c>.
        /// </summary>
        SPC_RIGID_DISK_GEOMETRY_PAGE = 0x04,
        /// <summary>
        /// Serial Printer Interface Page. Value <c>0x04</c>.
        /// </summary>
        SPC_SERIAL_PRINTER_INTERFACE_PAGE = 0x04,
        /// <summary>
        /// Flexible Disk Page. Value <c>0x05</c>.
        /// </summary>
        SPC_FLEXIBLE_DISK_PAGE = 0x05,
        /// <summary>
        /// Printer Options Page. Value <c>0x05</c>.
        /// </summary>
        SPC_PRINTER_OPTIONS_PAGE = 0x05,
        /// <summary>
        /// Optical Memory Page. Value <c>0x06</c>.
        /// </summary>
        SPC_OPTICAL_MEMORY_PAGE = 0x06,
        /// <summary>
        /// Verify Error Recovery Page. Value <c>0x07</c>.
        /// </summary>
        SPC_VERIFY_ERROR_RECOVERY_PAGE = 0x07,
        /// <summary>
        /// Caching Page. Value <c>0x08</c>.
        /// </summary>
        SPC_CACHING_PAGE = 0x08,
        /// <summary>
        /// Peripheral Device Page. Value <c>0x09</c>.
        /// </summary>
        SPC_PERIPHERAL_DEVICE_PAGE = 0x09,
        /// <summary>
        /// Control Mode Page. Value <c>0x0a</c>.
        /// </summary>
        SPC_CONTROL_MODE_PAGE = 0x0a,
        /// <summary>
        /// Medium Types Supported Page. Value <c>0x0b</c>.
        /// </summary>
        SPC_MEDIUM_TYPES_SUPPORTED_PAGE = 0x0b,
        /// <summary>
        /// Notch And Partition Page. Value <c>0x0c</c>.
        /// </summary>
        SPC_NOTCH_AND_PARTITION_PAGE = 0x0c,
        /// <summary>
        /// Direct Access Power Condition Page. Value <c>0x0d</c>. Note: direct access device only.
        /// </summary>
        SPC_DIRECT_ACCESS_POWER_CONDITION_PAGE = 0x0d, // direct access device only
        /// <summary>
        /// CD ROM Page. Value <c>0x0d</c>.
        /// </summary>
        SPC_CD_ROM_PAGE = 0x0d,
        /// <summary>
        /// CD ROM Audio Control Page. Value <c>0x0e</c>.
        /// </summary>
        SPC_CD_ROM_AUDIO_CONTROL_PAGE = 0x0e,
        /// <summary>
        /// Data Compression Page. Value <c>0x0f</c>.
        /// </summary>
        SPC_DATA_COMPRESSION_PAGE = 0x0f,
        /// <summary>
        /// Xor Control Mode Page. Value <c>0x10</c>.
        /// </summary>
        SPC_XOR_CONTROL_MODE_PAGE = 0x10,
        /// <summary>
        /// Device Configuration Page. Value <c>0x10</c>.
        /// </summary>
        SPC_DEVICE_CONFIGURATION_PAGE = 0x10,
        /// <summary>
        /// Medium Partition Page 1. Value <c>0x11</c>.
        /// </summary>
        SPC_MEDIUM_PARTITION_PAGE_1 = 0x11,
        /// <summary>
        /// Medium Partition Page 2. Value <c>0x12</c>.
        /// </summary>
        SPC_MEDIUM_PARTITION_PAGE_2 = 0x12,
        /// <summary>
        /// Medium Partition Page 3. Value <c>0x13</c>.
        /// </summary>
        SPC_MEDIUM_PARTITION_PAGE_3 = 0x13,
        /// <summary>
        /// Medium Partition Page 4. Value <c>0x14</c>.
        /// </summary>
        SPC_MEDIUM_PARTITION_PAGE_4 = 0x14,
        /// <summary>
        /// Power Condition Page. Value <c>0x1a</c>. Note: all other device types.
        /// </summary>
        SPC_POWER_CONDITION_PAGE = 0x1a, // all other device types
        /// <summary>
        /// Informational Exceptions Control Page. Value <c>0x1c</c>.
        /// </summary>
        SPC_INFORMATIONAL_EXCEPTIONS_CONTROL_PAGE = 0x1c,
        /// <summary>
        /// Element Address Assignment Page. Value <c>0x1d</c>.
        /// </summary>
        SPC_ELEMENT_ADDRESS_ASSIGNMENT_PAGE = 0x1d,
        /// <summary>
        /// Transport Geometry Parameters Page. Value <c>0x1e</c>.
        /// </summary>
        SPC_TRANSPORT_GEOMETRY_PARAMETERS_PAGE = 0x1e,
        /// <summary>
        /// Device Capabilities Page. Value <c>0x1f</c>.
        /// </summary>
        SPC_DEVICE_CAPABILITIES_PAGE = 0x1f,
        /// <summary>
        /// Return All Mode Pages. Value <c>0x3f</c>.
        /// </summary>
        SPC_RETURN_ALL_MODE_PAGES = 0x3f
    };

    // SCSI additional sense codes and additional sense code qualifiers, packaged together as additional qualified sense key codes; SCSI-2 table 71; extra SCSI-3 codes from "The SCSI Bench Reference"
    /// <summary>
    /// Legacy duplicate of SCSIAdditionalSenseCodes retained for the SCSI full-device model; see SCSIAdditionalSenseCodes.
    /// </summary>
    public enum SCSI_additional_sense_codes
    {
        /// <summary>
        /// No Additional Sense Information. Value <c>0x0000</c>.
        /// </summary>
        SKC_NO_ADDITIONAL_SENSE_INFORMATION = 0x0000,
        /// <summary>
        /// Filemark Detected. Value <c>0x0001</c>.
        /// </summary>
        SKC_FILEMARK_DETECTED = 0x0001,
        /// <summary>
        /// End Of Partition Medium Detected. Value <c>0x0002</c>.
        /// </summary>
        SKC_END_OF_PARTITION_MEDIUM_DETECTED = 0x0002,
        /// <summary>
        /// Setmark Detected. Value <c>0x0003</c>.
        /// </summary>
        SKC_SETMARK_DETECTED = 0x0003,
        /// <summary>
        /// Beginning Of Partition Medium Detected. Value <c>0x0004</c>.
        /// </summary>
        SKC_BEGINNING_OF_PARTITION_MEDIUM_DETECTED = 0x0004,
        /// <summary>
        /// End Of Data Detected. Value <c>0x0005</c>.
        /// </summary>
        SKC_END_OF_DATA_DETECTED = 0x0005,
        /// <summary>
        /// I/O Process Terminated. Value <c>0x0006</c>.
        /// </summary>
        SKC_IO_PROCESS_TERMINATED = 0x0006,
        /// <summary>
        /// Audio Play Operation In Progress. Value <c>0x0011</c>.
        /// </summary>
        SKC_AUDIO_PLAY_OPERATION_IN_PROGRESS = 0x0011,
        /// <summary>
        /// Audio Play Operation Paused. Value <c>0x0012</c>.
        /// </summary>
        SKC_AUDIO_PLAY_OPERATION_PAUSED = 0x0012,
        /// <summary>
        /// Audio Play Operation Successfully Completed. Value <c>0x0013</c>.
        /// </summary>
        SKC_AUDIO_PLAY_OPERATION_SUCCESSFULLY_COMPLETED = 0x0013,
        /// <summary>
        /// Audio Play Operation Stopped Due To Error. Value <c>0x0014</c>.
        /// </summary>
        SKC_AUDIO_PLAY_OPERATION_STOPPED_DUE_TO_ERROR = 0x0014,
        /// <summary>
        /// No Current Audio Status To Return. Value <c>0x0015</c>.
        /// </summary>
        SKC_NO_CURRENT_AUDIO_STATUS_TO_RETURN = 0x0015,
        /// <summary>
        /// Operation In Progress. Value <c>0x0016</c>.
        /// </summary>
        SKC_OPERATION_IN_PROGRESS = 0x0016,
        /// <summary>
        /// Cleaning Requested. Value <c>0x0017</c>.
        /// </summary>
        SKC_CLEANING_REQUESTED = 0x0017,
        /// <summary>
        /// No Index Sector Signal. Value <c>0x0100</c>.
        /// </summary>
        SKC_NO_INDEX_SECTOR_SIGNAL = 0x0100,
        /// <summary>
        /// No Seek Complete. Value <c>0x0200</c>.
        /// </summary>
        SKC_NO_SEEK_COMPLETE = 0x0200,
        /// <summary>
        /// Peripheral Device Write Fault. Value <c>0x0300</c>.
        /// </summary>
        SKC_PERIPHERAL_DEVICE_WRITE_FAULT = 0x0300,
        /// <summary>
        /// No Write Current. Value <c>0x0301</c>.
        /// </summary>
        SKC_NO_WRITE_CURRENT = 0x0301,
        /// <summary>
        /// Excessive Write Errors. Value <c>0x0302</c>.
        /// </summary>
        SKC_EXCESSIVE_WRITE_ERRORS = 0x0302,
        /// <summary>
        /// Logical Unit Not Ready Cause Not Reportable. Value <c>0x0400</c>.
        /// </summary>
        SKC_LOGICAL_UNIT_NOT_READY_CAUSE_NOT_REPORTABLE = 0x0400,
        /// <summary>
        /// Logical Unit Is In Process Of Becoming Ready. Value <c>0x0401</c>.
        /// </summary>
        SKC_LOGICAL_UNIT_IS_IN_PROCESS_OF_BECOMING_READY = 0x0401,
        /// <summary>
        /// Logical Unit Not Ready Initializing Command Required. Value <c>0x0402</c>.
        /// </summary>
        SKC_LOGICAL_UNIT_NOT_READY_INITIALIZING_COMMAND_REQUIRED = 0x0402,
        /// <summary>
        /// Logical Unit Not Ready Manual Intervention Required. Value <c>0x0403</c>.
        /// </summary>
        SKC_LOGICAL_UNIT_NOT_READY_MANUAL_INTERVENTION_REQUIRED = 0x0403,
        /// <summary>
        /// Logical Unit Not Ready Format In Progress. Value <c>0x0404</c>.
        /// </summary>
        SKC_LOGICAL_UNIT_NOT_READY_FORMAT_IN_PROGRESS = 0x0404,
        /// <summary>
        /// Logical Unit Not Ready Operation In Progress. Value <c>0x0407</c>.
        /// </summary>
        SKC_LOGICAL_UNIT_NOT_READY_OPERATION_IN_PROGRESS = 0x0407,
        /// <summary>
        /// Logical Unit Does Not Respond To Selection. Value <c>0x0500</c>.
        /// </summary>
        SKC_LOGICAL_UNIT_DOES_NOT_RESPOND_TO_SELECTION = 0x0500,
        /// <summary>
        /// No Reference Position Found. Value <c>0x0600</c>.
        /// </summary>
        SKC_NO_REFERENCE_POSITION_FOUND = 0x0600,
        /// <summary>
        /// Multiple Peripheral Devices Selected. Value <c>0x0700</c>.
        /// </summary>
        SKC_MULTIPLE_PERIPHERAL_DEVICES_SELECTED = 0x0700,
        /// <summary>
        /// Logical Unit Communication Failure. Value <c>0x0800</c>.
        /// </summary>
        SKC_LOGICAL_UNIT_COMMUNICATION_FAILURE = 0x0800,
        /// <summary>
        /// Logical Unit Communication Time Out. Value <c>0x0801</c>.
        /// </summary>
        SKC_LOGICAL_UNIT_COMMUNICATION_TIME_OUT = 0x0801,
        /// <summary>
        /// Logical Unit Communication Parity Error. Value <c>0x0802</c>.
        /// </summary>
        SKC_LOGICAL_UNIT_COMMUNICATION_PARITY_ERROR = 0x0802,
        /// <summary>
        /// Track Following Error. Value <c>0x0900</c>.
        /// </summary>
        SKC_TRACK_FOLLOWING_ERROR = 0x0900,
        /// <summary>
        /// Tracking Servo Failure. Value <c>0x0901</c>.
        /// </summary>
        SKC_TRACKING_SERVO_FAILURE = 0x0901,
        /// <summary>
        /// Focus Servo Failure. Value <c>0x0902</c>.
        /// </summary>
        SKC_FOCUS_SERVO_FAILURE = 0x0902,
        /// <summary>
        /// Spindle Servo Failure. Value <c>0x0903</c>.
        /// </summary>
        SKC_SPINDLE_SERVO_FAILURE = 0x0903,
        /// <summary>
        /// Head Select Fault. Value <c>0x0904</c>.
        /// </summary>
        SKC_HEAD_SELECT_FAULT = 0x0904,
        /// <summary>
        /// Error Log Overflow. Value <c>0x0a00</c>.
        /// </summary>
        SKC_ERROR_LOG_OVERFLOW = 0x0a00,
        /// <summary>
        /// Warning. Value <c>0x0b00</c>.
        /// </summary>
        SKC_WARNING = 0x0b00,
        /// <summary>
        /// Warning Specific Temperature Exceeded. Value <c>0x0b01</c>.
        /// </summary>
        SKC_WARNING_SPECIFIC_TEMPERATURE_EXCEEDED = 0x0b01,
        /// <summary>
        /// Write Error. Value <c>0x0c00</c>.
        /// </summary>
        SKC_WRITE_ERROR = 0x0c00,
        /// <summary>
        /// Write Error Recovered With Auto Reallocation. Value <c>0x0c01</c>.
        /// </summary>
        SKC_WRITE_ERROR_RECOVERED_WITH_AUTO_REALLOCATION = 0x0c01,
        /// <summary>
        /// Write Error Auto Reallocation Failed. Value <c>0x0c02</c>.
        /// </summary>
        SKC_WRITE_ERROR_AUTO_REALLOCATION_FAILED = 0x0c02,
        /// <summary>
        /// Write Error Recommend Reassignment. Value <c>0x0c03</c>.
        /// </summary>
        SKC_WRITE_ERROR_RECOMMEND_REASSIGNMENT = 0x0c03,
        /// <summary>
        /// Compression Check Miscompare Error. Value <c>0x0c04</c>.
        /// </summary>
        SKC_COMPRESSION_CHECK_MISCOMPARE_ERROR = 0x0c04,
        /// <summary>
        /// Data Expansion Occurred During Compression. Value <c>0x0c05</c>.
        /// </summary>
        SKC_DATA_EXPANSION_OCCURRED_DURING_COMPRESSION = 0x0c05,
        /// <summary>
        /// Block Not Compressable. Value <c>0x0c06</c>.
        /// </summary>
        SKC_BLOCK_NOT_COMPRESSABLE = 0x0c06,
        /// <summary>
        /// ID CRC or ECC Error. Value <c>0x1000</c>.
        /// </summary>
        SKC_ID_CRC_OR_ECC_ERROR = 0x1000,
        /// <summary>
        /// Unrecovered Read Error. Value <c>0x1100</c>.
        /// </summary>
        SKC_UNRECOVERED_READ_ERROR = 0x1100,
        /// <summary>
        /// Read Retries Exhausted. Value <c>0x1101</c>.
        /// </summary>
        SKC_READ_RETRIES_EXHAUSTED = 0x1101,
        /// <summary>
        /// Error Too Long To Correct. Value <c>0x1102</c>.
        /// </summary>
        SKC_ERROR_TOO_LONG_TO_CORRECT = 0x1102,
        /// <summary>
        /// Multiple Read Errors. Value <c>0x1103</c>.
        /// </summary>
        SKC_MULTIPLE_READ_ERRORS = 0x1103,
        /// <summary>
        /// Unrecovered Read Error Auto Reallocate Failed. Value <c>0x1104</c>.
        /// </summary>
        SKC_UNRECOVERED_READ_ERROR_AUTO_REALLOCATE_FAILED = 0x1104,
        /// <summary>
        /// L Ec Uncorrectable Error. Value <c>0x1105</c>.
        /// </summary>
        SKC_L_EC_UNCORRECTABLE_ERROR = 0x1105,
        /// <summary>
        /// CIRC Unrecovered Error. Value <c>0x1106</c>.
        /// </summary>
        SKC_CIRC_UNRECOVERED_ERROR = 0x1106,
        /// <summary>
        /// Data Resynchronization Error. Value <c>0x1107</c>.
        /// </summary>
        SKC_DATA_RESYNCHRONIZATION_ERROR = 0x1107,
        /// <summary>
        /// Incomplete Block Read. Value <c>0x1108</c>.
        /// </summary>
        SKC_INCOMPLETE_BLOCK_READ = 0x1108,
        /// <summary>
        /// No Gap Found. Value <c>0x1109</c>.
        /// </summary>
        SKC_NO_GAP_FOUND = 0x1109,
        /// <summary>
        /// Miscorrected Error. Value <c>0x110a</c>.
        /// </summary>
        SKC_MISCORRECTED_ERROR = 0x110a,
        /// <summary>
        /// Unrecovered Read Error Recommend Reassignment. Value <c>0x110b</c>.
        /// </summary>
        SKC_UNRECOVERED_READ_ERROR_RECOMMEND_REASSIGNMENT = 0x110b,
        /// <summary>
        /// Unrecovered Read Error Recommend Rewrite. Value <c>0x110c</c>.
        /// </summary>
        SKC_UNRECOVERED_READ_ERROR_RECOMMEND_REWRITE = 0x110c,
        /// <summary>
        /// Decompression CRC Error. Value <c>0x110d</c>.
        /// </summary>
        SKC_DECOMPRESSION_CRC_ERROR = 0x110d,
        /// <summary>
        /// Cannot Decompress Using Declared Algorithm. Value <c>0x100e</c>.
        /// </summary>
        SKC_CANNOT_DECOMPRESS_USING_DECLARED_ALGORITHM = 0x100e,
        /// <summary>
        /// Address Mark Not Found For ID Field. Value <c>0x1200</c>.
        /// </summary>
        SKC_ADDRESS_MARK_NOT_FOUND_FOR_ID_FIELD = 0x1200,
        /// <summary>
        /// Address Mark Not Found For Data Field. Value <c>0x1300</c>.
        /// </summary>
        SKC_ADDRESS_MARK_NOT_FOUND_FOR_DATA_FIELD = 0x1300,
        /// <summary>
        /// Recorded Entity Not Found. Value <c>0x1400</c>.
        /// </summary>
        SKC_RECORDED_ENTITY_NOT_FOUND = 0x1400,
        /// <summary>
        /// Record Not Found. Value <c>0x1401</c>.
        /// </summary>
        SKC_RECORD_NOT_FOUND = 0x1401,
        /// <summary>
        /// Filemark or Setmark Not Found. Value <c>0x1402</c>.
        /// </summary>
        SKC_FILEMARK_OR_SETMARK_NOT_FOUND = 0x1402,
        /// <summary>
        /// End Of Data Not Found. Value <c>0x1403</c>.
        /// </summary>
        SKC_END_OF_DATA_NOT_FOUND = 0x1403,
        /// <summary>
        /// Block Sequence Error. Value <c>0x1404</c>.
        /// </summary>
        SKC_BLOCK_SEQUENCE_ERROR = 0x1404,
        /// <summary>
        /// Record Not Found Recommend Reassignment. Value <c>0x1405</c>.
        /// </summary>
        SKC_RECORD_NOT_FOUND_RECOMMEND_REASSIGNMENT = 0x1405,
        /// <summary>
        /// Record Not Found Data Auto Reallocated. Value <c>0x1406</c>.
        /// </summary>
        SKC_RECORD_NOT_FOUND_DATA_AUTO_REALLOCATED = 0x1406,
        /// <summary>
        /// Random Positioning Error. Value <c>0x1500</c>.
        /// </summary>
        SKC_RANDOM_POSITIONING_ERROR = 0x1500,
        /// <summary>
        /// Mechanical Positioning Error. Value <c>0x1501</c>.
        /// </summary>
        SKC_MECHANICAL_POSITIONING_ERROR = 0x1501,
        /// <summary>
        /// Positioning Error Detected By Read Of Medium. Value <c>0x1502</c>.
        /// </summary>
        SKC_POSITIONING_ERROR_DETECTED_BY_READ_OF_MEDIUM = 0x1502,
        /// <summary>
        /// Data Synchronization Mark Error. Value <c>0x1600</c>.
        /// </summary>
        SKC_DATA_SYNCHRONIZATION_MARK_ERROR = 0x1600,
        /// <summary>
        /// Data Synchronization Error Data Rewritten. Value <c>0x1601</c>.
        /// </summary>
        SKC_DATA_SYNCHRONIZATION_ERROR_DATA_REWRITTEN = 0x1601,
        /// <summary>
        /// Data Synchronization Error Recommend Rewrite. Value <c>0x1602</c>.
        /// </summary>
        SKC_DATA_SYNCHRONIZATION_ERROR_RECOMMEND_REWRITE = 0x1602,
        /// <summary>
        /// Data Synchronization Error Data Auto Reallocated. Value <c>0x1603</c>.
        /// </summary>
        SKC_DATA_SYNCHRONIZATION_ERROR_DATA_AUTO_REALLOCATED = 0x1603,
        /// <summary>
        /// Data Synchronization Error Recommend Reassignment. Value <c>0x1604</c>.
        /// </summary>
        SKC_DATA_SYNCHRONIZATION_ERROR_RECOMMEND_REASSIGNMENT = 0x1604,
        /// <summary>
        /// Recovered Data With No Error Correction Applied. Value <c>0x1700</c>.
        /// </summary>
        SKC_RECOVERED_DATA_WITH_NO_ERROR_CORRECTION_APPLIED = 0x1700,
        /// <summary>
        /// Recovered Data With Retries. Value <c>0x1701</c>.
        /// </summary>
        SKC_RECOVERED_DATA_WITH_RETRIES = 0x1701,
        /// <summary>
        /// Recovered Data With Positive Head Offset. Value <c>0x1702</c>.
        /// </summary>
        SKC_RECOVERED_DATA_WITH_POSITIVE_HEAD_OFFSET = 0x1702,
        /// <summary>
        /// Recovered Data With Negative Head Offset. Value <c>0x1703</c>.
        /// </summary>
        SKC_RECOVERED_DATA_WITH_NEGATIVE_HEAD_OFFSET = 0x1703,
        /// <summary>
        /// Recovered Data With Retries And or CIRC Applied. Value <c>0x1704</c>.
        /// </summary>
        SKC_RECOVERED_DATA_WITH_RETRIES_AND_OR_CIRC_APPLIED = 0x1704,
        /// <summary>
        /// Recovered Data Using Previous Sector ID. Value <c>0x1705</c>.
        /// </summary>
        SKC_RECOVERED_DATA_USING_PREVIOUS_SECTOR_ID = 0x1705,
        /// <summary>
        /// Recovered Data Without ECC Data Auto Reallocated. Value <c>0x1706</c>.
        /// </summary>
        SKC_RECOVERED_DATA_WITHOUT_ECC_DATA_AUTO_REALLOCATED = 0x1706,
        /// <summary>
        /// Recovered Data Without ECC Recommend Reassignment. Value <c>0x1707</c>.
        /// </summary>
        SKC_RECOVERED_DATA_WITHOUT_ECC_RECOMMEND_REASSIGNMENT = 0x1707,
        /// <summary>
        /// Recovered Data Without ECC Recommend Rewrite. Value <c>0x1708</c>.
        /// </summary>
        SKC_RECOVERED_DATA_WITHOUT_ECC_RECOMMEND_REWRITE = 0x1708,
        /// <summary>
        /// Recovered Data Without ECC Data Rewritten. Value <c>0x1809</c>.
        /// </summary>
        SKC_RECOVERED_DATA_WITHOUT_ECC_DATA_REWRITTEN = 0x1809,
        /// <summary>
        /// Recovered Data With Error Correction Applied. Value <c>0x1800</c>.
        /// </summary>
        SKC_RECOVERED_DATA_WITH_ERROR_CORRECTION_APPLIED = 0x1800,
        /// <summary>
        /// Recovered Data With Error Correction Retries Applied. Value <c>0x1801</c>.
        /// </summary>
        SKC_RECOVERED_DATA_WITH_ERROR_CORRECTION_RETRIES_APPLIED = 0x1801,
        /// <summary>
        /// Recovered Data Data Auto Reallocated. Value <c>0x1802</c>.
        /// </summary>
        SKC_RECOVERED_DATA_DATA_AUTO_REALLOCATED = 0x1802,
        /// <summary>
        /// Recovered Data With CIRC. Value <c>0x1803</c>.
        /// </summary>
        SKC_RECOVERED_DATA_WITH_CIRC = 0x1803,
        /// <summary>
        /// Recovered Data With L Ec. Value <c>0x1804</c>.
        /// </summary>
        SKC_RECOVERED_DATA_WITH_L_EC = 0x1804,
        /// <summary>
        /// Recovered Data Recommend Reassignment. Value <c>0x1805</c>.
        /// </summary>
        SKC_RECOVERED_DATA_RECOMMEND_REASSIGNMENT = 0x1805,
        /// <summary>
        /// Recovered Data Recommend Rewrite. Value <c>0x1806</c>.
        /// </summary>
        SKC_RECOVERED_DATA_RECOMMEND_REWRITE = 0x1806,
        /// <summary>
        /// Recovered Data With ECC Data Rewritten. Value <c>0x1807</c>.
        /// </summary>
        SKC_RECOVERED_DATA_WITH_ECC_DATA_REWRITTEN = 0x1807,
        /// <summary>
        /// Defect List Error. Value <c>0x1900</c>.
        /// </summary>
        SKC_DEFECT_LIST_ERROR = 0x1900,
        /// <summary>
        /// Defect List Not Available. Value <c>0x1901</c>.
        /// </summary>
        SKC_DEFECT_LIST_NOT_AVAILABLE = 0x1901,
        /// <summary>
        /// Defect List Error In Primary List. Value <c>0x1902</c>.
        /// </summary>
        SKC_DEFECT_LIST_ERROR_IN_PRIMARY_LIST = 0x1902,
        /// <summary>
        /// Defect List Error In Grown List. Value <c>0x1903</c>.
        /// </summary>
        SKC_DEFECT_LIST_ERROR_IN_GROWN_LIST = 0x1903,
        /// <summary>
        /// Parameter List Length Error. Value <c>0x1a00</c>.
        /// </summary>
        SKC_PARAMETER_LIST_LENGTH_ERROR = 0x1a00,
        /// <summary>
        /// Synchronous Data Transfer Error. Value <c>0x1b00</c>.
        /// </summary>
        SKC_SYNCHRONOUS_DATA_TRANSFER_ERROR = 0x1b00,
        /// <summary>
        /// Defect List Not Found. Value <c>0x1c00</c>.
        /// </summary>
        SKC_DEFECT_LIST_NOT_FOUND = 0x1c00,
        /// <summary>
        /// Primary Defect List Not Found. Value <c>0x1c01</c>.
        /// </summary>
        SKC_PRIMARY_DEFECT_LIST_NOT_FOUND = 0x1c01,
        /// <summary>
        /// Grown Defect List Not Found. Value <c>0x1c02</c>.
        /// </summary>
        SKC_GROWN_DEFECT_LIST_NOT_FOUND = 0x1c02,
        /// <summary>
        /// Miscompare During Verify Operation. Value <c>0x1d00</c>.
        /// </summary>
        SKC_MISCOMPARE_DURING_VERIFY_OPERATION = 0x1d00,
        /// <summary>
        /// Recovered ID With ECC Correction. Value <c>0x1e00</c>.
        /// </summary>
        SKC_RECOVERED_ID_WITH_ECC_CORRECTION = 0x1e00,
        /// <summary>
        /// Partial Defect List Transfer. Value <c>0x1f00</c>.
        /// </summary>
        SKC_PARTIAL_DEFECT_LIST_TRANSFER = 0x1f00,
        /// <summary>
        /// Invalid Command Operation Code. Value <c>0x2000</c>.
        /// </summary>
        SKC_INVALID_COMMAND_OPERATION_CODE = 0x2000,
        /// <summary>
        /// Logical Block Address Out Of Range. Value <c>0x2100</c>.
        /// </summary>
        SKC_LOGICAL_BLOCK_ADDRESS_OUT_OF_RANGE = 0x2100,
        /// <summary>
        /// Invalid Element Address. Value <c>0x2101</c>.
        /// </summary>
        SKC_INVALID_ELEMENT_ADDRESS = 0x2101,
        /// <summary>
        /// Illegal Function. Value <c>0x2200</c>. Note: "should use 0x2000, 0x2400, or 0x2600".
        /// </summary>
        SKC_ILLEGAL_FUNCTION = 0x2200, // "should use 0x2000, 0x2400, or 0x2600"
        /// <summary>
        /// Invalid Field In CDB. Value <c>0x2400</c>.
        /// </summary>
        SKC_INVALID_FIELD_IN_CDB = 0x2400,
        /// <summary>
        /// Logical Unit Not Supported. Value <c>0x2500</c>.
        /// </summary>
        SKC_LOGICAL_UNIT_NOT_SUPPORTED = 0x2500,
        /// <summary>
        /// Invalid Field In Parameter List. Value <c>0x2600</c>.
        /// </summary>
        SKC_INVALID_FIELD_IN_PARAMETER_LIST = 0x2600,
        /// <summary>
        /// Parameter Not Supported. Value <c>0x2601</c>.
        /// </summary>
        SKC_PARAMETER_NOT_SUPPORTED = 0x2601,
        /// <summary>
        /// Parameter Value Invalid. Value <c>0x2602</c>.
        /// </summary>
        SKC_PARAMETER_VALUE_INVALID = 0x2602,
        /// <summary>
        /// Threshold Parameters Not Supported. Value <c>0x2603</c>.
        /// </summary>
        SKC_THRESHOLD_PARAMETERS_NOT_SUPPORTED = 0x2603,
        /// <summary>
        /// Invalid Release Of Active Persistent Reservation. Value <c>0x2604</c>.
        /// </summary>
        SKC_INVALID_RELEASE_OF_ACTIVE_PERSISTENT_RESERVATION = 0x2604,
        /// <summary>
        /// Write Protected. Value <c>0x2700</c>.
        /// </summary>
        SKC_WRITE_PROTECTED = 0x2700,
        /// <summary>
        /// Not Ready To Ready Transition Medium May Have Changed. Value <c>0x2800</c>.
        /// </summary>
        SKC_NOT_READY_TO_READY_TRANSITION_MEDIUM_MAY_HAVE_CHANGED = 0x2800,
        /// <summary>
        /// Import or Export Element Accessed. Value <c>0x2801</c>.
        /// </summary>
        SKC_IMPORT_OR_EXPORT_ELEMENT_ACCESSED = 0x2801,
        /// <summary>
        /// Power On Reset or Bus Device Reset Occurred. Value <c>0x2900</c>.
        /// </summary>
        SKC_POWER_ON_RESET_OR_BUS_DEVICE_RESET_OCCURRED = 0x2900,
        /// <summary>
        /// Power On Occurred. Value <c>0x2901</c>.
        /// </summary>
        SKC_POWER_ON_OCCURRED = 0x2901,
        /// <summary>
        /// SCSI Bus Reset Occurred. Value <c>0x2902</c>.
        /// </summary>
        SKC_SCSI_BUS_RESET_OCCURRED = 0x2902,
        /// <summary>
        /// SCSI Bus Device Reset Function Occurred. Value <c>0x2903</c>.
        /// </summary>
        SKC_SCSI_BUS_DEVICE_RESET_FUNCTION_OCCURRED = 0x2903,
        /// <summary>
        /// Parameters Changed. Value <c>0x2a00</c>.
        /// </summary>
        SKC_PARAMETERS_CHANGED = 0x2a00,
        /// <summary>
        /// Mode Parameters Changed. Value <c>0x2a01</c>.
        /// </summary>
        SKC_MODE_PARAMETERS_CHANGED = 0x2a01,
        /// <summary>
        /// Log Parameters Changed. Value <c>0x2a02</c>.
        /// </summary>
        SKC_LOG_PARAMETERS_CHANGED = 0x2a02,
        /// <summary>
        /// Reservations Preempted. Value <c>0x2a03</c>.
        /// </summary>
        SKC_RESERVATIONS_PREEMPTED = 0x2a03,
        /// <summary>
        /// Copy Cannot Execute Since Host Cannot Disconnect. Value <c>0x2b00</c>.
        /// </summary>
        SKC_COPY_CANNOT_EXECUTE_SINCE_HOST_CANNOT_DISCONNECT = 0x2b00,
        /// <summary>
        /// Command Sequence Error. Value <c>0x2c00</c>.
        /// </summary>
        SKC_COMMAND_SEQUENCE_ERROR = 0x2c00,
        /// <summary>
        /// Too Many Windows Specified. Value <c>0x2c01</c>.
        /// </summary>
        SKC_TOO_MANY_WINDOWS_SPECIFIED = 0x2c01,
        /// <summary>
        /// Invalid Combination Of Windows Specified. Value <c>0x2c02</c>.
        /// </summary>
        SKC_INVALID_COMBINATION_OF_WINDOWS_SPECIFIED = 0x2c02,
        /// <summary>
        /// Overwrite Error On Update In Place. Value <c>0x2d00</c>.
        /// </summary>
        SKC_OVERWRITE_ERROR_ON_UPDATE_IN_PLACE = 0x2d00,
        /// <summary>
        /// Commands Cleared By Another Initiator. Value <c>0x2f00</c>.
        /// </summary>
        SKC_COMMANDS_CLEARED_BY_ANOTHER_INITIATOR = 0x2f00,
        /// <summary>
        /// Incompatible Medium Installed. Value <c>0x3000</c>.
        /// </summary>
        SKC_INCOMPATIBLE_MEDIUM_INSTALLED = 0x3000,
        /// <summary>
        /// Cannot Read Medium Unknown Format. Value <c>0x3001</c>.
        /// </summary>
        SKC_CANNOT_READ_MEDIUM_UNKNOWN_FORMAT = 0x3001,
        /// <summary>
        /// Cannot Read Medium Incompatible Format. Value <c>0x3002</c>.
        /// </summary>
        SKC_CANNOT_READ_MEDIUM_INCOMPATIBLE_FORMAT = 0x3002,
        /// <summary>
        /// Cleaning Cartridge Installed. Value <c>0x3003</c>.
        /// </summary>
        SKC_CLEANING_CARTRIDGE_INSTALLED = 0x3003,
        /// <summary>
        /// Cannot Write Medium Unknown Format. Value <c>0x3004</c>.
        /// </summary>
        SKC_CANNOT_WRITE_MEDIUM_UNKNOWN_FORMAT = 0x3004,
        /// <summary>
        /// Cannot Write Medium Incompatible Format. Value <c>0x3005</c>.
        /// </summary>
        SKC_CANNOT_WRITE_MEDIUM_INCOMPATIBLE_FORMAT = 0x3005,
        /// <summary>
        /// Cannot Format Medium Incompatible Medium. Value <c>0x3006</c>.
        /// </summary>
        SKC_CANNOT_FORMAT_MEDIUM_INCOMPATIBLE_MEDIUM = 0x3006,
        /// <summary>
        /// Cleaning Failure. Value <c>0x3007</c>.
        /// </summary>
        SKC_CLEANING_FAILURE = 0x3007,
        /// <summary>
        /// Medium Format Corrupted. Value <c>0x3100</c>.
        /// </summary>
        SKC_MEDIUM_FORMAT_CORRUPTED = 0x3100,
        /// <summary>
        /// Format Command Failed. Value <c>0x3101</c>.
        /// </summary>
        SKC_FORMAT_COMMAND_FAILED = 0x3101,
        /// <summary>
        /// No Defect Spare Location Available. Value <c>0x3200</c>.
        /// </summary>
        SKC_NO_DEFECT_SPARE_LOCATION_AVAILABLE = 0x3200,
        /// <summary>
        /// Defect List Update Failure. Value <c>0x3201</c>.
        /// </summary>
        SKC_DEFECT_LIST_UPDATE_FAILURE = 0x3201,
        /// <summary>
        /// Tape Length Error. Value <c>0x3300</c>.
        /// </summary>
        SKC_TAPE_LENGTH_ERROR = 0x3300,
        /// <summary>
        /// Ribbon Ink or Toner Failure. Value <c>0x3600</c>.
        /// </summary>
        SKC_RIBBON_INK_OR_TONER_FAILURE = 0x3600,
        /// <summary>
        /// Rounded Parameter. Value <c>0x3700</c>.
        /// </summary>
        SKC_ROUNDED_PARAMETER = 0x3700,
        /// <summary>
        /// Saving Parameters Not Supported. Value <c>0x3900</c>.
        /// </summary>
        SKC_SAVING_PARAMETERS_NOT_SUPPORTED = 0x3900,
        /// <summary>
        /// Medium Not Present. Value <c>0x3a00</c>.
        /// </summary>
        SKC_MEDIUM_NOT_PRESENT = 0x3a00,
        /// <summary>
        /// Sequential Positioning Error. Value <c>0x3b00</c>.
        /// </summary>
        SKC_SEQUENTIAL_POSITIONING_ERROR = 0x3b00,
        /// <summary>
        /// Tape Position Error At Beginning Of Medium. Value <c>0x3b01</c>.
        /// </summary>
        SKC_TAPE_POSITION_ERROR_AT_BEGINNING_OF_MEDIUM = 0x3b01,
        /// <summary>
        /// Tape Position Error At End Of Medium. Value <c>0x3b02</c>.
        /// </summary>
        SKC_TAPE_POSITION_ERROR_AT_END_OF_MEDIUM = 0x3b02,
        /// <summary>
        /// Tape or Electronic Vertical Forms Unit Not Ready. Value <c>0x3b03</c>.
        /// </summary>
        SKC_TAPE_OR_ELECTRONIC_VERTICAL_FORMS_UNIT_NOT_READY = 0x3b03,
        /// <summary>
        /// Slew Failure. Value <c>0x3b04</c>.
        /// </summary>
        SKC_SLEW_FAILURE = 0x3b04,
        /// <summary>
        /// Paper Jam. Value <c>0x3b05</c>.
        /// </summary>
        SKC_PAPER_JAM = 0x3b05,
        /// <summary>
        /// Failed To Sense Top Of Form. Value <c>0x3b06</c>.
        /// </summary>
        SKC_FAILED_TO_SENSE_TOP_OF_FORM = 0x3b06,
        /// <summary>
        /// Failed To Sense Bottom Of Form. Value <c>0x3b07</c>.
        /// </summary>
        SKC_FAILED_TO_SENSE_BOTTOM_OF_FORM = 0x3b07,
        /// <summary>
        /// Reposition Error. Value <c>0x3b08</c>.
        /// </summary>
        SKC_REPOSITION_ERROR = 0x3b08,
        /// <summary>
        /// Read Past End Of Medium. Value <c>0x3b09</c>.
        /// </summary>
        SKC_READ_PAST_END_OF_MEDIUM = 0x3b09,
        /// <summary>
        /// Read Past Beginning Of Medium. Value <c>0x3b0a</c>.
        /// </summary>
        SKC_READ_PAST_BEGINNING_OF_MEDIUM = 0x3b0a,
        /// <summary>
        /// Position Past End Of Medium. Value <c>0x3b0b</c>.
        /// </summary>
        SKC_POSITION_PAST_END_OF_MEDIUM = 0x3b0b,
        /// <summary>
        /// Position Past Beginning Of Medium. Value <c>0x3b0c</c>.
        /// </summary>
        SKC_POSITION_PAST_BEGINNING_OF_MEDIUM = 0x3b0c,
        /// <summary>
        /// Medium Destination Element Full. Value <c>0x3b0d</c>.
        /// </summary>
        SKC_MEDIUM_DESTINATION_ELEMENT_FULL = 0x3b0d,
        /// <summary>
        /// Medium Source Element Empty. Value <c>0x3b0e</c>.
        /// </summary>
        SKC_MEDIUM_SOURCE_ELEMENT_EMPTY = 0x3b0e,
        /// <summary>
        /// Medium Magazine Not Accessible. Value <c>0x3b11</c>.
        /// </summary>
        SKC_MEDIUM_MAGAZINE_NOT_ACCESSIBLE = 0x3b11,
        /// <summary>
        /// Medium Magazine Removed. Value <c>0x3b12</c>.
        /// </summary>
        SKC_MEDIUM_MAGAZINE_REMOVED = 0x3b12,
        /// <summary>
        /// Medium Magazine Inserted. Value <c>0x3b13</c>.
        /// </summary>
        SKC_MEDIUM_MAGAZINE_INSERTED = 0x3b13,
        /// <summary>
        /// Medium Magazine Locked. Value <c>0x3b14</c>.
        /// </summary>
        SKC_MEDIUM_MAGAZINE_LOCKED = 0x3b14,
        /// <summary>
        /// Medium Magazine Unlocked. Value <c>0x3b15</c>.
        /// </summary>
        SKC_MEDIUM_MAGAZINE_UNLOCKED = 0x3b15,
        /// <summary>
        /// Invalid Bits In Identify Message. Value <c>0x3d00</c>.
        /// </summary>
        SKC_INVALID_BITS_IN_IDENTIFY_MESSAGE = 0x3d00,
        /// <summary>
        /// Logical Unit Has Not Self Configured Yet. Value <c>0x3e00</c>.
        /// </summary>
        SKC_LOGICAL_UNIT_HAS_NOT_SELF_CONFIGURED_YET = 0x3e00,
        /// <summary>
        /// Target Operating Conditions Have Changed. Value <c>0x3f00</c>.
        /// </summary>
        SKC_TARGET_OPERATING_CONDITIONS_HAVE_CHANGED = 0x3f00,
        /// <summary>
        /// Microcode Has Been Changed. Value <c>0x3f01</c>.
        /// </summary>
        SKC_MICROCODE_HAS_BEEN_CHANGED = 0x3f01,
        /// <summary>
        /// Changed Operating Definition. Value <c>0x3f02</c>.
        /// </summary>
        SKC_CHANGED_OPERATING_DEFINITION = 0x3f02,
        /// <summary>
        /// Inquiry Data Has Changed. Value <c>0x3f03</c>.
        /// </summary>
        SKC_INQUIRY_DATA_HAS_CHANGED = 0x3f03,
        /// <summary>
        /// RAM Failure. Value <c>0x4000</c>. Note: "should use 0x40nn".
        /// </summary>
        SKC_RAM_FAILURE = 0x4000, // "should use 0x40nn"
        /// <summary>
        /// Diagnostic Failure On Component nn. Value <c>0x4000</c>. Note: LSB is nn (0x80-0xff).
        /// </summary>
        SKC_DIAGNOSTIC_FAILURE_ON_COMPONENT_NN = 0x4000, // LSB is nn (0x80-0xff)
        /// <summary>
        /// Data Path Failure. Value <c>0x4100</c>. Note: "should use 0x40nn".
        /// </summary>
        SKC_DATA_PATH_FAILURE = 0x4100, // "should use 0x40nn"
        /// <summary>
        /// Power On or Self Test Failure. Value <c>0x4200</c>. Note: "should use 0x40nn".
        /// </summary>
        SKC_POWER_ON_OR_SELF_TEST_FAILURE = 0x4200, // "should use 0x40nn"
        /// <summary>
        /// Message Error. Value <c>0x4300</c>.
        /// </summary>
        SKC_MESSAGE_ERROR = 0x4300,
        /// <summary>
        /// Internal Target Failure. Value <c>0x4400</c>.
        /// </summary>
        SKC_INTERNAL_TARGET_FAILURE = 0x4400,
        /// <summary>
        /// Select or Reselect Failure. Value <c>0x4500</c>.
        /// </summary>
        SKC_SELECT_OR_RESELECT_FAILURE = 0x4500,
        /// <summary>
        /// Unsuccessful Soft Reset. Value <c>0x4600</c>.
        /// </summary>
        SKC_UNSUCCESSFUL_SOFT_RESET = 0x4600,
        /// <summary>
        /// SCSI Parity Error. Value <c>0x4700</c>.
        /// </summary>
        SKC_SCSI_PARITY_ERROR = 0x4700,
        /// <summary>
        /// Initiator Detected Error Message Received. Value <c>0x4800</c>.
        /// </summary>
        SKC_INITIATOR_DETECTED_ERROR_MESSAGE_RECEIVED = 0x4800,
        /// <summary>
        /// Invalid Message Error. Value <c>0x4900</c>.
        /// </summary>
        SKC_INVALID_MESSAGE_ERROR = 0x4900,
        /// <summary>
        /// Command Phase Error. Value <c>0x4a00</c>.
        /// </summary>
        SKC_COMMAND_PHASE_ERROR = 0x4a00,
        /// <summary>
        /// Data Phase Error. Value <c>0x4b00</c>.
        /// </summary>
        SKC_DATA_PHASE_ERROR = 0x4b00,
        /// <summary>
        /// Logical Unit Failed Self Configuration. Value <c>0x4c00</c>.
        /// </summary>
        SKC_LOGICAL_UNIT_FAILED_SELF_CONFIGURATION = 0x4c00,
        /// <summary>
        /// Tagged Overlapped Commands nn. Value <c>0x4d00</c>. Note: "queue tag"; LSB is nn.
        /// </summary>
        SKC_TAGGED_OVERLAPPED_COMMANDS_NN = 0x4d00, // "queue tag"; LSB is nn
        /// <summary>
        /// Overlapped Commands Attempted. Value <c>0x4e00</c>.
        /// </summary>
        SKC_OVERLAPPED_COMMANDS_ATTEMPTED = 0x4e00,
        /// <summary>
        /// Write Append Error. Value <c>0x5000</c>.
        /// </summary>
        SKC_WRITE_APPEND_ERROR = 0x5000,
        /// <summary>
        /// Write Append Position Error. Value <c>0x5001</c>.
        /// </summary>
        SKC_WRITE_APPEND_POSITION_ERROR = 0x5001,
        /// <summary>
        /// Position Error Related To Timing. Value <c>0x5002</c>.
        /// </summary>
        SKC_POSITION_ERROR_RELATED_TO_TIMING = 0x5002,
        /// <summary>
        /// Erase Failure. Value <c>0x5100</c>.
        /// </summary>
        SKC_ERASE_FAILURE = 0x5100,
        /// <summary>
        /// Cartridge Fault. Value <c>0x5200</c>.
        /// </summary>
        SKC_CARTRIDGE_FAULT = 0x5200,
        /// <summary>
        /// Media Load or Eject Failed. Value <c>0x5300</c>.
        /// </summary>
        SKC_MEDIA_LOAD_OR_EJECT_FAILED = 0x5300,
        /// <summary>
        /// Unload Tape Failure. Value <c>0x5301</c>.
        /// </summary>
        SKC_UNLOAD_TAPE_FAILURE = 0x5301,
        /// <summary>
        /// Medium Removal Prevented. Value <c>0x5302</c>.
        /// </summary>
        SKC_MEDIUM_REMOVAL_PREVENTED = 0x5302,
        /// <summary>
        /// SCSI To Host System Interface Failure. Value <c>0x5400</c>.
        /// </summary>
        SKC_SCSI_TO_HOST_SYSTEM_INTERFACE_FAILURE = 0x5400,
        /// <summary>
        /// System Resource Failure. Value <c>0x5500</c>.
        /// </summary>
        SKC_SYSTEM_RESOURCE_FAILURE = 0x5500,
        /// <summary>
        /// System Buffer Full. Value <c>0x5501</c>.
        /// </summary>
        SKC_SYSTEM_BUFFER_FULL = 0x5501,
        /// <summary>
        /// Unable To Recover Table Of Contents. Value <c>0x5700</c>.
        /// </summary>
        SKC_UNABLE_TO_RECOVER_TABLE_OF_CONTENTS = 0x5700,
        /// <summary>
        /// Generation Does Not Exist. Value <c>0x5800</c>.
        /// </summary>
        SKC_GENERATION_DOES_NOT_EXIST = 0x5800,
        /// <summary>
        /// Updated Block Read. Value <c>0x5900</c>.
        /// </summary>
        SKC_UPDATED_BLOCK_READ = 0x5900,
        /// <summary>
        /// Operator Request or State Change Input. Value <c>0x5a00</c>. Note: "unspecified".
        /// </summary>
        SKC_OPERATOR_REQUEST_OR_STATE_CHANGE_INPUT = 0x5a00, // "unspecified"
        /// <summary>
        /// Operator Medium Removal Request. Value <c>0x5a01</c>.
        /// </summary>
        SKC_OPERATOR_MEDIUM_REMOVAL_REQUEST = 0x5a01,
        /// <summary>
        /// Operator Selected Write Protect. Value <c>0x5a02</c>.
        /// </summary>
        SKC_OPERATOR_SELECTED_WRITE_PROTECT = 0x5a02,
        /// <summary>
        /// Operator Selected Write Permit. Value <c>0x5a03</c>.
        /// </summary>
        SKC_OPERATOR_SELECTED_WRITE_PERMIT = 0x5a03,
        /// <summary>
        /// Log Exception. Value <c>0x5b00</c>.
        /// </summary>
        SKC_LOG_EXCEPTION = 0x5b00,
        /// <summary>
        /// Threshold Condition Met. Value <c>0x5b01</c>.
        /// </summary>
        SKC_THRESHOLD_CONDITION_MET = 0x5b01,
        /// <summary>
        /// Log Counter At Maximum. Value <c>0x5b02</c>.
        /// </summary>
        SKC_LOG_COUNTER_AT_MAXIMUM = 0x5b02,
        /// <summary>
        /// Log List Codes Exhausted. Value <c>0x5b03</c>.
        /// </summary>
        SKC_LOG_LIST_CODES_EXHAUSTED = 0x5b03,
        /// <summary>
        /// RPL Status Change. Value <c>0x5c00</c>.
        /// </summary>
        SKC_RPL_STATUS_CHANGE = 0x5c00,
        /// <summary>
        /// Spindles Synchronized. Value <c>0x5c01</c>.
        /// </summary>
        SKC_SPINDLES_SYNCHRONIZED = 0x5c01,
        /// <summary>
        /// Spindles Not Synchronized. Value <c>0x5c02</c>.
        /// </summary>
        SKC_SPINDLES_NOT_SYNCHRONIZED = 0x5c02,
        /// <summary>
        /// Failure Prediction Threshold Exceeded. Value <c>0x5d00</c>.
        /// </summary>
        SKC_FAILURE_PREDICTION_THRESHOLD_EXCEEDED = 0x5d00,
        /// <summary>
        /// Failure Prediction Threshold Exceeded False. Value <c>0x5dff</c>. Note: what?!.
        /// </summary>
        SKC_FAILURE_PREDICTION_THRESHOLD_EXCEEDED_FALSE = 0x5dff, // what?!
        /// <summary>
        /// Low Power Condition On. Value <c>0x5e00</c>.
        /// </summary>
        SKC_LOW_POWER_CONDITION_ON = 0x5e00,
        /// <summary>
        /// Idle Condition Activated By Timer. Value <c>0x5e01</c>.
        /// </summary>
        SKC_IDLE_CONDITION_ACTIVATED_BY_TIMER = 0x5e01,
        /// <summary>
        /// Standby Condition Activated By Timer. Value <c>0x5e02</c>.
        /// </summary>
        SKC_STANDBY_CONDITION_ACTIVATED_BY_TIMER = 0x5e02,
        /// <summary>
        /// Idle Condition Activated By Command. Value <c>0x5e03</c>.
        /// </summary>
        SKC_IDLE_CONDITION_ACTIVATED_BY_COMMAND = 0x5e03,
        /// <summary>
        /// Standby Condition Activated By Command. Value <c>0x5e04</c>.
        /// </summary>
        SKC_STANDBY_CONDITION_ACTIVATED_BY_COMMAND = 0x5e04,
        /// <summary>
        /// Lamp Failure. Value <c>0x6000</c>.
        /// </summary>
        SKC_LAMP_FAILURE = 0x6000,
        /// <summary>
        /// Video Acquisition Error. Value <c>0x6100</c>.
        /// </summary>
        SKC_VIDEO_ACQUISITION_ERROR = 0x6100,
        /// <summary>
        /// Unable To Acquire Video. Value <c>0x6101</c>.
        /// </summary>
        SKC_UNABLE_TO_ACQUIRE_VIDEO = 0x6101,
        /// <summary>
        /// Out Of Focus. Value <c>0x6102</c>.
        /// </summary>
        SKC_OUT_OF_FOCUS = 0x6102,
        /// <summary>
        /// Scan Head Positioning Error. Value <c>0x6200</c>.
        /// </summary>
        SKC_SCAN_HEAD_POSITIONING_ERROR = 0x6200,
        /// <summary>
        /// End Of User Area Encountered On This Track. Value <c>0x6300</c>.
        /// </summary>
        SKC_END_OF_USER_AREA_ENCOUNTERED_ON_THIS_TRACK = 0x6300,
        /// <summary>
        /// Illegal Mode For This Track. Value <c>0x6400</c>.
        /// </summary>
        SKC_ILLEGAL_MODE_FOR_THIS_TRACK = 0x6400,
        /// <summary>
        /// Voltage Fault. Value <c>0x6500</c>.
        /// </summary>
        SKC_VOLTAGE_FAULT = 0x6500,
        /// <summary>
        /// Decompression Exception Short Algorithm ID Of nn. Value <c>0x7000</c>. Note: LSB is nn.
        /// </summary>
        SKC_DECOMPRESSION_EXCEPTION_SHORT_ALGORITHM_ID_OF_NN = 0x7000, // LSB is nn
        /// <summary>
        /// Decompression Exception Long Algorithm ID. Value <c>0x7100</c>.
        /// </summary>
        SKC_DECOMPRESSION_EXCEPTION_LONG_ALGORITHM_ID = 0x7100
    };

    // SCSI addtional sense code qualifiers
    /// <summary>
    /// Legacy duplicate of SCSIAdditionalSenseCodeQualifiers retained for the SCSI full-device model; see SCSIAdditionalSenseCodeQualifiers.
    /// </summary>
    public enum SCSI_sense_qualifiers
    {
        /// <summary>
        /// Additional sense code 0x24 - an invalid field was found in the command descriptor block.
        /// </summary>
        SK_ASC_INVALID_FIELD_IN_CDB = 0x24,
        /// <summary>
        /// Additional sense code 0x25 - the addressed logical unit is not supported.
        /// </summary>
        SK_ASC_LOGICAL_UNIT_NOT_SUPPORTED = 0x25,
        /// <summary>
        /// Additional sense code 0x3A - no medium is present in the device. Value <c>0x3a</c>.
        /// </summary>
        SK_ASC_MEDIUM_NOT_PRESENT = 0x3a
    };

    // SCSI commands
    //static const char*const command_names[256];
    /// <summary>
    /// Obsolete duplicate of SCSICommands - do not use; kept only for source-compatibility with the original C port.
    /// </summary>
    public enum SCSI_commands_do_not_use
    {
        /// <summary>
        /// Checks whether the logical unit is ready to accept media-access commands; no data is transferred. Mandatory for all device types. Value <c>0x00</c>.
        /// </summary>
        SC_TEST_UNIT_READY = 0x00,
        /// <summary>
        /// Rewinds the tape to beginning-of-medium; no data transfer. Sequential-access (tape) devices. Value <c>0x01</c>.
        /// </summary>
        SC_REWIND = 0x01,
        /// <summary>
        /// Seeks the heads to logical block zero / track zero; no data transfer. Direct-access devices (obsolete). Value <c>0x01</c>.
        /// </summary>
        SC_REZERO_UNIT = 0x01,
        /// <summary>
        /// Returns the current logical position on the medium to the initiator. Sequential-access devices. Value <c>0x02</c>.
        /// </summary>
        SC_REQUEST_BLOCK_ADDRESS = 0x02,
        /// <summary>
        /// Returns sense data describing the most recent CHECK CONDITION to the initiator. Mandatory for all device types. Value <c>0x03</c>.
        /// </summary>
        SC_REQUEST_SENSE = 0x03,
        /// <summary>
        /// Formats the medium (printer/processor variant of FORMAT UNIT). Device-class specific. Value <c>0x04</c>.
        /// </summary>
        SC_FORMAT = 0x04,
        /// <summary>
        /// Formats the medium into addressable logical blocks and builds the defect map; data-out carries the optional defect/parameter list. Mandatory for direct-access devices. Value <c>0x04</c>.
        /// </summary>
        SC_FORMAT_UNIT = 0x04,
        /// <summary>
        /// Returns the maximum and minimum block lengths the device supports to the initiator. Sequential-access devices. Value <c>0x05</c>.
        /// </summary>
        SC_READ_BLOCK_LIMITS = 0x05,
        /// <summary>
        /// Causes a medium changer to inventory all of its elements; no data transfer. Medium-changer devices. Value <c>0x07</c>.
        /// </summary>
        SC_INITIALIZE_ELEMENT_STATUS = 0x07,
        /// <summary>
        /// Reassigns defective logical blocks to spare locations; the data-out list names the blocks. Direct-access devices. Value <c>0x07</c>.
        /// </summary>
        SC_REASSIGN_BLOCKS = 0x07,
        /// <summary>
        /// Receives a message-system message from the device (6-byte CDB). Communication/processor devices. Value <c>0x08</c>.
        /// </summary>
        SC_GET_MESSAGE_6 = 0x08,
        /// <summary>
        /// Transfers logical blocks to the initiator using the 6-byte CDB (21-bit LBA, 8-bit length). Mandatory for direct-access devices. Value <c>0x08</c>.
        /// </summary>
        SC_READ_6 = 0x08,
        /// <summary>
        /// Receives data from a processor/communication device (shares opcode with READ (6)). Value <c>0x08</c>.
        /// </summary>
        SC_RECEIVE = 0x08,
        /// <summary>
        /// Sends data to be printed to a printer device. Printer devices. Value <c>0x0a</c>.
        /// </summary>
        SC_PRINT = 0x0a,
        /// <summary>
        /// Sends a message-system message to the device (6-byte CDB). Communication/processor devices. Value <c>0x0a</c>.
        /// </summary>
        SC_SEND_MESSAGE_6 = 0x0a,
        /// <summary>
        /// Sends data to a processor/communication device (6-byte CDB). Value <c>0x0a</c>.
        /// </summary>
        SC_SEND_6 = 0x0a,
        /// <summary>
        /// Transfers logical blocks from the initiator using the 6-byte CDB (21-bit LBA, 8-bit length). Direct-access / sequential devices. Value <c>0x0a</c>.
        /// </summary>
        SC_WRITE_6 = 0x0a,
        /// <summary>
        /// Positions the heads to the specified logical block using the 6-byte CDB; no data transfer. Direct-access devices. Value <c>0x0b</c>.
        /// </summary>
        SC_SEEK_6 = 0x0b,
        /// <summary>
        /// Advances the printer form by a number of lines and prints. Printer devices. Value <c>0x0b</c>.
        /// </summary>
        SC_SLEW_AND_PRINT = 0x0b,
        /// <summary>
        /// Positions a sequential device to the specified block. Sequential-access devices. Value <c>0x0c</c>.
        /// </summary>
        SC_SEEK_BLOCK = 0x0c,
        /// <summary>
        /// Reads blocks from tape in the reverse direction toward beginning-of-medium, returning data to the initiator. Sequential-access devices. Value <c>0x0f</c>.
        /// </summary>
        SC_READ_REVERSE = 0x0f,
        /// <summary>
        /// Forces buffered write data held in the device to be committed to the medium; no data transfer. Sequential/printer devices. Value <c>0x10</c>.
        /// </summary>
        SC_SYNCHRONIZE_BUFFER = 0x10,
        /// <summary>
        /// Writes the requested number of filemarks (or setmarks) to tape. Sequential-access devices. Value <c>0x10</c>.
        /// </summary>
        SC_WRITE_FILEMARKS = 0x10,
        /// <summary>
        /// Positions the tape forward or backward over blocks, filemarks or setmarks; no data transfer. Sequential-access devices. Value <c>0x11</c>.
        /// </summary>
        SC_SPACE = 0x11,
        /// <summary>
        /// Returns device identification, type and capability data to the initiator. Mandatory for all device types. Value <c>0x12</c>.
        /// </summary>
        SC_INQUIRY = 0x12,
        /// <summary>
        /// Verifies blocks on the medium (6-byte CDB) without returning data, optionally comparing against transferred data. Sequential devices. Value <c>0x13</c>.
        /// </summary>
        SC_VERIFY_6 = 0x13,
        /// <summary>
        /// Reads data still held in the device buffer back to the initiator after a write failure. Sequential/printer devices. Value <c>0x14</c>.
        /// </summary>
        SC_RECOVER_BUFFERED_DATA = 0x14,
        /// <summary>
        /// Sends mode-page parameters from the initiator to the device using the 6-byte CDB. Common to most device types. Value <c>0x15</c>.
        /// </summary>
        SC_MODE_SELECT_6 = 0x15,
        /// <summary>
        /// Reserves the logical unit (or extents) for the issuing initiator using the 6-byte CDB. Common to most device types. Value <c>0x16</c>.
        /// </summary>
        SC_RESERVE_6 = 0x16,
        /// <summary>
        /// Reserves the whole logical unit for the issuing initiator. Common to most device types. Value <c>0x16</c>.
        /// </summary>
        SC_RESERVE_UNIT = 0x16,
        /// <summary>
        /// Releases a reservation previously made with RESERVE using the 6-byte CDB. Common to most device types. Value <c>0x17</c>.
        /// </summary>
        SC_RELEASE_6 = 0x17,
        /// <summary>
        /// Releases a logical-unit reservation previously made with RESERVE UNIT. Common to most device types. Value <c>0x17</c>.
        /// </summary>
        SC_RELEASE_UNIT = 0x17,
        /// <summary>
        /// Copies data between two logical units without routing it through the initiator. Optional, all device types. Value <c>0x18</c>.
        /// </summary>
        SC_COPY = 0x18,
        /// <summary>
        /// Erases part or all of the medium ahead of the current position; no data transfer. Sequential/optical devices. Value <c>0x19</c>.
        /// </summary>
        SC_ERASE = 0x19,
        /// <summary>
        /// Returns mode-page parameters to the initiator using the 6-byte CDB. Common to most device types. Value <c>0x1a</c>.
        /// </summary>
        SC_MODE_SENSE_6 = 0x1a,
        /// <summary>
        /// Loads, unloads, tensions or retensions the tape; no data transfer. Sequential-access devices. Value <c>0x1b</c>.
        /// </summary>
        SC_LOAD_UNLOAD = 0x1b,
        /// <summary>
        /// Initiates a scan operation on a scanner device. Scanner devices. Value <c>0x1b</c>.
        /// </summary>
        SC_SCAN = 0x1b,
        /// <summary>
        /// Stops the current print operation. Printer devices. Value <c>0x1b</c>.
        /// </summary>
        SC_STOP_PRINT = 0x1b,
        /// <summary>
        /// Spins the medium up or down and controls load/eject; no data transfer. Direct-access / CD devices. Value <c>0x1b</c>.
        /// </summary>
        SC_START_STOP_UNIT = 0x1b,
        /// <summary>
        /// Returns the results of a previous SEND DIAGNOSTIC to the initiator. Common to most device types. Value <c>0x1c</c>.
        /// </summary>
        SC_RECEIVE_DIAGNOSTIC_RESULTS = 0x1c,
        /// <summary>
        /// Asks the device to run self-test or diagnostic pages supplied in the data-out buffer. Mandatory for most device types. Value <c>0x1d</c>.
        /// </summary>
        SC_SEND_DIAGNOSTIC = 0x1d,
        /// <summary>
        /// Locks or unlocks the medium against operator/eject removal; no data transfer. Removable-media devices. Value <c>0x1e</c>.
        /// </summary>
        SC_PREVENT_ALLOW_MEDIUM_REMOVAL = 0x1e,
        /// <summary>
        /// Returns the current and formattable capacities of the medium to the initiator. MMC/removable devices. Value <c>0x23</c>.
        /// </summary>
        SC_READ_FORMAT_CAPACITIES = 0x23,
        /// <summary>
        /// Defines the scan window/parameters for a scanner. Scanner devices. Value <c>0x24</c>.
        /// </summary>
        SC_SET_WINDOW = 0x24,
        /// <summary>
        /// Returns the current scan window parameters to the initiator. Scanner devices. Value <c>0x25</c>.
        /// </summary>
        SC_GET_WINDOW = 0x25,
        /// <summary>
        /// Returns the last logical block address and block length of the device to the initiator. Mandatory for direct-access devices. Value <c>0x25</c>.
        /// </summary>
        SC_READ_CAPACITY = 0x25,
        /// <summary>
        /// Returns the recorded capacity of a CD to the initiator. CD-ROM/MMC devices. Value <c>0x25</c>.
        /// </summary>
        SC_READ_CD_RECORDED_CAPACITY = 0x25,
        /// <summary>
        /// Receives a message-system message from the device (10-byte CDB). Communication/processor devices. Value <c>0x28</c>.
        /// </summary>
        SC_GET_MESSAGE_10 = 0x28,
        /// <summary>
        /// Transfers logical blocks to the initiator using the 10-byte CDB (32-bit LBA, 16-bit length). Mandatory for direct-access devices. Value <c>0x28</c>.
        /// </summary>
        SC_READ_10 = 0x28,
        /// <summary>
        /// Returns the maximum generation address of an updated block to the initiator. Optical-memory devices. Value <c>0x29</c>.
        /// </summary>
        SC_READ_GENERATION = 0x29,
        /// <summary>
        /// Sends a message-system message to the device (10-byte CDB). Communication/processor devices. Value <c>0x2a</c>.
        /// </summary>
        SC_SEND_MESSAGE_10 = 0x2a,
        /// <summary>
        /// Sends data to the device using the 10-byte CDB. Scanner/processor devices. Value <c>0x2a</c>.
        /// </summary>
        SC_SEND_10 = 0x2a,
        /// <summary>
        /// Transfers logical blocks from the initiator using the 10-byte CDB (32-bit LBA, 16-bit length). Mandatory for direct-access devices. Value <c>0x2a</c>.
        /// </summary>
        SC_WRITE_10 = 0x2a,
        /// <summary>
        /// Positions a sequential device to a specified logical block address; no data transfer. Sequential-access devices. Value <c>0x2b</c>.
        /// </summary>
        SC_LOCATE = 0x2b,
        /// <summary>
        /// Moves a medium changer's transport to the specified element. Medium-changer devices. Value <c>0x2b</c>.
        /// </summary>
        SC_POSITION_TO_ELEMENT = 0x2b,
        /// <summary>
        /// Positions the heads to the specified logical block using the 10-byte CDB; no data transfer. Direct-access devices. Value <c>0x2b</c>.
        /// </summary>
        SC_SEEK_10 = 0x2b,
        /// <summary>
        /// Erases blocks starting at a 32-bit LBA (10-byte CDB); no data transfer. Optical devices. Value <c>0x2c</c>.
        /// </summary>
        SC_ERASE_10 = 0x2c,
        /// <summary>
        /// Reads a specific generation of an updated block back to the initiator. Optical-memory devices. Value <c>0x2d</c>.
        /// </summary>
        SC_READ_UPDATED_BLOCK = 0x2d,
        /// <summary>
        /// Writes blocks from the initiator then verifies them on the medium (10-byte CDB). Direct-access devices. Value <c>0x2e</c>.
        /// </summary>
        SC_WRITE_AND_VERIFY_10 = 0x2e,
        /// <summary>
        /// Verifies blocks on the medium (10-byte CDB), optionally byte-comparing against transferred data. Direct-access devices. Value <c>0x2f</c>.
        /// </summary>
        SC_VERIFY_10 = 0x2f,
        /// <summary>
        /// Searches the medium for a block whose data is greater than the supplied pattern (10-byte CDB). Direct-access (obsolete). Value <c>0x30</c>.
        /// </summary>
        SC_SEARCH_DATA_HIGH_10 = 0x30,
        /// <summary>
        /// Positions an optical/object device to the specified object. Optical devices. Value <c>0x31</c>.
        /// </summary>
        SC_OBJECT_POSITION = 0x31,
        /// <summary>
        /// Searches the medium for a block whose data equals the supplied pattern (10-byte CDB). Direct-access (obsolete). Value <c>0x31</c>.
        /// </summary>
        SC_SEARCH_DATA_EQUAL_10 = 0x31,
        /// <summary>
        /// Searches the medium for a block whose data is less than the supplied pattern (10-byte CDB). Direct-access (obsolete). Value <c>0x32</c>.
        /// </summary>
        SC_SEARCH_DATA_LOW_10 = 0x32,
        /// <summary>
        /// Defines the logical-block boundaries within which subsequent commands may operate (10-byte CDB). Direct-access (obsolete). Value <c>0x33</c>.
        /// </summary>
        SC_SET_LIMITS_10 = 0x33,
        /// <summary>
        /// Requests the device to pre-read blocks into its cache without returning them to the initiator. Direct-access devices. Value <c>0x34</c>.
        /// </summary>
        SC_PREFETCH = 0x34,
        /// <summary>
        /// Returns the current logical/physical tape position to the initiator. Sequential-access devices. Value <c>0x34</c>.
        /// </summary>
        SC_READ_POSITION = 0x34,
        /// <summary>
        /// Forces cached write data for the given LBA range to be committed to the medium; no data transfer. Direct-access devices. Value <c>0x35</c>.
        /// </summary>
        SC_SYNCHRONIZE_CACHE = 0x35,
        /// <summary>
        /// Locks or unlocks a range of logical blocks in the device cache. Direct-access devices. Value <c>0x36</c>.
        /// </summary>
        SC_LOCK_UNLOCK_CACHE = 0x36,
        /// <summary>
        /// Returns the primary and/or grown defect list to the initiator (10-byte CDB). Direct-access devices. Value <c>0x37</c>.
        /// </summary>
        SC_READ_DEFECT_DATA_10 = 0x37,
        /// <summary>
        /// Scans the medium for written/blank areas and reports their boundaries. Optical/WORM devices. Value <c>0x38</c>.
        /// </summary>
        SC_MEDIUM_SCAN = 0x38,
        /// <summary>
        /// Compares data from two logical units (extended-copy family) without involving the initiator. Optional. Value <c>0x39</c>.
        /// </summary>
        SC_COMPARE = 0x39,
        /// <summary>
        /// As COPY, but the copied data is verified after writing. Optional. Value <c>0x3a</c>.
        /// </summary>
        SC_COPY_AND_VERIFY = 0x3a,
        /// <summary>
        /// Writes data (often microcode or buffer test patterns) into the device's data buffer. Common to most device types. Value <c>0x3b</c>.
        /// </summary>
        SC_WRITE_BUFFER = 0x3b,
        /// <summary>
        /// Reads the device's data buffer (or its descriptor) back to the initiator, mainly for diagnostics. Common to most device types. Value <c>0x3c</c>.
        /// </summary>
        SC_READ_BUFFER = 0x3c,
        /// <summary>
        /// Writes a new generation of a previously written block. Optical-memory devices. Value <c>0x3d</c>.
        /// </summary>
        SC_UPDATE_BLOCK = 0x3d,
        /// <summary>
        /// Reads a block together with its ECC bytes to the initiator for diagnostics. Direct-access devices. Value <c>0x3e</c>.
        /// </summary>
        SC_READ_LONG = 0x3e,
        /// <summary>
        /// Writes a block together with supplied ECC bytes, used to create deliberate defects for testing. Direct-access devices. Value <c>0x3f</c>.
        /// </summary>
        SC_WRITE_LONG = 0x3f,
        /// <summary>
        /// Changes the SCSI protocol level/operating definition the device presents. Common to most device types. Value <c>0x40</c>.
        /// </summary>
        SC_CHANGE_DEFINITION = 0x40,
        /// <summary>
        /// Writes a single block of data repeatedly across a range of LBAs. Direct-access devices. Value <c>0x41</c>.
        /// </summary>
        SC_WRITE_SAME = 0x41,
        /// <summary>
        /// Returns CD sub-channel data (current audio position, Q sub-channel) to the initiator. CD-ROM devices. Value <c>0x42</c>.
        /// </summary>
        SC_READ_SUB_CHANNEL = 0x42,
        /// <summary>
        /// Returns the CD table of contents, PMA or ATIP information to the initiator. CD-ROM/MMC devices. Value <c>0x43</c>.
        /// </summary>
        SC_READ_TOC_PMA_ATIP = 0x43,
        /// <summary>
        /// Returns the header of the addressed CD block (mode and absolute address) to the initiator. CD-ROM devices. Value <c>0x44</c>.
        /// </summary>
        SC_READ_HEADER = 0x44,
        /// <summary>
        /// Begins audio playback over a range of CD blocks (10-byte CDB); no data transfer to the initiator. CD-ROM devices. Value <c>0x45</c>.
        /// </summary>
        SC_PLAY_AUDIO_10 = 0x45,
        /// <summary>
        /// Returns the supported feature/profile descriptors of an MMC device to the initiator. MMC devices. Value <c>0x46</c>.
        /// </summary>
        SC_GET_CONFIGURATION = 0x46,
        /// <summary>
        /// Begins audio playback between two MSF (minute-second-frame) addresses. CD-ROM devices. Value <c>0x47</c>.
        /// </summary>
        SC_PLAY_AUDIO_MSF = 0x47,
        /// <summary>
        /// Begins audio playback from a starting track/index to an ending track/index. CD-ROM devices (obsolete). Value <c>0x48</c>.
        /// </summary>
        SC_PLAY_AUDIO_TRACK_INDEX = 0x48,
        /// <summary>
        /// Begins audio playback relative to the start of a track (10-byte CDB). CD-ROM devices (obsolete). Value <c>0x49</c>.
        /// </summary>
        SC_PLAY_TRACK_RELATIVE_10 = 0x49,
        /// <summary>
        /// Returns asynchronous event status (media change, etc.) to the initiator. MMC devices. Value <c>0x4a</c>.
        /// </summary>
        SC_GET_EVENT_STATUS_NOTIFICATION = 0x4a,
        /// <summary>
        /// Pauses or resumes an in-progress audio play/scan operation. CD-ROM devices. Value <c>0x4b</c>.
        /// </summary>
        SC_PAUSE_RESUME = 0x4b,
        /// <summary>
        /// Sends log-page parameters (or clears log counters) from the initiator to the device. Common to most device types. Value <c>0x4c</c>.
        /// </summary>
        SC_LOG_SELECT = 0x4c,
        /// <summary>
        /// Returns log-page statistics/counters to the initiator. Common to most device types. Value <c>0x4d</c>.
        /// </summary>
        SC_LOG_SENSE = 0x4d,
        /// <summary>
        /// Stops an audio play or scan operation on a CD. CD-ROM/MMC devices. Value <c>0x4e</c>.
        /// </summary>
        SC_STOP_PLAY_SCAN = 0x4e,
        /// <summary>
        /// Writes data while the device XORs it with existing data, for RAID parity update. Direct-access (storage-array) devices. Value <c>0x50</c>.
        /// </summary>
        SC_XDWRITE = 0x50,
        /// <summary>
        /// Reads a block, XORs it with supplied data and writes the result back, for RAID parity. Direct-access (storage-array) devices. Value <c>0x51</c>.
        /// </summary>
        SC_XPWRITE = 0x51,
        /// <summary>
        /// Returns recordable-disc status and structure to the initiator. MMC devices. Value <c>0x51</c>.
        /// </summary>
        SC_READ_DISC_INFORMATION = 0x51,
        /// <summary>
        /// Returns information about a track or border of a recordable disc to the initiator. MMC devices. Value <c>0x52</c>.
        /// </summary>
        SC_READ_TRACK_INFORMATION = 0x52,
        /// <summary>
        /// Reads back the XOR data generated by a prior XDWRITE. Direct-access (storage-array) devices. Value <c>0x52</c>.
        /// </summary>
        SC_XDREAD = 0x52,
        /// <summary>
        /// Reserves space on a recordable disc for a track to be written later. MMC devices. Value <c>0x53</c>.
        /// </summary>
        SC_RESERVE_TRACK = 0x53,
        /// <summary>
        /// Sends optimum-power-calibration data to a recorder. MMC devices. Value <c>0x54</c>.
        /// </summary>
        SC_SEND_OPC_INFORMATION = 0x54,
        /// <summary>
        /// Sends mode-page parameters from the initiator to the device using the 10-byte CDB. Common to most device types. Value <c>0x55</c>.
        /// </summary>
        SC_MODE_SELECT_10 = 0x55,
        /// <summary>
        /// Reserves the logical unit (or extents) for the issuing initiator using the 10-byte CDB. Common to most device types. Value <c>0x56</c>.
        /// </summary>
        SC_RESERVE_10 = 0x56,
        /// <summary>
        /// Releases a reservation previously made with RESERVE using the 10-byte CDB. Common to most device types. Value <c>0x57</c>.
        /// </summary>
        SC_RELEASE_10 = 0x57,
        /// <summary>
        /// Repairs a partially-written track on a recordable disc. MMC devices. Value <c>0x58</c>.
        /// </summary>
        SC_REPAIR_TRACK = 0x58,
        /// <summary>
        /// Reads master cue-sheet information from a recorder. MMC devices (obsolete). Value <c>0x59</c>.
        /// </summary>
        SC_READ_MASTER_CUE = 0x59,
        /// <summary>
        /// Returns mode-page parameters to the initiator using the 10-byte CDB. Common to most device types. Value <c>0x5a</c>.
        /// </summary>
        SC_MODE_SENSE_10 = 0x5a,
        /// <summary>
        /// Closes a track, session or border on a recordable disc. MMC devices. Value <c>0x5b</c>.
        /// </summary>
        SC_CLOSE_TRACK_SESSION = 0x5b,
        /// <summary>
        /// Returns the size and free space of a recorder's write buffer to the initiator. MMC devices. Value <c>0x5c</c>.
        /// </summary>
        SC_READ_BUFFER_CAPACITY = 0x5c,
        /// <summary>
        /// Sends a cue sheet describing the disc layout for session-at-once recording. MMC devices. Value <c>0x5d</c>.
        /// </summary>
        SC_SEND_CUE_SHEET = 0x5d,
        /// <summary>
        /// Returns persistent-reservation registration and reservation state to the initiator. Common to most device types. Value <c>0x5e</c>.
        /// </summary>
        SC_PERSISTENT_RESERVE_IN = 0x5e,
        /// <summary>
        /// Registers, reserves, releases or pre-empts persistent reservations from the initiator. Common to most device types. Value <c>0x5f</c>.
        /// </summary>
        SC_PERSISTENT_RESERVE_OUT = 0x5f,
        /// <summary>
        /// Extended XDWRITE (16-byte CDB) for RAID parity-update transfers. Direct-access (storage-array) devices. Value <c>0x80</c>.
        /// </summary>
        SC_XDWRITE_EXTENDED = 0x80,
        /// <summary>
        /// Regenerates data onto a replacement device from the remaining members of a redundancy group. Storage-array devices. Value <c>0x81</c>.
        /// </summary>
        SC_REBUILD = 0x81,
        /// <summary>
        /// Recomputes data from the other members of a redundancy group without writing a replacement. Storage-array devices. Value <c>0x82</c>.
        /// </summary>
        SC_REGENERATE = 0x82,
        /// <summary>
        /// Copies data between multiple source and destination devices under a copy-manager segment descriptor list. Optional, all device types. Value <c>0x83</c>.
        /// </summary>
        SC_EXTENDED_COPY = 0x83,
        /// <summary>
        /// Returns the status/parameters of a prior EXTENDED COPY to the initiator. Optional. Value <c>0x84</c>.
        /// </summary>
        SC_RECEIVE_COPY_RESULTS = 0x84,
        /// <summary>
        /// Returns the list of logical unit numbers accessible through the target to the initiator. Mandatory in SCSI-3. Value <c>0xa0</c>.
        /// </summary>
        SC_REPORT_LUNS = 0xa0,
        /// <summary>
        /// Erases (blanks) all or part of a rewritable CD/DVD. MMC devices. Value <c>0xa1</c>.
        /// </summary>
        SC_BLANK = 0xa1,
        /// <summary>
        /// Sends an event/notification to the device. MMC devices. Value <c>0xa2</c>.
        /// </summary>
        SC_SEND_EVENT = 0xa2,
        /// <summary>
        /// Returns the device's stored identifier to the initiator. Common to most device types. Value <c>0xa3</c>.
        /// </summary>
        SC_REPORT_DEVICE_IDENTIFIER = 0xa3,
        /// <summary>
        /// Sends a copy-protection (CSS/CPRM) key or challenge to the device. DVD/MMC devices. Value <c>0xa3</c>.
        /// </summary>
        SC_SEND_KEY = 0xa3,
        /// <summary>
        /// Returns a copy-protection (CSS/CPRM) key or challenge to the initiator. DVD/MMC devices. Value <c>0xa4</c>.
        /// </summary>
        SC_REPORT_KEY = 0xa4,
        /// <summary>
        /// Stores a device identifier supplied by the initiator. Common to most device types. Value <c>0xa4</c>.
        /// </summary>
        SC_SET_DEVICE_IDENTIFIER = 0xa4,
        /// <summary>
        /// Begins audio playback over a range of CD blocks (12-byte CDB). CD-ROM devices (obsolete). Value <c>0xa5</c>.
        /// </summary>
        SC_PLAY_AUDIO_12 = 0xa5,
        /// <summary>
        /// Loads or unloads medium in a changer-attached drive. Medium-changer devices. Value <c>0xa6</c>.
        /// </summary>
        SC_LOAD_UNLOAD_MEDIUM = 0xa6,
        /// <summary>
        /// Moves medium between elements of a changer attached to this device. Medium-changer devices. Value <c>0xa7</c>.
        /// </summary>
        SC_MOVE_MEDIUM_ATTACHED = 0xa7,
        /// <summary>
        /// Sets the read-ahead/cache position hint for the device. Direct-access devices (obsolete). Value <c>0xa7</c>.
        /// </summary>
        SC_SET_READ_AHEAD = 0xa7,
        /// <summary>
        /// Transfers logical blocks to the initiator using the 12-byte CDB (32-bit LBA, 32-bit length). Direct-access devices. Value <c>0xa8</c>.
        /// </summary>
        SC_READ_12 = 0xa8,
        /// <summary>
        /// Begins audio playback relative to the start of a track (12-byte CDB). CD-ROM devices (obsolete). Value <c>0xa9</c>.
        /// </summary>
        SC_PLAY_RELATIVE_12 = 0xa9,
        /// <summary>
        /// Transfers logical blocks from the initiator using the 12-byte CDB (32-bit LBA, 32-bit length). Direct-access devices. Value <c>0xaa</c>.
        /// </summary>
        SC_WRITE_12 = 0xaa,
        /// <summary>
        /// Erases blocks starting at a 32-bit LBA (12-byte CDB). Optical devices. Value <c>0xac</c>.
        /// </summary>
        SC_ERASE_12 = 0xac,
        /// <summary>
        /// Returns performance and write-speed descriptors of an MMC device to the initiator. MMC devices. Value <c>0xac</c>.
        /// </summary>
        SC_GET_PERFORMANCE = 0xac,
        /// <summary>
        /// Returns physical/format structure data of a DVD to the initiator. DVD/MMC devices. Value <c>0xad</c>.
        /// </summary>
        SC_READ_DVD_STRUCTURE = 0xad,
        /// <summary>
        /// Writes blocks from the initiator then verifies them on the medium (12-byte CDB). Direct-access devices. Value <c>0xae</c>.
        /// </summary>
        SC_WRITE_AND_VERIFY_12 = 0xae,
        /// <summary>
        /// Verifies blocks on the medium (12-byte CDB), optionally byte-comparing against transferred data. Direct-access devices. Value <c>0xaf</c>.
        /// </summary>
        SC_VERIFY_12 = 0xaf,
        /// <summary>
        /// Searches the medium for a block whose data is greater than the supplied pattern (12-byte CDB). Direct-access (obsolete). Value <c>0xb0</c>.
        /// </summary>
        SC_SEARCH_DATA_HIGH_12 = 0xb0,
        /// <summary>
        /// Searches the medium for a block whose data equals the supplied pattern (12-byte CDB). Direct-access (obsolete). Value <c>0xb1</c>.
        /// </summary>
        SC_SEARCH_DATA_EQUAL_12 = 0xb1,
        /// <summary>
        /// Searches the medium for a block whose data is less than the supplied pattern (12-byte CDB). Direct-access (obsolete). Value <c>0xb2</c>.
        /// </summary>
        SC_SEARCH_DATA_LOW_12 = 0xb2,
        /// <summary>
        /// Defines the logical-block boundaries within which subsequent commands may operate (12-byte CDB). Direct-access (obsolete). Value <c>0xb3</c>.
        /// </summary>
        SC_SET_LIMITS_12 = 0xb3,
        /// <summary>
        /// Returns the status of elements in a changer attached to this device. Medium-changer devices. Value <c>0xb4</c>.
        /// </summary>
        SC_READ_ELEMENT_STATUS_ATTACHED = 0xb4,
        /// <summary>
        /// Sets streaming performance parameters for real-time read/write. MMC devices. Value <c>0xb6</c>.
        /// </summary>
        SC_SET_STREAMING = 0xb6,
        /// <summary>
        /// Returns the primary and/or grown defect list to the initiator (12-byte CDB). Direct-access devices. Value <c>0xb7</c>.
        /// </summary>
        SC_READ_DEFECT_DATA_12 = 0xb7,
        /// <summary>
        /// Reads CD sectors addressed by MSF range, returning user data and selected sub-data. CD-ROM/MMC devices. Value <c>0xb9</c>.
        /// </summary>
        SC_READ_CD_MSF = 0xb9,
        /// <summary>
        /// Performs a fast audio scan (forward/back) on an MMC device. MMC devices. Value <c>0xba</c>.
        /// </summary>
        SC_SCAN_MMC = 0xba,
        /// <summary>
        /// Sets the rotational/read speed of a CD/DVD drive. MMC devices. Value <c>0xbb</c>.
        /// </summary>
        SC_SET_CD_SPEED = 0xbb,
        /// <summary>
        /// Begins CD audio playback (12-byte CDB). CD-ROM devices (obsolete). Value <c>0xbc</c>.
        /// </summary>
        SC_PLAY_CD = 0xbc,
        /// <summary>
        /// Returns the state of the drive's changer/loading mechanism to the initiator. MMC devices. Value <c>0xbd</c>.
        /// </summary>
        SC_MECHANISM_STATUS = 0xbd,
        /// <summary>
        /// Reads CD sectors by LBA, returning user data plus selectable headers/sub-channel/C2 data. CD-ROM/MMC devices. Value <c>0xbe</c>.
        /// </summary>
        SC_READ_CD = 0xbe,
        /// <summary>
        /// Sends DVD format/structure data (e.g. for recordable DVD) to the device. DVD/MMC devices. Value <c>0xbf</c>.
        /// </summary>
        SC_SEND_DVD_STRUCTURE = 0xbf
    };

    /// <summary>
    /// Buffer identifiers used by the emulated SCSI device to distinguish its internal data/sense/tape buffers.
    /// </summary>
    public enum SBUF
    {
        /// <summary>
        /// Main data buffer identifier used by the emulated SCSI device's buffer model. Value <c>0</c>.
        /// </summary>
        SBUF_MAIN = 0,
        /// <summary>
        /// Sense-data buffer identifier used by the emulated SCSI device's buffer model. Value <c>1</c>.
        /// </summary>
        SBUF_SENSE = 1,
        /// <summary>
        /// Data-transfer buffer identifier used by the emulated SCSI device's buffer model. Value <c>2</c>.
        /// </summary>
        SBUF_DATA = 2,
        /// <summary>
        /// The sense data now being sent as the answer to a REQUEST SENSE: a copy, so the device's
        /// sense can be cleared or set anew while the bytes are on their way. Value <c>4</c>.
        /// </summary>
        SBUF_SENSE_REPLY = 4,

        /// <summary>
        /// Tape read/write buffer identifier (shares the value of the data buffer). Value <c>2</c>.
        /// </summary>
        TAPE_RW_BUF_ID = 2,
        /// <summary>
        /// Tape play/positioning buffer identifier. Value <c>3</c>.
        /// </summary>
        TAPE_PL_BUF_ID = 3
    };

    #endregion

}

