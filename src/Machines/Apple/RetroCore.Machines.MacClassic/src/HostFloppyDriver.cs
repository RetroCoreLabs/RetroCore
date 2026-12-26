//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Common;

// The host side of the replacement .Sony floppy driver (MacFloppyMode.PatchedRom): the ROM's own
// driver is swapped for a small one that hands each request to the host with one byte write.
//
// Implements the Macintosh Device Manager and Disk Driver contract (Inside Macintosh:
// the IOParam / CntrlParam parameter blocks, the device control entry, the drive status
// record and drive queue, the .Sony control and status codes) for the small 68000 driver
// that CompactMacFloppyDriverRomPatch installs in the ROM.
//
// Lineage: this file descends from Basilisk II's sony.cpp (Copyright (c) Christian Bauer
// et al., GPL v2) through Matt Evans' cut-down host-call port (umac, 2024) and the earlier
// RetroCore port of it. The 2026-10-31 rewrite changed the drive model (two drives, eject,
// poll, 800K GCR values) and the names, but the Prime / Control / Status step order still
// follows that ancestry. A from-scratch implementation written from Inside Macintosh alone
// is planned; until then the Basilisk II licence applies to this file.

namespace RetroCore.Machines.MacClassic
{
    /// <summary>
    /// Callback for floppy block activity notifications.
    /// </summary>
    /// <param name="unit">0-based drive index.</param>
    /// <param name="isWrite">True for write activity, false for read.</param>
    public delegate void HostFloppyDriverBlockActivity(int unit, bool isWrite);

    /// <summary>
    /// Raised when the guest ejects a floppy (the .Sony Eject control call): the disk has left the
    /// drive, so the machine releases the image the host had mounted there.
    /// </summary>
    /// <param name="unit">0-based drive index.</param>
    public delegate void HostFloppyDriverDiskEjected(int unit);

    /// <summary>
    /// Reads a byte from emulated Macintosh guest memory (the system bus).
    /// </summary>
    /// <param name="address">24-bit Mac bus address (RAM is based at 0).</param>
    /// <returns>The byte at <paramref name="address"/>.</returns>
    public delegate byte GuestMemoryReadByte(uint address);

    /// <summary>
    /// Writes a byte to emulated Macintosh guest memory (the system bus).
    /// </summary>
    /// <param name="address">24-bit Mac bus address (RAM is based at 0).</param>
    /// <param name="value">Byte to write.</param>
    public delegate void GuestMemoryWriteByte(uint address, byte value);

    /// <summary>
    /// Host side of the host call Macintosh floppy driver. The patched ROM's <c>.Sony</c> driver
    /// (see <see cref="CompactMacFloppyDriverRomPatch"/>) writes a function code to one byte inside the disk
    /// controller's address window; this chip owns that byte. On the write it reads the CPU
    /// registers the machine snapshotted just before the instruction, carries out the driver
    /// call against guest memory and the mounted image, and leaves the result for the machine to
    /// load into D0.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Function codes</b> (the byte written):
    /// </para>
    /// <list type="bullet">
    /// <item><description><c>0</c> Open — A1 = device control entry, A2 = a cleared 32-byte drive
    /// status record the stub allocated, D3 = connector (0 internal, 1 external). Answers D0 = the
    /// Macintosh drive number given to that connector (the stub then calls <c>_AddDrive</c>), or 0
    /// when the connector has no drive.</description></item>
    /// <item><description><c>1</c> Prime — A0 = IOParam, A1 = device control entry: a 512-byte-block
    /// read or write between the image and guest RAM at <c>dCtlPosition</c>.</description></item>
    /// <item><description><c>2</c> Control — A0 = CntrlParam: eject, verify, format, drive info, the
    /// cache and tag-buffer calls, and accRun.</description></item>
    /// <item><description><c>3</c> Status — A0 = CntrlParam: drive status record, format list.</description></item>
    /// <item><description><c>4</c> Poll — answers D0 = the drive number of a drive the host has
    /// just put a disk into, or 0 when there is none. The stub calls this from accRun and posts a
    /// disk-inserted event for each answer, which is how the Finder learns that a disk arrived:
    /// exactly what the real driver does when it sees the drive's disk-in-place line go active.</description></item>
    /// </list>
    /// <para>
    /// Results are sign-extended OSErr values in D0 (<c>noErr</c> = 0). Guest memory is
    /// big-endian and reached through the accessors the machine wires with
    /// <see cref="SetMemoryAccessors"/>; the structure offsets live in the enums at the end of
    /// the file.
    /// </para>
    /// <para>
    /// <b>Media changes.</b> A host mount while the guest runs behaves as a disk pushed into the
    /// drive: the drive status record shows the disk and the next Poll names the drive, so the
    /// stub posts the disk-inserted event. A host unmount behaves as a disk pulled out by hand:
    /// the record shows no disk and the guest finds the volume off-line. A guest Eject clears the
    /// record, drops the image and raises <see cref="DiskEjected"/> so the host side follows; the
    /// drive stays installed and takes the next disk.
    /// </para>
    /// </remarks>
    [Chip(0,
        Name = "Mac Sony host floppy Emulator",
        Description = "Host side of the host call .Sony floppy driver for the Mac Plus ROM",
        Manufacturer = "RetroCore",
        PartNumber = "HostFloppyDriver",
        Year = 2026)]
    public sealed class HostFloppyDriver : ChipBase, IMemoryDevice
    {
        #region Fields

        private readonly int _driveCount;
        private readonly HostDrive[] _drives;
        private uint _startAddress;
        private uint _endAddress;
        private ushort _memoryType;

        // CPU register snapshot — populated by the machine before dispatching a host-call write.
        private uint _regA0;   // parameter block
        private uint _regA1;   // device control entry
        private uint _regA2;   // drive status record (Open)
        private uint _regD3;   // connector index (Open)
        private uint _regD0;   // result

        // True when WriteByte ran a host-call dispatch and produced a D0 result the
        // owning machine has not yet consumed back into the CPU's D0.
        private bool _resultPending;

        // Diagnostic dispatch counters.
        private long _countOpen;
        private long _countPrime;
        private long _countControl;
        private long _countStatus;
        private long _countPoll;

        // Guest-memory accessors wired by the machine (system bus). Null until
        // SetMemoryAccessors is called — the driver bodies guard on this so unit
        // tests that never wire memory don't crash.
        private GuestMemoryReadByte? _readGuest;
        private GuestMemoryWriteByte? _writeGuest;

        #endregion Fields

        #region Constants

        // Function codes (the byte the ROM stub writes to the trap address).
        private const byte FUNC_OPEN = 0;
        private const byte FUNC_PRIME = 1;
        private const byte FUNC_CONTROL = 2;
        private const byte FUNC_STATUS = 3;
        private const byte FUNC_POLL = 4;

        // Two connectors: internal and external drive.
        private const int DEFAULT_DRIVE_COUNT = 2;

        // Sony media is addressed in 512-byte blocks.
        private const int BLOCK_SIZE = 512;

        // Raw image sizes the drive knows.
        private const uint IMAGE_400K = 400 * 1024;
        private const uint IMAGE_800K = 800 * 1024;

        // Low-memory globals the Disk Driver uses:
        //   DskErr   ($0142) — last disk error code (word).
        //   TagData  ($02FC) — 12 bytes of sector tag from the last read.
        //   DrvQHdr  ($0308) — head of the drive queue.
        private const uint LOWMEM_DSKERR = 0x0142;
        private const uint LOWMEM_TAGDATA = 0x02FC;
        private const uint LOWMEM_DRVQHDR = 0x0308;

        // Longest drive queue we will walk before deciding the guest's list is not a list.
        //
        // The queue lives in GUEST memory and its links are whatever the guest wrote there. A
        // corrupt or circular chain would turn the walk into a host loop that never ends — and
        // it would end inside ONE emulated instruction, so the machine's Run loop never reaches
        // its StopRequested check and the whole application stops responding. A real Mac has a
        // handful of drives; sixty-four is far beyond anything legitimate and still bounded.
        private const int MaxDriveQueueWalk = 64;

        // Highest drive number to try before giving up, for the same reason as the walk bound.
        private const int MaxDriveNumberSearch = 64;

        #endregion Constants

        #region Events

        /// <summary>Raised after a successful Prime read or write.</summary>
        public event HostFloppyDriverBlockActivity? BlockActivity;

        /// <summary>Raised when the guest ejects a disk (the .Sony Eject control call).</summary>
        public event HostFloppyDriverDiskEjected? DiskEjected;

        #endregion Events

        #region Constructor

        /// <summary>
        /// Construct the host-served disk driver host. The chip owns a single byte-wide window (the
        /// host-call address); the owning machine attaches it to the bus with
        /// <c>bus.AttachMemoryDevice(diskEmu)</c>.
        /// </summary>
        /// <param name="driveCount">Number of drive connectors (default 2: internal + external).</param>
        /// <param name="name">Diagnostic name shown in logs / UI.</param>
        public HostFloppyDriver(int driveCount = DEFAULT_DRIVE_COUNT, string name = "HostFloppyDriver")
        {
            Name = name;
            _driveCount = driveCount;
            _drives = new HostDrive[driveCount];
            for (int i = 0; i < driveCount; i++)
            {
                _drives[i] = new HostDrive();
            }
        }

        #endregion Constructor

        #region Properties

        /// <summary>Number of drive connectors.</summary>
        public int DriveCount => _driveCount;

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _endAddress;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// CPU D0 value produced by the last host-call dispatch. Prefer <see cref="TryTakeResult"/>,
        /// which also reports whether a dispatch actually occurred.
        /// </summary>
        public uint OutputD0 => _regD0;

        /// <summary>Diagnostic: total host-call dispatches by function.</summary>
        public string DispatchCounts => $"Open={_countOpen} Prime={_countPrime} Control={_countControl} Status={_countStatus} Poll={_countPoll}";

        // Diagnostic: how often each Control csCode was called (0..127). Cheap, and it answers
        // "did the guest eject the disk?" without a debugger.
        private readonly int[] _diagControlCodes = new int[128];

        /// <summary>
        /// Diagnostic: the Control csCodes the guest has used so far and how often, as text
        /// (<c>code=count</c> pairs). Codes: 1 KillIO, 5 Verify, 6 Format, 7 Eject, 8 SetTagBuffer,
        /// 9 TrackCache, 21/22 icons, 23 DriveInfo, 65 accRun.
        /// </summary>
        public string DiagControlCodes
        {
            get
            {
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                for (int i = 0; i < _diagControlCodes.Length; i++)
                {
                    if (_diagControlCodes[i] == 0) continue;
                    if (sb.Length > 0) sb.Append(' ');
                    sb.Append(i).Append('=').Append(_diagControlCodes[i]);
                }
                return sb.Length == 0 ? "(none)" : sb.ToString();
            }
        }

        #endregion Properties

        #region Public methods

        /// <summary>
        /// Wire the guest-memory accessors (system bus) so the driver can read and write Mac RAM
        /// (parameter blocks, drive status records, and the data buffers).
        /// </summary>
        /// <param name="read">Reads a byte from a 24-bit Mac bus address.</param>
        /// <param name="write">Writes a byte to a 24-bit Mac bus address.</param>
        public void SetMemoryAccessors(GuestMemoryReadByte read, GuestMemoryWriteByte write)
        {
            _readGuest = read ?? throw new ArgumentNullException(nameof(read));
            _writeGuest = write ?? throw new ArgumentNullException(nameof(write));
        }

        /// <summary>
        /// Configure the address window owned by this host call on the system bus: a single byte
        /// inside the IWM region, <see cref="CompactMacFloppyDriverRomPatch.HostCallAddress"/> on the Mac Plus.
        /// </summary>
        /// <param name="startAddress">First address (inclusive).</param>
        /// <param name="endAddress">Last address (inclusive).</param>
        public void SetAddressRange(uint startAddress, uint endAddress)
        {
            _startAddress = startAddress;
            _endAddress = endAddress;
        }

        /// <summary>
        /// Put a disk in drive <paramref name="driveNum"/>. If the guest has already opened the
        /// drive, its drive status record shows the disk at once and the next Poll names the drive
        /// so the stub posts the disk-inserted event. A disk already in the drive is replaced — the
        /// same as pulling it out and pushing the new one in.
        /// </summary>
        /// <param name="driveNum">Connector (0-based).</param>
        /// <param name="data">Complete raw floppy image bytes (400K or 800K).</param>
        /// <param name="readOnly">True to mount write-protected.</param>
        public void LoadFloppyImage(int driveNum, byte[] data, bool readOnly = false)
        {
            if (driveNum < 0 || driveNum >= _driveCount)
            {
                Logger.Log($"[HostFloppyDriver] Invalid drive number: {driveNum}", Logger.LogLevel.Error);
                return;
            }
            if (data == null) throw new ArgumentNullException(nameof(data));

            Logger.Log($"[HostFloppyDriver] Disk inserted in drive {driveNum}: {data.Length} bytes{(readOnly ? ", write-protected" : "")}",
                       Logger.LogLevel.Device);

            HostDrive d = _drives[driveNum];
            d.Image = data;
            d.ReadOnly = readOnly;
            d.InsertPending = data.Length > 0;
            WriteDiskPresence(d);
        }

        /// <summary>
        /// Take the disk out of drive <paramref name="driveNum"/> from the host side — the drive
        /// status record shows no disk, as it would after a disk was pulled out by hand.
        /// </summary>
        /// <param name="driveNum">Connector (0-based).</param>
        public void EjectFloppy(int driveNum)
        {
            if (driveNum < 0 || driveNum >= _driveCount) return;
            HostDrive d = _drives[driveNum];
            if (d.Image.Length == 0) return;
            d.Image = Array.Empty<byte>();
            d.ReadOnly = false;
            d.InsertPending = false;
            WriteDiskPresence(d);
            Logger.Log($"[HostFloppyDriver] Disk removed from drive {driveNum}", Logger.LogLevel.Device);
        }

        /// <summary>Is there a disk in drive <paramref name="driveNum"/>?</summary>
        /// <param name="driveNum">Connector (0-based).</param>
        /// <returns><c>true</c> when an image is loaded.</returns>
        public bool IsMounted(int driveNum)
        {
            if (driveNum < 0 || driveNum >= _driveCount) return false;
            return _drives[driveNum].Image.Length > 0;
        }

        /// <summary>
        /// The Macintosh drive number the guest gave connector <paramref name="driveNum"/> at Open,
        /// or 0 when the guest has not opened it.
        /// </summary>
        /// <param name="driveNum">Connector (0-based).</param>
        /// <returns>The guest drive number (1 = internal, 2 = external on an untouched queue), or 0.</returns>
        public int GuestDriveNumber(int driveNum)
        {
            if (driveNum < 0 || driveNum >= _driveCount) return 0;
            return _drives[driveNum].DriveNumber;
        }

        /// <summary>
        /// Snapshot the CPU registers the driver stub passes. The owning machine MUST call this
        /// immediately before the instruction that writes the trap byte.
        /// </summary>
        /// <param name="a0">CPU register A0 (parameter block).</param>
        /// <param name="a1">CPU register A1 (device control entry).</param>
        /// <param name="a2">CPU register A2 (drive status record, Open only).</param>
        /// <param name="d3">CPU register D3 (connector index, Open only).</param>
        public void SetCpuRegisters(uint a0, uint a1, uint a2, uint d3)
        {
            _regA0 = a0;
            _regA1 = a1;
            _regA2 = a2;
            _regD3 = d3;
        }

        /// <summary>
        /// Take the D0 result of the most recent host-call dispatch, if one occurred since the last call.
        /// The owning machine calls this right after stepping the CPU and, on <c>true</c>, loads
        /// <paramref name="d0"/> into the CPU's D0 register.
        /// </summary>
        /// <param name="d0">Receives the D0 result (sign-extended OSErr, or a drive number for Open / Poll).</param>
        /// <returns>True when a host-call dispatch produced a fresh result.</returns>
        public bool TryTakeResult(out uint d0)
        {
            if (_resultPending)
            {
                _resultPending = false;
                d0 = _regD0;
                return true;
            }
            d0 = 0;
            return false;
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address) => 0x00;

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            switch (value)
            {
                case FUNC_OPEN:
                    _countOpen++;
                    _regD0 = DriverOpen();
                    break;
                case FUNC_PRIME:
                    _countPrime++;
                    _regD0 = DriverPrime();
                    break;
                case FUNC_CONTROL:
                    _countControl++;
                    _regD0 = DriverControl();
                    break;
                case FUNC_STATUS:
                    _countStatus++;
                    _regD0 = DriverStatus();
                    break;
                case FUNC_POLL:
                    _countPoll++;
                    _regD0 = DriverPoll();
                    break;
                default:
                    Logger.Log($"[HostFloppyDriver] Unknown host-call function code {value}", Logger.LogLevel.Warning);
                    _regD0 = Result(OSErr.paramErr);
                    break;
            }
            _resultPending = true;
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            // Cold start: the guest will open the drives again and give them fresh status
            // records. Disks stay in the drives and are announced again after the next Open.
            for (int i = 0; i < _driveCount; i++)
            {
                HostDrive d = _drives[i];
                d.DriveNumber = 0;
                d.StatusRecord = 0;
                d.InsertPending = d.Image.Length > 0;
            }
            _regA0 = 0;
            _regA1 = 0;
            _regA2 = 0;
            _regD3 = 0;
            _regD0 = 0;
            _resultPending = false;
        }

        /// <inheritdoc/>
        public override void Tick()
        {
        }

        #endregion Public methods

        #region Private methods — driver calls

        // Open: A1 = device control entry, A2 = the cleared drive status record the stub
        // allocated, D3 = connector. Give the connector a drive number, describe the drive in the
        // record, and answer the drive number so the stub adds the drive to the drive queue.
        private uint DriverOpen()
        {
            uint dce = _regA1;
            uint record = _regA2;
            int connector = (int)(_regD3 & 0xFFFF);

            if (connector < 0 || connector >= _driveCount || record == 0)
                return 0; // no drive on this connector — the stub frees the record

            HostDrive d = _drives[connector];

            // The Device Manager starts the driver at byte position 0.
            WriteGuest32(dce + (uint)DCtlEntry.dCtlPosition, 0);
            SetDskErr(OSErr.noErr);

            // Internal drive wants number 1, external 2; take the next free one if the guest's
            // drive queue already holds it.
            d.DriveNumber = (ushort)FindFreeDriveNumber(connector + 1);
            d.StatusRecord = record;

            // The drive: an 800K double-sided Sony drive, installed, GCR only.
            WriteGuest16(record + (uint)DrvSts.dsQType, 0);
            WriteGuest8(record + (uint)DrvSts.dsInstalled, 1);
            WriteGuest8(record + (uint)DrvSts.dsSides, 0xFF);     // -1: double-sided drive
            WriteGuest8(record + (uint)DrvSts.dsMFMDrive, 0);
            WriteGuest8(record + (uint)DrvSts.dsMFMDisk, 0);
            WriteGuest8(record + (uint)DrvSts.dsTwoMegFmt, 0);
            WriteDiskPresence(d);

            // A disk already in the drive is announced by the first accRun unless the guest has
            // accessed it by then (the boot volume: the start-up code mounts it itself, and a
            // second announcement made the System eject it as a swapped disk, measured 2026-10-31
            // as control code 7 right after the first poll). Poll checks the record's
            // disk-in-place byte for that.
            d.InsertPending = d.Image.Length > 0;

            Logger.Log($"[HostFloppyDriver] Open: connector {connector} is drive {d.DriveNumber}, status record at ${record:X6}, {(d.Image.Length > 0 ? "disk in place" : "no disk")}",
                       Logger.LogLevel.Device);
            return d.DriveNumber;
        }

        // Prime: a block read or write. A0 = IOParam, A1 = device control entry; the Device
        // Manager has already turned ioPosMode/ioPosOffset into dCtlPosition.
        private uint DriverPrime()
        {
            uint pb = _regA0;
            uint dce = _regA1;

            WriteGuest32(pb + (uint)IOParam.ioActCount, 0);

            HostDrive? d = DriveByNumber(ReadGuest16(pb + (uint)IOParam.ioVRefNum));
            if (d == null)
                return SetDskErr(OSErr.nsDrvErr);
            if (d.Image.Length == 0)
                return SetDskErr(OSErr.offLinErr);

            uint buffer = ReadGuest32(pb + (uint)IOParam.ioBuffer) & 0x00FF_FFFF;
            uint count = ReadGuest32(pb + (uint)IOParam.ioReqCount);
            uint position = ReadGuest32(dce + (uint)DCtlEntry.dCtlPosition);

            if ((count % BLOCK_SIZE) != 0 || (position % BLOCK_SIZE) != 0)
            {
                Logger.Log($"[HostFloppyDriver] Prime: count 0x{count:X} / position 0x{position:X} not block-aligned", Logger.LogLevel.Warning);
                return SetDskErr(OSErr.paramErr);
            }
            if ((ulong)position + count > (ulong)d.Image.Length)
            {
                Logger.Log($"[HostFloppyDriver] Prime: 0x{count:X} bytes at 0x{position:X} is past the end of a 0x{d.Image.Length:X}-byte disk", Logger.LogLevel.Warning);
                return SetDskErr(OSErr.paramErr);
            }

            bool isRead = (ReadGuest16(pb + (uint)IOParam.ioTrap) & 0xFF) == (ushort)TrapCommand.aRdCmd;
            if (isRead)
            {
                for (uint i = 0; i < count; i++)
                {
                    WriteGuest8(buffer + i, d.Image[position + i]);
                }
                // The tag bytes of the last sector read go to TagData; a raw image has none.
                for (uint i = 0; i < 12; i++)
                {
                    WriteGuest8(LOWMEM_TAGDATA + i, 0);
                }
            }
            else
            {
                if (d.ReadOnly)
                    return SetDskErr(OSErr.wPrErr);
                for (uint i = 0; i < count; i++)
                {
                    d.Image[position + i] = ReadGuest8(buffer + i);
                }
            }

            // The disk has now been accessed (dsDiskInPlace 2) and the transfer is complete.
            WriteGuest8(d.StatusRecord + (uint)DrvSts.dsDiskInPlace, 2);
            WriteGuest32(pb + (uint)IOParam.ioActCount, count);
            WriteGuest32(dce + (uint)DCtlEntry.dCtlPosition, position + count);
            BlockActivity?.Invoke(ConnectorOf(d), !isRead);
            return SetDskErr(OSErr.noErr);
        }

        // Control: A0 = CntrlParam.
        private uint DriverControl()
        {
            uint pb = _regA0;
            ushort code = ReadGuest16(pb + (uint)CntrlParam.csCode);
            if (code < _diagControlCodes.Length) _diagControlCodes[code]++;

            switch (code)
            {
                case (ushort)SonyControl.KillIO:
                    // Every call completes before it returns, so there is never anything to kill.
                    return SetDskErr(OSErr.noErr);
                case (ushort)SonyControl.TrackCache:
                    // The image lives in host memory; there is no track cache to turn on or off.
                    return SetDskErr(OSErr.noErr);
                case (ushort)SonyControl.AccRun:
                    // The stub follows this call with Poll (function 4) to learn about new disks.
                    return SetDskErr(OSErr.noErr);
            }

            HostDrive? d = DriveByNumber(ReadGuest16(pb + (uint)CntrlParam.ioVRefNum));
            if (d == null)
                return SetDskErr(OSErr.nsDrvErr);

            switch (code)
            {
                case (ushort)SonyControl.Verify:
                    // Every block of a raw image reads back; only an empty drive fails.
                    return SetDskErr(d.Image.Length == 0 ? OSErr.offLinErr : OSErr.noErr);

                case (ushort)SonyControl.Format:
                    // A formatted disk carries no data: the image becomes all zeros.
                    if (d.Image.Length == 0) return SetDskErr(OSErr.offLinErr);
                    if (d.ReadOnly) return SetDskErr(OSErr.wPrErr);
                    Array.Clear(d.Image, 0, d.Image.Length);
                    BlockActivity?.Invoke(ConnectorOf(d), true);
                    return SetDskErr(OSErr.noErr);

                case (ushort)SonyControl.Eject:
                    if (d.Image.Length > 0)
                    {
                        int connector = ConnectorOf(d);
                        Logger.Log($"[HostFloppyDriver] Guest ejected the disk in drive {connector}", Logger.LogLevel.Device);
                        d.Image = Array.Empty<byte>();
                        d.ReadOnly = false;
                        d.InsertPending = false;
                        WriteDiskPresence(d);
                        DiskEjected?.Invoke(connector);
                    }
                    return SetDskErr(OSErr.noErr);

                case (ushort)SonyControl.SetTagBuffer:
                    // Raw images carry no tag bytes, so there is nothing to put in a tag buffer.
                    return SetDskErr(OSErr.noErr);

                case (ushort)SonyControl.DriveInfo:
                {
                    // Low nibble: drive type (3 = 800K double-sided). Bit 8: the external drive.
                    uint info = ConnectorOf(d) == 0 ? 0x0003u : 0x0103u;
                    WriteGuest32(pb + (uint)CntrlParam.csParam, info);
                    return SetDskErr(OSErr.noErr);
                }

                default:
                    // Includes the icon calls (21, 22): the System then uses its own floppy icons.
                    return SetDskErr(OSErr.controlErr);
            }
        }

        // Status: A0 = CntrlParam.
        private uint DriverStatus()
        {
            uint pb = _regA0;
            ushort code = ReadGuest16(pb + (uint)CntrlParam.csCode);

            HostDrive? d = DriveByNumber(ReadGuest16(pb + (uint)CntrlParam.ioVRefNum));
            if (d == null)
                return SetDskErr(OSErr.nsDrvErr);

            switch (code)
            {
                case (ushort)SonyStatus.FormatList:
                {
                    // csParam: word = number of entries the caller has room for, then a pointer
                    // to the list. Each entry: long sector count, long flags (bit 30 = the
                    // disk in the drive has this format). One entry: the disk in the drive, or
                    // the drive's native 800K when it is empty.
                    ushort room = ReadGuest16(pb + (uint)CntrlParam.csParam);
                    if (room == 0)
                        return SetDskErr(OSErr.paramErr);
                    uint list = ReadGuest32(pb + (uint)CntrlParam.csParam + 2);
                    bool present = d.Image.Length > 0;
                    uint sectors = present ? (uint)d.Image.Length / BLOCK_SIZE : IMAGE_800K / BLOCK_SIZE;
                    WriteGuest16(pb + (uint)CntrlParam.csParam, 1);
                    WriteGuest32(list, sectors);
                    WriteGuest32(list + 4, present ? 0x4000_0000u : 0u);
                    return SetDskErr(OSErr.noErr);
                }

                case (ushort)SonyStatus.DriveStatus:
                {
                    // Copy the 22-byte drive status record into csParam.
                    uint dst = pb + (uint)CntrlParam.csParam;
                    for (uint i = 0; i < 22; i++)
                    {
                        WriteGuest8(dst + i, ReadGuest8(d.StatusRecord + i));
                    }
                    return SetDskErr(OSErr.noErr);
                }

                default:
                    return SetDskErr(OSErr.statusErr);
            }
        }

        // Poll: which drive did the host just put a disk into? Answers the guest drive number
        // once per inserted disk, then 0. Only an opened drive can be announced — before Open
        // the disk waits and is reported by the first accRun after Open. A disk the guest has
        // already accessed (disk-in-place byte 2, the boot volume) is never announced: the
        // System has it, and a disk-inserted event for it is read as a swap and ends in an Eject.
        private uint DriverPoll()
        {
            for (int i = 0; i < _driveCount; i++)
            {
                HostDrive d = _drives[i];
                if (!d.InsertPending) continue;
                if (d.DriveNumber == 0 || d.StatusRecord == 0) continue;
                if (d.Image.Length == 0) { d.InsertPending = false; continue; }
                if (ReadGuest8(d.StatusRecord + (uint)DrvSts.dsDiskInPlace) == 2)
                {
                    d.InsertPending = false;
                    Logger.Log($"[HostFloppyDriver] Drive {i} already in use by the guest; not announced", Logger.LogLevel.Device);
                    continue;
                }

                d.InsertPending = false;
                WriteDiskPresence(d);
                Logger.Log($"[HostFloppyDriver] Announcing the disk in drive {i} (guest drive {d.DriveNumber})", Logger.LogLevel.Device);
                return d.DriveNumber;
            }
            return 0;
        }

        #endregion Private methods — driver calls

        #region Private methods — drive bookkeeping

        // Find the drive the guest means by its drive number (DrvQEl.dQDrive / ioVRefNum).
        private HostDrive? DriveByNumber(ushort driveNumber)
        {
            if (driveNumber == 0) return null;
            for (int i = 0; i < _driveCount; i++)
            {
                if (_drives[i].DriveNumber == driveNumber)
                    return _drives[i];
            }
            return null;
        }

        private int ConnectorOf(HostDrive d)
        {
            for (int i = 0; i < _driveCount; i++)
            {
                if (ReferenceEquals(d, _drives[i])) return i;
            }
            return 0;
        }

        // Write the disk-in-place and write-protect bytes of a drive's status record, if the
        // guest has opened the drive. dsDiskInPlace: 0 = no disk, 1 = disk in place (2 once it
        // has been accessed). dsWriteProt: 0 writable, $80 locked. dsTwoSideFmt: -1 when the
        // disk in the drive is two-sided (an 800K image), valid only while a disk is present.
        private void WriteDiskPresence(HostDrive d)
        {
            if (_writeGuest == null || d.StatusRecord == 0) return;
            bool present = d.Image.Length > 0;
            // Keep 2 ("accessed") for a disk that is still the same disk; a drop from 2 to 1 reads
            // to the System as a disk that went out and came back.
            byte inPlace = ReadGuest8(d.StatusRecord + (uint)DrvSts.dsDiskInPlace);
            if (!present) inPlace = 0;
            else if (inPlace != 2) inPlace = 1;
            WriteGuest8(d.StatusRecord + (uint)DrvSts.dsDiskInPlace, inPlace);
            WriteGuest8(d.StatusRecord + (uint)DrvSts.dsWriteProt, (byte)(present && d.ReadOnly ? 0x80 : 0));
            WriteGuest8(d.StatusRecord + (uint)DrvSts.dsTwoSideFmt, (byte)(present && d.Image.Length > IMAGE_400K ? 0xFF : 0));
        }

        // Is drive number `num` free in the guest's drive queue at DrvQHdr ($308)?
        private bool IsDriveNumberFree(int num)
        {
            uint element = ReadGuest32(LOWMEM_DRVQHDR + (uint)QHdr.qHead);
            int walked = 0;
            while (element != 0)
            {
                if (++walked > MaxDriveQueueWalk)
                {
                    // Say so rather than pretend the answer means something: a queue this long is
                    // corrupt, and silently guessing would hide a real guest fault.
                    Logger.Log(
                        "[HostFloppyDriver] Drive queue at $0308 did not end after " + MaxDriveQueueWalk
                            + " entries - treating it as corrupt and stopping the walk.",
                        Logger.LogLevel.Error);
                    return false;
                }
                if (ReadGuest16(element + (uint)DrvQEl.dQDrive) == num)
                    return false;
                element = ReadGuest32(element + (uint)DrvQEl.qLink);
            }
            return true;
        }

        // The first free drive number at or above `num`, also skipping numbers this driver has
        // already given to another connector.
        private int FindFreeDriveNumber(int num)
        {
            int tried = 0;
            while (!IsDriveNumberFree(num) || IsNumberUsedHere(num))
            {
                if (++tried > MaxDriveNumberSearch)
                {
                    Logger.Log(
                        "[HostFloppyDriver] No free drive number found below " + num
                            + "; using it anyway rather than searching for ever.",
                        Logger.LogLevel.Error);
                    return num;
                }
                num++;
            }
            return num;
        }

        private bool IsNumberUsedHere(int num)
        {
            for (int i = 0; i < _driveCount; i++)
            {
                if (_drives[i].DriveNumber == num) return true;
            }
            return false;
        }

        // Store the last error in DskErr and return it as the sign-extended D0 result.
        private uint SetDskErr(OSErr err)
        {
            WriteGuest16(LOWMEM_DSKERR, (ushort)(short)err);
            return Result(err);
        }

        private static uint Result(OSErr err) => (uint)(int)(short)err;

        #endregion Private methods — drive bookkeeping

        #region Private methods — big-endian guest memory access

        // The 68000 is big-endian; all Mac structures are stored MSB-first. These helpers funnel
        // through the machine-wired byte accessors and do nothing when memory has not been wired
        // (unit tests of the host-side bookkeeping alone).

        private void WriteGuest8(uint addr, byte value)
        {
            _writeGuest?.Invoke(addr, value);
        }

        private void WriteGuest16(uint addr, ushort value)
        {
            if (_writeGuest == null) return;
            _writeGuest(addr, (byte)(value >> 8));
            _writeGuest(addr + 1, (byte)value);
        }

        private void WriteGuest32(uint addr, uint value)
        {
            if (_writeGuest == null) return;
            _writeGuest(addr, (byte)(value >> 24));
            _writeGuest(addr + 1, (byte)(value >> 16));
            _writeGuest(addr + 2, (byte)(value >> 8));
            _writeGuest(addr + 3, (byte)value);
        }

        private byte ReadGuest8(uint addr)
        {
            return _readGuest != null ? _readGuest(addr) : (byte)0;
        }

        private ushort ReadGuest16(uint addr)
        {
            if (_readGuest == null) return 0;
            return (ushort)((_readGuest(addr) << 8) | _readGuest(addr + 1));
        }

        private uint ReadGuest32(uint addr)
        {
            if (_readGuest == null) return 0;
            return ((uint)_readGuest(addr) << 24) | ((uint)_readGuest(addr + 1) << 16) |
                   ((uint)_readGuest(addr + 2) << 8) | _readGuest(addr + 3);
        }

        #endregion Private methods — big-endian guest memory access

        #region Nested types

        /// <summary>One drive connector as the host sees it.</summary>
        private sealed class HostDrive
        {
            /// <summary>Macintosh drive number the guest gave this connector at Open (0 = not opened).</summary>
            public ushort DriveNumber;

            /// <summary>Guest address of this drive's status record (0 = not opened).</summary>
            public uint StatusRecord;

            /// <summary>The host put a disk in and the guest has not been told yet.</summary>
            public bool InsertPending;

            /// <summary>Raw image bytes — empty when no disk is in the drive.</summary>
            public byte[] Image = Array.Empty<byte>();

            /// <summary>True when the disk is write-protected.</summary>
            public bool ReadOnly;
        }

        // Mac OS result codes (OSErr). Written to DskErr as a word and to D0 sign-extended.
        private enum OSErr : short
        {
            noErr = 0,
            controlErr = -17,
            statusErr = -18,
            wPrErr = -44,
            paramErr = -50,
            nsDrvErr = -56,
            offLinErr = -65,
        }

        // Low byte of ioTrap: the Device Manager command.
        private enum TrapCommand
        {
            aRdCmd = 2,
            aWrCmd = 3,
        }

        // .Sony Control call codes.
        private enum SonyControl
        {
            KillIO = 1,
            Verify = 5,
            Format = 6,
            Eject = 7,
            SetTagBuffer = 8,
            TrackCache = 9,
            DriveInfo = 23,
            AccRun = 65,
        }

        // .Sony Status call codes.
        private enum SonyStatus
        {
            FormatList = 6,
            DriveStatus = 8,
        }

        // IOParam (the I/O parameter block) offsets.
        private enum IOParam
        {
            ioTrap = 6,
            ioVRefNum = 22,  // drive number
            ioBuffer = 32,   // data buffer
            ioReqCount = 36, // bytes requested (multiple of 512)
            ioActCount = 40, // bytes transferred
        }

        // CntrlParam (Control / Status parameter block) offsets.
        private enum CntrlParam
        {
            ioVRefNum = 22,  // drive number
            csCode = 26,     // call code
            csParam = 28,    // call-specific parameters (22 bytes)
        }

        // Drive status record (DrvSts) offsets. The drive queue element starts at dsQLink.
        private enum DrvSts
        {
            dsTrack = 0,
            dsWriteProt = 2,
            dsDiskInPlace = 3,
            dsInstalled = 4,
            dsSides = 5,
            dsQLink = 6,
            dsQType = 10,
            dsQDrive = 12,
            dsQRefNum = 14,
            dsQFSID = 16,
            dsTwoSideFmt = 18,
            dsNewIntf = 19,
            dsDiskErrs = 20,
            dsMFMDrive = 22,
            dsMFMDisk = 23,
            dsTwoMegFmt = 24,
        }

        // Drive queue element offsets (relative to the element, i.e. DrvSts + dsQLink).
        private enum DrvQEl
        {
            qLink = 0,
            qType = 4,
            dQDrive = 6,
            dQRefNum = 8,
            dQFSID = 10,
        }

        // Device control entry (DCtlEntry) offsets.
        private enum DCtlEntry
        {
            dCtlDriver = 0,
            dCtlFlags = 4,
            dCtlQHdr = 6,
            dCtlPosition = 16,
            dCtlStorage = 20,
            dCtlRefNum = 24,
        }

        // Queue header offsets.
        private enum QHdr
        {
            qFlags = 0,
            qHead = 2,
            qTail = 6,
        }

        #endregion Nested types
    }
}
