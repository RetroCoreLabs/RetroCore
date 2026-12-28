//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.MacClassic
{
    /// <summary>
    /// Result codes the Macintosh Disk Driver gives back in D0.
    /// </summary>
    /// <remarks>
    /// Names and values from Inside Macintosh volume II, pages II-217 and II-218, and Technical Note
    /// #272 "What Your Sony Drives For You", pages 2 to 11. <c>controlErr</c> and <c>statusErr</c> are
    /// the Device Manager's answers to a call code a driver does not know.
    /// </remarks>
    internal enum DiskDriverResult : short
    {
        /// <summary>noErr: the call was carried out.</summary>
        NoError = 0,

        /// <summary>The answer to KillIO, which this driver does not support (Technical Note #272, page 3).</summary>
        KillIoNotSupported = -1,

        /// <summary>controlErr: the driver does not have this control call.</summary>
        ControlError = -17,

        /// <summary>statusErr: the driver does not have this status call.</summary>
        StatusError = -18,

        /// <summary>wPrErr: the disk is write-protected.</summary>
        WriteProtected = -44,

        /// <summary>paramErr: past the end of the disk, or not a multiple of 512 bytes.</summary>
        BadParameter = -50,

        /// <summary>nsDrvErr: no such drive number.</summary>
        NoSuchDrive = -56,

        /// <summary>noDriveErr: also the answer to Return Format List when the drive is empty (Technical Note #272, page 9).</summary>
        DriveNotInstalled = -64,

        /// <summary>offLinErr: no disk in the drive.</summary>
        NoDiskInDrive = -65,

        /// <summary>dataVerErr: what is on the disk is not what is in memory.</summary>
        VerifyFailed = -68,

        /// <summary>wrUnderrun: used here when the host cannot store a block.</summary>
        WriteFailed = -74,

        /// <summary>sectNFErr: used here when the host cannot read a block.</summary>
        SectorNotFound = -81,
    }
}
