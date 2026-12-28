//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.MacClassic
{
    /// <summary>
    /// Offsets, call codes and low-memory addresses of the Macintosh Disk Driver's interface.
    /// </summary>
    /// <remarks>
    /// Sources, by short name:
    ///  - IM II: Inside Macintosh volume II (1985), chapters 4, 6 and 7.
    ///  - IM III: Inside Macintosh volume III (1985), appendix D, the list of low-memory variables.
    ///  - TN 272: Macintosh Technical Note #272, "What Your Sony Drives For You" (June 1990).
    /// </remarks>
    internal static class DiskDriverLayout
    {
        // Parameter block, from A0 (IM II-181 to II-186).

        /// <summary>ioTrap: the trap word; its low byte tells Read from Write (IM II-193).</summary>
        public const uint IoTrap = 6;

        /// <summary>ioVRefNum, also called ioDrvNum: the drive number (IM II-182).</summary>
        public const uint IoDriveNumber = 22;

        /// <summary>csCode: which control or status call (TN 272, page 3).</summary>
        public const uint CsCode = 26;

        /// <summary>csParam: what goes with a control or status call, both ways (TN 272, page 3).</summary>
        public const uint CsParam = 28;

        /// <summary>ioBuffer: where the data is in the Macintosh's memory.</summary>
        public const uint IoBuffer = 32;

        /// <summary>ioReqCount: bytes asked for.</summary>
        public const uint IoRequestCount = 36;

        /// <summary>ioActCount: bytes moved.</summary>
        public const uint IoActualCount = 40;

        /// <summary>ioPosMode: positioning mode, with the read-verify bit.</summary>
        public const uint IoPositionMode = 44;

        /// <summary>aRdCmd: low byte of ioTrap for a Read call (IM II-194).</summary>
        public const byte ReadCommand = 2;

        /// <summary>aWrCmd: low byte of ioTrap for a Write call (IM II-194).</summary>
        public const byte WriteCommand = 3;

        /// <summary>rdVerify: added to the positioning mode of a Read to compare only (IM II-213).</summary>
        public const ushort ReadVerify = 64;

        /// <summary>dCtlPosition in the device control entry, from A1: bytes from the start of the disk (IM II-190).</summary>
        public const uint DcePosition = 16;

        // Control calls, by csCode.

        /// <summary>killCode: stop the current request (IM II-194).</summary>
        public const ushort ControlKillIo = 1;

        /// <summary>Verify Disk (TN 272, page 3).</summary>
        public const ushort ControlVerifyDisk = 5;

        /// <summary>Format Disk (TN 272, page 3).</summary>
        public const ushort ControlFormatDisk = 6;

        /// <summary>ejectCode: Eject Disk (IM II-214).</summary>
        public const ushort ControlEject = 7;

        /// <summary>tgBuffCode: Set Tag Buffer (IM II-214).</summary>
        public const ushort ControlSetTagBuffer = 8;

        /// <summary>Track Cache Control (TN 272, page 5).</summary>
        public const ushort ControlTrackCache = 9;

        /// <summary>Return Physical Drive Icon (TN 272, page 5).</summary>
        public const ushort ControlDriveIcon = 21;

        /// <summary>Return Media Icon (TN 272, page 6).</summary>
        public const ushort ControlMediaIcon = 22;

        /// <summary>Return Drive Info (TN 272, page 6).</summary>
        public const ushort ControlDriveInfo = 23;

        /// <summary>accRun: the periodic call from SystemTask (IM II-189).</summary>
        public const ushort ControlPeriodic = 65;

        // Status calls, by csCode.

        /// <summary>Return Format List (TN 272, page 9).</summary>
        public const ushort StatusFormatList = 6;

        /// <summary>drvStsCode: Drive Status (IM II-215).</summary>
        public const ushort StatusDriveStatus = 8;

        // Drive status record (IM II-215; TN 272, page 11). The drive queue element is its bytes 6 to 17.

        /// <summary>dsTrack: the track the head is on, a word.</summary>
        public const uint StatusTrack = 0;

        /// <summary>dsWriteProt: bit 7 set when the disk is write-protected.</summary>
        public const uint StatusWriteProtect = 2;

        /// <summary>dsDiskInPlace: 0 no disk, 1 put in and not used yet, 2 read or written.</summary>
        public const uint StatusDiskInPlace = 3;

        /// <summary>dsInstalled: 1 when the drive is there.</summary>
        public const uint StatusInstalled = 4;

        /// <summary>dsSides: -1 for a double-sided drive.</summary>
        public const uint StatusSides = 5;

        /// <summary>dsTwoSideFmt: -1 when the disk has the double-sided format.</summary>
        public const uint StatusTwoSidedFormat = 18;

        /// <summary>The interface of the drive: -1 for the 800K drive and later (TN 272, page 11).</summary>
        public const uint StatusNewInterface = 19;

        /// <summary>Length of the record a Drive Status call gives back: csParam through csParam+21 (IM II-215).</summary>
        public const uint StatusLength = 22;

        // The drive queue (IM II-127, II-128).

        /// <summary>DrvQHdr, the header of the drive queue (IM III, appendix D).</summary>
        public const uint DriveQueueHeader = 0x308;

        /// <summary>qHead in a queue header: the first element.</summary>
        public const uint QueueHead = 2;

        /// <summary>qLink in a queue element: the next one, 0 after the last.</summary>
        public const uint QueueLink = 0;

        /// <summary>dQDrive in a drive queue element: the drive number.</summary>
        public const uint QueueDriveNumber = 6;

        // Low memory.

        /// <summary>DskErr: the last error of the Disk Driver. The address is not in the documents read; measured on the Macintosh Plus ROM.</summary>
        public const uint DiskErrorVariable = 0x142;

        /// <summary>BufTgFNum, the start of the 12-byte file tags buffer (IM III, appendix D; TN 272, page 4: TagData+2).</summary>
        public const uint FileTagsBuffer = 0x2FC;
    }
}
