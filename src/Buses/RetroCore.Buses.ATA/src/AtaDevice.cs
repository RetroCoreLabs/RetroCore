//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.ATA
{
    /// <summary>
    /// Abstract ATA drive — owns the task-file registers, the IDENTIFY block, and
    /// the PIO data-transfer state machine for READ / WRITE SECTORS (and the
    /// MULTIPLE variants). A concrete drive (hard disk, CompactFlash) subclasses
    /// this and implements the two block hooks that move 512-byte sectors to and
    /// from its backing image.
    /// </summary>
    /// <remarks>
    /// One device is the channel master (id 0), the other the slave (id 1). The
    /// owning <see cref="AtaBus"/> latches the shared task file into both devices
    /// but only routes the Command write and the data port to the selected one
    /// (the device whose id matches the DEV bit of the Device/Head register).
    /// </remarks>
    public abstract class AtaDevice : AtaBusDevice
    {
        /// <summary>Logical sector size in bytes — fixed at 512 for ATA disks and CompactFlash.</summary>
        public const int SectorSize = 512;

        /// <summary>The largest READ / WRITE MULTIPLE block, in sectors (IDENTIFY word 47).</summary>
        public const int MaxMultipleBlock = 16;

        // Transfer direction currently in flight on the PIO data port.
        private enum Transfer : byte
        {
            None = 0,
            Read,      // device → host (READ SECTORS / READ MULTIPLE)
            Write,     // host → device (WRITE SECTORS / WRITE MULTIPLE)
            Identify,  // device → host (IDENTIFY DEVICE, single 512-byte block)
        }

        private readonly IAtaConfigurable _config;

        // ── Task-file registers ──────────────────────────────────────────────
        private byte _features;
        private byte _sectorCount;
        private byte _lbaLow;
        private byte _lbaMid;
        private byte _lbaHigh;
        private byte _driveHead;
        private AtaStatus _status;
        private AtaError _error;

        // ── PIO transfer state ───────────────────────────────────────────────
        private readonly byte[] _buffer = new byte[SectorSize];
        private int _bufPos;
        private int _bufLen;
        private int _sectorsRemaining;
        // READ / WRITE MULTIPLE: the block size set by SET MULTIPLE MODE (0 = the multiple
        // commands are not enabled), whether the running transfer is a multiple one, and the
        // sectors still to move in the block that is being transferred.
        private int _multipleBlock;
        private bool _multipleTransfer;
        private int _blockSectorsLeft;
        private uint _currentLba;
        private Transfer _transfer;

        // Current CHS geometry — defaults from config, overridden by INITIALIZE
        // DEVICE PARAMETERS.
        private int _curHeads;
        private int _curSpt;

        private bool _interrupt;

        // The command written to the Command register while the drive is busy with it, and
        // the channel clocks (AtaBus.ClockHz) still to pass before it is carried out
        // (0 = not busy with a command).
        private byte _busyCommand;
        private int _busyClocksLeft;

        /// <summary>
        /// How many channel clocks (<see cref="AtaBus.ClockHz"/>) the drive stays busy after a
        /// command is written, before it carries the command out: 20, which is 200
        /// microseconds.
        /// </summary>
        /// <remarks>
        /// NOT FROM A DOCUMENT: the ATA standard (X3T10 791D Revision 4c, §7.2.13 and §9) says
        /// the drive sets BSY within 400 ns of the command write, but gives no figure for how
        /// long it stays set, and no drive manual found gives one. 200 microseconds is a
        /// value chosen for this model (decided 2026-11-08) and is written in BUGS.md as such.
        /// Every command waits the same time; the time a real drive spends seeking or on each
        /// further sector of a transfer is not modelled.
        /// </remarks>
        public const int CommandBusyClocks = 20;

        /// <summary>
        /// Construct a drive bound to <paramref name="config"/> on channel position
        /// <paramref name="deviceId"/> (0 = master, 1 = slave).
        /// </summary>
        /// <param name="config">Geometry / identity metadata for this drive.</param>
        /// <param name="deviceId">Channel position: 0 (master) or 1 (slave).</param>
        protected AtaDevice(IAtaConfigurable config, int deviceId)
            : base(deviceId)
        {
            _config = config;
            _curHeads = config.Heads;
            _curSpt = config.SectorsPerTrack;
            Reset();
        }

        // ── Public observation surface (for hosts / tests) ───────────────────

        /// <summary>Current Status register value.</summary>
        public override AtaStatus StatusRegister => _status;

        /// <summary>Current Error register value.</summary>
        public AtaError ErrorRegister => _error;

        /// <summary><c>true</c> while this device is asserting its interrupt request (cleared when the host reads the Status register).</summary>
        public override bool InterruptPending => _interrupt;

        /// <summary>
        /// <c>true</c> while the drive is busy with a command it has not carried out yet.
        /// </summary>
        public override bool CommandBusy => _busyClocksLeft != 0;

        /// <inheritdoc/>
        internal override int BusyClocksLeft => _busyClocksLeft;

        /// <summary>The drive's geometry / identity configuration.</summary>
        public IAtaConfigurable Configuration => _config;

        // ── Power-on / soft reset ────────────────────────────────────────────

        /// <summary>
        /// Reset the device to its idle state — clears the task file, drops any
        /// transfer in progress, and reports DRDY | DSC (ready, seek complete).
        /// </summary>
        public override void Reset()
        {
            _features = 0;
            _sectorCount = 1;
            _lbaLow = 1;
            _lbaMid = 0;
            _lbaHigh = 0;
            _driveHead = 0;
            _error = AtaError.None;
            _status = AtaStatus.Ready | AtaStatus.SeekComplete;

            _bufPos = 0;
            _bufLen = 0;
            _sectorsRemaining = 0;
            _multipleBlock = 0;
            _multipleTransfer = false;
            _blockSectorsLeft = 0;
            _currentLba = 0;
            _transfer = Transfer.None;
            _curHeads = _config.Heads;
            _curSpt = _config.SectorsPerTrack;
            _interrupt = false;
            _busyClocksLeft = 0;
        }

        /// <summary>
        /// Complete a software reset (the SRST high→low edge on the Device Control register,
        /// port 0x3F6). Per the ATA standard the drive posts its power-on diagnostic result:
        /// the ERROR register (read at port 0x1F1) reads 0x01 ("device 0 passed"), STATUS is
        /// DRDY | DSC and BSY is clear. The AT fixed-disk BIOS reads that 0x01 back to confirm
        /// the drive is present and healthy BEFORE it will read the boot sector — without it
        /// the BIOS reports "DISK BOOT FAILURE". Any transfer in progress is dropped and the
        /// pending interrupt cleared; the geometry the host programmed via INITIALIZE DEVICE
        /// PARAMETERS is preserved (the BIOS re-issues it anyway).
        /// </summary>
        public override void SoftReset()
        {
            _transfer = Transfer.None;
            _bufPos = 0;
            _bufLen = 0;
            _status = AtaStatus.Ready | AtaStatus.SeekComplete;
            _error = (AtaError)0x01;   // device 0 passed diagnostic
            _interrupt = false;
            _busyClocksLeft = 0;       // a reset ends a command the drive was busy with

            // Post-reset SIGNATURE. A software reset must leave the same task-file
            // signature as a power-on/hardware reset, and a host uses it to tell what kind
            // of device answered: a non-packet (disk) device reports sector count 01h,
            // sector number 01h, cylinder 0000h; an ATAPI device reports cylinder EB14h.
            // See ATA/ATAPI-4 §9.1 "Signature and persistence" and the reset protocol in
            // §9.3, and Reset() above, which loads the same values for a hard reset.
            //
            // Leaving these out is not cosmetic: the LGPL Bochs rombios ata_detect writes
            // the scratch pattern 55h/AAh into sector count + sector number, resets the
            // channel, then REQUIRES both to read back 01h before it will accept the drive
            // (bochs/bios/rombios.c ata_reset step "8.2.1 (g) -- check for sc==sn==0x01").
            // Without this the scratch bytes survived the reset, the check failed, and the
            // BIOS printed "ata0 master: Unknown device" and then "No bootable device"
            // even with a disk mounted (measured on pcat486, 2026-09-06).
            _sectorCount = 1;
            _lbaLow = 1;
            _lbaMid = 0;
            _lbaHigh = 0;
            _driveHead = 0;
        }

        /// <summary>
        /// Enter the software-reset state: the device asserts BSY for as long as the host
        /// holds SRST in the Device Control register.
        /// </summary>
        /// <remarks>
        /// ATA/ATAPI-4 §9.3.1: the device sets BSY within 400 ns of the host setting SRST,
        /// and keeps it set until the reset completes. A host that follows the standard
        /// sequence waits for BSY to appear before clearing SRST — the Bochs rombios does
        /// exactly that (<c>await_ide(BSY, ...)</c> between steps 8.2.1 (a) and (f)), and
        /// logged "IDE time out" for the full timeout because our device never raised it.
        /// The wait is bounded, so the old behaviour cost time rather than correctness, but
        /// a host that treats the missing BSY as "no device present" would be entitled to.
        /// </remarks>
        public override void BeginSoftReset()
        {
            _transfer = Transfer.None;
            _bufPos = 0;
            _bufLen = 0;
            _interrupt = false;
            _busyClocksLeft = 0;
            _status = AtaStatus.Busy;
        }

        /// <summary>
        /// Let <paramref name="clocks"/> channel clocks (<see cref="AtaBus.ClockHz"/>) pass: a
        /// command the drive is busy with is carried out once its busy time
        /// (<see cref="CommandBusyClocks"/>) is over.
        /// </summary>
        /// <param name="clocks">The number of channel clocks that passed, 1 or more.</param>
        internal override void ClockCommand(long clocks)
        {
            if (_busyClocksLeft == 0)
            {
                return;
            }
            if (clocks < _busyClocksLeft)
            {
                _busyClocksLeft -= (int)clocks;
                return;
            }
            _busyClocksLeft = 0;
            RunCommand(_busyCommand);
        }

        // ── Backing-store hooks (implemented by the concrete drive) ──────────

        /// <summary>
        /// Read one 512-byte sector at <paramref name="lba"/> into
        /// <paramref name="destination"/>. The base class guarantees
        /// <paramref name="lba"/> is within <see cref="IAtaConfigurable.TotalSectors"/>.
        /// </summary>
        /// <param name="lba">Zero-based logical block address.</param>
        /// <param name="destination">512-byte buffer to fill.</param>
        protected abstract void ReadBlock(uint lba, byte[] destination);

        /// <summary>
        /// Write one 512-byte sector from <paramref name="source"/> to
        /// <paramref name="lba"/>. The base class guarantees <paramref name="lba"/>
        /// is within <see cref="IAtaConfigurable.TotalSectors"/>.
        /// </summary>
        /// <param name="lba">Zero-based logical block address.</param>
        /// <param name="source">512-byte buffer to store.</param>
        protected abstract void WriteBlock(uint lba, byte[] source);

        /// <summary>
        /// Says whether the sector at <paramref name="lba"/> can be stored, before the device stores it.
        /// </summary>
        /// <remarks>
        /// A drive whose sectors are all backed returns <see cref="AtaError.None"/> (the default). A drive
        /// backed by an image file shorter than its geometry, or mounted read-only, returns the error the
        /// write ends with; the command is then aborted with that error, as a drive reports a sector it
        /// could not write, instead of the sector being dropped without a word.
        /// </remarks>
        /// <param name="lba">
        /// The sector about to be written, within <see cref="IAtaConfigurable.TotalSectors"/>.
        /// </param>
        /// <returns>
        /// <see cref="AtaError.None"/> to store the sector, or the error to abort the write with.
        /// </returns>
        protected virtual AtaError CheckWrite(uint lba) => AtaError.None;

        // ── Task-file access (called by the AtaBus) ──────────────────────────

        /// <summary>
        /// Read a task-file register. Reading the Status register clears the
        /// device interrupt request; use <see cref="ReadAltStatus"/> for a
        /// non-clearing read.
        /// </summary>
        /// <param name="register">The register to read.</param>
        /// <returns>The register byte.</returns>
        internal override byte ReadRegister(AtaRegister register)
        {
            switch (register)
            {
                case AtaRegister.Error: return (byte)_error;
                case AtaRegister.SectorCount: return _sectorCount;
                case AtaRegister.LbaLow: return _lbaLow;
                case AtaRegister.LbaMid: return _lbaMid;
                case AtaRegister.LbaHigh: return _lbaHigh;
                case AtaRegister.DriveHead: return _driveHead;
                case AtaRegister.Status:
                    _interrupt = false; // reading Status acknowledges the interrupt
                    return (byte)_status;
                default:
                    return 0xFF;
            }
        }

        /// <summary>Read the Status register without clearing the interrupt (the Alternate Status register).</summary>
        /// <returns>The Status byte.</returns>
        internal override byte ReadAltStatus() => (byte)_status;

        /// <summary>
        /// Write a task-file register. A write to the Command register starts the
        /// command on the selected device.
        /// </summary>
        /// <param name="register">The register to write.</param>
        /// <param name="value">The byte to store.</param>
        internal override void WriteRegister(AtaRegister register, byte value)
        {
            switch (register)
            {
                case AtaRegister.Features: _features = value; break;
                case AtaRegister.SectorCount: _sectorCount = value; break;
                case AtaRegister.LbaLow: _lbaLow = value; break;
                case AtaRegister.LbaMid: _lbaMid = value; break;
                case AtaRegister.LbaHigh: _lbaHigh = value; break;
                case AtaRegister.DriveHead: _driveHead = value; break;
                case AtaRegister.Command: ExecuteCommand(value); break;
            }
        }

        // ── PIO data port (called by the AtaBus) ─────────────────────────────

        /// <summary>
        /// Read the next 16-bit word from the active data transfer. When the
        /// current sector is exhausted this advances to the next sector (raising a
        /// fresh interrupt) or ends the transfer.
        /// </summary>
        /// <returns>The little-endian data word; <c>0xFFFF</c> when no read transfer is active.</returns>
        internal override ushort ReadDataWord()
        {
            if (_transfer != Transfer.Read && _transfer != Transfer.Identify)
                return 0xFFFF;

            ushort word = (ushort)(_buffer[_bufPos] | (_buffer[_bufPos + 1] << 8));
            _bufPos += 2;

            if (_bufPos >= _bufLen)
            {
                if (_transfer == Transfer.Read)
                {
                    _currentLba++;
                    _sectorsRemaining--;
                    _blockSectorsLeft--;
                    if (_sectorsRemaining > 0)
                    {
                        LoadNextReadSector(); // raises the per-sector interrupt
                    }
                    else
                    {
                        EndTransfer();
                    }
                }
                else // Identify — a single block
                {
                    EndTransfer();
                }
            }

            return word;
        }

        /// <summary>
        /// Peek the next 16-bit data word WITHOUT advancing the transfer — a
        /// debug-safe read for the chip browser. Returns the same value
        /// <see cref="ReadDataWord"/> would, but does not move the buffer cursor,
        /// load the next sector, or change any status.
        /// </summary>
        /// <returns>The data word at the current cursor, or <c>0xFFFF</c> when no read transfer is active.</returns>
        internal override ushort PeekDataWord()
        {
            if (_transfer != Transfer.Read && _transfer != Transfer.Identify)
                return 0xFFFF;
            return (ushort)(_buffer[_bufPos] | (_buffer[_bufPos + 1] << 8));
        }

        /// <summary>
        /// Write the next 16-bit word into the active write transfer. When the
        /// current sector buffer fills it is flushed to the backing store and the
        /// transfer advances to the next sector (raising an interrupt) or ends.
        /// </summary>
        /// <param name="value">The little-endian data word from the host.</param>
        internal override void WriteDataWord(ushort value)
        {
            if (_transfer != Transfer.Write)
                return;

            _buffer[_bufPos] = (byte)value;
            _buffer[_bufPos + 1] = (byte)(value >> 8);
            _bufPos += 2;

            if (_bufPos >= _bufLen)
            {
                AtaError refused = CheckWrite(_currentLba);
                if (refused != AtaError.None)
                {
                    AbortCommand(refused);
                    return;
                }
                WriteBlock(_currentLba, _buffer);
                _currentLba++;
                _sectorsRemaining--;
                _blockSectorsLeft--;

                if (_sectorsRemaining > 0)
                {
                    // Ready for the next sector: keep DRQ asserted. The host is
                    // interrupted to feed it only when a block has been taken (for
                    // WRITE SECTORS each sector is a block).
                    _bufPos = 0;
                    _status = AtaStatus.Ready | AtaStatus.SeekComplete | AtaStatus.DataRequest;
                    if (_blockSectorsLeft == 0)
                    {
                        _blockSectorsLeft = NextBlockLength();
                        RaiseInterrupt();
                    }
                }
                else
                {
                    // Final sector written: drop DRQ and interrupt completion.
                    _transfer = Transfer.None;
                    _status = AtaStatus.Ready | AtaStatus.SeekComplete;
                    RaiseInterrupt();
                }
            }
        }

        // ── Command execution ────────────────────────────────────────────────

        // A write to the Command register: the drive goes busy and carries the command out
        // when the busy time has passed (ClockCommand).
        // X3T10 791D Revision 4c (the first ATA standard), §7.2.13: the drive sets BSY
        // "within 400 nsec of a host write of the Command Register" for the non-data and
        // read commands, and §9 (command acceptance) sets BSY first for every class of
        // command. §9.12, Initialize Drive Parameters: "the drive sets BSY, saves the
        // parameters, clears BSY, and generates an interrupt". A status read made at once
        // after the write therefore finds BSY, and the interrupt comes later. Until
        // 2026-11-08 the command ran inside the write, so that status read cleared the
        // interrupt before the processor could take it, and SCO Xenix 286, which reads
        // Status once after Initialize Drive Parameters and then waits for IRQ 14, waited
        // for ever.
        private void ExecuteCommand(byte command)
        {
            _error = AtaError.None;
            _interrupt = false;
            _status = AtaStatus.Busy;
            _busyCommand = command;
            _busyClocksLeft = CommandBusyClocks;
        }

        // The command, carried out when the busy time is over.
        private void RunCommand(byte command)
        {
            _error = AtaError.None;
            _interrupt = false;

            // Range commands match on the high nibble.
            byte high = (byte)(command & 0xF0);
            if (high == (byte)AtaCommand.Recalibrate || high == (byte)AtaCommand.Seek)
            {
                _status = AtaStatus.Ready | AtaStatus.SeekComplete;
                RaiseInterrupt();
                return;
            }

            switch ((AtaCommand)command)
            {
                case AtaCommand.IdentifyDevice:
                    BuildIdentify(_buffer);
                    _bufPos = 0;
                    _bufLen = SectorSize;
                    _transfer = Transfer.Identify;
                    _status = AtaStatus.Ready | AtaStatus.SeekComplete | AtaStatus.DataRequest;
                    RaiseInterrupt();
                    break;

                case AtaCommand.ReadSectors:
                case AtaCommand.ReadSectorsNoRetry:
                    BeginRead(false);
                    break;

                case AtaCommand.WriteSectors:
                case AtaCommand.WriteSectorsNoRetry:
                    BeginWrite(false);
                    break;

                // READ / WRITE MULTIPLE move the sectors in blocks of the size SET MULTIPLE
                // MODE gave, with one interrupt per block rather than per sector: "Interrupts
                // are generated when DRQ is set at the beginning of each block or partial
                // block", and when the count is not a whole number of blocks the last one is
                // a partial block of (sector count) modulo (block count) sectors (Toshiba
                // MK6017MAP manual, READ MULTIPLE (C4h); Maxtor 4320 manual, the same command).
                // Issued while the multiple commands are not enabled they are refused with
                // Aborted Command (same manuals). Until 2026-11-19 they ran as READ / WRITE
                // SECTORS, one interrupt per sector and SET MULTIPLE MODE was ignored (found
                // while tracing OS/2 Warp 3's disk reads, which use READ MULTIPLE in blocks
                // of 16 with a partial last block; OS/2 read correctly either way).
                case AtaCommand.ReadMultiple:
                    if (_multipleBlock == 0)
                    {
                        AbortCommand(AtaError.Aborted);
                        break;
                    }
                    BeginRead(true);
                    break;

                case AtaCommand.WriteMultiple:
                    if (_multipleBlock == 0)
                    {
                        AbortCommand(AtaError.Aborted);
                        break;
                    }
                    BeginWrite(true);
                    break;

                case AtaCommand.ReadVerifySectors:
                case AtaCommand.ReadVerifySectorsNoRetry:
                    VerifySectors();
                    break;

                case AtaCommand.ExecuteDeviceDiagnostic:
                    _error = (AtaError)0x01; // 0x01 = device 0 passed, device 1 absent/passed
                    _status = AtaStatus.Ready | AtaStatus.SeekComplete;
                    RaiseInterrupt();
                    break;

                case AtaCommand.InitializeDeviceParameters:
                    _curHeads = (_driveHead & 0x0F) + 1;
                    _curSpt = _sectorCount;
                    _status = AtaStatus.Ready | AtaStatus.SeekComplete;
                    RaiseInterrupt();
                    break;

                case AtaCommand.SetMultipleMode:
                    // The Sector Count register holds the block size. 0 turns the multiple
                    // commands off; a size above the most IDENTIFY word 47 offers (16) is
                    // refused with Aborted Command and leaves the old setting.
                    if (_sectorCount > MaxMultipleBlock)
                    {
                        AbortCommand(AtaError.Aborted);
                        break;
                    }
                    _multipleBlock = _sectorCount;
                    _status = AtaStatus.Ready | AtaStatus.SeekComplete;
                    RaiseInterrupt();
                    break;

                case AtaCommand.FlushCache:
                case AtaCommand.SetFeatures:
                    _status = AtaStatus.Ready | AtaStatus.SeekComplete;
                    RaiseInterrupt();
                    break;

                default:
                    AbortCommand(AtaError.Aborted);
                    break;
            }
        }

        private void BeginRead(bool multiple)
        {
            _currentLba = ComputeLba();
            _sectorsRemaining = SectorCountOr256();
            _multipleTransfer = multiple;
            _blockSectorsLeft = 0;
            if (_currentLba >= _config.TotalSectors)
            {
                AbortCommand(AtaError.IdNotFound);
                return;
            }
            LoadNextReadSector();
        }

        // The sectors of the next block: the block size for a multiple transfer (the last
        // block may be shorter), one sector otherwise.
        private int NextBlockLength()
        {
            if (!_multipleTransfer)
            {
                return 1;
            }
            return _sectorsRemaining < _multipleBlock ? _sectorsRemaining : _multipleBlock;
        }

        // READ VERIFY SECTOR(S), 40h and 41h. X3T10 791D Revision 4c (ATA-1) §9.19: "This command
        // is identical to the Read Sectors command, except that DRQ is never set, and no data is
        // transferred to the host ... If an error occurs, the verify terminates at the sector
        // where the error occurs. The Command Block Registers contain the cylinder, head, and
        // sector number of the sector where the error occurred. The Sector Count Register shall
        // contain the number of sectors not yet verified." ATA-3 (X3T13/2008D rev 7b) §7.19 says
        // the same. So a sector the drive does not have ends the verify with ID Not Found, as a
        // read of it does (BeginRead). Until 2026-11-18 every verify answered success at once:
        // the AMI BIOS of the CS4031 board verifies the last cylinder of the drive type in the
        // CMOS during its power-on test, and a 306 x 4 x 17 drive set up as type 32
        // (1024 x 15 x 17) passed that test (src/docs/
        // pcat-cs4031-hd10-drive-not-ready-analysis.md).
        private void VerifySectors()
        {
            uint lba = ComputeLba();
            int count = SectorCountOr256();
            for (int i = 0; i < count; i++)
            {
                if (lba + (uint)i >= _config.TotalSectors)
                {
                    SetAddressRegisters(lba + (uint)i);
                    _sectorCount = (byte)(count - i);
                    AbortCommand(AtaError.IdNotFound);
                    return;
                }
            }
            _status = AtaStatus.Ready | AtaStatus.SeekComplete;
            RaiseInterrupt();
        }

        // Writes a sector address back into the task file, in the addressing the command used:
        // LBA bits 0-27 when the LBA bit of Drive/Head is set, else cylinder, head and sector
        // under the heads and sectors per track of the last INITIALIZE DRIVE PARAMETERS.
        private void SetAddressRegisters(uint lba)
        {
            if ((_driveHead & 0x40) != 0)
            {
                _lbaLow = (byte)lba;
                _lbaMid = (byte)(lba >> 8);
                _lbaHigh = (byte)(lba >> 16);
                _driveHead = (byte)((_driveHead & 0xF0) | (int)((lba >> 24) & 0x0F));
                return;
            }
            int heads = _curHeads > 0 ? _curHeads : _config.Heads;
            int spt = _curSpt > 0 ? _curSpt : _config.SectorsPerTrack;
            uint track = lba / (uint)spt;
            uint cylinder = track / (uint)heads;
            _lbaLow = (byte)(lba % (uint)spt + 1);
            _lbaMid = (byte)cylinder;
            _lbaHigh = (byte)(cylinder >> 8);
            _driveHead = (byte)((_driveHead & 0xF0) | (int)(track % (uint)heads));
        }

        private void LoadNextReadSector()
        {
            if (_currentLba >= _config.TotalSectors)
            {
                AbortCommand(AtaError.IdNotFound);
                return;
            }
            ReadBlock(_currentLba, _buffer);
            _bufPos = 0;
            _bufLen = SectorSize;
            _transfer = Transfer.Read;
            _status = AtaStatus.Ready | AtaStatus.SeekComplete | AtaStatus.DataRequest;
            // The interrupt comes at the start of each block only (for READ SECTORS each
            // sector is a block).
            if (_blockSectorsLeft == 0)
            {
                _blockSectorsLeft = NextBlockLength();
                RaiseInterrupt();
            }
        }

        private void BeginWrite(bool multiple)
        {
            _currentLba = ComputeLba();
            _sectorsRemaining = SectorCountOr256();
            _multipleTransfer = multiple;
            _blockSectorsLeft = NextBlockLength();
            if (_currentLba >= _config.TotalSectors)
            {
                AbortCommand(AtaError.IdNotFound);
                return;
            }
            // The host supplies the data: assert DRQ and wait. No interrupt at the
            // start of a write — the device interrupts after each sector is taken.
            _bufPos = 0;
            _bufLen = SectorSize;
            _transfer = Transfer.Write;
            _status = AtaStatus.Ready | AtaStatus.SeekComplete | AtaStatus.DataRequest;
        }

        private void EndTransfer()
        {
            _transfer = Transfer.None;
            _bufPos = 0;
            _bufLen = 0;
            _status = AtaStatus.Ready | AtaStatus.SeekComplete;
        }

        // Ends a command with an error. The Error register holds the reason only. X3T10 791D
        // Revision 4c (ATA-1) §7.2.9 defines ABRT as "the requested command has been aborted due
        // to a drive status error (Not Ready, Write Fault, etc.) or because the command code is
        // invalid", and IDNF as "the requested sector's ID field could not be found". A sector
        // past the end of the drive is the second and not the first, so it is IDNF alone. Until
        // 2026-11-18 ABRT was added to every error: a missing sector read 14h, and the AMI BIOS
        // of the CS4031 board turned that into INT 13h status 01h ("bad command") instead of
        // 04h ("sector not found").
        private void AbortCommand(AtaError reason)
        {
            _transfer = Transfer.None;
            _bufPos = 0;
            _bufLen = 0;
            _error = reason;
            _status = AtaStatus.Ready | AtaStatus.SeekComplete | AtaStatus.Error;
            RaiseInterrupt();
        }

        private void RaiseInterrupt() => _interrupt = true;

        private int SectorCountOr256() => _sectorCount == 0 ? 256 : _sectorCount;

        private uint ComputeLba()
        {
            if ((_driveHead & 0x40) != 0)
            {
                // LBA mode: 28-bit address spread across the task file.
                return (uint)(((_driveHead & 0x0F) << 24)
                              | (_lbaHigh << 16)
                              | (_lbaMid << 8)
                              | _lbaLow);
            }

            // CHS mode: translate cylinder / head / sector to LBA.
            int cylinder = (_lbaHigh << 8) | _lbaMid;
            int head = _driveHead & 0x0F;
            int sector = _lbaLow; // 1-based
            int heads = _curHeads > 0 ? _curHeads : _config.Heads;
            int spt = _curSpt > 0 ? _curSpt : _config.SectorsPerTrack;
            return (uint)(((cylinder * heads + head) * spt) + (sector - 1));
        }

        // ── IDENTIFY DEVICE ──────────────────────────────────────────────────

        /// <summary>
        /// Build the 256-word IDENTIFY DEVICE parameter block into
        /// <paramref name="destination"/>. Concrete drives may override to add or
        /// adjust fields (e.g. CompactFlash word 0).
        /// </summary>
        /// <param name="destination">512-byte buffer to populate.</param>
        protected virtual void BuildIdentify(byte[] destination)
        {
            System.Array.Clear(destination, 0, destination.Length);

            // Word 0 — general configuration. Bit 6 = not removable controller;
            // bit 7 = removable media (CompactFlash). Bit 15 = 0 (ATA, not ATAPI).
            ushort word0 = 0x0040;
            if (_config.Removable) word0 = 0x0080;
            PutWord(destination, 0, word0);

            PutWord(destination, 1, _config.Cylinders);
            PutWord(destination, 3, _config.Heads);

            // Words 4 and 5 — unformatted bytes per track / per sector. ATA-1 fields, marked
            // obsolete from ATA-2 on, but AT-era firmware still reads them and a real drive
            // of that generation fills them in.
            //
            // Word 5 is LOAD-BEARING for the LGPL Bochs rombios: ata_detect takes its PIO
            // transfer size straight from it (rombios.c: blksize = read_word_SS(buffer+10),
            // byte offset 10 = word 5) and then transfers blksize/2 words per sector with
            // rep insw. Left at zero it transferred NO words, so DRQ never cleared, and the
            // BIOS rejected the completed read with "int13_harddisk: function 02, error 04"
            // ("no sectors left", i.e. the post-transfer status was not plain DRDY) and
            // printed "No bootable device" with a perfectly good disk attached (measured on
            // pcat486, 2026-09-06). ATA-1 (X3T10/791D revision 4c, sections 9.9.3 and 9.9.4)
            // defines them as the UNFORMATTED bytes per track and per sector and gives no numbers;
            // the formatted sizes are used here (word 4 = sectors-per-track * 512, word 5 = 512),
            // which is what that BIOS needs.
            PutWord(destination, 4, (ushort)(_config.SectorsPerTrack * SectorSize));
            PutWord(destination, 5, SectorSize);

            PutWord(destination, 6, _config.SectorsPerTrack);

            // String fields, in WORDS (PutString writes two characters per word):
            //   words 10-19 serial number      = 10 words / 20 characters
            //   words 23-26 firmware revision  =  4 words /  8 characters
            //   words 27-46 model number       = 20 words / 40 characters
            //
            // These used to be given the CHARACTER counts (20 / 8 / 40), so every field was
            // written at twice its length and the model number ran from word 27 all the way
            // to word 66. Words 47, 49 and 53-61 were written after it and so survived, but
            // word 48 was not, and it kept a space character from the overrun.
            //
            // Word 48 is the ATA-1 "32-bit data transfers supported" flag, and a non-zero
            // value there is load-bearing for the LGPL Bochs rombios: it selects the PIO
            // mode with `mode = read_byte_SS(buffer+96) ? ATA_MODE_PIO32 : ATA_MODE_PIO16`
            // (byte 96 = word 48 low byte) and then moves sector data with `rep insd`
            // instead of `rep insw`. On this ISA AT the 32-bit access is split into two
            // 16-bit halves at 0x1F0 and 0x1F2, so half of every dword came out of the
            // sector-count register, the transfer ended after 128 words instead of 256, DRQ
            // never cleared, and the BIOS rejected a perfectly good sector read with
            // "int13_harddisk: function 02, error 04" (measured on pcat486, 2026-09-06).
            // An ATA-1 drive on an AT reports word 48 = 0, which the cleared buffer gives.
            PutString(destination, 10, 10, _config.SerialNumber);
            PutString(destination, 23, 4, _config.FirmwareRevision);
            PutString(destination, 27, 20, _config.ModelNumber);

            // Word 47 — maximum sectors per interrupt for READ/WRITE MULTIPLE.
            PutWord(destination, 47, (ushort)(0x8000 | MaxMultipleBlock)); // high byte 0x80 (required), 16 sectors

            // Word 49 — capabilities: bit 9 = LBA supported.
            PutWord(destination, 49, 0x0200);

            // Word 53 — bit 0: words 54-58 are valid.
            PutWord(destination, 53, 0x0001);
            PutWord(destination, 54, _config.Cylinders);
            PutWord(destination, 55, _config.Heads);
            PutWord(destination, 56, _config.SectorsPerTrack);

            uint chsCapacity = (uint)_config.Cylinders * _config.Heads * _config.SectorsPerTrack;
            PutWord(destination, 57, (ushort)(chsCapacity & 0xFFFF));
            PutWord(destination, 58, (ushort)(chsCapacity >> 16));

            // Words 60-61 — total user-addressable LBA28 sectors.
            PutWord(destination, 60, (ushort)(_config.TotalSectors & 0xFFFF));
            PutWord(destination, 61, (ushort)(_config.TotalSectors >> 16));
        }

        /// <summary>Store a 16-bit word at IDENTIFY word index <paramref name="wordIndex"/> (little-endian byte order, matching the data-port read).</summary>
        /// <param name="buffer">The 512-byte block.</param>
        /// <param name="wordIndex">Word index (0-255).</param>
        /// <param name="value">The word value.</param>
        protected static void PutWord(byte[] buffer, int wordIndex, ushort value)
        {
            int b = wordIndex << 1;
            buffer[b] = (byte)value;
            buffer[b + 1] = (byte)(value >> 8);
        }

        /// <summary>
        /// Store an ATA string into the IDENTIFY block. ATA packs two characters
        /// per word with the first character in the high byte; the field is
        /// space-padded to <paramref name="wordLength"/> words.
        /// </summary>
        /// <param name="buffer">The 512-byte block.</param>
        /// <param name="wordIndex">First word index of the field.</param>
        /// <param name="wordLength">Field length in words (the field holds twice this many characters).</param>
        /// <param name="text">The source string (truncated if longer than the field).</param>
        protected static void PutString(byte[] buffer, int wordIndex, int wordLength, string text)
        {
            text ??= string.Empty;
            int chars = wordLength * 2;
            for (int i = 0; i < chars; i++)
            {
                char c = i < text.Length ? text[i] : ' ';
                int word = wordIndex + (i >> 1);
                int b = word << 1;
                // Even char → high byte of the word, odd char → low byte.
                if ((i & 1) == 0) buffer[b + 1] = (byte)c;
                else buffer[b] = (byte)c;
            }
        }
    }
}
