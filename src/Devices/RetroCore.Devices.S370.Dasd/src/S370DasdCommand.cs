//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Devices.S370.Dasd
{
    /// <summary>
    /// Channel command codes of the count-key-data command set.
    /// </summary>
    /// <remarks>
    /// GA26-1592-5 Figure 12 "Channel Command Summary" and each command page (3830/3330);
    /// GA26-1661-9 Figure 4-1 (3880). Bit 0 (0x80) is the multitrack bit on the search and
    /// read commands that have a multitrack form: <see cref="Multitrack"/>.
    /// </remarks>
    public static class S370DasdCommand
    {
        /// <summary>
        /// The multitrack bit (command bit 0), GA26-1592-5 page 66.
        /// </summary>
        public const byte Multitrack = 0x80;

        /// <summary>
        /// Write Special Count, Key and Data (overflow segment). GA26-1592-5 page 58.
        /// </summary>
        public const byte WriteSpecialCkd = 0x01;

        /// <summary>
        /// Read Initial Program Load. GA26-1592-5 page 47.
        /// </summary>
        public const byte ReadIpl = 0x02;

        /// <summary>
        /// No Operation (immediate). GA26-1592-5 page 22.
        /// </summary>
        public const byte NoOperation = 0x03;

        /// <summary>
        /// Sense I/O (24 bytes). GA26-1592-5 page 49.
        /// </summary>
        public const byte Sense = 0x04;

        /// <summary>
        /// Write Data. GA26-1592-5 page 59.
        /// </summary>
        public const byte WriteData = 0x05;

        /// <summary>
        /// Read Data. GA26-1592-5 page 44.
        /// </summary>
        public const byte ReadData = 0x06;

        /// <summary>
        /// Seek. GA26-1592-5 page 24.
        /// </summary>
        public const byte Seek = 0x07;

        /// <summary>
        /// Seek Cylinder. GA26-1592-5 page 25.
        /// </summary>
        public const byte SeekCylinder = 0x0B;

        /// <summary>
        /// Write Key and Data. GA26-1592-5 page 60.
        /// </summary>
        public const byte WriteKeyAndData = 0x0D;

        /// <summary>
        /// Read Key and Data. GA26-1592-5 page 45.
        /// </summary>
        public const byte ReadKeyAndData = 0x0E;

        /// <summary>
        /// Space Count. GA26-1592-5 page 27.
        /// </summary>
        public const byte SpaceCount = 0x0F;

        /// <summary>
        /// Erase. GA26-1592-5 page 56.
        /// </summary>
        public const byte Erase = 0x11;

        /// <summary>
        /// Read Count. GA26-1592-5 page 42.
        /// </summary>
        public const byte ReadCount = 0x12;

        /// <summary>
        /// Recalibrate. GA26-1592-5 page 23.
        /// </summary>
        public const byte Recalibrate = 0x13;

        /// <summary>
        /// Write Record 0. GA26-1592-5 page 55.
        /// </summary>
        public const byte WriteRecord0 = 0x15;

        /// <summary>
        /// Read Record 0. GA26-1592-5 page 43.
        /// </summary>
        public const byte ReadRecord0 = 0x16;

        /// <summary>
        /// Restore (no action). GA26-1592-5 page 30.
        /// </summary>
        public const byte Restore = 0x17;

        /// <summary>
        /// Write Home Address. GA26-1592-5 page 54.
        /// </summary>
        public const byte WriteHomeAddress = 0x19;

        /// <summary>
        /// Read Home Address. GA26-1592-5 page 41.
        /// </summary>
        public const byte ReadHomeAddress = 0x1A;

        /// <summary>
        /// Seek Head. GA26-1592-5 page 26.
        /// </summary>
        public const byte SeekHead = 0x1B;

        /// <summary>
        /// Write Count, Key and Data. GA26-1592-5 page 57.
        /// </summary>
        public const byte WriteCkd = 0x1D;

        /// <summary>
        /// Read Count, Key and Data. GA26-1592-5 page 46.
        /// </summary>
        public const byte ReadCkd = 0x1E;

        /// <summary>
        /// Set File Mask. GA26-1592-5 page 28.
        /// </summary>
        public const byte SetFileMask = 0x1F;

        /// <summary>
        /// Read Sector. GA26-1592-5 page 48.
        /// </summary>
        public const byte ReadSector = 0x22;

        /// <summary>
        /// Set Sector. GA26-1592-5 page 29.
        /// </summary>
        public const byte SetSector = 0x23;

        /// <summary>
        /// Search Key Equal (multitrack form 0xA9). GA26-1592-5 page 38.
        /// </summary>
        public const byte SearchKeyEqual = 0x29;

        /// <summary>
        /// Search ID Equal (multitrack form 0xB1). GA26-1592-5 page 35.
        /// </summary>
        public const byte SearchIdEqual = 0x31;

        /// <summary>
        /// Search Home Address Equal (multitrack form 0xB9). GA26-1592-5 page 34.
        /// </summary>
        public const byte SearchHomeAddressEqual = 0x39;

        /// <summary>
        /// Search Key High (multitrack form 0xC9). GA26-1592-5 page 39.
        /// </summary>
        public const byte SearchKeyHigh = 0x49;

        /// <summary>
        /// Search ID High (multitrack form 0xD1). GA26-1592-5 page 36.
        /// </summary>
        public const byte SearchIdHigh = 0x51;

        /// <summary>
        /// Read Multiple Count, Key and Data (3880 only). GA26-1661-9 page 4-54.
        /// </summary>
        public const byte ReadMultipleCkd = 0x5E;

        /// <summary>
        /// Read Device Characteristics: 64 bytes describing the storage control and the drive.
        /// 3990: StorageTek 9500 SVA Reference MP4005C ("SVA reference" below) page 35, Table 2-6
        /// page 36, Appendix A page 223. 3880 with a 3380: GA26-1661-9 page 4-69, Figure 4-4.
        /// </summary>
        public const byte ReadDeviceCharacteristics = 0x64;

        /// <summary>
        /// Search Key Equal or High (multitrack form 0xE9). GA26-1592-5 page 40.
        /// </summary>
        public const byte SearchKeyEqualOrHigh = 0x69;

        /// <summary>
        /// Search ID Equal or High (multitrack form 0xF1). GA26-1592-5 page 37.
        /// </summary>
        public const byte SearchIdEqualOrHigh = 0x71;

        /// <summary>
        /// Device Release. GA26-1592-5 page 52.
        /// </summary>
        public const byte DeviceRelease = 0x94;

        /// <summary>
        /// Read and Reset Buffered Log. GA26-1592-5 page 50.
        /// </summary>
        public const byte ReadAndResetBufferedLog = 0xA4;

        /// <summary>
        /// Device Reserve. GA26-1592-5 page 51.
        /// </summary>
        public const byte DeviceReserve = 0xB4;

        /// <summary>
        /// Sense Identification (3880). GA26-1661-9 page 4-58.
        /// </summary>
        public const byte SenseId = 0xE4;

        /// <summary>
        /// Read Special Home Address (3880 with 3375/3380). GA26-1661-9 page 4-48.
        /// </summary>
        public const byte ReadSpecialHomeAddress = 0x0A;

        /// <summary>
        /// Unconditional Reserve (3880: 3350, 3375, 3380). GA26-1661-9 page 4-66; 3990: SVA reference page 69.
        /// </summary>
        public const byte UnconditionalReserve = 0x14;

        /// <summary>
        /// Sense Path Group ID (dynamic path selection). GA26-1661-9 page 4-60; 3990: SVA reference page 76.
        /// </summary>
        public const byte SensePathGroupId = 0x34;

        /// <summary>
        /// Locate Record (3880 with the speed matching buffer: GA26-1661-9 page 4-26; 3990: Memorex 3890-2 page 3-10).
        /// </summary>
        public const byte LocateRecord = 0x47;

        /// <summary>
        /// Suspend Multipath Reconnection (dynamic path selection). GA26-1661-9 page 4-19; 3990: SVA reference page 78.
        /// </summary>
        public const byte SuspendMultipathReconnection = 0x5B;

        /// <summary>
        /// Define Extent (3880 with the speed matching buffer: GA26-1661-9 page 4-23; 3990: Memorex 3890-2 page 3-5).
        /// </summary>
        public const byte DefineExtent = 0x63;

        /// <summary>
        /// Write Update Data (3880 with the speed matching buffer: GA26-1661-9 page 4-85; 3990: Memorex 3890-2 page 3-69).
        /// </summary>
        public const byte WriteUpdateData = 0x85;

        /// <summary>
        /// Write Update Key and Data (3880 with the speed matching buffer: GA26-1661-9 page 4-86; 3990: Memorex 3890-2 page 3-70).
        /// </summary>
        public const byte WriteUpdateKeyAndData = 0x8D;

        /// <summary>
        /// Write Count, Key and Data Next Track (3880 with the speed matching buffer: GA26-1661-9 page 4-87; 3990: Memorex 3890-2 page 3-68).
        /// </summary>
        public const byte WriteCkdNextTrack = 0x9D;

        /// <summary>
        /// Set Path Group ID (dynamic path selection). GA26-1661-9 page 4-20; 3990: SVA reference page 74.
        /// </summary>
        public const byte SetPathGroupId = 0xAF;

        /// <summary>
        /// Write Special (Diagnostic Write) Home Address (3880 with 3375/3380: GA26-1661-9 page
        /// 4-74; 3990: Memorex 3890-2 page 3-76).
        /// </summary>
        public const byte WriteSpecialHomeAddress = 0x09;

        /// <summary>
        /// Reset Allegiance on the 3990 (Memorex 3890-2 page 3-45, SVA reference page 71). On the
        /// 3830 and 3880 the code is Read Diagnostic Status 1 (GA26-1592-5, GA26-1661-9 page 4-88).
        /// </summary>
        public const byte ResetAllegiance = 0x44;

        /// <summary>
        /// Locate Record Extended (3990). SVA reference Table 2-2.
        /// </summary>
        public const byte LocateRecordExtended = 0x4B;

        /// <summary>
        /// Sense Subsystem Status (3990). SVA reference page 100.
        /// </summary>
        public const byte SenseSubsystemStatus = 0x54;

        /// <summary>
        /// Set Subsystem Mode (3990). SVA reference page 79.
        /// </summary>
        public const byte SetSubsystemMode = 0x87;

        /// <summary>
        /// Diagnostic Sense/Read (3990). Memorex 3890-2 page 3-78.
        /// </summary>
        public const byte DiagnosticSenseRead = 0xC4;

        /// <summary>
        /// Read Track (3990, in a Locate Record domain). Memorex 3890-2 page 3-60.
        /// </summary>
        public const byte ReadTrack = 0xDE;

        /// <summary>
        /// Diagnostic Control (3880: GA26-1661-9 page 4-91; 3990: SVA reference page 48).
        /// </summary>
        public const byte DiagnosticControl = 0xF3;

        /// <summary>
        /// Read Configuration Data (3990). SVA reference page 57.
        /// </summary>
        public const byte ReadConfigurationData = 0xFA;
    }
}
