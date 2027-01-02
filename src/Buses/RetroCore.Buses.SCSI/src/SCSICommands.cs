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
    /// The operation code in the first byte of a command.
    /// </summary>
    /// <remarks>
    /// S2 annex D, Table D.2, p.412-415. The top three bits of a code are its group, which gives
    /// the number of command bytes (S2 7.2.1, p.69). One code can be a different command for a
    /// different device type, so several names share a value; a name with no device type in its
    /// comment holds for direct-access devices and mostly for others too.
    /// </remarks>
    public enum SCSICommands : byte
    {
        /// <summary>
        /// 00h TEST UNIT READY.
        /// </summary>
        TestUnitReady = 0x00,

        /// <summary>
        /// 01h REWIND (sequential-access).
        /// </summary>
        Rewind = 0x01,

        /// <summary>
        /// 01h REZERO UNIT.
        /// </summary>
        RezeroUnit = 0x01,

        /// <summary>
        /// 03h REQUEST SENSE.
        /// </summary>
        RequestSense = 0x03,

        /// <summary>
        /// 04h FORMAT (printer).
        /// </summary>
        Format = 0x04,

        /// <summary>
        /// 04h FORMAT UNIT.
        /// </summary>
        FormatUnit = 0x04,

        /// <summary>
        /// 05h READ BLOCK LIMITS (sequential-access).
        /// </summary>
        ReadBlockLimits = 0x05,

        /// <summary>
        /// 07h INITIALIZE ELEMENT STATUS (medium changer).
        /// </summary>
        InitializeElementStatus = 0x07,

        /// <summary>
        /// 07h REASSIGN BLOCKS.
        /// </summary>
        ReassignBlocks = 0x07,

        /// <summary>
        /// 08h GET MESSAGE(06) (communication).
        /// </summary>
        GetMessage6 = 0x08,

        /// <summary>
        /// 08h READ(06).
        /// </summary>
        Read6 = 0x08,

        /// <summary>
        /// 08h RECEIVE (processor).
        /// </summary>
        Receive = 0x08,

        /// <summary>
        /// 0Ah PRINT (printer).
        /// </summary>
        Print = 0x0A,

        /// <summary>
        /// 0Ah SEND MESSAGE(06) (communication).
        /// </summary>
        SendMessage6 = 0x0A,

        /// <summary>
        /// 0Ah SEND(06) (processor).
        /// </summary>
        Send6 = 0x0A,

        /// <summary>
        /// 0Ah WRITE(06).
        /// </summary>
        Write6 = 0x0A,

        /// <summary>
        /// 0Bh SEEK(06).
        /// </summary>
        Seek6 = 0x0B,

        /// <summary>
        /// 0Bh SLEW AND PRINT (printer).
        /// </summary>
        SlewAndPrint = 0x0B,

        /// <summary>
        /// 0Fh READ REVERSE (sequential-access).
        /// </summary>
        ReadReverse = 0x0F,

        /// <summary>
        /// 10h SYNCHRONIZE BUFFER (printer).
        /// </summary>
        SynchronizeBuffer = 0x10,

        /// <summary>
        /// 10h WRITE FILEMARKS (sequential-access).
        /// </summary>
        WriteFilemarks = 0x10,

        /// <summary>
        /// 11h SPACE (sequential-access).
        /// </summary>
        Space = 0x11,

        /// <summary>
        /// 12h INQUIRY.
        /// </summary>
        Inquiry = 0x12,

        /// <summary>
        /// 13h VERIFY(06) (sequential-access).
        /// </summary>
        Verify6 = 0x13,

        /// <summary>
        /// 14h RECOVER BUFFERED DATA.
        /// </summary>
        RecoverBufferedData = 0x14,

        /// <summary>
        /// 15h MODE SELECT(06).
        /// </summary>
        ModeSelect6 = 0x15,

        /// <summary>
        /// 16h RESERVE.
        /// </summary>
        Reserve = 0x16,

        /// <summary>
        /// 16h RESERVE UNIT.
        /// </summary>
        ReserveUnit = 0x16,

        /// <summary>
        /// 17h RELEASE.
        /// </summary>
        Release = 0x17,

        /// <summary>
        /// 17h RELEASE UNIT.
        /// </summary>
        ReleaseUnit = 0x17,

        /// <summary>
        /// 18h COPY.
        /// </summary>
        Copy = 0x18,

        /// <summary>
        /// 19h ERASE (sequential-access).
        /// </summary>
        Erase = 0x19,

        /// <summary>
        /// 1Ah MODE SENSE(06).
        /// </summary>
        ModeSense6 = 0x1A,

        /// <summary>
        /// 1Bh LOAD UNLOAD (sequential-access).
        /// </summary>
        LoadUnload = 0x1B,

        /// <summary>
        /// 1Bh SCAN (scanner).
        /// </summary>
        Scan = 0x1B,

        /// <summary>
        /// 1Bh STOP PRINT (printer).
        /// </summary>
        StopPrint = 0x1B,

        /// <summary>
        /// 1Bh STOP START UNIT in Table D.2; START STOP UNIT in S2 9.2.10.
        /// </summary>
        StartStopUnit = 0x1B,

        /// <summary>
        /// 1Ch RECEIVE DIAGNOSTIC RESULTS.
        /// </summary>
        ReceiveDiagnosticResults = 0x1C,

        /// <summary>
        /// 1Dh SEND DIAGNOSTIC.
        /// </summary>
        SendDiagnostic = 0x1D,

        /// <summary>
        /// 1Eh PREVENT ALLOW MEDIUM REMOVAL.
        /// </summary>
        PreventAllowMediumRemoval = 0x1E,

        /// <summary>
        /// 24h SET WINDOW (scanner).
        /// </summary>
        SetWindow = 0x24,

        /// <summary>
        /// 25h GET WINDOW (scanner).
        /// </summary>
        GetWindow = 0x25,

        /// <summary>
        /// 25h READ CAPACITY.
        /// </summary>
        ReadCapacity = 0x25,

        /// <summary>
        /// 25h READ CD-ROM CAPACITY.
        /// </summary>
        ReadCdRomCapacity = 0x25,

        /// <summary>
        /// 28h GET MESSAGE(10) (communication).
        /// </summary>
        GetMessage10 = 0x28,

        /// <summary>
        /// 28h READ(10).
        /// </summary>
        Read10 = 0x28,

        /// <summary>
        /// 29h READ GENERATION (optical memory).
        /// </summary>
        ReadGeneration = 0x29,

        /// <summary>
        /// 2Ah SEND MESSAGE(10) (communication).
        /// </summary>
        SendMessage10 = 0x2A,

        /// <summary>
        /// 2Ah SEND(10) (scanner).
        /// </summary>
        Send10 = 0x2A,

        /// <summary>
        /// 2Ah WRITE(10).
        /// </summary>
        Write10 = 0x2A,

        /// <summary>
        /// 2Bh LOCATE (sequential-access).
        /// </summary>
        Locate = 0x2B,

        /// <summary>
        /// 2Bh POSITION TO ELEMENT (medium changer).
        /// </summary>
        PositionToElement = 0x2B,

        /// <summary>
        /// 2Bh SEEK(10).
        /// </summary>
        Seek10 = 0x2B,

        /// <summary>
        /// 2Ch ERASE(10) (optical memory).
        /// </summary>
        Erase10 = 0x2C,

        /// <summary>
        /// 2Dh READ UPDATED BLOCK (optical memory).
        /// </summary>
        ReadUpdatedBlock = 0x2D,

        /// <summary>
        /// 2Eh WRITE AND VERIFY(10).
        /// </summary>
        WriteAndVerify10 = 0x2E,

        /// <summary>
        /// 2Fh VERIFY(10).
        /// </summary>
        Verify10 = 0x2F,

        /// <summary>
        /// 30h SEARCH DATA HIGH(10).
        /// </summary>
        SearchDataHigh10 = 0x30,

        /// <summary>
        /// 31h OBJECT POSITION (scanner).
        /// </summary>
        ObjectPosition = 0x31,

        /// <summary>
        /// 31h SEARCH DATA EQUAL(10).
        /// </summary>
        SearchDataEqual10 = 0x31,

        /// <summary>
        /// 32h SEARCH DATA LOW(10).
        /// </summary>
        SearchDataLow10 = 0x32,

        /// <summary>
        /// 33h SET LIMITS(10).
        /// </summary>
        SetLimits10 = 0x33,

        /// <summary>
        /// 34h GET DATA BUFFER STATUS (scanner).
        /// </summary>
        GetDataBufferStatus = 0x34,

        /// <summary>
        /// 34h PRE-FETCH.
        /// </summary>
        PreFetch = 0x34,

        /// <summary>
        /// 34h READ POSITION (sequential-access).
        /// </summary>
        ReadPosition = 0x34,

        /// <summary>
        /// 35h SYNCHRONIZE CACHE.
        /// </summary>
        SynchronizeCache = 0x35,

        /// <summary>
        /// 36h LOCK UNLOCK CACHE.
        /// </summary>
        LockUnlockCache = 0x36,

        /// <summary>
        /// 37h READ DEFECT DATA(10).
        /// </summary>
        ReadDefectData10 = 0x37,

        /// <summary>
        /// 38h MEDIUM SCAN (write-once, optical memory).
        /// </summary>
        MediumScan = 0x38,

        /// <summary>
        /// 39h COMPARE.
        /// </summary>
        Compare = 0x39,

        /// <summary>
        /// 3Ah COPY AND VERIFY.
        /// </summary>
        CopyAndVerify = 0x3A,

        /// <summary>
        /// 3Bh WRITE BUFFER.
        /// </summary>
        WriteBuffer = 0x3B,

        /// <summary>
        /// 3Ch READ BUFFER.
        /// </summary>
        ReadBuffer = 0x3C,

        /// <summary>
        /// 3Dh UPDATE BLOCK (optical memory).
        /// </summary>
        UpdateBlock = 0x3D,

        /// <summary>
        /// 3Eh READ LONG.
        /// </summary>
        ReadLong = 0x3E,

        /// <summary>
        /// 3Fh WRITE LONG.
        /// </summary>
        WriteLong = 0x3F,

        /// <summary>
        /// 40h CHANGE DEFINITION.
        /// </summary>
        ChangeDefinition = 0x40,

        /// <summary>
        /// 41h WRITE SAME.
        /// </summary>
        WriteSame = 0x41,

        /// <summary>
        /// 42h READ SUB-CHANNEL (CD-ROM).
        /// </summary>
        ReadSubChannel = 0x42,

        /// <summary>
        /// 43h READ TOC (CD-ROM).
        /// </summary>
        ReadToc = 0x43,

        /// <summary>
        /// 44h READ HEADER (CD-ROM).
        /// </summary>
        ReadHeader = 0x44,

        /// <summary>
        /// 45h PLAY AUDIO(10) (CD-ROM).
        /// </summary>
        PlayAudio10 = 0x45,

        /// <summary>
        /// 47h PLAY AUDIO MSF (CD-ROM).
        /// </summary>
        PlayAudioMsf = 0x47,

        /// <summary>
        /// 48h PLAY AUDIO TRACK INDEX (CD-ROM).
        /// </summary>
        PlayAudioTrackIndex = 0x48,

        /// <summary>
        /// 49h PLAY TRACK RELATIVE(10) (CD-ROM).
        /// </summary>
        PlayTrackRelative10 = 0x49,

        /// <summary>
        /// 4Bh PAUSE RESUME (CD-ROM).
        /// </summary>
        PauseResume = 0x4B,

        /// <summary>
        /// 4Ch LOG SELECT.
        /// </summary>
        LogSelect = 0x4C,

        /// <summary>
        /// 4Dh LOG SENSE.
        /// </summary>
        LogSense = 0x4D,

        /// <summary>
        /// 55h MODE SELECT(10).
        /// </summary>
        ModeSelect10 = 0x55,

        /// <summary>
        /// 5Ah MODE SENSE(10).
        /// </summary>
        ModeSense10 = 0x5A,

        /// <summary>
        /// A5h MOVE MEDIUM (medium changer).
        /// </summary>
        MoveMedium = 0xA5,

        /// <summary>
        /// A5h PLAY AUDIO(12) (CD-ROM).
        /// </summary>
        PlayAudio12 = 0xA5,

        /// <summary>
        /// A6h EXCHANGE MEDIUM (medium changer).
        /// </summary>
        ExchangeMedium = 0xA6,

        /// <summary>
        /// A8h GET MESSAGE(12) (communication).
        /// </summary>
        GetMessage12 = 0xA8,

        /// <summary>
        /// A8h READ(12).
        /// </summary>
        Read12 = 0xA8,

        /// <summary>
        /// A9h PLAY TRACK RELATIVE(12) (CD-ROM).
        /// </summary>
        PlayTrackRelative12 = 0xA9,

        /// <summary>
        /// AAh SEND MESSAGE(12) (communication).
        /// </summary>
        SendMessage12 = 0xAA,

        /// <summary>
        /// AAh WRITE(12).
        /// </summary>
        Write12 = 0xAA,

        /// <summary>
        /// ACh ERASE(12) (optical memory).
        /// </summary>
        Erase12 = 0xAC,

        /// <summary>
        /// AEh WRITE AND VERIFY(12).
        /// </summary>
        WriteAndVerify12 = 0xAE,

        /// <summary>
        /// AFh VERIFY(12).
        /// </summary>
        Verify12 = 0xAF,

        /// <summary>
        /// B0h SEARCH DATA HIGH(12).
        /// </summary>
        SearchDataHigh12 = 0xB0,

        /// <summary>
        /// B1h SEARCH DATA EQUAL(12).
        /// </summary>
        SearchDataEqual12 = 0xB1,

        /// <summary>
        /// B2h SEARCH DATA LOW(12).
        /// </summary>
        SearchDataLow12 = 0xB2,

        /// <summary>
        /// B3h SET LIMITS(12).
        /// </summary>
        SetLimits12 = 0xB3,

        /// <summary>
        /// B5h REQUEST VOLUME ELEMENT ADDRESS (medium changer).
        /// </summary>
        RequestVolumeElementAddress = 0xB5,

        /// <summary>
        /// B6h SEND VOLUME TAG (medium changer).
        /// </summary>
        SendVolumeTag = 0xB6,

        /// <summary>
        /// B7h READ DEFECT DATA(12) (optical memory).
        /// </summary>
        ReadDefectData12 = 0xB7,

        /// <summary>
        /// B8h READ ELEMENT STATUS (medium changer).
        /// </summary>
        ReadElementStatus = 0xB8,
    }
}
