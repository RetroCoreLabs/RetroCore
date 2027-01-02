//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Codes of the SCSI standard, by the names the standard gives them.
//
// Sources, by the short names used in the comments below:
//   S1 = ANSI X3.131-1986, Small Computer System Interface.
//   S2 = ANSI X3.131-1994, Small Computer System Interface - 2.
// The comment on an enum names the table it was taken from and the printed page.
//
// Names: the name of the standard with every word starting in a capital and nothing between the
// words; the comment on a member gives the standard's own writing. A number in brackets in the
// standard's name, as in READ(10), is the number of command bytes and follows the name.

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// The page codes of MODE SELECT and MODE SENSE.
    /// </summary>
    /// <remarks>
    /// S2 Table 95 (all device types, p.140), Table 155 (direct-access, p.196), Table 199
    /// (sequential-access, p.250), Table 216 (printer), Table 267 (CD-ROM, p.309), Table 296
    /// (scanner), Table 324 (optical memory) and Table 350 (medium changer). One code can name
    /// different pages for different device types.
    /// </remarks>
    public enum SCSIModeSelectSense : byte
    {
        /// <summary>
        /// Vendor-specific page that needs no page format.
        /// </summary>
        VendorSpecific = 0x00,

        /// <summary>
        /// Read-write error recovery page (direct-access, sequential-access, optical memory).
        /// </summary>
        ReadWriteErrorRecoveryPage = 0x01,

        /// <summary>
        /// Read error recovery page (CD-ROM).
        /// </summary>
        ReadErrorRecoveryPage = 0x01,

        /// <summary>
        /// Disconnect-reconnect page.
        /// </summary>
        DisconnectReconnectPage = 0x02,

        /// <summary>
        /// Format device page (direct-access).
        /// </summary>
        FormatDevicePage = 0x03,

        /// <summary>
        /// Parallel printer interface page (printer).
        /// </summary>
        ParallelPrinterInterfacePage = 0x03,

        /// <summary>
        /// Measurement units page (scanner).
        /// </summary>
        MeasurementUnitsPage = 0x03,

        /// <summary>
        /// Rigid disk geometry page (direct-access).
        /// </summary>
        RigidDiskGeometryPage = 0x04,

        /// <summary>
        /// Serial printer interface page (printer).
        /// </summary>
        SerialPrinterInterfacePage = 0x04,

        /// <summary>
        /// Flexible disk page (direct-access).
        /// </summary>
        FlexibleDiskPage = 0x05,

        /// <summary>
        /// Printer options page (printer).
        /// </summary>
        PrinterOptionsPage = 0x05,

        /// <summary>
        /// Optical memory page (optical memory).
        /// </summary>
        OpticalMemoryPage = 0x06,

        /// <summary>
        /// Verify error recovery page.
        /// </summary>
        VerifyErrorRecoveryPage = 0x07,

        /// <summary>
        /// Caching page.
        /// </summary>
        CachingPage = 0x08,

        /// <summary>
        /// Peripheral device page.
        /// </summary>
        PeripheralDevicePage = 0x09,

        /// <summary>
        /// Control mode page.
        /// </summary>
        ControlModePage = 0x0A,

        /// <summary>
        /// Medium types supported page.
        /// </summary>
        MediumTypesSupportedPage = 0x0B,

        /// <summary>
        /// Notch and partition page (direct-access).
        /// </summary>
        NotchAndPartitionPage = 0x0C,

        /// <summary>
        /// CD-ROM page (CD-ROM).
        /// </summary>
        CdRomPage = 0x0D,

        /// <summary>
        /// CD-ROM audio control page (CD-ROM).
        /// </summary>
        CdRomAudioControlPage = 0x0E,

        /// <summary>
        /// Device configuration page (sequential-access).
        /// </summary>
        DeviceConfigurationPage = 0x10,

        /// <summary>
        /// Medium partition page 1 (sequential-access).
        /// </summary>
        MediumPartitionPage1 = 0x11,

        /// <summary>
        /// Medium partition page 2 (sequential-access).
        /// </summary>
        MediumPartitionPage2 = 0x12,

        /// <summary>
        /// Medium partition page 3 (sequential-access).
        /// </summary>
        MediumPartitionPage3 = 0x13,

        /// <summary>
        /// Medium partition page 4 (sequential-access).
        /// </summary>
        MediumPartitionPage4 = 0x14,

        /// <summary>
        /// Element address assignment page (medium changer).
        /// </summary>
        ElementAddressAssignmentPage = 0x1D,

        /// <summary>
        /// Transport geometry parameters page (medium changer).
        /// </summary>
        TransportGeometryParametersPage = 0x1E,

        /// <summary>
        /// Device capabilities page (medium changer).
        /// </summary>
        DeviceCapabilitiesPage = 0x1F,

        /// <summary>
        /// Return all pages; MODE SENSE only.
        /// </summary>
        ReturnAllModePages = 0x3F,
    }
}
