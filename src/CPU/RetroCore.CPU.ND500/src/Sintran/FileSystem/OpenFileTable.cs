//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using System;
using System.IO;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500.Sintran.FileSystem
{
    /// <summary>
    /// File access mode codes from SINTRAN OPEN MON call (MON 50B).
    ///
    /// The numeric VALUE of each member IS the SINTRAN access code - MON_50_OPEN.cs
    /// casts the raw code straight into this enum ((FileAccessMode)accessCode), so the
    /// values below must match the authoritative table exactly. Source: SINTRAN III
    /// MASTER reference ND-860228.2 EN (access codes 0-9) and the C reference
    /// implementation ~/repos/nd500x/src/libmon/mon_file_table.c / mon_file_table.h
    /// (ACCESS_SEQ_WRITE .. ACCESS_RAND_EXTEND), which is treated as authoritative
    /// truth for this port. Per-code host fopen()/FileStream semantics noted below.
    /// </summary>
    public enum FileAccessMode
    {
        /// <summary>0: Sequential write. Host: create/truncate, write-only ("wb").</summary>
        SequentialWrite = 0,

        /// <summary>1: Sequential read. Host: open existing, read-only ("rb").</summary>
        SequentialRead = 1,

        /// <summary>2: Random read or write. Host: open-or-create, read/write ("r+b", falls back to "w+b" if missing).</summary>
        RandomReadWrite = 2,

        /// <summary>3: Random read only. Host: open existing, read-only ("rb").</summary>
        RandomRead = 3,

        /// <summary>4: Sequential read or write. Host: open-or-create, read/write ("r+b"/"w+b").</summary>
        SequentialReadWrite = 4,

        /// <summary>5: Sequential write append. Host: open-or-create, write at EOF ("ab").</summary>
        SequentialWriteAppend = 5,

        /// <summary>6: Random read or write, common on contiguous files. Host: open-or-create, read/write ("r+b"/"w+b").</summary>
        RandomReadWriteCommon = 6,

        /// <summary>7: Random read, common on contiguous files. Host: open existing, read-only ("rb").</summary>
        RandomReadCommon = 7,

        /// <summary>8: Random read or write on contiguous files (direct transfer for RT). Host: open-or-create, read/write ("r+b"/"w+b").</summary>
        RandomReadWriteContiguous = 8,

        /// <summary>9: Random read, write append (used by WriteToFile/WFILE). Host: open-or-create, write at EOF ("ab").</summary>
        RandomReadWriteAppend = 9
    }

    /// <summary>
    /// Entry in the open file table.
    /// </summary>
    public class OpenFileEntry
    {
        public bool InUse { get; set; }

        /// <summary>
        /// True if this is a scratch file (user = "SCRATCH").
        /// Scratch files are deleted when closed.
        /// </summary>
        public bool IsScratch { get; set; }

        public ObjectEntry ObjectEntry { get; set; }
        public uint CurrentPosition { get; set; }
        public FileAccessMode AccessMode { get; set; }
        public string HostPath { get; set; }
        public FileStream HostFile { get; set; }

        /// <summary>
        /// Block size for random access operations (RFILE/WFILE).
        /// Default is 512 bytes, changed via SETBS (MON 76B).
        /// </summary>
        public uint BlockSize { get; set; } = 512;

        /// <summary>
        /// True if this file is connected as a segment via FSCNT (MON 412B).
        /// When mapped, RFILE/WFILE cannot be used on this file.
        /// </summary>
        public bool MappedAsSegment { get; set; }

        /// <summary>
        /// Logical segment number when mapped as segment.
        /// </summary>
        public uint MappedSegmentNo { get; set; }

        /// <summary>
        /// Segment access type (0=read, 1=write, 2=read/write, 3=sequential).
        /// </summary>
        public byte SegmentAccessType { get; set; }

        /// <summary>
        /// Nesting generation of the program that opened this file.
        /// </summary>
        /// <remarks>
        /// So a nested program's MON 0B LEAVE closes only its OWN files and leaves the caller's
        /// (its scratch file, its open sources) intact - otherwise the caller resumes on closed
        /// handles. Mirrors <c>OpenFileEntry.open_gen</c> in nd500x ndmonlib mon_file_table.c.
        /// </remarks>
        public int OpenGen { get; set; }

        /// <summary>
        /// True once MON 73B SMAX has set a logical length on this file.
        /// </summary>
        /// <remarks>
        /// SMAX only RECORDS the length; the physical truncation happens at CLOSE. This flag is
        /// what separates "SMAX ran and said 971 bytes" from "nobody ever set a length", and
        /// without it every close would truncate to a BytesInFile that may be stale or zero.
        /// Mirrors <c>max_bytes_set</c> in nd500x ndmonlib mon_file_table.c.
        /// </remarks>
        public bool MaxBytesSet { get; set; }

        /// <summary>
        /// True when <c>ObjectEntry.BytesInFile</c> is tracking this session's max byte pointer
        /// for a sequential-write (access code 0) open. Starts at 0, is raised by every write,
        /// and CLOSE truncates the host file to it.
        /// </summary>
        /// <remarks>
        /// This is SINTRAN's in-core datafield word 21B, carved from the L file system segment
        /// (NDInsight SINTRAN/ND500/nd-500-mon/CARVE-ANSWER-FOUR-OPEN-QUESTIONS-2026-08-17.md,
        /// question 4, and item 19 of the shared rolling notes file):
        /// <c>SOFT@066123B</c> copies the object entry's stored max byte pointer into datafield
        /// word 21B for every access code, then for access 0 ALONE overwrites it with -1 at
        /// <c>066374B</c>. Nothing reaches the disk there - <c>FCL2@070132B</c> stores datafield
        /// 21B into object entry word 62B at <c>071311B</c>-<c>071314B</c> when the file closes.
        ///
        /// So a program that opens an existing 5000-byte file for sequential write and writes
        /// 100 bytes ends up with a 100-byte file, one that writes nothing ends up with an empty
        /// file, and one that is killed straight after the open loses nothing at all. That last
        /// case is why the open mode must not be <c>FileMode.Create</c>.
        ///
        /// Mirrors <c>seq_write_length</c> in nd500x ndmonlib mon_file_table.c.
        /// </remarks>
        public bool SeqWriteLength { get; set; }

        public void Close()
        {
            string pathToDelete = IsScratch ? HostPath : null;

            // Apply a deferred MON 73B SMAX length. The ND-500 tools build a file by writing
            // whole blocks and then declaring the real length with SMAX, so the file on disk is
            // longer than its contents: NC's HELLO:NRF came out as a full 2048-byte page whose
            // first 971 bytes were correct and whose tail was 0xF0 filler. SMAX says 971, and
            // this is where that becomes true of the host file.
            //
            // Never a scratch file: it is about to be deleted anyway, and truncating it first
            // would shorten an image another program may still be reading through a segment.
            // Mirrors nd500x mon_file_table.c (ftruncate at close, guarded the same way).
            // The same act also ends a sequential-write session - see SeqWriteLength. Excluded
            // for a segment-mapped file: those bytes reach the host path through the segment
            // write-back, which never advances CurrentPosition, so BytesInFile says nothing
            // about the real length and truncating to it would discard the whole output (a
            // linked :DOM, for instance).
            bool applySeqLength = SeqWriteLength && !MappedAsSegment;

            if ((MaxBytesSet || applySeqLength) && HostFile != null && !IsScratch)
            {
                string which = MaxBytesSet ? "SMAX" : "sequential-write";
                try
                {
                    HostFile.Flush();
                    HostFile.SetLength(ObjectEntry.BytesInFile);
                    Logger.Log($"MON CLOSE: applied {which} length {ObjectEntry.BytesInFile} to '{HostPath}'", Logger.LogLevel.Debug);
                }
                catch (IOException ex)
                {
                    Logger.Log($"MON CLOSE: could not apply {which} length {ObjectEntry.BytesInFile} to '{HostPath}': {ex.Message}", Logger.LogLevel.Warning);
                }
            }
            else if (SeqWriteLength && MappedAsSegment)
            {
                Logger.Log($"MON CLOSE: '{HostPath}' was opened for sequential write but is segment-mapped - leaving its length alone", Logger.LogLevel.Debug);
            }

            if (HostFile != null)
            {
                try
                {
                    HostFile.Close();
                }
                catch
                {
                    // Ignore close errors
                }
                HostFile = null;
            }

            // Delete scratch files
            if (!string.IsNullOrEmpty(pathToDelete))
            {
                try
                {
                    File.Delete(pathToDelete);
                    Logger.Log($"Deleted scratch file: {pathToDelete}", Logger.LogLevel.Debug);
                }
                catch
                {
                    // Ignore delete errors
                }
            }

            InUse = false;
            IsScratch = false;
            MaxBytesSet = false;
            SeqWriteLength = false;
            MappedAsSegment = false;
            MappedSegmentNo = 0;
            SegmentAccessType = 0;
        }
    }

    /// <summary>
    /// SINTRAN III Open File Table.
    ///
    /// Manages file numbers 64-127 (octal 100-177) for mass storage files.
    /// Implements MON 50 (OPEN) and MON 43 (CLOSE) functionality.
    /// </summary>
    public class OpenFileTable
    {
        private readonly OpenFileEntry[] _entries;

        /// <summary>
        /// Global scratch file counter for unique naming.
        /// </summary>
        private static int _scratchCounter = 1;

        /// <summary>
        /// Base directory for file operations.
        /// If null, uses current directory.
        /// </summary>
        public string BaseDirectory { get; set; }

        /// <summary>
        /// The SINTRAN user whose files are meant when a name has no (USER) in front. One per table,
        /// so one per processor.
        /// </summary>
        public string CurrentUser { get; set; } = SintranPath.DefaultUser;

        /// <summary>
        /// Initialize the open file table.
        /// </summary>
        public OpenFileTable()
        {
            _entries = new OpenFileEntry[DeviceClassification.FileTableSize];
            for (int i = 0; i < _entries.Length; i++)
            {
                _entries[i] = new OpenFileEntry();
            }
        }

        /// <summary>
        /// Reset the table, closing all open files.
        /// </summary>
        public void Reset()
        {
            for (int i = 0; i < _entries.Length; i++)
            {
                if (_entries[i].InUse)
                {
                    _entries[i].Close();
                }
            }
            _generation = 0;
            Logger.Log("MON: Open file table reset", Logger.LogLevel.Debug);
        }

        /// <summary>
        /// Nesting generation files are tagged with as they are opened.
        /// </summary>
        /// <remarks>
        /// 0 is the top-level program. Raised around a nested program run (317B UECOM) so that
        /// program's exit closes only its own files. Mirrors <c>g_file_gen</c> in nd500x ndmonlib.
        /// </remarks>
        private int _generation;

        /// <summary>The current nesting generation; 0 means the top-level program.</summary>
        public int CurrentGeneration => _generation;

        /// <summary>
        /// Flush a segment-mapped file back to its host file and release the segment.
        /// </summary>
        /// <param name="segment">Logical segment number the file is connected to.</param>
        /// <param name="hostPath">Backing host file.</param>
        public delegate void SegmentWriteBackHandler(uint segment, string hostPath);

        /// <summary>
        /// Hook used to write back files connected as a segment when they are closed.
        /// </summary>
        /// <remarks>
        /// Set by SintranEmulation to CpuND500's segment write-back. It is a hook rather than a
        /// direct call because the file table has no business knowing about the MMU; when it is
        /// null - as in a file-table unit test - closing simply skips the flush.
        /// </remarks>
        public SegmentWriteBackHandler SegmentWriteBack { get; set; }

        /// <summary>
        /// Enter a nested program: files opened from now on belong to it.
        /// </summary>
        /// <remarks>
        /// The only caller is a nested 317B UECOM run, matching nd500x_shell.c's
        /// mon_file_table_push_generation() around its nested execution loop. C#'s MON 317B is
        /// still a stub that does not run the sub-program, so nothing calls this yet and the
        /// generation stays 0 - which makes <see cref="CloseAllForExit"/> close every file, the
        /// correct behaviour for the flat case this emulator actually runs.
        /// </remarks>
        public void PushGeneration()
        {
            _generation++;
        }

        /// <summary>Leave a nested program, returning to the caller's generation.</summary>
        public void PopGeneration()
        {
            if (_generation > 0) _generation--;
        }

        /// <summary>
        /// Close every file owned by the EXITING program - what SINTRAN means by "background
        /// programs close all files not set permanently open".
        /// </summary>
        /// <returns>Number of files closed.</returns>
        /// <remarks>
        /// <para>
        /// Ported from nd500x ndmonlib <c>mon_file_table_close_all_for_exit</c>. Without this, MON
        /// 0B LEAVE only halted the CPU: a program that wrote a file and exited without an explicit
        /// MON 43B CLOSE left the host FileStream open with its buffered writes unflushed.
        /// </para>
        /// <para>
        /// Only files with <see cref="OpenFileEntry.OpenGen"/> &gt;= the current generation are
        /// closed, so a nested program flushes its own output but leaves the caller's files -
        /// notably the shared scratch and the caller's open sources - intact.
        /// </para>
        /// <para>
        /// NOT ported: the C version also writes back files still connected as a segment
        /// (writeback_file_segment / release_file_segment). RetroCore has no file-as-segment memory
        /// mapping to write back FROM - MON 412B FSCNT here only records the mapping - so there is
        /// nothing to flush. When real segment mapping lands, add the writeback here.
        /// </para>
        /// </remarks>
        public int CloseAllForExit()
        {
            int closed = 0;
            for (int i = 0; i < _entries.Length; i++)
            {
                OpenFileEntry entry = _entries[i];
                if (!entry.InUse || entry.OpenGen < _generation) continue;

                if (entry.MappedAsSegment && SegmentWriteBack != null)
                {
                    // Segment-mapped output (a linker :DOM, a scratch file built through the
                    // segment) is written back to its host file and released - the same thing a
                    // single MON 43B CLOSE does. Without this the program's output dies with it.
                    SegmentWriteBack(entry.MappedSegmentNo, entry.HostPath);
                }

                entry.Close();
                closed++;
            }

            Logger.Log($"MON: closed {closed} file(s) at program exit (generation {_generation})", Logger.LogLevel.Debug);
            return closed;
        }

        /// <summary>
        /// Get entry by file number (64-127).
        /// </summary>
        public OpenFileEntry Get(int fileNumber)
        {
            if (!DeviceClassification.IsValidFileNumber(fileNumber))
            {
                return null;
            }
            int index = fileNumber - DeviceClassification.FileNumberMin;
            return _entries[index];
        }

        /// <summary>
        /// Open a file with automatic file number allocation.
        /// </summary>
        /// <param name="filename">SINTRAN filename</param>
        /// <param name="filetype">SINTRAN file extension</param>
        /// <param name="accessMode">Access mode (0-9)</param>
        /// <returns>File number (64-127) on success, negative error code on failure</returns>
        public int Open(string filename, string filetype, FileAccessMode accessMode)
        {
            return Open(filename, filetype, accessMode, 0);
        }

        /// <summary>
        /// Open a file with optional requested file number.
        /// Per MASTER reference (ND-860228.2 EN): If requestedFileNo is 0, allocate new;
        /// otherwise use the specified file number.
        /// </summary>
        /// <param name="filename">SINTRAN filename</param>
        /// <param name="filetype">SINTRAN file extension</param>
        /// <param name="accessMode">Access mode (0-9)</param>
        /// <param name="requestedFileNo">Requested file number (0 = auto-allocate)</param>
        /// <returns>File number (64-127) on success, negative error code on failure</returns>
        public int Open(string filename, string filetype, FileAccessMode accessMode, int requestedFileNo)
        {
            // Check for empty filename - return SINTRAN error instead of throwing exception
            if (string.IsNullOrEmpty(filename))
            {
                Logger.Log($"MON 50B [OPEN / OpenFile]: Error: Filename is empty", Logger.LogLevel.Warning);
                return -46;  // Error 46: No such filename
            }

            bool isScratch = false;
            string effectiveFilename = filename;
            string effectiveFiletype = filetype;

            // A file name IN QUOTES means "create it if it does not exist".
            //
            // ND-60.128.5 SINTRAN III Reference Manual: "If the file does not exist, it is created
            // by giving the name in quotes. It will be an indexed file." The quotes are SINTRAN
            // syntax, not part of the name - they arrive here as literal characters because the
            // caller passes the name exactly as written.
            //
            // Nothing stripped them, so an open of "RESULT" went looking for a file whose name
            // really did start and end with a double quote, and failed with 46 "no such file name".
            // On Windows those characters are not even legal in a path. HELLO-P2 does exactly this
            // (PLANC passes FileName='"RESULT"'), and so does the ND linker for OPEN-DOMAIN.
            //
            // The C strips them and records that the open asked to create
            // (mon_file_table.c:486-500, same manual citation).
            bool quotedCreate = false;
            if (!string.IsNullOrEmpty(effectiveFilename)
                && effectiveFilename.Length >= 2
                && effectiveFilename[0] == '"'
                && effectiveFilename[effectiveFilename.Length - 1] == '"')
            {
                effectiveFilename = effectiveFilename.Substring(1, effectiveFilename.Length - 2);
                quotedCreate = true;
                Logger.Log($"MON OPEN: quoted name '{filename}' -> create '{effectiveFilename}'", Logger.LogLevel.Debug);
            }

            // Handle :TYPE scratch file syntax
            // When filename is just ":TYPE" (e.g., ":NRF"), it means "create a
            // scratch file of type TYPE". Generate unique name like SCRATCH-00001.
            if (filename.StartsWith(":"))
            {
                isScratch = true;

                // Use part after colon as the file type if not empty
                string typePart = filename.Substring(1);
                if (!string.IsNullOrEmpty(typePart) && string.IsNullOrEmpty(filetype))
                {
                    effectiveFiletype = typePart;
                }

                // Generate unique scratch filename
                effectiveFilename = $"(SCRATCH)SCRATCH-{_scratchCounter:D5}";
                _scratchCounter++;

                Logger.Log($"MON OPEN: Generating scratch file '{effectiveFilename}:{effectiveFiletype ?? ""}' for '{filename}'", Logger.LogLevel.Debug);
            }

            int freeSlot = -1;

            // If caller requested a specific file number, try to use it
            if (requestedFileNo != 0)
            {
                if (!DeviceClassification.IsValidFileNumber(requestedFileNo))
                {
                    Logger.Log($"MON 50B [OPEN / OpenFile]: FileName='{effectiveFilename}', FileNo={requestedFileNo} -> Error: File number out of range", Logger.LogLevel.Warning);
                    // Decimal 87 = "File number out of range" (octal 127). Monitor Calls.md Appendix A, line 26195.
                    return -87;
                }

                int requestedSlot = requestedFileNo - DeviceClassification.FileNumberMin;
                if (_entries[requestedSlot].InUse)
                {
                    Logger.Log($"MON 50B [OPEN / OpenFile]: FileName='{effectiveFilename}', FileNo={requestedFileNo} -> Error: File number already in use", Logger.LogLevel.Warning);
                    // Decimal 69 = "File already open" (octal 105). Monitor Calls.md Appendix A, line 26177.
                    return -69;
                }
                freeSlot = requestedSlot;
            }
            else
            {
                // Find a free slot
                for (int i = 0; i < _entries.Length; i++)
                {
                    if (!_entries[i].InUse)
                    {
                        freeSlot = i;
                        break;
                    }
                }
            }

            if (freeSlot < 0)
            {
                Logger.Log($"MON 50B [OPEN / OpenFile]: FileName='{effectiveFilename}' -> Error: No free file slots", Logger.LogLevel.Warning);
                // Decimal 81 = "Attempt to open too many mass storage files" (octal 121).
                // Monitor Calls.md Appendix A, line 26189. Nearest match: this table only
                // manages mass-storage file numbers 64-127, so "no free slots" means exactly this.
                return -81;
            }

            int fileNumber = DeviceClassification.FileNumberMin + freeSlot;
            OpenFileEntry entry = _entries[freeSlot];

            // Parse SINTRAN filename to extract user, name, and extension
            var (user, name, ext) = SintranPath.Parse(effectiveFilename);

            // Check if this is a scratch file (user is "SCRATCH" - case insensitive, or detected from :TYPE syntax)
            if (!isScratch)
            {
                isScratch = string.Equals(user, "SCRATCH", StringComparison.OrdinalIgnoreCase);
            }

            // Translate SINTRAN path to host path.
            //
            // A LOOKUP searches the caller's own directory and then (SYSTEM) - that is how a program
            // asks for DDBTABLES-G:VTM and gets the SYSTEM copy without naming the user. A CREATE (a
            // quoted name, or a scratch :TYPE) stays put, so a new file is never shadowed by a
            // same-named SYSTEM file. Same split as the C (mon_file_table.c:577-583).
            string hostPath = (quotedCreate || isScratch)
                ? SintranPath.TranslateToHost(effectiveFilename, effectiveFiletype, BaseDirectory ?? ".", CurrentUser)
                : SintranPath.TranslateToHostForLookup(effectiveFilename, effectiveFiletype, BaseDirectory ?? ".", CurrentUser);

            // Ensure parent directory exists for scratch files
            if (isScratch)
            {
                SintranPath.EnsureParentDirectory(hostPath);
            }

            // Determine FileMode and FileAccess based on access code
            FileMode mode;
            FileAccess access;
            GetFileOpenParams(accessMode, out mode, out access);

            // For scratch files, delete any existing file first to avoid lock issues
            if (isScratch && File.Exists(hostPath))
            {
                try
                {
                    File.Delete(hostPath);
                }
                catch
                {
                    // Ignore delete errors - file may be locked by another process
                }
            }

            // ─────────────────────────────────────────────────────────────
            // CREATE vs LOOKUP - byte-verified against the SINTRAN GCFIL/CROBJ/GFILI resolver
            // (carve 006-S3FS: GCFIL @064670B, CROBJ @063726B, GFILI @057173B; see the C's
            // CARVE-ANSWER-OPEN-QUOTED-FILENAME.md and mon_file_table.c:660-690).
            //
            //   QUOTED name   creates the file when absent, and reports 076B "File already exists"
            //                 when present. CROBJ NEVER truncates or overwrites.
            //   SCRATCH file  is created on open by definition.
            //   UNQUOTED name is LOOKUP-ONLY. If it is missing, OPEN returns 056B "no such file
            //                 name" for EVERY access code. SINTRAN III has NO write-open-creates.
            //
            // This replaces an auto-create-on-write that the C calls out as "non-standard" and
            // "diverged from real hardware": a plain write-open of a missing name used to CREATE it,
            // and a quoted open of an existing file used to TRUNCATE it. The second one destroyed
            // data - a caller that quotes a name to be safe got its file emptied instead.
            //
            // Callers that need a new file either quote the name or create it first with
            // @CREATE-FILE / MON 221B, which is exactly what NC does for its scratch CAT file.
            // ─────────────────────────────────────────────────────────────

            FileStream fs = null;

            if (quotedCreate)
            {
                if (File.Exists(hostPath))
                {
                    Logger.Log($"MON 50B [OPEN / OpenFile]: quoted name but '{hostPath}' already exists -> 076B", Logger.LogLevel.Warning);
                    return -62;  // Error 62: File already exists (076B)
                }

                SintranPath.EnsureParentDirectory(hostPath);
                try
                {
                    fs = new FileStream(hostPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.ReadWrite);
                }
                catch (Exception ex)
                {
                    Logger.Log($"MON 50B [OPEN / OpenFile]: cannot create '{hostPath}': {ex.Message}", Logger.LogLevel.Warning);
                }
            }
            else if (isScratch)
            {
                // Scratch files are created on open by definition (the existing file, if any, was
                // deleted above).
                try
                {
                    fs = new FileStream(hostPath, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite);
                }
                catch (Exception ex)
                {
                    Logger.Log($"MON 50B [OPEN / OpenFile]: cannot create scratch '{hostPath}': {ex.Message}", Logger.LogLevel.Warning);
                }
            }
            else
            {
                // LOOKUP. The name must already resolve to a file that exists - the open itself
                // never brings one into being.
                //
                // SINTRAN allows an ABBREVIATED name on a lookup (never when creating), so a name
                // that does not match literally is resolved against the directory with the carved
                // COMPS/GOBJI rules, own directory first and then (SYSTEM). The exact-name SYSTEM
                // fallback in TranslateToHostForLookup cannot do this, because the stored name
                // carries a version suffix the caller never types: the LINKER asks for
                // DDBTABLES-G:VTM and the file on disk is DDBTABLES-G06.VTM.
                // Same split as the C (mon_file_table.c:687-736).
                if (!File.Exists(hostPath))
                {
                    string resolvedPath;
                    SintranPath.AbbrevResult abbrev = SintranPath.ResolveAbbreviated(hostPath, out resolvedPath);

                    // Ambiguity is an ERROR, not a reason to pick one: 57B "Ambiguous file name".
                    if (abbrev == SintranPath.AbbrevResult.Ambiguous)
                    {
                        Logger.Log($"MON 50B [OPEN / OpenFile]: Ambiguous file name '{hostPath}'", Logger.LogLevel.Warning);
                        return -47;  // Error 47: Ambiguous file name (057B)
                    }

                    if (abbrev == SintranPath.AbbrevResult.NotFound && string.IsNullOrEmpty(user))
                    {
                        // Retry the abbreviation under (SYSTEM), the same COMPS way.
                        string systemCandidate = Path.Combine(BaseDirectory ?? ".", "SYSTEM", Path.GetFileName(hostPath));
                        abbrev = SintranPath.ResolveAbbreviated(systemCandidate, out resolvedPath);

                        if (abbrev == SintranPath.AbbrevResult.Ambiguous)
                        {
                            Logger.Log($"MON 50B [OPEN / OpenFile]: Ambiguous file name in SYSTEM '{systemCandidate}'", Logger.LogLevel.Warning);
                            return -47;
                        }
                    }

                    if (abbrev == SintranPath.AbbrevResult.Resolved)
                    {
                        Logger.Log($"MON 50B [OPEN / OpenFile]: '{hostPath}' resolved to '{resolvedPath}'", Logger.LogLevel.Machine);
                        hostPath = resolvedPath;
                    }
                }

                if (File.Exists(hostPath))
                {
                    try
                    {
                        fs = new FileStream(hostPath, mode, access, FileShare.ReadWrite);
                    }
                    catch (Exception ex)
                    {
                        Logger.Log($"MON 50B [OPEN / OpenFile]: FileName='{filename}' -> Error: {ex.Message}", Logger.LogLevel.Warning);
                    }
                }
            }

            if (fs == null)
            {
                Logger.Log($"MON 50B [OPEN / OpenFile]: FileName='{filename}' -> Error: File not found", Logger.LogLevel.Warning);
                return -46;  // Error 46: No such filename
            }

            // Get file size
            long fileSize = fs.Length;

            // Initialize entry
            entry.InUse = true;
            entry.IsScratch = isScratch;
            entry.AccessMode = accessMode;
            entry.CurrentPosition = 0;
            entry.BlockSize = 512;  // Default block size, changed via SETBS (MON 76B)
            entry.HostFile = fs;
            // Owned by the program running at this nesting depth, so its exit closes it and a
            // caller's files survive a nested program's LEAVE. See CloseAllForExit.
            entry.OpenGen = _generation;
            entry.HostPath = hostPath;

            // Initialize ObjectEntry - use parsed name if available
            string objName = !string.IsNullOrEmpty(name) ? name : effectiveFilename;
            string objType = !string.IsNullOrEmpty(effectiveFiletype) ? effectiveFiletype : ext;
            entry.ObjectEntry = ObjectEntry.CreateFile(objName, objType, (uint)fileSize, FileTypeFlags.Indexed);
            entry.ObjectEntry.CurrentOpenCount = 1;
            entry.ObjectEntry.TotalOpenCount = 1;
            entry.ObjectEntry.ObjectIndex = (ushort)fileNumber;
            entry.ObjectEntry.Header = ObjectEntryHeader.Used;
            if (AllowsWrite(accessMode))
            {
                entry.ObjectEntry.Header |= ObjectEntryHeader.WriteOpen;
            }

            // A sequential-write open starts this session's length at zero, and CLOSE applies it
            // - see SeqWriteLength for the carved SINTRAN behaviour this reproduces. Scratch
            // files are excluded: created empty, deleted at close, and handed between programs by
            // the NC/CAT-500 pipeline, so there is nothing to gain and a working path to break.
            if (accessMode == FileAccessMode.SequentialWrite && !isScratch)
            {
                entry.ObjectEntry.BytesInFile = 0;
                entry.SeqWriteLength = true;
            }

            // Set dates from host file stats.
            // When a DeterministicClock is configured, use that fixed instant for all
            // three timestamps instead of the real host file times: a freshly created
            // scratch file gets a new creation/access/write time on every run, and NC
            // surfaces these via MON 41B ROBJE, so real timestamps perturb the run.
            try
            {
                if (SintranEmulation.DeterministicClock.HasValue)
                {
                    uint fixedDate = DateHelper.ToNDDate(AdjustYearForNDDate(SintranEmulation.DeterministicClock.Value));
                    entry.ObjectEntry.DateCreated = fixedDate;
                    entry.ObjectEntry.DateRead = fixedDate;
                    entry.ObjectEntry.DateWritten = fixedDate;
                }
                else
                {
                    var fileInfo = new FileInfo(hostPath);
                    entry.ObjectEntry.DateCreated = DateHelper.ToNDDate(AdjustYearForNDDate(fileInfo.CreationTime));
                    entry.ObjectEntry.DateRead = DateHelper.ToNDDate(AdjustYearForNDDate(fileInfo.LastAccessTime));
                    entry.ObjectEntry.DateWritten = DateHelper.ToNDDate(AdjustYearForNDDate(fileInfo.LastWriteTime));
                }
            }
            catch
            {
                // Ignore date errors
            }

            string scratchLabel = isScratch ? ", scratch" : "";
            Logger.Log($"MON 50B [OPEN / OpenFile]: FileName='{hostPath}', Mode={accessMode}{scratchLabel} -> Opened as FileNo={fileNumber}", Logger.LogLevel.Machine);

            return fileNumber;
        }

        /// <summary>
        /// Close a file.
        /// </summary>
        /// <param name="fileNumber">File number (64-127)</param>
        /// <returns>0 on success, negative error code on failure</returns>
        public int Close(int fileNumber)
        {
            if (!DeviceClassification.IsValidFileNumber(fileNumber))
            {
                // Decimal 87 = "File number out of range" (octal 127). Monitor Calls.md Appendix A, line 26195.
                return -87;
            }

            int index = fileNumber - DeviceClassification.FileNumberMin;
            OpenFileEntry entry = _entries[index];

            if (!entry.InUse)
            {
                Logger.Log($"MON 43B [CLOSE / CloseFile]: FileNo={fileNumber} -> Error: File not open", Logger.LogLevel.Warning);
                // Decimal 90 = "No file opened with this number" (octal 132). Monitor Calls.md Appendix A, line 26198.
                // (The file number does not correspond to any currently open file.)
                return -90;
            }

            string path = entry.HostPath;

            // A file connected as a segment must be flushed back before it is closed - this is the
            // single-file equivalent of what CloseAllForExit does for a program's exit.
            if (entry.MappedAsSegment && SegmentWriteBack != null)
            {
                SegmentWriteBack(entry.MappedSegmentNo, path);
            }

            entry.Close();

            Logger.Log($"MON 43B [CLOSE / CloseFile]: FileNo={fileNumber} -> Closed '{path}'", Logger.LogLevel.Machine);

            return 0;
        }

        /// <summary>
        /// Read a byte from an open file.
        /// </summary>
        public int ReadByte(int fileNumber)
        {
            OpenFileEntry entry = Get(fileNumber);
            if (entry == null || !entry.InUse || entry.HostFile == null)
            {
                // Decimal 2 = "Bad file number" (octal 002). Monitor Calls.md Appendix A, line 26097.
                return -2;
            }

            int b = entry.HostFile.ReadByte();
            if (b >= 0)
            {
                entry.CurrentPosition++;
            }
            return b;
        }

        /// <summary>
        /// Write a byte to an open file.
        /// </summary>
        public int WriteByte(int fileNumber, byte value)
        {
            OpenFileEntry entry = Get(fileNumber);
            if (entry == null || !entry.InUse || entry.HostFile == null)
            {
                // Decimal 2 = "Bad file number" (octal 002). Monitor Calls.md Appendix A, line 26097.
                return -2;
            }

            // Check access mode allows writing.
            // WriteByte is single-byte (sequential) I/O, so the appropriate error is
            // "Not open for sequential write" = decimal 83 (octal 123).
            // Monitor Calls.md Appendix A, line 26191.
            if (entry.AccessMode == FileAccessMode.SequentialRead ||
                entry.AccessMode == FileAccessMode.RandomRead)
            {
                return -83;
            }

            try
            {
                entry.HostFile.WriteByte(value);
                entry.CurrentPosition++;
                NoteWrite(entry);
                return 0;
            }
            catch
            {
                // Decimal 97 = "Transfer error" (octal 141), the closest generic match
                // for an unexpected host I/O failure. Monitor Calls.md Appendix A, line 26218.
                return -97;
            }
        }

        /// <summary>
        /// Raise this session's max byte pointer if a write extended the file. Call after ANY
        /// write to a file, once CurrentPosition has been advanced past the written bytes.
        /// </summary>
        /// <remarks>
        /// What SINTRAN's write paths do to datafield word 21B. Miss a write path and an
        /// access-0 file gets truncated at CLOSE back to whatever the last caller that did
        /// remember reached - on the C side, three handlers (2B OUTBT, 24B, 504B) advanced the
        /// position without raising the length, and turning the truncation on before fixing them
        /// cut their output to zero. Mirrors <c>mon_file_note_write()</c> in nd500x ndmonlib.
        /// </remarks>
        public static void NoteWrite(OpenFileEntry entry)
        {
            if (entry == null || !entry.InUse) return;
            if (entry.CurrentPosition > entry.ObjectEntry.BytesInFile)
            {
                entry.ObjectEntry.BytesInFile = entry.CurrentPosition;
            }
        }

        /// <summary>
        /// Check if a file is a scratch file.
        /// </summary>
        public bool IsScratchFile(int fileNumber)
        {
            OpenFileEntry entry = Get(fileNumber);
            return entry != null && entry.InUse && entry.IsScratch;
        }

        /// <summary>
        /// Close all open scratch files and delete them.
        /// </summary>
        public void CloseAllScratchFiles()
        {
            for (int i = 0; i < _entries.Length; i++)
            {
                if (_entries[i].InUse && _entries[i].IsScratch)
                {
                    int fileNumber = DeviceClassification.FileNumberMin + i;
                    Logger.Log($"Closing scratch file {fileNumber}", Logger.LogLevel.Debug);
                    _entries[i].Close();
                }
            }
        }

        /// <summary>
        /// Open a scratch file (convenience method).
        /// Scratch files are automatically deleted when closed.
        /// </summary>
        /// <param name="filename">SINTRAN filename (should include (SCRATCH) prefix)</param>
        /// <param name="filetype">SINTRAN file extension</param>
        /// <returns>File number (64-127) on success, negative error code on failure</returns>
        public int OpenScratchFile(string filename, string filetype)
        {
            return Open(filename, filetype, FileAccessMode.RandomReadWrite);
        }

        /// <summary>
        /// Open the default scratch file 64 (SCRATCH64:DATA).
        ///
        /// Per SINTRAN III documentation, file 64 is automatically opened when
        /// a program starts. This scratch file is used by compilers (Pascal CAT)
        /// and other programs for temporary buffering.
        ///
        /// If file 64 is already open, returns 64 without error.
        /// </summary>
        /// <returns>64 on success, negative error code on failure</returns>
        public int OpenScratchFile64()
        {
            // Check if already open
            var entry = _entries[0];  // Index 0 = file number 64
            if (entry.InUse)
            {
                Logger.Log("MON: Scratch file 64 already open", Logger.LogLevel.Debug);
                return DeviceClassification.FileNumberMin;  // Return 64
            }

            // Open with specific file number 64
            int result = Open("(SCRATCH)SCRATCH64", "DATA", FileAccessMode.RandomReadWrite, DeviceClassification.FileNumberMin);

            if (result == DeviceClassification.FileNumberMin)
            {
                // Truncate scratch file to 0 bytes (in case it existed from a previous run)
                // Scratch files should always start empty per SINTRAN semantics
                var openEntry = _entries[0];
                if (openEntry.HostFile != null)
                {
                    openEntry.HostFile.SetLength(0);
                    openEntry.ObjectEntry.BytesInFile = 0;
                    openEntry.ObjectEntry.PagesInFile = 0;
                }
                Logger.Log("MON: Default scratch file 64 opened (0 bytes)", Logger.LogLevel.Machine);
            }
            else
            {
                Logger.Log($"MON: Failed to open scratch file 64: error {result}", Logger.LogLevel.Warning);
            }

            return result;
        }

        /// <summary>
        /// True if the given SINTRAN access mode permits writing to the file.
        /// Mirrors the C reference's "allows_write" flag (mon_file_table.c:319-362):
        /// every mode except the three pure-read modes (SequentialRead=1, RandomRead=3,
        /// RandomReadCommon=7) allows writing.
        /// </summary>
        /// <param name="accessMode">The mode the file was opened with.</param>
        /// <returns>True when the mode permits writing.</returns>
        /// <remarks>
        /// Public because MON 412B FSCNT needs the SAME rule when it decides whether a file
        /// connected as a segment gets a writable capability - the C reference derives that from
        /// the open mode too (mon_412B_FileAsSegment.c:91-95). Keep it in one place: a second copy
        /// of this list is how a file opened read/write ends up with a read-only segment.
        /// </remarks>
        public static bool AllowsWrite(FileAccessMode accessMode)
        {
            switch (accessMode)
            {
                case FileAccessMode.SequentialRead:
                case FileAccessMode.RandomRead:
                case FileAccessMode.RandomReadCommon:
                    return false;
                default:
                    return true;
            }
        }

        /// <summary>
        /// Get FileMode and FileAccess for the given access mode.
        /// Mirrors the C reference's fopen() mode table in nd500x ndmonlib mon_file_table.c:
        ///   Read-only  (1,3,7)   -> "rb"  -> FileMode.Open,         FileAccess.Read
        ///   Write-only (0)       -> "r+b" -> FileMode.OpenOrCreate, FileAccess.ReadWrite
        ///   Read/write (2,4,6,8) -> "r+b" -> FileMode.OpenOrCreate, FileAccess.ReadWrite
        ///   Append     (5,9)     -> "ab"  -> FileMode.Append,       FileAccess.Write
        ///
        /// Access code 0 was FileMode.Create until 2026-08-17, which TRUNCATED an existing file
        /// the moment it was opened, before the guest had written a byte - so a program that
        /// opened its output and then aborted destroyed whatever was there. Real SINTRAN does
        /// not do that. The carve is in SeqWriteLength's remarks: open leaves the object entry
        /// on disk completely alone, and the length is written back by the close worker. The
        /// shortening still happens, but at CLOSE and only down to what this session actually
        /// wrote - which is what SeqWriteLength implements.
        /// </summary>
        private static void GetFileOpenParams(FileAccessMode accessMode, out FileMode mode, out FileAccess access)
        {
            switch (accessMode)
            {
                case FileAccessMode.SequentialRead:
                case FileAccessMode.RandomRead:
                case FileAccessMode.RandomReadCommon:
                    mode = FileMode.Open;
                    access = FileAccess.Read;
                    break;
                case FileAccessMode.SequentialWrite:
                case FileAccessMode.RandomReadWrite:
                case FileAccessMode.SequentialReadWrite:
                case FileAccessMode.RandomReadWriteCommon:
                case FileAccessMode.RandomReadWriteContiguous:
                    mode = FileMode.OpenOrCreate;
                    access = FileAccess.ReadWrite;
                    break;
                case FileAccessMode.SequentialWriteAppend:
                case FileAccessMode.RandomReadWriteAppend:
                    mode = FileMode.Append;
                    access = FileAccess.Write;
                    break;
                default:
                    mode = FileMode.Open;
                    access = FileAccess.Read;
                    break;
            }
        }

        /// <summary>
        /// Adjust a DateTime to be within the valid ND date range (1950-2013).
        /// Subtracts 10 years repeatedly for dates &gt; 2013.
        /// Adds 10 years repeatedly for dates &lt; 1950.
        /// </summary>
        private static DateTime AdjustYearForNDDate(DateTime dt)
        {
            int year = dt.Year;

            // Subtract 10 years repeatedly until within range
            while (year > 2013)
            {
                year -= 10;
            }
            while (year < 1950)
            {
                year += 10;
            }

            // Create new DateTime with adjusted year
            try
            {
                return new DateTime(year, dt.Month, dt.Day, dt.Hour, dt.Minute, dt.Second, dt.Kind);
            }
            catch
            {
                // Handle edge cases like Feb 29 in non-leap year
                return new DateTime(year, dt.Month, Math.Min(dt.Day, 28), dt.Hour, dt.Minute, dt.Second, dt.Kind);
            }
        }
    }
}

#endif
