//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Common;

namespace RetroCore.Machines.MacClassic
{
    /// <summary>
    /// Tells that the Macintosh ejected a disk.
    /// </summary>
    /// <param name="unit">The connector, 0 = internal, 1 = external.</param>
    public delegate void HostFloppyEjected(int unit);

    /// <summary>
    /// Tells that a block was read or written.
    /// </summary>
    /// <param name="unit">The connector, 0 = internal, 1 = external.</param>
    /// <param name="isWrite">Whether it was written.</param>
    public delegate void HostFloppyActivity(int unit, bool isWrite);

    /// <summary>
    /// The host side of the compact Macintosh's floppy driver on the patched-ROM path: does the work of
    /// the ROM's <c>.Sony</c> Disk Driver on disk images.
    /// </summary>
    /// <remarks>
    /// <para><b>How a call gets here</b></para>
    /// The device is one long word that can only be written. The small driver that
    /// <see cref="CompactMacFloppyDriverRomPatch"/> puts into the ROM makes a call record in memory
    /// (<see cref="HostFloppyCallRecord"/>) and writes the address of the record here. The write of the last byte
    /// carries out the request (<see cref="HostFloppyRequest"/>); the answer is in the record, in place of the
    /// request, before the processor's next instruction:
    ///  - Open: block = the drive's cleared status record, connector = 0 or 1; the answer is the drive number, or 0.
    ///  - Transfer: a Read or Write call; block = parameter block, and the device control entry.
    ///  - Control and Status: block = parameter block.
    ///  - Poll: the answer is the number of a drive that got a disk, or 0. The small driver posts the disk-inserted event.
    /// Everything a call needs is in its record, so nothing has to be known about the processor.
    /// <para><b>What the calls do</b></para>
    /// Written from Inside Macintosh volume II, chapter 7 "The Disk Driver" (II-209 to II-219) and
    /// chapter 6 "The Device Manager", volume IV pages IV-223 and IV-224, volume V pages V-469 to V-472,
    /// Inside Macintosh: Devices pages 1-20 and 1-70, and Technical Note #272 "What Your Sony Drives For
    /// You". The offsets are in <see cref="DiskDriverLayout"/>, the results in <see cref="DiskDriverResult"/>.
    /// <para><b>What is not there</b></para>
    /// A transfer is finished when the call returns, so there is no request to stop and no track cache.
    /// The two icon calls answer <c>controlErr</c>; the Finder then uses its own icon (Technical Note #28).
    /// </remarks>
    // Not a part of the real board: no maker, part number or year is stated. The text rests on the code.
    [Chip(0,
        Name = "Floppy driver port (patched ROM)",
        Description = "Not a part of the real board: one write-only long word through which the small floppy driver in the patched ROM hands its calls to the program, which carries them out on disk images.")]
    public sealed class HostFloppyDriver : ChipBase, IMemoryDevice
    {
        private readonly HostFloppyDrive[] _drives;
        private readonly byte[] _block = new byte[HostFloppyDisk.BlockBytes];
        private readonly long[] _calls = new long[RequestNames.Length];
        private readonly long[] _controlCalls = new long[HighestCountedControlCode + 1];

        // By HostFloppyRequest, from Open on.
        private static readonly string[] RequestNames = { "open", "transfer", "control", "status", "poll" };

        private const int HighestCountedControlCode = 255;

        // A damaged drive queue must not hold the machine for ever.
        private const int LongestDriveQueue = 256;

        // Return Drive Info (Technical Note #272, page 6): type in bits 0 to 3, "external" in bit 8.
        private const uint DriveInfo800K = 3;
        private const uint DriveInfoExternal = 1u << 8;

        // Return Format List (Technical Note #272, figure 6): "the disk in the drive has this format".
        // The bit for valid track, side and sector fields stays clear and the fields are zero.
        private const uint FormatIsCurrent = 0x4000_0000;

        private GuestMemory? _memory;
        private uint _startAddress;
        private uint _endAddress;
        private uint _recordAddress;   // the bytes written so far, the last one lowest
        private uint _a0;   // the call's parameter block, or the drive status record
        private uint _a1;   // the call's device control entry
        private uint _tagBuffer;
        private bool _formatListWasRead;

        /// <summary>
        /// Raised when the Macintosh ejects a disk; the disk is out of the drive by then.
        /// </summary>
        public event HostFloppyEjected? DiskEjected;

        /// <summary>
        /// Raised for each block read or written.
        /// </summary>
        public event HostFloppyActivity? BlockActivity;

        /// <summary>
        /// Creates the device with empty drives.
        /// </summary>
        /// <param name="driveCount">Number of drive connectors.</param>
        /// <param name="name">The device's name.</param>
        public HostFloppyDriver(int driveCount = 2, string name = "HostFloppyDriver")
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(driveCount);
            Name = name;
            _drives = new HostFloppyDrive[driveCount];
            for (int unit = 0; unit < driveCount; unit++) _drives[unit] = new HostFloppyDrive();
        }

        /// <summary>
        /// Number of drive connectors.
        /// </summary>
        public int DriveCount => _drives.Length;

        /// <summary>
        /// How often each request was made, for a test's report.
        /// </summary>
        public string DispatchCounts
        {
            get
            {
                StringBuilder text = new StringBuilder();
                for (int i = 0; i < _calls.Length; i++) text.Append(i == 0 ? "" : " ").Append(RequestNames[i]).Append('=').Append(_calls[i]);
                return text.ToString();
            }
        }

        /// <summary>
        /// How often each control code was asked for, as <c>code=count</c>, for a test's report.
        /// </summary>
        public string DiagControlCodes
        {
            get
            {
                StringBuilder text = new StringBuilder();
                for (int code = 0; code < _controlCalls.Length; code++)
                {
                    if (_controlCalls[code] != 0) text.Append(text.Length == 0 ? "" : " ").Append(code).Append('=').Append(_controlCalls[code]);
                }
                return text.ToString();
            }
        }

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; }

        #region IMemoryDevice

        /// <summary>
        /// Says where the long word is.
        /// </summary>
        /// <param name="startAddress">First address.</param>
        /// <param name="endAddress">Last address, included.</param>
        public void SetAddressRange(uint startAddress, uint endAddress)
        {
            _startAddress = startAddress;
            _endAddress = endAddress;
            OnAddressesChanged();
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _endAddress;

        /// <summary>
        /// Reads a byte of the long word: there is nothing to read.
        /// </summary>
        /// <param name="address">The address.</param>
        /// <returns>0.</returns>
        public byte ReadByte(uint address) => 0;

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <summary>
        /// Takes a byte of the address of a call record. The last byte carries out the request.
        /// </summary>
        /// <param name="address">The address.</param>
        /// <param name="value">The byte.</param>
        public void WriteByte(uint address, byte value)
        {
            _recordAddress = (_recordAddress << 8) | value;
            if (address == _endAddress) CarryOut(_recordAddress);
        }

        private void CarryOut(uint record)
        {
            GuestMemory memory = _memory ?? throw new InvalidOperationException("The floppy driver was called before it was given the Macintosh's memory.");
            uint request = memory.Read32(record + HostFloppyCallRecord.Request);
            uint index = request - (uint)HostFloppyRequest.Open;
            if (index < (uint)_calls.Length) _calls[index]++;
            _a0 = memory.Read32(record + HostFloppyCallRecord.Block);
            _a1 = memory.Read32(record + HostFloppyCallRecord.DeviceControlEntry);
            int answer;
            switch ((HostFloppyRequest)request)
            {
                case HostFloppyRequest.Open:
                    answer = Open(memory, memory.Read32(record + HostFloppyCallRecord.Connector));
                    break;
                case HostFloppyRequest.Transfer:
                    answer = Finish(memory, Prime(memory));
                    break;
                case HostFloppyRequest.Control:
                    answer = Finish(memory, Control(memory));
                    break;
                case HostFloppyRequest.Status:
                    answer = Finish(memory, Status(memory));
                    break;
                case HostFloppyRequest.Poll:
                    answer = Poll();
                    break;
                default:
                    Logger.Log($"[{Name}] unknown request {request} in the call record at ${record:X6}.", Logger.LogLevel.Warning);
                    answer = (int)DiskDriverResult.ControlError;
                    break;
            }
            memory.Write32(record + HostFloppyCallRecord.Request, unchecked((uint)answer));
        }

        #endregion IMemoryDevice

        #region The Macintosh's side

        /// <summary>
        /// Gives the driver access to the Macintosh's memory.
        /// </summary>
        /// <param name="read">Reads a byte.</param>
        /// <param name="write">Writes a byte.</param>
        public void SetMemoryAccessors(GuestByteReader read, GuestByteWriter write) => _memory = new GuestMemory(read, write);

        /// <summary>
        /// Forgets what the Macintosh set up. The disks stay in the drives.
        /// </summary>
        public override void Reset()
        {
            _recordAddress = 0;
            _tagBuffer = 0;
            _formatListWasRead = false;
            for (int unit = 0; unit < _drives.Length; unit++) _drives[unit].Close();
        }

        #endregion The Macintosh's side

        #region Disks

        /// <summary>
        /// Puts a disk image that is in memory into a drive. What the Macintosh writes goes into the array.
        /// </summary>
        /// <param name="unit">The connector, 0 = internal, 1 = external.</param>
        /// <param name="image">The blocks of the disk.</param>
        /// <param name="readOnly">Whether the disk is write-protected.</param>
        public void LoadFloppyImage(int unit, byte[] image, bool readOnly = false)
        {
            ArgumentNullException.ThrowIfNull(image);
            bool inserted = InsertDisk(unit, image.Length, readOnly,
                (position, block) => Array.Copy(image, position, block, 0, block.Length),
                (position, block) => Array.Copy(block, 0, image, position, block.Length));
            if (!inserted) throw new ArgumentException("The image holds no whole 512-byte block.", nameof(image));
        }

        /// <summary>
        /// Puts a disk into a drive, in place of the one that is there.
        /// </summary>
        /// <param name="unit">The connector, 0 = internal, 1 = external.</param>
        /// <param name="bytes">Size of the image. Bytes after the last whole block are left alone.</param>
        /// <param name="readOnly">Whether the disk is write-protected.</param>
        /// <param name="read">Reads a block of the image.</param>
        /// <param name="write">Writes a block of the image.</param>
        /// <returns>False when the image holds no whole block; the drive is unchanged then.</returns>
        public bool InsertDisk(int unit, long bytes, bool readOnly, DiskBlockReader read, DiskBlockWriter write)
        {
            HostFloppyDrive drive = _drives[unit];
            long blocks = bytes / HostFloppyDisk.BlockBytes;
            if (blocks <= 0 || blocks > int.MaxValue / HostFloppyDisk.BlockBytes) return false;
            drive.Insert(new HostFloppyDisk((int)blocks, readOnly, read, write));
            return true;
        }

        /// <summary>
        /// Takes a disk out by hand. The Macintosh sees an empty drive and gets no event.
        /// </summary>
        /// <param name="unit">The connector, 0 = internal, 1 = external.</param>
        public void EjectFloppy(int unit) => _drives[unit].Remove();

        /// <summary>
        /// Whether there is a disk in a drive.
        /// </summary>
        /// <param name="unit">The connector, 0 = internal, 1 = external.</param>
        /// <returns>True when there is one.</returns>
        public bool IsMounted(int unit) => _drives[unit].Disk != null;

        /// <summary>
        /// The number the Macintosh knows a drive by.
        /// </summary>
        /// <param name="unit">The connector, 0 = internal, 1 = external.</param>
        /// <returns>The drive number, or 0 while the Macintosh has not opened the drive.</returns>
        public int GuestDriveNumber(int unit) => _drives[unit].DriveNumber;

        #endregion Disks

        private static int Finish(GuestMemory memory, DiskDriverResult result)
        {
            // A call that goes well leaves the last error there (measured on the Macintosh Plus ROM).
            if (result != DiskDriverResult.NoError) memory.Write16(DiskDriverLayout.DiskErrorVariable, unchecked((ushort)result));
            return (int)result;
        }

        private int Open(GuestMemory memory, uint connector)
        {
            if (connector >= (uint)_drives.Length) return 0;
            int unit = (int)connector;
            int number = FreeDriveNumber(memory, unit);
            memory.Write32(_a1 + DiskDriverLayout.DcePosition, 0);
            _drives[unit].Open(memory, _a0, number);
            return number;
        }

        // Drive numbers are given out in order, without gaps (Inside Macintosh V-470). A number that is
        // in the drive queue already, a SCSI disk's say, is left alone (Technical Note #36).
        private int FreeDriveNumber(GuestMemory memory, int unit)
        {
            int number = 1;
            while (IsInDriveQueue(memory, number) || IsOnAnotherConnector(number, unit)) number++;
            return number;
        }

        private static bool IsInDriveQueue(GuestMemory memory, int number)
        {
            uint element = memory.Read32(DiskDriverLayout.DriveQueueHeader + DiskDriverLayout.QueueHead);
            for (int i = 0; i < LongestDriveQueue && element != 0; i++)
            {
                if (memory.Read16(element + DiskDriverLayout.QueueDriveNumber) == number) return true;
                element = memory.Read32(element + DiskDriverLayout.QueueLink);
            }
            return false;
        }

        private bool IsOnAnotherConnector(int number, int unit)
        {
            for (int other = 0; other < _drives.Length; other++)
            {
                if (other != unit && _drives[other].DriveNumber == number) return true;
            }
            return false;
        }

        private int Poll()
        {
            for (int unit = 0; unit < _drives.Length; unit++)
            {
                if (_drives[unit].TakeInsertion()) return _drives[unit].DriveNumber;
            }
            return 0;
        }

        // The connector whose drive number is in the parameter block, or -1.
        private int FindUnit(GuestMemory memory)
        {
            int number = memory.Read16(_a0 + DiskDriverLayout.IoDriveNumber);
            if (number == 0) return -1;
            for (int unit = 0; unit < _drives.Length; unit++)
            {
                if (_drives[unit].DriveNumber == number) return unit;
            }
            return -1;
        }

        #region Read and write

        private DiskDriverResult Prime(GuestMemory memory)
        {
            memory.Write32(_a0 + DiskDriverLayout.IoActualCount, 0);
            int unit = FindUnit(memory);
            if (unit < 0) return DiskDriverResult.NoSuchDrive;
            HostFloppyDrive drive = _drives[unit];
            HostFloppyDisk? disk = drive.Disk;
            if (disk == null) return DiskDriverResult.NoDiskInDrive;

            uint count = memory.Read32(_a0 + DiskDriverLayout.IoRequestCount);
            if (count % HostFloppyDisk.BlockBytes != 0) return DiskDriverResult.BadParameter;
            bool isWrite = (byte)memory.Read16(_a0 + DiskDriverLayout.IoTrap) == DiskDriverLayout.WriteCommand;
            if (isWrite && disk.IsWriteProtected) return DiskDriverResult.WriteProtected;

            // The Device Manager has turned the positioning mode and offset into a position from the
            // start of the disk (Technical Note #272, page 2). A position inside a block means that
            // block, as measured on the driver in the Macintosh Plus ROM.
            uint position = memory.Read32(_a1 + DiskDriverLayout.DcePosition);
            uint firstBlock = position / HostFloppyDisk.BlockBytes;
            uint blocks = count / HostFloppyDisk.BlockBytes;
            // Past the end is paramErr, but the blocks that are there are moved first (measured on the
            // driver in the Macintosh Plus ROM).
            uint blocksThere = Math.Min(blocks, (uint)disk.BlockCount - Math.Min(firstBlock, (uint)disk.BlockCount));
            DiskDriverResult result = Transfer(memory, unit, disk, (int)firstBlock, (int)blocksThere, isWrite, out int done);
            if (result == DiskDriverResult.NoError && blocksThere < blocks) result = DiskDriverResult.BadParameter;

            uint moved = (uint)(done * HostFloppyDisk.BlockBytes);
            memory.Write32(_a0 + DiskDriverLayout.IoActualCount, moved);
            // The driver moves the position on (Inside Macintosh II-194). It does not write it into
            // ioPosOffset: II-185 says the caller finds it there, but the driver in the Macintosh Plus
            // ROM leaves that field as it was (measured).
            memory.Write32(_a1 + DiskDriverLayout.DcePosition, position + moved);
            if (blocksThere > 0) drive.MarkUsed((int)firstBlock + Math.Max(done, 1) - 1);
            return result;
        }

        private DiskDriverResult Transfer(GuestMemory memory, int unit, HostFloppyDisk disk, int firstBlock, int blocks, bool isWrite, out int done)
        {
            uint buffer = memory.Read32(_a0 + DiskDriverLayout.IoBuffer);
            bool verify = !isWrite && (memory.Read16(_a0 + DiskDriverLayout.IoPositionMode) & DiskDriverLayout.ReadVerify) != 0;
            for (done = 0; done < blocks; done++)
            {
                int block = firstBlock + done;
                uint address = buffer + (uint)(done * HostFloppyDisk.BlockBytes);
                try
                {
                    if (isWrite)
                    {
                        memory.CopyFrom(address, _block);
                        disk.Write(block, _block);
                        TagsToDisk(memory, disk, block, done);
                    }
                    else
                    {
                        disk.Read(block, _block);
                        // Read-verify compares and leaves the memory alone (Inside Macintosh II-213).
                        if (verify && !IsInMemory(memory, address)) return DiskDriverResult.VerifyFailed;
                        if (!verify)
                        {
                            memory.CopyTo(address, _block);
                            TagsFromDisk(memory, disk, block, done);
                        }
                    }
                }
                catch (IOException problem)
                {
                    // The host's disk is full or gone. The Macintosh gets a disk error and says so itself.
                    Logger.Log($"[{Name}] block {block} of drive {unit} could not be {(isWrite ? "written" : "read")}: {problem.Message}", Logger.LogLevel.Error);
                    return isWrite ? DiskDriverResult.WriteFailed : DiskDriverResult.SectorNotFound;
                }
                BlockActivity?.Invoke(unit, isWrite);
            }
            return DiskDriverResult.NoError;
        }

        private bool IsInMemory(GuestMemory memory, uint address)
        {
            for (int i = 0; i < _block.Length; i++)
            {
                if (memory.Read8(address + (uint)i) != _block[i]) return false;
            }
            return true;
        }

        // A block's tags go to the file tags buffer and, when the program set one, to its own buffer: 12
        // bytes for each block of the call, from the start of the buffer (Inside Macintosh II-214, II-215).
        private void TagsFromDisk(GuestMemory memory, HostFloppyDisk disk, int block, int index)
        {
            Span<byte> tags = disk.Tags(block);
            memory.CopyTo(DiskDriverLayout.FileTagsBuffer, tags);
            if (_tagBuffer != 0) memory.CopyTo(_tagBuffer + (uint)(index * HostFloppyDisk.TagBytes), tags);
        }

        // The other way: from the program's buffer to the file tags buffer, and from there to the disk.
        private void TagsToDisk(GuestMemory memory, HostFloppyDisk disk, int block, int index)
        {
            Span<byte> tags = disk.Tags(block);
            if (_tagBuffer != 0)
            {
                memory.CopyFrom(_tagBuffer + (uint)(index * HostFloppyDisk.TagBytes), tags);
                memory.CopyTo(DiskDriverLayout.FileTagsBuffer, tags);
            }
            else
            {
                memory.CopyFrom(DiskDriverLayout.FileTagsBuffer, tags);
            }
        }

        #endregion Read and write

        #region Control

        private DiskDriverResult Control(GuestMemory memory)
        {
            ushort code = memory.Read16(_a0 + DiskDriverLayout.CsCode);
            if (code < _controlCalls.Length) _controlCalls[code]++;

            // These do not name a drive.
            switch (code)
            {
                case DiskDriverLayout.ControlKillIo:
                    return DiskDriverResult.KillIoNotSupported;
                case DiskDriverLayout.ControlPeriodic:
                    return DiskDriverResult.NoError;   // the small driver polls after this
                case DiskDriverLayout.ControlSetTagBuffer:
                    _tagBuffer = memory.Read32(_a0 + DiskDriverLayout.CsParam);
                    return DiskDriverResult.NoError;
                case DiskDriverLayout.ControlTrackCache:
                    return DiskDriverResult.NoError;   // a cache would hold what the image gives at once
            }

            if (code != DiskDriverLayout.ControlVerifyDisk && code != DiskDriverLayout.ControlFormatDisk
                && code != DiskDriverLayout.ControlEject && code != DiskDriverLayout.ControlDriveInfo
                && code != DiskDriverLayout.ControlDriveIcon && code != DiskDriverLayout.ControlMediaIcon)
            {
                return DiskDriverResult.ControlError;
            }

            int unit = FindUnit(memory);
            if (unit < 0) return DiskDriverResult.NoSuchDrive;
            switch (code)
            {
                case DiskDriverLayout.ControlVerifyDisk:
                    return VerifyDisk(unit);
                case DiskDriverLayout.ControlFormatDisk:
                    return FormatDisk(memory, unit);
                case DiskDriverLayout.ControlEject:
                    if (_drives[unit].Remove()) DiskEjected?.Invoke(unit);
                    return DiskDriverResult.NoError;
                case DiskDriverLayout.ControlDriveInfo:
                    memory.Write32(_a0 + DiskDriverLayout.CsParam, unit == 0 ? DriveInfo800K : DriveInfo800K | DriveInfoExternal);
                    return DiskDriverResult.NoError;
                default:
                    return DiskDriverResult.ControlError;   // the two icons
            }
        }

        // Reads every sector (Technical Note #272, page 3).
        private DiskDriverResult VerifyDisk(int unit)
        {
            HostFloppyDisk? disk = _drives[unit].Disk;
            if (disk == null) return DiskDriverResult.NoDiskInDrive;
            try
            {
                for (int block = 0; block < disk.BlockCount; block++) disk.Read(block, _block);
            }
            catch (IOException problem)
            {
                Logger.Log($"[{Name}] the disk in drive {unit} could not be read: {problem.Message}", Logger.LogLevel.Error);
                return DiskDriverResult.SectorNotFound;
            }
            return DiskDriverResult.NoError;
        }

        private DiskDriverResult FormatDisk(GuestMemory memory, int unit)
        {
            HostFloppyDrive drive = _drives[unit];
            HostFloppyDisk? disk = drive.Disk;
            if (disk == null) return DiskDriverResult.NoDiskInDrive;
            if (disk.IsWriteProtected) return DiskDriverResult.WriteProtected;

            // csParam is 1 for a one-sided disk and anything else for a two-sided one. For a program
            // that has read the format list it is a place in that list instead (Technical Note #272,
            // page 3), and the list has one entry: the format the disk has.
            ushort format = memory.Read16(_a0 + DiskDriverLayout.CsParam);
            bool twoSided = _formatListWasRead ? disk.IsTwoSided : format != 1;
            if (_formatListWasRead && format > 1) return DiskDriverResult.BadParameter;
            try
            {
                if (!disk.Format(twoSided))
                {
                    Logger.Log($"[{Name}] the 400K image in drive {unit} has no room for a two-sided format.", Logger.LogLevel.Warning);
                    return DiskDriverResult.BadParameter;
                }
            }
            catch (IOException problem)
            {
                Logger.Log($"[{Name}] the disk in drive {unit} could not be formatted: {problem.Message}", Logger.LogLevel.Error);
                return DiskDriverResult.WriteFailed;
            }
            drive.WriteDiskState();
            return DiskDriverResult.NoError;
        }

        #endregion Control

        #region Status

        private DiskDriverResult Status(GuestMemory memory)
        {
            ushort code = memory.Read16(_a0 + DiskDriverLayout.CsCode);
            if (code != DiskDriverLayout.StatusDriveStatus && code != DiskDriverLayout.StatusFormatList) return DiskDriverResult.StatusError;
            int unit = FindUnit(memory);
            if (unit < 0) return DiskDriverResult.NoSuchDrive;
            if (code == DiskDriverLayout.StatusFormatList) return FormatList(memory, _drives[unit].Disk);

            uint record = _drives[unit].Record;
            for (uint i = 0; i < DiskDriverLayout.StatusLength; i++)
            {
                memory.Write8(_a0 + DiskDriverLayout.CsParam + i, memory.Read8(record + i));
            }
            return DiskDriverResult.NoError;
        }

        // csParam: room in the caller's table, a word, and the table's address, a long word. The number of
        // entries comes back in the word (Technical Note #272, pages 9 and 10).
        private DiskDriverResult FormatList(GuestMemory memory, HostFloppyDisk? disk)
        {
            if (disk == null) return DiskDriverResult.DriveNotInstalled;
            uint parameters = _a0 + DiskDriverLayout.CsParam;
            if ((short)memory.Read16(parameters) <= 0) return DiskDriverResult.BadParameter;
            uint table = memory.Read32(parameters + 2);
            memory.Write16(parameters, 1);
            memory.Write32(table, (uint)disk.BlockCount);
            memory.Write32(table + 4, FormatIsCurrent);
            _formatListWasRead = true;
            return DiskDriverResult.NoError;
        }

        #endregion Status
    }
}
