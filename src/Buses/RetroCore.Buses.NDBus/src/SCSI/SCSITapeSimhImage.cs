//
// SPDX-License-Identifier: BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Based on MAME:
//   https://github.com/mamedev/mame/blob/master/src/lib/util/simh_tape_file.cpp
//   license:BSD-3-Clause, copyright-holders:Mietek Bak
//   https://github.com/mamedev/mame/blob/master/src/lib/util/tape_file_interface.h
//   license:BSD-3-Clause, copyright-holders:Mietek Bak
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

/*
 * SCSITapeSimhImage - a tape held in a SIMH .tap image file
 *
 * C# port of nd100x src/devices/scsi/tape_image.c / tape_image.h (nd100x commit
 * a751b4a), which is itself ported from MAME src/lib/util/simh_tape_file.cpp
 * (BSD-3-Clause, Mietek Bak), which follows the SIMH magtape format
 * (simh_magtape.pdf, rev 17 Jan 2022). The two must behave the same: the
 * NUnit tests in Emulated.Tests/SCSI/SCSITapeTandbergTDC3600Tests.cs mirror
 * nd100x tests/test_scsi_tape.c check for check.
 *
 * The image file is the whole tape, start to physical end:
 *   - a data record is a 4-byte little-endian length, the data, one pad byte
 *     when the length is odd, then the same 4-byte length again;
 *   - a 4-byte 00000000 is a tape mark (filemark);
 *   - FFFFFFFF is the end of recorded data, FFFFFFFE an erase gap.
 * A blank tape is a file full of FF bytes, so its first word already says
 * "end of recorded data". The length of the file is the length of the tape:
 * a write that would run past it reports physical end of tape.
 *
 * Differences from the MAME class, each one deliberate (the same as nd100x):
 *   - Bytes are reached through the owning target's block callbacks
 *     (BlockReadCallback / BlockWriteCallback, the StorageManager of the
 *     machine), in 1024-byte blocks, never through a FileStream, so the same
 *     code works for any storage backend. Byte access is a read-modify-write
 *     of the 1024-byte block that holds the byte (one block is cached).
 *   - MAME throws on a broken image; here every operation returns
 *     TapeImageStatus.Error and the caller reports a medium error.
 *   - WriteBlock and WriteFilemarks also write an FFFFFFFF marker after what
 *     they wrote, when there is room. On a streamer the end of the last write
 *     IS the end of recorded data: whatever an older recording left further
 *     down the tape cannot be read past it. MAME leaves the old bytes in place,
 *     so rewriting a used tape from the start would let a later read run on
 *     into the old recording.
 *   - Blocks are counted with filemarks included where a block address is
 *     asked for; see BlockAddress.
 *
 * Differences from nd100x, forced by the RetroCore callback shape, and what
 * they change:
 *   - nd100x reads and writes image block N through readFunc/writeFunc with a
 *     block number; RetroCore's callbacks take a byte position and a count, so
 *     image block N is the byte range N*1024 .. N*1024+1023. Same bytes.
 *   - nd100x asks diskInfoFunc for the size and write protection, and that
 *     callback fails when nothing is mounted. Here IsMountedCallback says
 *     whether an image is mounted and DeviceInfoCallback gives its size and
 *     read-only flag (DeviceInfo.Size, DeviceInfo.IsReadOnly).
 *   - nd100x readFunc/writeFunc return a count, and anything but 1 is an I/O
 *     failure. The StorageManager callbacks throw instead
 *     (InvalidOperationException when the unit is not mounted, IOException on
 *     an I/O error) and a read can come back null or short. All of those are
 *     the same I/O failure here: an error log, IoError set, and the caller
 *     reports CHECK CONDITION / MEDIUM ERROR, as nd100x does on rc != 1.
 */

using System;
using System.Buffers.Binary;
using System.IO;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

using RetroCore.Buses.SCSI; using RetroCore.Devices.SCSI; namespace RetroCore.Buses.NDBus.SCSI
{
    /// <summary>
    /// What a tape operation ran into (MAME tape_file_interface.h tape_status,
    /// minus the setmark states SIMH does not define). nd100x TapeStatus.
    /// </summary>
    public enum TapeImageStatus
    {
        /// <summary>Operation done.</summary>
        Ok = 0,

        /// <summary>Beginning of medium reached (reverse motion).</summary>
        Bom,

        /// <summary>Done, but now past the early warning point.</summary>
        Ew,

        /// <summary>Stopped after a filemark.</summary>
        Filemark,

        /// <summary>The same, past early warning.</summary>
        FilemarkEw,

        /// <summary>Reached the end of recorded data.</summary>
        Eod,

        /// <summary>The same, past early warning.</summary>
        EodEw,

        /// <summary>Reached the physical end of the tape.</summary>
        Eom,

        /// <summary>The image is broken, or the image I/O failed.</summary>
        Error
    }

    /// <summary>
    /// A tape held in a SIMH .tap image, reached through the block callbacks of
    /// the SCSI target that owns it. Port of nd100x tape_image.c.
    /// </summary>
    public sealed class SCSITapeSimhImage
    {
        #region Constants

        /// <summary>
        /// The image is reached in blocks of this size (the nd100x SCSI
        /// controller's blockSizeBytes, TAPE_IMAGE_BLOCK_BYTES).
        /// </summary>
        public const int ImageBlockBytes = 1024;

        /// <summary>
        /// Early warning, as MAME: 32 KB before the physical end. MAME notes
        /// that ANSI puts it 10 feet before the end whatever the density; the
        /// TDC 3600 manual does not give the distance for QIC cartridges.
        /// (nd100x TAPE_IMAGE_EARLY_WARNING_BYTES.)
        /// </summary>
        public const int EarlyWarningBytes = 32768;

        // SIMH markers (MAME simh_marker).
        private const uint SimhTapeMark = 0x00000000u;
        private const uint SimhEraseGap = 0xfffffffeu;
        private const uint SimhEom = 0xffffffffu;

        // Marker classes, the top four bits (MAME simh_marker_class).
        private const uint SimhClassGoodData = 0x0;
        private const uint SimhClassPrivateMarker = 0x7;
        private const uint SimhClassReservedMarker = 0xf;

        #endregion Constants

        #region State

        // The SCSI target whose block callbacks reach the image (nd100x
        // ti->owner and ti->unit). Its callbacks are read at each access, so
        // they may be wired after the target is built.
        private readonly SCSIFullDevice _owner;

        // One cached 1024-byte block of the image.
        private readonly byte[] _cache = new byte[ImageBlockBytes];
        private long _cacheBlock = -1;   // block number held, -1 = none
        private bool _cacheDirty;        // written to, not yet stored

        /// <summary>Tape length in bytes (image length, whole blocks).</summary>
        public long Size { get; private set; }

        /// <summary>
        /// The image is write protected. Settable so a test can protect a
        /// mounted cartridge, the way nd100x test_write_protect sets
        /// tape.read_only.
        /// </summary>
        public bool ReadOnly { get; set; }

        /// <summary>Tape position, a byte offset, always even.</summary>
        public long Pos { get; internal set; }

        /// <summary>A block callback failed.</summary>
        public bool IoError { get; private set; }

        #endregion State

        /// <summary>
        /// A tape image reached through <paramref name="owner"/>'s callbacks.
        /// Nothing is read until <see cref="Open"/>.
        /// </summary>
        /// <param name="owner">SCSI target whose block callbacks reach the image.</param>
        public SCSITapeSimhImage(SCSIFullDevice owner)
        {
            _owner = owner;
        }

        #region Marker helpers

        /// <summary>An erase gap marker half overwritten, met while reading forward.</summary>
        private static bool IsHalfGapForward(uint marker)
        {
            return marker == 0xfffeffffu;
        }

        /// <summary>The same met while reading in reverse.</summary>
        private static bool IsHalfGapReverse(uint marker)
        {
            return marker >= 0xffff0000u && marker <= 0xfffffffdu;
        }

        /// <summary>Markers that end the recorded data, reading forward.</summary>
        private static bool IsEodForward(uint marker)
        {
            return marker == SimhEraseGap || IsHalfGapForward(marker) || marker == SimhEom;
        }

        /// <summary>Markers that end the recorded data, reading in reverse.</summary>
        private static bool IsEodReverse(uint marker)
        {
            return marker == SimhEraseGap || IsHalfGapReverse(marker) || marker == SimhEom;
        }

        /// <summary>
        /// Whole length of a record whose header word is marker: header, data,
        /// the pad byte for an odd length, trailer.
        /// </summary>
        private static long RecordBytes(uint marker)
        {
            uint blockLen = marker & 0x0fffffffu;
            return 4L + blockLen + (blockLen % 2u) + 4L;
        }

        #endregion Marker helpers

        #region Byte access through the block callbacks

        private string Unit => _owner.scsi_id.ToString();

        /// <summary>
        /// Write the cached block back to the image if it was changed
        /// (nd100x tape_image_flush).
        /// </summary>
        /// <returns>true on success.</returns>
        public bool Flush()
        {
            if (!_cacheDirty || _cacheBlock < 0)
            {
                return true;
            }

            var write = _owner.BlockWriteCallback;
            if (write == null)
            {
                IoError = true;
                return false;
            }

            try
            {
                // The cache array is handed over as it is: the StorageManager
                // writes it out before it returns.
                write(_owner.ControllerId, _owner.DeviceUnit, _cacheBlock * ImageBlockBytes, _cache);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidOperationException)
            {
                Logger.Log($"TAPE{Unit}: image write of block {_cacheBlock} failed ({ex.Message})", Logger.LogLevel.Error);
                IoError = true;
                return false;
            }

            _cacheDirty = false;
            return true;
        }

        /// <summary>
        /// Forget the cached block, so the next access reads the image again
        /// (nd100x tape_image_drop_cache).
        /// </summary>
        public void DropCache()
        {
            Flush();
            _cacheBlock = -1;
            _cacheDirty = false;
        }

        /// <summary>Make the image block holding byte offset pos the cached one.</summary>
        private bool Load(long pos)
        {
            long block = pos / ImageBlockBytes;
            if (block == _cacheBlock)
            {
                return true;
            }

            if (!Flush())
            {
                return false;
            }

            var read = _owner.BlockReadCallback;
            if (read == null)
            {
                IoError = true;
                return false;
            }

            byte[] data;
            try
            {
                data = read(_owner.ControllerId, _owner.DeviceUnit, block * ImageBlockBytes, ImageBlockBytes);
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidOperationException)
            {
                Logger.Log($"TAPE{Unit}: image read of block {block} failed ({ex.Message})", Logger.LogLevel.Error);
                _cacheBlock = -1;
                IoError = true;
                return false;
            }

            // A missing or short answer is the same failure as nd100x rc != 1.
            if (data == null || data.Length < ImageBlockBytes)
            {
                Logger.Log($"TAPE{Unit}: image read of block {block} failed ({(data == null ? "no data" : $"{data.Length} bytes")})", Logger.LogLevel.Error);
                _cacheBlock = -1;
                IoError = true;
                return false;
            }

            data.AsSpan(0, ImageBlockBytes).CopyTo(_cache);
            _cacheBlock = block;
            return true;
        }

        private bool ReadBytes(long pos, Span<byte> buf)
        {
            int done = 0;
            while (done < buf.Length)
            {
                if (!Load(pos))
                {
                    return false;
                }
                int at = (int)(pos % ImageBlockBytes);
                int n = ImageBlockBytes - at;
                if (n > buf.Length - done)
                {
                    n = buf.Length - done;
                }
                _cache.AsSpan(at, n).CopyTo(buf.Slice(done, n));
                done += n;
                pos += n;
            }
            return true;
        }

        private bool WriteBytes(long pos, ReadOnlySpan<byte> buf)
        {
            int done = 0;
            while (done < buf.Length)
            {
                if (!Load(pos))
                {
                    return false;
                }
                int at = (int)(pos % ImageBlockBytes);
                int n = ImageBlockBytes - at;
                if (n > buf.Length - done)
                {
                    n = buf.Length - done;
                }
                buf.Slice(done, n).CopyTo(_cache.AsSpan(at, n));
                _cacheDirty = true;
                done += n;
                pos += n;
            }
            return true;
        }

        private bool WriteRepeat(long pos, byte value, long len)
        {
            while (len > 0)
            {
                if (!Load(pos))
                {
                    return false;
                }
                int at = (int)(pos % ImageBlockBytes);
                long n = ImageBlockBytes - at;
                if (n > len)
                {
                    n = len;
                }
                _cache.AsSpan(at, (int)n).Fill(value);
                _cacheDirty = true;
                pos += n;
                len -= n;
            }
            return true;
        }

        /// <summary>Little-endian 32-bit word at pos.</summary>
        private bool ReadWord(long pos, out uint word)
        {
            Span<byte> b = stackalloc byte[4];
            if (!ReadBytes(pos, b))
            {
                word = 0;
                return false;
            }
            word = BinaryPrimitives.ReadUInt32LittleEndian(b);
            return true;
        }

        private bool WriteWord(long pos, uint word)
        {
            Span<byte> b = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(b, word);
            return WriteBytes(pos, b);
        }

        #endregion Byte access through the block callbacks

        #region Open and position-only queries

        /// <summary>
        /// Ask the owner's callbacks whether an image is mounted, and its size
        /// and write protection. The nd100x diskInfoFunc.
        /// </summary>
        /// <param name="imageSize">The image length in bytes.</param>
        /// <param name="writeProtected">The image is mounted read-only.</param>
        /// <returns>true when an image is mounted on the unit.</returns>
        internal bool QueryImage(out long imageSize, out bool writeProtected)
        {
            imageSize = 0;
            writeProtected = false;

            var isMounted = _owner.IsMountedCallback;
            if (isMounted != null && !isMounted(_owner.ControllerId, _owner.DeviceUnit))
            {
                return false;
            }

            var info = _owner.DeviceInfoCallback;
            if (info == null)
            {
                return false;
            }

            // null: nothing is mounted on this unit (StorageManager.GetDeviceInfo).
            DeviceInfo di = info(_owner.ControllerId, _owner.DeviceUnit);
            if (di == null)
            {
                return false;
            }

            imageSize = di.Size;
            writeProtected = di.IsReadOnly;
            return true;
        }

        /// <summary>
        /// Attach the tape image: read its size and write protection through
        /// the owner's callbacks and put the position at the start
        /// (nd100x tape_image_open).
        /// </summary>
        /// <returns>
        /// true if an image is mounted on the unit and is at least one block
        /// long, false if there is no tape.
        /// </returns>
        public bool Open()
        {
            Size = 0;
            ReadOnly = false;
            Pos = 0;
            _cacheBlock = -1;
            _cacheDirty = false;
            IoError = false;

            if (!QueryImage(out long imageSize, out bool wp))
            {
                return false;
            }

            // Only whole image blocks are used: a byte past the last whole
            // block would need a read-modify-write of a block the image does
            // not fully hold, and storing that block would make the file
            // longer.
            long usable = imageSize - (imageSize % ImageBlockBytes);
            if (usable != imageSize)
            {
                Logger.Log($"TAPE{Unit}: image is {imageSize} bytes, not a multiple of {ImageBlockBytes}; the last {imageSize - usable} bytes are not used", Logger.LogLevel.Warning);
            }
            if (usable < ImageBlockBytes)
            {
                return false;
            }

            Size = usable;
            ReadOnly = wp;
            return true;
        }

        /// <summary>Is the position past the early warning point?</summary>
        /// <returns>true when fewer than <see cref="EarlyWarningBytes"/> remain.</returns>
        public bool IsEw()
        {
            return Pos + EarlyWarningBytes >= Size;
        }

        /// <summary>Is the position at the beginning of the tape?</summary>
        /// <returns>true at byte 0.</returns>
        public bool IsBot()
        {
            return Pos == 0;
        }

        /// <summary>
        /// Is the position at the end of recorded data - the next word on the
        /// tape an end-of-data marker, or the physical end reached?
        /// </summary>
        /// <param name="atEod">Receives the answer.</param>
        /// <returns>Ok, or Error if the image could not be read.</returns>
        public TapeImageStatus AtEod(out bool atEod)
        {
            atEod = false;
            if (Pos + 4 > Size)
            {
                atEod = true;
                return TapeImageStatus.Ok;
            }

            if (!ReadWord(Pos, out uint marker))
            {
                return TapeImageStatus.Error;
            }
            atEod = IsEodForward(marker);
            return TapeImageStatus.Ok;
        }

        /// <summary>Move to the beginning (or the physical end) of the tape.</summary>
        /// <param name="eom">true to go to the physical end instead of the beginning.</param>
        public void Rewind(bool eom)
        {
            Pos = eom ? Size : 0;
        }

        /// <summary>
        /// Records between the start and the position. MAME read_position
        /// counts data blocks only; here a filemark counts as a record too.
        /// ASSUMPTION, not taken from the drive: on a QIC cartridge a filemark
        /// is written as a block of its own (TDC 3600 manual chapter 6, "File
        /// Mark Blocks"), and the drive's block address is a count of the
        /// blocks on the tape, so a filemark is taken to have an address of its
        /// own. The manual does not say so in words.
        /// </summary>
        /// <param name="count">Receives the count.</param>
        /// <returns>Ok when the position is on a record boundary, else Error.</returns>
        public TapeImageStatus BlockAddress(out uint count)
        {
            // The scan moves only a local position; the cache is the only state
            // it changes.
            count = 0;
            uint records = 0;
            long at = 0;

            while (at < Pos)
            {
                if (at + 4 > Size || !ReadWord(at, out uint marker))
                {
                    return TapeImageStatus.Error;
                }
                if (marker == SimhTapeMark)
                {
                    at += 4;
                    records++;
                    continue;
                }
                if (IsEodForward(marker))
                {
                    // The position is past the end of recorded data.
                    return TapeImageStatus.Error;
                }

                uint cls = marker >> 28;
                if (cls == SimhClassPrivateMarker || cls == SimhClassReservedMarker)
                {
                    at += 4;
                    continue;
                }

                long rec = RecordBytes(marker);
                if (at + rec > Size)
                {
                    return TapeImageStatus.Error;
                }
                at += rec;
                if (cls == SimhClassGoodData)
                {
                    records++;
                }
            }

            if (at != Pos)
            {
                // Inside a record.
                return TapeImageStatus.Error;
            }

            count = records;
            return TapeImageStatus.Ok;
        }

        #endregion Open and position-only queries

        #region Non-destructive motion

        /// <summary>
        /// Go to the record with the given number counted from the start of
        /// the tape, filemarks included (MAME locate_block, with filemarks
        /// counted).
        /// </summary>
        /// <param name="index">Number of records (blocks and filemarks) to leave behind.</param>
        /// <returns>Ok, Eod(Ew) if the recorded data ends first, Eom, or Error.</returns>
        public TapeImageStatus Locate(uint index)
        {
            uint records = 0;
            Pos = 0;

            while (Pos < Size)
            {
                if (records == index)
                {
                    return TapeImageStatus.Ok;
                }

                if (Pos + 4 > Size || !ReadWord(Pos, out uint marker))
                {
                    return TapeImageStatus.Error;
                }
                if (marker == SimhTapeMark)
                {
                    Pos += 4;
                    records++;
                    continue;
                }
                if (IsEodForward(marker))
                {
                    return IsEw() ? TapeImageStatus.EodEw : TapeImageStatus.Eod;
                }

                uint cls = marker >> 28;
                if (cls == SimhClassPrivateMarker || cls == SimhClassReservedMarker)
                {
                    Pos += 4;
                    continue;
                }

                long rec = RecordBytes(marker);
                if (Pos + rec > Size)
                {
                    return TapeImageStatus.Error;
                }
                Pos += rec;
                if (cls == SimhClassGoodData)
                {
                    records++;
                }
            }

            return TapeImageStatus.Eom;
        }

        /// <summary>Go forward to the end of recorded data (MAME space_eod).</summary>
        /// <returns>Ok, Eom or Error.</returns>
        public TapeImageStatus SpaceEod()
        {
            while (Pos < Size)
            {
                if (Pos + 4 > Size || !ReadWord(Pos, out uint marker))
                {
                    return TapeImageStatus.Error;
                }
                if (marker == SimhTapeMark)
                {
                    Pos += 4;
                    continue;
                }
                if (IsEodForward(marker))
                {
                    return TapeImageStatus.Ok;
                }

                uint cls = marker >> 28;
                if (cls == SimhClassPrivateMarker || cls == SimhClassReservedMarker)
                {
                    Pos += 4;
                    continue;
                }

                long rec = RecordBytes(marker);
                if (Pos + rec > Size)
                {
                    return TapeImageStatus.Error;
                }
                Pos += rec;
            }

            return TapeImageStatus.Eom;
        }

        /// <summary>Space forward over data blocks (MAME space_blocks).</summary>
        /// <param name="count">Blocks to space over, at least 1.</param>
        /// <param name="done">Receives the number of blocks spaced over.</param>
        /// <returns>Ok, Filemark(Ew) (stopped after a filemark), Eod(Ew), Eom or Error.</returns>
        public TapeImageStatus SpaceBlocks(uint count, out uint done)
        {
            done = 0;
            while (Pos < Size)
            {
                if (Pos + 4 > Size || !ReadWord(Pos, out uint marker))
                {
                    return TapeImageStatus.Error;
                }
                if (marker == SimhTapeMark)
                {
                    Pos += 4;
                    return IsEw() ? TapeImageStatus.FilemarkEw : TapeImageStatus.Filemark;
                }
                if (IsEodForward(marker))
                {
                    return IsEw() ? TapeImageStatus.EodEw : TapeImageStatus.Eod;
                }

                uint cls = marker >> 28;
                if (cls == SimhClassPrivateMarker || cls == SimhClassReservedMarker)
                {
                    Pos += 4;
                    continue;
                }

                long rec = RecordBytes(marker);
                if (Pos + rec > Size)
                {
                    return TapeImageStatus.Error;
                }
                Pos += rec;
                if (cls == SimhClassGoodData)
                {
                    done++;
                    if (done == count)
                    {
                        return TapeImageStatus.Ok;
                    }
                }
            }

            return TapeImageStatus.Eom;
        }

        /// <summary>Space backward over data blocks (MAME space_blocks_reverse).</summary>
        /// <param name="count">Blocks to space over, at least 1.</param>
        /// <param name="done">Receives the number of blocks spaced over.</param>
        /// <returns>Ok, Filemark(Ew) (stopped before a filemark), Eod(Ew), Bom or Error.</returns>
        public TapeImageStatus SpaceBlocksReverse(uint count, out uint done)
        {
            done = 0;
            while (Pos > 0)
            {
                if (Pos < 4 || !ReadWord(Pos - 4, out uint marker))
                {
                    return TapeImageStatus.Error;
                }
                if (marker == SimhTapeMark)
                {
                    Pos -= 4;
                    return IsEw() ? TapeImageStatus.FilemarkEw : TapeImageStatus.Filemark;
                }
                if (IsEodReverse(marker))
                {
                    return IsEw() ? TapeImageStatus.EodEw : TapeImageStatus.Eod;
                }

                uint cls = marker >> 28;
                if (cls == SimhClassPrivateMarker || cls == SimhClassReservedMarker)
                {
                    Pos -= 4;
                    continue;
                }

                long rec = RecordBytes(marker);
                if (Pos < rec)
                {
                    return TapeImageStatus.Error;
                }
                Pos -= rec;
                if (cls == SimhClassGoodData)
                {
                    done++;
                    if (done == count)
                    {
                        return TapeImageStatus.Ok;
                    }
                }
            }

            return TapeImageStatus.Bom;
        }

        /// <summary>
        /// Space forward over filemarks (MAME space_filemarks).
        /// Sequential filemarks (SCSI Space code 2) is not in MAME (it asserts
        /// !sequential). Here: count filemarks that follow one another with no
        /// data block between them, start again from zero at each data block,
        /// and stop after the count-th one in a row.
        /// </summary>
        /// <param name="count">Filemarks to space over, at least 1.</param>
        /// <param name="sequential">
        /// true to look for count filemarks in a row with no block between
        /// them (SCSI Space code 2).
        /// </param>
        /// <param name="done">Receives the number of filemarks spaced over.</param>
        /// <returns>Ok, Eod(Ew), Eom or Error.</returns>
        public TapeImageStatus SpaceFilemarks(uint count, bool sequential, out uint done)
        {
            done = 0;
            while (Pos < Size)
            {
                if (Pos + 4 > Size || !ReadWord(Pos, out uint marker))
                {
                    return TapeImageStatus.Error;
                }
                if (marker == SimhTapeMark)
                {
                    Pos += 4;
                    done++;
                    if (done == count)
                    {
                        return TapeImageStatus.Ok;
                    }
                    continue;
                }
                if (IsEodForward(marker))
                {
                    return IsEw() ? TapeImageStatus.EodEw : TapeImageStatus.Eod;
                }

                uint cls = marker >> 28;
                if (cls == SimhClassPrivateMarker || cls == SimhClassReservedMarker)
                {
                    Pos += 4;
                    continue;
                }

                long rec = RecordBytes(marker);
                if (Pos + rec > Size)
                {
                    return TapeImageStatus.Error;
                }
                Pos += rec;
                if (sequential)
                {
                    done = 0;
                }
            }

            return TapeImageStatus.Eom;
        }

        /// <summary>Space backward over filemarks (MAME space_filemarks_reverse).</summary>
        /// <param name="count">Filemarks to space over, at least 1.</param>
        /// <param name="done">Receives the number of filemarks spaced over.</param>
        /// <returns>Ok, Eod(Ew), Bom or Error.</returns>
        public TapeImageStatus SpaceFilemarksReverse(uint count, out uint done)
        {
            done = 0;
            while (Pos > 0)
            {
                if (Pos < 4 || !ReadWord(Pos - 4, out uint marker))
                {
                    return TapeImageStatus.Error;
                }
                if (marker == SimhTapeMark)
                {
                    Pos -= 4;
                    done++;
                    if (done == count)
                    {
                        return TapeImageStatus.Ok;
                    }
                    continue;
                }
                if (IsEodReverse(marker))
                {
                    return IsEw() ? TapeImageStatus.EodEw : TapeImageStatus.Eod;
                }

                uint cls = marker >> 28;
                if (cls == SimhClassPrivateMarker || cls == SimhClassReservedMarker)
                {
                    Pos -= 4;
                    continue;
                }

                long rec = RecordBytes(marker);
                if (Pos < rec)
                {
                    return TapeImageStatus.Error;
                }
                Pos -= rec;
            }

            return TapeImageStatus.Bom;
        }

        /// <summary>Read the next data block (MAME read_block).</summary>
        /// <param name="buf">Receives the data; its length is the room there is.</param>
        /// <param name="len">Receives the length of the block read.</param>
        /// <returns>
        /// Ok, Filemark(Ew) (the position is then after the filemark), Eod(Ew),
        /// Eom, or Error (also for a block longer than buf).
        /// </returns>
        public TapeImageStatus ReadBlock(Span<byte> buf, out uint len)
        {
            len = 0;
            while (Pos < Size)
            {
                if (Pos + 4 > Size || !ReadWord(Pos, out uint marker))
                {
                    return TapeImageStatus.Error;
                }
                if (marker == SimhTapeMark)
                {
                    Pos += 4;
                    return IsEw() ? TapeImageStatus.FilemarkEw : TapeImageStatus.Filemark;
                }
                if (IsEodForward(marker))
                {
                    return IsEw() ? TapeImageStatus.EodEw : TapeImageStatus.Eod;
                }

                uint cls = marker >> 28;
                if (cls == SimhClassPrivateMarker || cls == SimhClassReservedMarker)
                {
                    Pos += 4;
                    continue;
                }

                long rec = RecordBytes(marker);
                if (Pos + rec > Size)
                {
                    return TapeImageStatus.Error;
                }
                if (cls == SimhClassGoodData)
                {
                    uint blockLen = marker & 0x0fffffffu;
                    if (blockLen > (uint)buf.Length)
                    {
                        Logger.Log($"TAPE{Unit}: block of {blockLen} bytes at offset {Pos} is longer than {buf.Length}", Logger.LogLevel.Error);
                        return TapeImageStatus.Error;
                    }
                    if (!ReadBytes(Pos + 4, buf.Slice(0, (int)blockLen)))
                    {
                        return TapeImageStatus.Error;
                    }
                    Pos += rec;
                    len = blockLen;
                    return TapeImageStatus.Ok;
                }
                Pos += rec;
            }

            return TapeImageStatus.Eom;
        }

        #endregion Non-destructive motion

        #region Destructive operations

        /// <summary>
        /// Erase from the position to the physical end (MAME erase). The
        /// position does not move; the caller rewinds if the drive does.
        /// </summary>
        /// <returns>Ok or Error.</returns>
        public TapeImageStatus Erase()
        {
            if (ReadOnly)
            {
                return TapeImageStatus.Error;
            }
            if (!WriteRepeat(Pos, 0xff, Size - Pos) || !Flush())
            {
                return TapeImageStatus.Error;
            }
            return TapeImageStatus.Ok;
        }

        /// <summary>The end of recorded data after a write: an FFFFFFFF word, when it fits.</summary>
        private bool MarkEnd()
        {
            if (Pos + 4 > Size)
            {
                return true;
            }
            return WriteWord(Pos, SimhEom);
        }

        /// <summary>
        /// Write one data block at the position (MAME write_block) and mark the
        /// end of recorded data after it.
        /// </summary>
        /// <param name="buf">Block data; its length is the block length.</param>
        /// <returns>Ok, Ew (written, past early warning), Eom (no room, nothing written) or Error.</returns>
        public TapeImageStatus WriteBlock(ReadOnlySpan<byte> buf)
        {
            if (ReadOnly)
            {
                return TapeImageStatus.Error;
            }

            uint len = (uint)buf.Length;
            uint pad = len % 2u;
            long rec = 4L + len + pad + 4L;
            if (Pos + rec >= Size)
            {
                return TapeImageStatus.Eom;
            }

            ReadOnlySpan<byte> zero = stackalloc byte[1];
            if (!WriteWord(Pos, len) ||
                !WriteBytes(Pos + 4, buf) ||
                (pad != 0 && !WriteBytes(Pos + 4 + len, zero)) ||
                !WriteWord(Pos + 4 + len + pad, len))
            {
                return TapeImageStatus.Error;
            }
            Pos += rec;

            if (!MarkEnd())
            {
                return TapeImageStatus.Error;
            }
            return IsEw() ? TapeImageStatus.Ew : TapeImageStatus.Ok;
        }

        /// <summary>
        /// Write filemarks at the position (MAME write_filemarks) and mark the
        /// end of recorded data after them.
        /// </summary>
        /// <param name="count">Number of filemarks.</param>
        /// <returns>Ok, Ew, Eom or Error.</returns>
        public TapeImageStatus WriteFilemarks(uint count)
        {
            if (ReadOnly)
            {
                return TapeImageStatus.Error;
            }

            long len = (long)count * 4;
            if (Pos + len >= Size)
            {
                return TapeImageStatus.Eom;
            }

            for (uint i = 0; i < count; i++)
            {
                if (!WriteWord(Pos, SimhTapeMark))
                {
                    return TapeImageStatus.Error;
                }
                Pos += 4;
            }

            if (!MarkEnd())
            {
                return TapeImageStatus.Error;
            }
            return IsEw() ? TapeImageStatus.Ew : TapeImageStatus.Ok;
        }

        #endregion Destructive operations
    }
}
