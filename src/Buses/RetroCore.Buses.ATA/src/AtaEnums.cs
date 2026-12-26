//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.ATA
{
    /// <summary>
    /// ATA command-block task-file register offsets (0-7). Several offsets carry
    /// a different meaning on read versus write.
    /// </summary>
    /// <remarks>
    /// Mapping to the classic IDE I/O block (the host adapter applies its own base
    /// address):
    ///  - <c>0</c> Data (16-bit PIO port).
    ///  - <c>1</c> Error (read) / Features (write).
    ///  - <c>2</c> Sector Count.
    ///  - <c>3</c> LBA[7:0] (a.k.a. Sector Number).
    ///  - <c>4</c> LBA[15:8] (a.k.a. Cylinder Low).
    ///  - <c>5</c> LBA[23:16] (a.k.a. Cylinder High).
    ///  - <c>6</c> Device / Head — DEV select bit, LBA mode bit, LBA[27:24] / head.
    ///  - <c>7</c> Status (read) / Command (write).
    /// </remarks>
    public enum AtaRegister : byte
    {
        /// <summary>16-bit PIO data port (offset 0).</summary>
        Data = 0,

        /// <summary>Error register (read at offset 1).</summary>
        Error = 1,

        /// <summary>Features register (write at offset 1).</summary>
        Features = 1,

        /// <summary>Sector Count register (offset 2).</summary>
        SectorCount = 2,

        /// <summary>LBA[7:0] / Sector Number (offset 3).</summary>
        LbaLow = 3,

        /// <summary>LBA[15:8] / Cylinder Low (offset 4).</summary>
        LbaMid = 4,

        /// <summary>LBA[23:16] / Cylinder High (offset 5).</summary>
        LbaHigh = 5,

        /// <summary>Device / Head register — DEV select, LBA mode, LBA[27:24] / head (offset 6).</summary>
        DriveHead = 6,

        /// <summary>Status register (read at offset 7).</summary>
        Status = 7,

        /// <summary>Command register (write at offset 7).</summary>
        Command = 7,

        /// <summary>
        /// Device Control register (write), the control block register at CS(1:0)=1h, DA(2:0)=6h
        /// (port 3F6h on the AT). Not a task-file offset: the channel reports it to its activity
        /// event under this number (ATA-3, X3T13/2008D revision 7b, 5.2.7).
        /// </summary>
        DeviceControl = 8,

        /// <summary>
        /// Alternate Status register (read), the same control block address as
        /// <see cref="DeviceControl"/>: the Status bits without an interrupt acknowledge (ATA-3 5.2.1).
        /// </summary>
        AlternateStatus = 8,
    }

    /// <summary>
    /// ATA Status register bits (read at task-file offset 7).
    /// </summary>
    [System.Flags]
    public enum AtaStatus : byte
    {
        /// <summary>No bits set.</summary>
        None = 0,

        /// <summary>ERR — an error occurred; consult the Error register.</summary>
        [System.ComponentModel.Description("ERR — an error occurred; consult the Error register")]
        Error = 0x01,

        /// <summary>IDX — index mark (vendor specific / obsolete).</summary>
        [System.ComponentModel.Description("IDX — index mark (vendor specific / obsolete)")]
        Index = 0x02,

        /// <summary>CORR — corrected data (obsolete).</summary>
        [System.ComponentModel.Description("CORR — corrected data (obsolete)")]
        CorrectedData = 0x04,

        /// <summary>DRQ — data request: the device is ready to transfer a PIO data word.</summary>
        [System.ComponentModel.Description("DRQ — data request: ready to transfer a PIO data word")]
        DataRequest = 0x08,

        /// <summary>DSC — device seek complete.</summary>
        [System.ComponentModel.Description("DSC — device seek complete")]
        SeekComplete = 0x10,

        /// <summary>DF — device fault.</summary>
        [System.ComponentModel.Description("DF — device fault")]
        DeviceFault = 0x20,

        /// <summary>DRDY — device ready to accept a command.</summary>
        [System.ComponentModel.Description("DRDY — device ready to accept a command")]
        Ready = 0x40,

        /// <summary>BSY — device busy; the task file is being updated and must not be read for status.</summary>
        [System.ComponentModel.Description("BSY — device busy; task file updating, do not read status")]
        Busy = 0x80,
    }

    /// <summary>
    /// ATA Error register bits (read at task-file offset 1, valid when
    /// <see cref="AtaStatus.Error"/> is set).
    /// </summary>
    [System.Flags]
    public enum AtaError : byte
    {
        /// <summary>No error.</summary>
        None = 0,

        /// <summary>AMNF — address mark not found.</summary>
        [System.ComponentModel.Description("AMNF — address mark not found")]
        AddressMarkNotFound = 0x01,

        /// <summary>TK0NF — track 0 not found.</summary>
        [System.ComponentModel.Description("TK0NF — track 0 not found")]
        Track0NotFound = 0x02,

        /// <summary>ABRT — command aborted (unsupported or invalid command).</summary>
        [System.ComponentModel.Description("ABRT — command aborted (not supported or not valid)")]
        Aborted = 0x04,

        /// <summary>MCR — media change requested.</summary>
        [System.ComponentModel.Description("MCR — media change requested")]
        MediaChangeRequest = 0x08,

        /// <summary>IDNF — sector ID / requested LBA not found.</summary>
        [System.ComponentModel.Description("IDNF — sector ID or requested address not found")]
        IdNotFound = 0x10,

        /// <summary>MC — media changed.</summary>
        [System.ComponentModel.Description("MC — media changed")]
        MediaChanged = 0x20,

        /// <summary>UNC — uncorrectable data error.</summary>
        [System.ComponentModel.Description("UNC — data error that could not be corrected")]
        Uncorrectable = 0x40,

        /// <summary>BBK — bad block detected.</summary>
        [System.ComponentModel.Description("BBK — bad block (ICRC, interface CRC error, from ATA/ATAPI-4 on)")]
        BadBlock = 0x80,
    }

    /// <summary>
    /// ATA Device/Head register bits (task-file offset 6, read and write).
    /// </summary>
    /// <remarks>
    /// Layout from ATA/ATAPI-4 (NCITS 317-1998), the Device/Head register: bits 7 and 5 are
    /// obsolete and are written as 1 by most hosts, bit 6 selects LBA addressing, bit 4 (DEV)
    /// selects device 0 or device 1, and bits 3-0 hold the head number in CHS mode or LBA bits
    /// 27-24 in LBA mode.
    /// </remarks>
    [System.Flags]
    public enum AtaDeviceHeadBits : byte
    {
        /// <summary>
        /// Bits 3-0: head number (CHS) or LBA bits 27-24 (LBA).
        /// </summary>
        [System.ComponentModel.Description("HS3-HS0 — head number (CHS) or LBA bits 27-24 (LBA)")]
        HeadOrLbaHigh = 0x0F,

        /// <summary>
        /// Bit 4 (DEV): 0 selects device 0 (master), 1 selects device 1 (slave).
        /// </summary>
        [System.ComponentModel.Description("DEV — 0 = device 0 (master), 1 = device 1 (slave)")]
        Device = 0x10,

        /// <summary>
        /// Bit 5: obsolete, written as 1 by most hosts.
        /// </summary>
        [System.ComponentModel.Description("Obsolete (bit 5, usually written as 1)")]
        Obsolete5 = 0x20,

        /// <summary>
        /// Bit 6 (L): 1 selects LBA addressing, 0 selects cylinder/head/sector addressing.
        /// </summary>
        [System.ComponentModel.Description("L — 1 = LBA addressing, 0 = cylinder/head/sector")]
        Lba = 0x40,

        /// <summary>
        /// Bit 7: obsolete, written as 1 by most hosts.
        /// </summary>
        [System.ComponentModel.Description("Obsolete (bit 7, usually written as 1)")]
        Obsolete7 = 0x80,
    }

    /// <summary>
    /// ATA Device Control register bits (control block, write only; the same port reads as
    /// Alternate Status).
    /// </summary>
    /// <remarks>
    /// Layout from ATA/ATAPI-4 (NCITS 317-1998), the Device Control register: bit 0 is written
    /// as 0, bit 1 (nIEN) masks the INTRQ line when set, bit 2 (SRST) holds every device on the
    /// channel in software reset while set, bits 7-3 are reserved.
    /// </remarks>
    [System.Flags]
    public enum AtaDeviceControlBits : byte
    {
        /// <summary>
        /// Bit 1 (nIEN): 1 masks the INTRQ line, 0 lets it reach the host.
        /// </summary>
        [System.ComponentModel.Description("nIEN — 1 = interrupt line masked, 0 = interrupt enabled")]
        InterruptDisable = 0x02,

        /// <summary>
        /// Bit 2 (SRST): 1 holds the devices on the channel in software reset.
        /// </summary>
        [System.ComponentModel.Description("SRST — 1 = software reset held on the channel")]
        SoftwareReset = 0x04,
    }

    /// <summary>
    /// The subset of ATA commands modelled by <see cref="AtaDevice"/>. Commands
    /// that occupy a range (Recalibrate <c>$1x</c>, Seek <c>$7x</c>) are matched
    /// on their high nibble.
    /// </summary>
    public enum AtaCommand : byte
    {
        /// <summary>Recalibrate (base of the <c>$10-$1F</c> range).</summary>
        Recalibrate = 0x10,

        /// <summary>READ SECTORS (with retries).</summary>
        ReadSectors = 0x20,

        /// <summary>READ SECTORS (without retries) — handled identically.</summary>
        ReadSectorsNoRetry = 0x21,

        /// <summary>WRITE SECTORS (with retries).</summary>
        WriteSectors = 0x30,

        /// <summary>WRITE SECTORS (without retries) — handled identically.</summary>
        WriteSectorsNoRetry = 0x31,

        /// <summary>READ VERIFY SECTORS — no data is transferred to the host.</summary>
        ReadVerifySectors = 0x40,

        /// <summary>READ VERIFY SECTORS (without retries) — handled identically (ATA-1 §9.19, mandatory).</summary>
        ReadVerifySectorsNoRetry = 0x41,

        /// <summary>SEEK (base of the <c>$70-$7F</c> range).</summary>
        Seek = 0x70,

        /// <summary>EXECUTE DEVICE DIAGNOSTIC.</summary>
        ExecuteDeviceDiagnostic = 0x90,

        /// <summary>INITIALIZE DEVICE PARAMETERS — sets the current heads / sectors-per-track for CHS.</summary>
        InitializeDeviceParameters = 0x91,

        /// <summary>READ MULTIPLE.</summary>
        ReadMultiple = 0xC4,

        /// <summary>WRITE MULTIPLE.</summary>
        WriteMultiple = 0xC5,

        /// <summary>SET MULTIPLE MODE — sets the block size for the MULTIPLE commands.</summary>
        SetMultipleMode = 0xC6,

        /// <summary>FLUSH CACHE.</summary>
        FlushCache = 0xE7,

        /// <summary>IDENTIFY DEVICE — returns a 256-word parameter block.</summary>
        IdentifyDevice = 0xEC,

        /// <summary>SET FEATURES.</summary>
        SetFeatures = 0xEF,
    }
}
