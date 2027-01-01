//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Parts follow MAME:
//   https://github.com/mamedev/mame/blob/master/src/lib/util/simh_tape_file.cpp
//   license:BSD-3-Clause, copyright-holders:Mietek Bak
//   https://github.com/mamedev/mame/blob/master/src/lib/util/tape_file_interface.h
//   license:BSD-3-Clause, copyright-holders:Mietek Bak
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

/*
 * SCSI Tape Image I/O
 *
 * Supports three tape image formats:
 *
 * 1. TME split-file format (directory):
 *    Directory with numbered files (01, 02, 03...)
 *    Each file = one tape segment, boundary between files = filemark
 *    Read-only for existing images
 *    With other names, a text file index.tape in the folder lists the files in tape order, one name on a
 *    line. That file is what is mounted (the kept tapes of Commodore's Amiga Unix come like this).
 *
 * 2. CPTP format (single file):
 *    Created by the copytape utility (comp.sources.unix volume 10)
 *    Text-based headers: CPTP:BLK NNNNNN\n[data]\n, CPTP:MRK\n, CPTP:EOT\n
 *    Used for SunOS 4.x distribution tapes
 *    Read-only
 *
 * 3. SIMH .tap format (single file):
 *    [4-byte LE length] [data, padded to an even length] [4-byte LE length again]
 *    Tape mark = 0x00000000, erase gap = 0xFFFFFFFE, end of medium = 0xFFFFFFFF
 *    Used for the bitsavers Sun-2 SunOS 3.5 tapes
 *    Read-only
 *    Source: "SIMH Magtape Representation and Handling" (Bob Supnik), the standard format:
 *    length word bit 31 = record contains an error, bits 30:24 must be zero, bits 23:0 = the
 *    non-zero record length; an odd-length record is followed by one pad byte;
 *    0xFF000000..0xFFFFFFFD are reserved.
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Buses.SCSI;
using RetroCore.Common;

using Buffer = RetroCore.Buses.SCSI.Buffer;

namespace RetroCore.Devices.SCSI
{
    /// <summary>
    /// Status result of a SCSI tape operation, indicating the resulting position or condition.
    /// </summary>
    public enum tape_status : byte
    {
        /// <summary>
        /// Operation completed successfully with no special position condition.
        /// </summary>
        OK,
        /// <summary>
        /// Beginning of medium (BOM) reached.
        /// </summary>
        BOM,
        /// <summary>
        /// Early warning (EW) zone reached near the end of the medium.
        /// </summary>
        EW,
        /// <summary>
        /// A filemark was encountered.
        /// </summary>
        FILEMARK,
        /// <summary>
        /// A filemark was encountered while in the early-warning (EW) zone.
        /// </summary>
        FILEMARK_EW,
        /// <summary>
        /// A setmark was encountered.
        /// </summary>
        SETMARK,
        /// <summary>
        /// A setmark was encountered while in the early-warning (EW) zone.
        /// </summary>
        SETMARK_EW,
        /// <summary>
        /// End of data (EOD) reached.
        /// </summary>
        EOD,
        /// <summary>
        /// End of data (EOD) reached while in the early-warning (EW) zone.
        /// </summary>
        EOD_EW,
        /// <summary>
        /// An unknown or unrecognised condition was encountered.
        /// </summary>
        UNKNOWN,
        /// <summary>
        /// An unknown condition was encountered while in the early-warning (EW) zone.
        /// </summary>
        UNKNOWN_EW,
        /// <summary>
        /// End of medium (EOM) reached.
        /// </summary>
        EOM
    }

    /// <summary>
    /// Tape image format type.
    /// </summary>
    public enum TapeFormat
    {
        /// <summary>
        /// No tape image is loaded.
        /// </summary>
        None,
        /// <summary>
        /// TME split-file format: a directory of numbered segment files.
        /// </summary>
        SplitFile,  // TME directory with numbered files
        /// <summary>
        /// CPTP single-file format produced by the copytape utility.
        /// </summary>
        CPTP,       // copytape single-file format
        /// <summary>
        /// SIMH standard single-file format: each record framed by its length before and after.
        /// </summary>
        Simh,
    }

    /// <summary>
    /// A record in the index of a single-file tape (CPTP or SIMH) — either a data block or a
    /// filemark. Both formats are read through the same index, so every read, space and rewind
    /// path is shared; only the scan that builds the index differs.
    /// </summary>
    internal struct CptpRecord
    {
        internal bool IsFilemark;   // true = filemark, false = data block
        internal long DataOffset;   // byte offset of data in file (after header)
        internal int DataLength;    // length of data block (0 for filemark)
    }

    /// <summary>
    /// Tape image reader supporting TME split-file, CPTP and SIMH formats.
    /// The split-file layout is the one TME's posix-tape.c reads, CPTP is from copytape.5; SIMH from its format
    /// document (see the file header).
    /// </summary>
    public class tape_file : IDisposable
    {
        /// <summary>
        /// The name of the text file that lists the files of a tape in their order.
        /// </summary>
        public const string IndexFileName = "index.tape";

        #region Fields

        private TapeFormat _format = TapeFormat.None;

        // Split-file state
        private string _directory = "";
        private string[] _segmentFiles = Array.Empty<string>();
        private int _segmentCount;
        private int _currentSegment = -1;
        private FileStream? _currentFile;

        // CPTP state
        private string _cptpFilePath = "";
        private FileStream? _cptpFile;
        private CptpRecord[] _cptpIndex = Array.Empty<CptpRecord>();
        private int _cptpRecordCount;
        private int _cptpCurrentRecord = -1;

        // Fixed-block (QIC) reads take a record in block-sized pieces. The offset
        // belongs to the record named by _cptpOffsetRecord; any other code that
        // moves _cptpCurrentRecord (space, rewind, a variable read) leaves the
        // two unequal, which means "start of record".
        private int _cptpRecordOffset;
        private int _cptpOffsetRecord = -1;

        // Common state
        private bool _readOnly = true;
        private byte _densityCode;
        private uint _blockNumber;
        private bool _isLoaded;
        private bool _disposed;

        #endregion Fields

        #region Properties

        /// <summary>
        /// Gets a value indicating whether a tape image is currently loaded.
        /// </summary>
        public bool IsLoaded => _isLoaded;

        /// <summary>
        /// Gets the number of segment files in a split-file image, or <c>0</c> for other formats.
        /// </summary>
        public int SegmentCount => _format == TapeFormat.SplitFile ? _segmentCount : 0;

        /// <summary>
        /// Gets the index of the current segment in a split-file image, or <c>-1</c> for other formats.
        /// </summary>
        public int CurrentSegmentIndex => _format == TapeFormat.SplitFile ? _currentSegment : -1;

        /// <summary>Total number of records in the single-file index, CPTP or SIMH (data blocks + filemarks).</summary>
        public int CptpRecordCount => _cptpRecordCount;

        /// <summary>Current record index in a single-file tape, CPTP or SIMH.</summary>
        public int CptpCurrentRecord => _cptpCurrentRecord;

        /// <summary>The detected tape format.</summary>
        public TapeFormat Format => _format;

        // CPTP and SIMH share one record index and every path that reads it.
        private bool IsSingleFile => _format == TapeFormat.CPTP || _format == TapeFormat.Simh;

        #endregion Properties

        #region Public methods

        /// <summary>
        /// Auto-detect and load a tape image from a path.
        /// If the path is a directory: loads as TME split-file format, as does the index file of one.
        /// If the path is a file starting with "CPTP:": loads as CPTP format; any other file is
        /// read as SIMH, and refused unless every record in it is well formed.
        /// </summary>
        public bool Load(string path)
        {
            if (Directory.Exists(path))
                return LoadDirectory(path);

            if (File.Exists(path))
                return LoadFile(path);

            Logger.Log($"tape_file: Path not found: {path}", Logger.LogLevel.Error);
            return false;
        }

        /// <summary>
        /// Load a tape image from a directory containing numbered segment files.
        /// </summary>
        public bool LoadDirectory(string directoryPath)
        {
            if (!Directory.Exists(directoryPath))
            {
                Logger.Log($"tape_file: Directory not found: {directoryPath}", Logger.LogLevel.Error);
                return false;
            }

            Reset();
            _format = TapeFormat.SplitFile;
            _directory = directoryPath;

            string index = Path.Combine(directoryPath, IndexFileName);
            if (File.Exists(index))
                return LoadIndexed(directoryPath, index);

            string[] allFiles = Directory.GetFiles(directoryPath);
            Array.Sort(allFiles, StringComparer.OrdinalIgnoreCase);

            int count = 0;
            for (int i = 0; i < allFiles.Length; i++)
            {
                string name = Path.GetFileName(allFiles[i]);
                if (name.Length > 0 && name[0] >= '0' && name[0] <= '9')
                    count++;
            }

            _segmentFiles = new string[count];
            int idx = 0;
            for (int i = 0; i < allFiles.Length; i++)
            {
                string name = Path.GetFileName(allFiles[i]);
                if (name.Length > 0 && name[0] >= '0' && name[0] <= '9')
                    _segmentFiles[idx++] = allFiles[i];
            }
            _segmentCount = count;

            return StartSplitFile();
        }

        /// <summary>
        /// Load a tape image from a single file (CPTP or SIMH format).
        /// Scans the file to build an index of all records and filemarks.
        /// </summary>
        public bool LoadFile(string filePath)
        {
            if (!File.Exists(filePath))
            {
                Logger.Log($"tape_file: File not found: {filePath}", Logger.LogLevel.Error);
                return false;
            }

            if (string.Equals(Path.GetFileName(filePath), IndexFileName, StringComparison.OrdinalIgnoreCase))
                return LoadDirectory(Path.GetDirectoryName(Path.GetFullPath(filePath))!);

            Reset();

            // Check for CPTP header; anything else must be SIMH
            byte[] header = new byte[9];
            bool isCptp;
            using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                int read = fs.Read(header, 0, 9);
                isCptp = read >= 9 && header[0] == 'C' && header[1] == 'P' && header[2] == 'T' && header[3] == 'P' && header[4] == ':';
            }

            _format = isCptp ? TapeFormat.CPTP : TapeFormat.Simh;
            _cptpFilePath = filePath;
            _readOnly = true;

            // Scan the file to build index
            if (!(isCptp ? BuildCptpIndex(filePath) : BuildSimhIndex(filePath)))
            {
                if (!isCptp)
                    Logger.Log($"tape_file: Neither a CPTP nor a SIMH tape image: {filePath}", Logger.LogLevel.Error);
                Reset();
                return false;
            }

            // Open for reading
            _cptpFile = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            _cptpCurrentRecord = 0;
            _isLoaded = true;

            Logger.Log($"tape_file: Loaded {_format} tape from {filePath} ({_cptpRecordCount} records)", Logger.LogLevel.Device);
            return true;
        }

        /// <summary>
        /// Gets a value indicating whether the loaded tape image is read-only.
        /// </summary>
        /// <returns>
        /// <c>true</c> if the image cannot be written; otherwise <c>false</c>.
        /// </returns>
        public bool is_read_only() => _readOnly;

        /// <summary>
        /// Gets a value indicating whether the tape is positioned at or past the early-warning (EW) zone.
        /// </summary>
        /// <returns>
        /// <c>true</c> if the current position is in the early-warning zone; otherwise <c>false</c>.
        /// </returns>
        public bool is_ew()
        {
            if (!_isLoaded) return false;

            if (_format == TapeFormat.SplitFile)
                return _currentSegment >= _segmentCount - 1 && _currentFile != null &&
                       _currentFile.Position >= _currentFile.Length;

            if (IsSingleFile)
                return _cptpCurrentRecord >= _cptpRecordCount;

            return false;
        }

        /// <summary>
        /// Gets the SCSI tape density code currently in effect.
        /// </summary>
        /// <returns>
        /// The current density code byte.
        /// </returns>
        public byte get_density_code() => _densityCode;

        /// <summary>
        /// Sets the SCSI tape density code.
        /// </summary>
        /// <param name="code">
        /// The density code byte to apply.
        /// </param>
        public void set_density_code(byte code) => _densityCode = code;

        /// <summary>
        /// Reports the current logical tape position.
        /// </summary>
        /// <returns>
        /// A tuple of the current <see cref="tape_status"/> and the current block number.
        /// </returns>
        public (tape_status status, uint position) read_position()
        {
            if (!_isLoaded) return (tape_status.EOM, 0);
            return IsAtStart ? (tape_status.BOM, 0) : (tape_status.OK, _blockNumber);
        }

        // Taken from the place in the image: the block number does not move when file marks are skipped.
        private bool IsAtStart => _format == TapeFormat.SplitFile
            ? _currentSegment == 0 && (_currentFile == null || _currentFile.Position == 0)
            : _cptpCurrentRecord == 0 && _cptpOffsetRecord != 0;

        /// <summary>
        /// Rewind tape to beginning (eom=false) or fast-forward to end (eom=true).
        /// </summary>
        public void rewind(bool eom)
        {
            if (!_isLoaded) return;

            if (_format == TapeFormat.SplitFile)
            {
                CloseCurrentSegment();
                if (eom)
                {
                    _currentSegment = _segmentCount - 1;
                    OpenSegment(_currentSegment);
                    if (_currentFile != null)
                        _currentFile.Seek(0, SeekOrigin.End);
                }
                else
                {
                    _currentSegment = 0;
                    OpenSegment(0);
                    _blockNumber = 0;
                }
            }
            else if (IsSingleFile)
            {
                _cptpOffsetRecord = -1; // or the first record would go on in its middle
                if (eom)
                {
                    _cptpCurrentRecord = _cptpRecordCount;
                }
                else
                {
                    _cptpCurrentRecord = 0;
                    _blockNumber = 0;
                }
            }
        }

        /// <summary>
        /// Read one block from the tape.
        /// </summary>
        public (tape_status status, uint bytesRead) read_block(byte[] buf, uint bufSize)
        {
            if (!_isLoaded) return (tape_status.EOM, 0);

            if (_format == TapeFormat.SplitFile)
                return ReadBlockSplitFile(buf, bufSize);

            if (IsSingleFile)
                return ReadBlockCptp(buf, bufSize);

            return (tape_status.EOM, 0);
        }

        /// <summary>
        /// Reads one fixed-length block from the data stream of the current file, the way a
        /// fixed-block-only drive (QIC: 512-byte physical blocks) sees the medium.
        /// </summary>
        /// <remarks>
        /// A QIC cartridge has no records larger than its physical block, so the record sizes in
        /// an image are only how it was dumped: a file written with 32 KB writes and dumped as
        /// one 32 KB CPTP record must read back as 64 blocks of 512, exactly like the same file
        /// dumped as 64 records of 512. The block is filled across record boundaries inside a
        /// file. A filemark ends the stream: with nothing read yet it is consumed and reported;
        /// after a partial block it is left for the next read and the short length returned.
        /// </remarks>
        /// <param name="buf">Destination; at least <paramref name="blockLen"/> bytes.</param>
        /// <param name="blockLen">Fixed block length.</param>
        /// <returns>The status and the number of bytes placed in <paramref name="buf"/>.</returns>
        public (tape_status status, uint bytesRead) read_fixed_block(byte[] buf, uint blockLen)
        {
            if (!_isLoaded) return (tape_status.EOM, 0);

            // The split-file reader already hands out block-sized chunks of each segment.
            if (_format == TapeFormat.SplitFile)
                return ReadBlockSplitFile(buf, blockLen);

            if (IsSingleFile)
                return ReadFixedBlockCptp(buf, blockLen);

            return (tape_status.EOM, 0);
        }

        /// <summary>
        /// Positions the tape at the specified logical block address by rewinding and spacing forward.
        /// </summary>
        /// <param name="reqBlockAddr">
        /// The target block address to locate.
        /// </param>
        /// <returns>
        /// <see cref="tape_status.OK"/> if the block was reached; otherwise the status that stopped the search.
        /// </returns>
        public tape_status locate_block(uint reqBlockAddr)
        {
            rewind(false);
            byte[] scratch = new byte[65536];
            for (uint i = 0; i < reqBlockAddr; i++)
            {
                var (status, _) = read_block(scratch, (uint)scratch.Length);
                if (status == tape_status.FILEMARK) { i--; continue; }
                if (status != tape_status.OK) return status;
            }
            return tape_status.OK;
        }

        /// <summary>
        /// Spaces the tape forward to the end of data (EOD).
        /// </summary>
        /// <returns>
        /// <see cref="tape_status.EOD"/> when end of data is reached, or <see cref="tape_status.EOM"/> if no image is loaded.
        /// </returns>
        public tape_status space_eod()
        {
            if (!_isLoaded) return tape_status.EOM;

            if (_format == TapeFormat.SplitFile)
            {
                CloseCurrentSegment();
                _currentSegment = _segmentCount;
            }
            else if (IsSingleFile)
            {
                _cptpCurrentRecord = _cptpRecordCount;
            }

            return tape_status.EOD;
        }

        /// <summary>
        /// Skip N filemarks forward.
        /// </summary>
        public (tape_status status, uint skipped) space_filemarks(uint reqMarksNum, bool setmarks = false, bool sequential = false)
        {
            if (!_isLoaded) return (tape_status.EOM, 0);

            if (_format == TapeFormat.SplitFile)
                return SpaceFilemarksSplitFile(reqMarksNum, forward: true);

            if (IsSingleFile)
                return SpaceFilemarksCptp(reqMarksNum, forward: true);

            return (tape_status.EOM, 0);
        }

        /// <summary>
        /// Skip N filemarks backward.
        /// </summary>
        public (tape_status status, uint skipped) space_filemarks_reverse(uint reqMarksNum, bool setmarks = false, bool sequential = false)
        {
            if (!_isLoaded) return (tape_status.BOM, 0);

            if (_format == TapeFormat.SplitFile)
                return SpaceFilemarksSplitFile(reqMarksNum, forward: false);

            if (IsSingleFile)
                return SpaceFilemarksCptp(reqMarksNum, forward: false);

            return (tape_status.BOM, 0);
        }

        /// <summary>
        /// Skip N blocks forward.
        /// </summary>
        public (tape_status status, uint skipped) space_blocks(uint reqBlocksNum)
        {
            if (!_isLoaded) return (tape_status.EOM, 0);

            uint skipped = 0;
            byte[] scratch = new byte[65536];
            for (uint i = 0; i < reqBlocksNum; i++)
            {
                var (status, bytesRead) = read_block(scratch, (uint)scratch.Length);
                if (status == tape_status.FILEMARK)
                    return (tape_status.FILEMARK, skipped);
                if (status != tape_status.OK)
                    return (status, skipped);
                skipped++;
            }
            return (tape_status.OK, skipped);
        }

        /// <summary>
        /// Spaces the tape backward by the requested number of blocks.
        /// </summary>
        /// <param name="reqBlocksNum">
        /// The number of blocks to skip in reverse.
        /// </param>
        /// <returns>
        /// A tuple of the resulting <see cref="tape_status"/> and the number of blocks actually skipped.
        /// </returns>
        public (tape_status status, uint skipped) space_blocks_reverse(uint reqBlocksNum)
        {
            if (!_isLoaded) return (tape_status.BOM, 0);

            if (IsSingleFile)
            {
                // CPTP has an index — we can go backward
                uint skipped = 0;
                for (uint i = 0; i < reqBlocksNum; i++)
                {
                    _cptpCurrentRecord--;
                    if (_cptpCurrentRecord < 0)
                    {
                        _cptpCurrentRecord = 0;
                        return (tape_status.BOM, skipped);
                    }
                    // Skip over filemarks in reverse
                    if (_cptpIndex[_cptpCurrentRecord].IsFilemark)
                        return (tape_status.FILEMARK, skipped);
                    skipped++;
                    if (_blockNumber > 0) _blockNumber--;
                }
                return (tape_status.OK, skipped);
            }

            // Split-file: limited backward support
            if (_currentFile != null && _currentFile.Position > 0)
            {
                long newPos = _currentFile.Position - (long)(reqBlocksNum * 512);
                if (newPos < 0) newPos = 0;
                _currentFile.Seek(newPos, SeekOrigin.Begin);
                return (tape_status.OK, reqBlocksNum);
            }
            return (tape_status.BOM, 0);
        }

        // --- Destructive operations (future: SIMH format) ---

        /// <summary>
        /// Erases the tape, optionally only from the current position to the end of medium.
        /// Currently a no-op for the read-only split-file and CPTP formats.
        /// </summary>
        /// <param name="eom">
        /// <c>true</c> to erase from the current position to the end of medium; <c>false</c> to erase the whole tape.
        /// </param>
        public void erase(bool eom) { }

        /// <summary>
        /// Writes one data block to the tape. Not supported for the read-only split-file and CPTP formats.
        /// </summary>
        /// <param name="buf">
        /// The buffer containing the block data to write.
        /// </param>
        /// <param name="len">
        /// The number of bytes from <paramref name="buf"/> to write.
        /// </param>
        /// <returns>
        /// Always <see cref="tape_status.EOM"/> because the supported formats are read-only.
        /// </returns>
        public tape_status write_block(byte[] buf, uint len)
        {
            return tape_status.EOM; // Read-only for split-file and CPTP
        }

        /// <summary>
        /// Writes the requested number of filemarks or setmarks. Not supported for the read-only split-file and CPTP formats.
        /// </summary>
        /// <param name="reqMarksNum">
        /// The number of marks to write.
        /// </param>
        /// <param name="setmarks">
        /// <c>true</c> to write setmarks instead of filemarks.
        /// </param>
        /// <returns>
        /// Always <see cref="tape_status.EOM"/> because the supported formats are read-only.
        /// </returns>
        public tape_status write_filemarks(uint reqMarksNum, bool setmarks = false)
        {
            return tape_status.EOM;
        }

        /// <summary>
        /// Releases the underlying file handles held by the tape image.
        /// </summary>
        public void Dispose()
        {
            if (!_disposed)
            {
                CloseCurrentSegment();
                if (_cptpFile != null)
                {
                    _cptpFile.Close();
                    _cptpFile.Dispose();
                    _cptpFile = null;
                }
                _disposed = true;
            }
        }

        #endregion Public methods

        #region Private methods — Split-file format

        // The files of the folder in the order of the index. A name that is not a file of this folder refuses the tape:
        // with a file left out, every later one would be found at the wrong place.
        private bool LoadIndexed(string directoryPath, string index)
        {
            string[] lines = File.ReadAllLines(index);
            var files = new List<string>(lines.Length);
            for (int i = 0; i < lines.Length; i++)
            {
                string name = lines[i].Trim();
                if (name.Length == 0) continue;
                string file = Path.Combine(directoryPath, name);
                if (Path.GetFileName(name) != name || !File.Exists(file))
                {
                    Logger.Log($"tape_file: {index} names {name}, which is not a file in that folder", Logger.LogLevel.Error);
                    Reset();
                    return false;
                }
                files.Add(file);
            }
            _segmentFiles = files.ToArray();
            _segmentCount = _segmentFiles.Length;
            return StartSplitFile();
        }

        private bool StartSplitFile()
        {
            _readOnly = true;
            _isLoaded = _segmentCount > 0;
            if (_isLoaded)
            {
                _currentSegment = 0;
                OpenSegment(0);
            }
            Logger.Log($"tape_file: Loaded {_segmentCount} segments from {_directory}", Logger.LogLevel.Device);
            return _isLoaded;
        }

        private (tape_status, uint) ReadBlockSplitFile(byte[] buf, uint bufSize)
        {
            if (_currentSegment < 0) return (tape_status.EOM, 0);

            if (_currentFile == null)
            {
                if (_currentSegment >= _segmentCount)
                    return (tape_status.EOD, 0);
                OpenSegment(_currentSegment);
                if (_currentFile == null)
                    return (tape_status.EOM, 0);
            }

            int bytesRead = _currentFile.Read(buf, 0, (int)bufSize);

            if (bytesRead == 0)
            {
                CloseCurrentSegment();
                _currentSegment++;
                if (_currentSegment >= _segmentCount)
                    return (tape_status.EOD, 0);
                OpenSegment(_currentSegment);
                return (tape_status.FILEMARK, 0);
            }

            _blockNumber++;
            return (tape_status.OK, (uint)bytesRead);
        }

        private (tape_status, uint) SpaceFilemarksSplitFile(uint count, bool forward)
        {
            uint skipped = 0;
            for (uint i = 0; i < count; i++)
            {
                CloseCurrentSegment();
                if (forward)
                {
                    _currentSegment++;
                    if (_currentSegment >= _segmentCount)
                        return (tape_status.EOD, skipped);
                }
                else
                {
                    _currentSegment--;
                    if (_currentSegment < 0)
                    {
                        _currentSegment = 0;
                        OpenSegment(0);
                        return (tape_status.BOM, skipped);
                    }
                }
                OpenSegment(_currentSegment);
                if (!forward && _currentFile != null)
                    _currentFile.Seek(0, SeekOrigin.End);
                skipped++;
            }
            return (tape_status.OK, skipped);
        }

        private void OpenSegment(int index)
        {
            CloseCurrentSegment();
            if (index < 0 || index >= _segmentCount) return;

            try
            {
                _currentFile = new FileStream(_segmentFiles[index], FileMode.Open, FileAccess.Read, FileShare.Read);
                _currentSegment = index;
            }
            catch (Exception ex)
            {
                Logger.Log($"tape_file: Failed to open segment {index}: {ex.Message}", Logger.LogLevel.Error);
                _currentFile = null;
            }
        }

        private void CloseCurrentSegment()
        {
            if (_currentFile != null)
            {
                _currentFile.Close();
                _currentFile.Dispose();
                _currentFile = null;
            }
        }

        #endregion Private methods — Split-file format

        #region Private methods — CPTP format

        /// <summary>
        /// Scan a CPTP file and build an index of all records.
        /// CPTP format:
        ///   CPTP:BLK NNNNNN\n[data]\n  — data block (N = decimal length, zero-padded)
        ///   CPTP:MRK\n                 — filemark
        ///   CPTP:EOT\n                 — end of tape
        /// </summary>
        private bool BuildCptpIndex(string filePath)
        {
            var records = new List<CptpRecord>();

            try
            {
                using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                byte[] lineBuf = new byte[64];
                long fileLength = fs.Length;

                while (fs.Position < fileLength)
                {
                    // Read the header line (up to newline)
                    int lineLen = ReadCptpLine(fs, lineBuf);
                    if (lineLen < 8) break; // Minimum: "CPTP:MRK" = 8 chars

                    // Parse header
                    // lineBuf[0..3] = "CPTP"
                    // lineBuf[4] = ':'
                    // lineBuf[5..7] = "BLK" or "MRK" or "EOT"
                    if (lineBuf[5] == 'B' && lineBuf[6] == 'L' && lineBuf[7] == 'K')
                    {
                        // CPTP:BLK NNNNNN — data block
                        // Parse length from position 9 onward (after "CPTP:BLK ")
                        int dataLen = 0;
                        for (int i = 9; i < lineLen; i++)
                        {
                            byte c = lineBuf[i];
                            if (c >= '0' && c <= '9')
                                dataLen = dataLen * 10 + (c - '0');
                        }

                        long dataOffset = fs.Position;
                        records.Add(new CptpRecord
                        {
                            IsFilemark = false,
                            DataOffset = dataOffset,
                            DataLength = dataLen
                        });

                        // Skip past data + trailing newline
                        fs.Seek(dataLen + 1, SeekOrigin.Current);
                    }
                    else if (lineBuf[5] == 'M' && lineBuf[6] == 'R' && lineBuf[7] == 'K')
                    {
                        // CPTP:MRK — filemark
                        records.Add(new CptpRecord
                        {
                            IsFilemark = true,
                            DataOffset = 0,
                            DataLength = 0
                        });
                    }
                    else if (lineBuf[5] == 'E' && lineBuf[6] == 'O' && lineBuf[7] == 'T')
                    {
                        // CPTP:EOT — end of tape
                        break;
                    }
                    else
                    {
                        Logger.Log($"tape_file: Unknown CPTP header at offset {fs.Position - lineLen}", Logger.LogLevel.Error);
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Log($"tape_file: Failed to scan CPTP file: {ex.Message}", Logger.LogLevel.Error);
                return false;
            }

            _cptpIndex = records.ToArray();
            _cptpRecordCount = _cptpIndex.Length;
            return _cptpRecordCount > 0;
        }

        /// <summary>
        /// Scan a SIMH standard-format file and build the same index as CPTP.
        /// </summary>
        /// <remarks>
        /// Each record is a 4-byte little-endian length, the data, one pad byte when the length is
        /// odd, and the length again. A zero word is a tape mark and an erase gap word is skipped.
        /// The index ends at an end-of-medium word or at the end of the file.
        /// Everything else is refused, so a damaged or unknown image fails loudly at mount time
        /// instead of reading as garbage:
        ///  - a record marked as containing an error (bit 31): the reader has no way to report a
        ///    bad block yet.
        ///  - a reserved word, or non-zero bits 30:24.
        ///  - a trailing length that differs from the leading one; this includes images written
        ///    without the pad byte after odd-length records, which this reader does not guess at.
        ///  - a record or word cut off by the end of the file.
        /// </remarks>
        private bool BuildSimhIndex(string filePath)
        {
            const uint TapeMark = 0x00000000;
            const uint EraseGap = 0xFFFFFFFE;
            const uint EndOfMedium = 0xFFFFFFFF;
            const uint ErrorBit = 0x80000000;
            const uint MustBeZero = 0x7F000000;
            const uint LengthMask = 0x00FFFFFF;

            var records = new List<CptpRecord>();
            try
            {
                using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                long fileLength = fs.Length;
                Span<byte> word = stackalloc byte[4];
                long pos = 0;
                while (pos < fileLength)
                {
                    if (pos + 4 > fileLength)
                    {
                        Logger.Log($"tape_file: SIMH image ends inside a length word at offset {pos}", Logger.LogLevel.Error);
                        return false;
                    }
                    fs.Seek(pos, SeekOrigin.Begin);
                    fs.ReadExactly(word);
                    uint lead = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(word);
                    if (lead == TapeMark)
                    {
                        records.Add(new CptpRecord { IsFilemark = true, DataOffset = 0, DataLength = 0 });
                        pos += 4;
                        continue;
                    }
                    if (lead == EndOfMedium)
                        break;
                    if (lead == EraseGap)
                    {
                        pos += 4;
                        continue;
                    }
                    if ((lead & ErrorBit) != 0 || (lead & MustBeZero) != 0)
                    {
                        Logger.Log($"tape_file: SIMH word 0x{lead:X8} at offset {pos} is an error record or a reserved value, which this reader does not handle", Logger.LogLevel.Error);
                        return false;
                    }
                    int length = (int)(lead & LengthMask);
                    long padded = length + (length & 1);
                    long trailerAt = pos + 4 + padded;
                    if (trailerAt + 4 > fileLength)
                    {
                        Logger.Log($"tape_file: SIMH record of {length} bytes at offset {pos} runs past the end of the file", Logger.LogLevel.Error);
                        return false;
                    }
                    fs.Seek(trailerAt, SeekOrigin.Begin);
                    fs.ReadExactly(word);
                    uint trail = System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(word);
                    if (trail != lead)
                    {
                        Logger.Log($"tape_file: SIMH record at offset {pos} has length 0x{lead:X8} before and 0x{trail:X8} after", Logger.LogLevel.Error);
                        return false;
                    }
                    records.Add(new CptpRecord { IsFilemark = false, DataOffset = pos + 4, DataLength = length });
                    pos = trailerAt + 4;
                }
            }
            catch (Exception ex)
            {
                Logger.Log($"tape_file: Failed to scan SIMH file: {ex.Message}", Logger.LogLevel.Error);
                return false;
            }

            _cptpIndex = records.ToArray();
            _cptpRecordCount = _cptpIndex.Length;
            return _cptpRecordCount > 0;
        }

        /// <summary>
        /// Read one line from a CPTP file (up to newline or max buffer).
        /// Returns number of bytes read (excluding newline).
        /// </summary>
        private static int ReadCptpLine(FileStream fs, byte[] buf)
        {
            int pos = 0;
            int maxLen = buf.Length - 1;

            while (pos < maxLen)
            {
                int b = fs.ReadByte();
                if (b < 0) break; // EOF
                if (b == '\n') break; // End of line
                buf[pos++] = (byte)b;
            }

            return pos;
        }

        private (tape_status, uint) ReadBlockCptp(byte[] buf, uint bufSize)
        {
            if (_cptpFile == null || _cptpCurrentRecord < 0)
                return (tape_status.EOM, 0);

            // Skip past any consumed records
            while (_cptpCurrentRecord < _cptpRecordCount)
            {
                ref CptpRecord rec = ref _cptpIndex[_cptpCurrentRecord];

                if (rec.IsFilemark)
                {
                    _cptpCurrentRecord++;
                    return (tape_status.FILEMARK, 0);
                }

                // Data block — read it (the rest of it, if a fixed-block read took the front)
                int offset = _cptpOffsetRecord == _cptpCurrentRecord ? _cptpRecordOffset : 0;
                int toRead = rec.DataLength - offset;
                if (toRead > (int)bufSize)
                    toRead = (int)bufSize;

                _cptpFile.Seek(rec.DataOffset + offset, SeekOrigin.Begin);
                int bytesRead = _cptpFile.Read(buf, 0, toRead);

                _cptpOffsetRecord = -1;
                _cptpCurrentRecord++;
                _blockNumber++;

                return (tape_status.OK, (uint)bytesRead);
            }

            return (tape_status.EOD, 0);
        }

        private (tape_status, uint) ReadFixedBlockCptp(byte[] buf, uint blockLen)
        {
            if (_cptpFile == null || _cptpCurrentRecord < 0)
                return (tape_status.EOM, 0);

            int filled = 0;
            while (filled < (int)blockLen && _cptpCurrentRecord < _cptpRecordCount)
            {
                ref CptpRecord rec = ref _cptpIndex[_cptpCurrentRecord];
                if (rec.IsFilemark)
                {
                    if (filled > 0) break; // short block; the filemark is read next time
                    _cptpCurrentRecord++;
                    return (tape_status.FILEMARK, 0);
                }

                int offset = _cptpOffsetRecord == _cptpCurrentRecord ? _cptpRecordOffset : 0;
                int left = rec.DataLength - offset;
                int take = (int)blockLen - filled;
                if (take > left) take = left;

                _cptpFile.Seek(rec.DataOffset + offset, SeekOrigin.Begin);
                int got = _cptpFile.Read(buf, filled, take);
                filled += got;
                offset += got;

                if (offset >= rec.DataLength || got < take)
                {
                    _cptpCurrentRecord++;
                    _cptpOffsetRecord = -1;
                }
                else
                {
                    _cptpOffsetRecord = _cptpCurrentRecord;
                    _cptpRecordOffset = offset;
                }
            }

            if (filled == 0)
                return (tape_status.EOD, 0);

            _blockNumber++;
            return (tape_status.OK, (uint)filled);
        }

        private (tape_status, uint) SpaceFilemarksCptp(uint count, bool forward)
        {
            uint skipped = 0;
            for (uint i = 0; i < count; i++)
            {
                if (forward)
                {
                    // Advance until we find a filemark
                    while (_cptpCurrentRecord < _cptpRecordCount)
                    {
                        if (_cptpIndex[_cptpCurrentRecord].IsFilemark)
                        {
                            _cptpCurrentRecord++; // Move past the filemark
                            skipped++;
                            break;
                        }
                        _cptpCurrentRecord++;
                    }
                    if (_cptpCurrentRecord >= _cptpRecordCount)
                        return (tape_status.EOD, skipped);
                }
                else
                {
                    // Go backward until we find a filemark
                    _cptpCurrentRecord--;
                    while (_cptpCurrentRecord >= 0)
                    {
                        if (_cptpIndex[_cptpCurrentRecord].IsFilemark)
                        {
                            // Position before the filemark (on the BOM side)
                            skipped++;
                            break;
                        }
                        _cptpCurrentRecord--;
                    }
                    if (_cptpCurrentRecord < 0)
                    {
                        _cptpCurrentRecord = 0;
                        return (tape_status.BOM, skipped);
                    }
                }
            }
            return (tape_status.OK, skipped);
        }

        #endregion Private methods — CPTP format

        #region Private methods — Common

        private void Reset()
        {
            CloseCurrentSegment();
            if (_cptpFile != null)
            {
                _cptpFile.Close();
                _cptpFile.Dispose();
                _cptpFile = null;
            }

            _format = TapeFormat.None;
            _directory = "";
            _segmentFiles = Array.Empty<string>();
            _segmentCount = 0;
            _currentSegment = -1;
            _cptpFilePath = "";
            _cptpIndex = Array.Empty<CptpRecord>();
            _cptpRecordCount = 0;
            _cptpCurrentRecord = -1;
            _blockNumber = 0;
            _isLoaded = false;
        }

        #endregion Private methods — Common
    }

    /// <summary>
    /// Wrapper for tape image device. Manages the tape_file instance
    /// and tracks media changes via sequence counter.
    /// </summary>
    public class simh_tape_image_device
    {
        private tape_file _currentFile = new();
        private uint _sequenceCounter;

        /// <summary>
        /// Gets the currently managed <see cref="tape_file"/> instance.
        /// </summary>
        /// <returns>
        /// The active <see cref="tape_file"/>.
        /// </returns>
        public tape_file get_file() => _currentFile;

        /// <summary>
        /// Load a tape image (auto-detects directory vs CPTP file).
        /// </summary>
        public bool Load(string path)
        {
            bool result = _currentFile.Load(path);
            if (result)
                _sequenceCounter++;
            return result;
        }

        /// <summary>
        /// Load a tape directory (TME split-file format).
        /// </summary>
        public bool LoadDirectory(string directoryPath)
        {
            bool result = _currentFile.LoadDirectory(directoryPath);
            if (result)
                _sequenceCounter++;
            return result;
        }

        /// <summary>
        /// Gets the media-change sequence counter, incremented each time a new image is loaded.
        /// </summary>
        /// <returns>
        /// The current sequence counter value.
        /// </returns>
        public uint sequence_counter() => _sequenceCounter;

        // Known limitations / legacy preservation notes
        // -------------------------------------------------
        // * Implements SIMH ".tap" image format + TME split-file
        //   format. Auto-detect via Load() distinguishes directory
        //   (TME split) from file (SIMH/CPTP).
        // * Public surface (Load, LoadDirectory, IsLoaded,
        //   SegmentCount, CurrentSegmentIndex, Format,
        //   CptpRecordCount, read_block, rewind, tape_status,
        //   TapeFormat) preserved verbatim — legacy tests in
        //   Emulated.Tests/SCSI/SCSITapeFileTests.cs depended on
        //   exactly this surface.
    }
}
