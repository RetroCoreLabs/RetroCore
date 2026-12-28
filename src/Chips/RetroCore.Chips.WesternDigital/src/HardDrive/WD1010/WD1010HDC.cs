//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Storage;
using RetroCore.Chips.Base;
using RetroCore.Common;

namespace RetroCore.Chips.WesternDigital.HardDrive.WD1010
{
    /// <summary>
    /// WD1010
    /// =========
    /// Track 0-77
    /// Sector 0-26
    /// Disk 0-3
    ///
    /// Every sector is 1024 bytes
    ///
    /// Refrence code ? https://github.com/karlvr/arnold/blob/ef5082d88958181cd1e3d0f4ce1bb34b2ae4a614/src/cpc/vortexwd20.c
    /// </summary>
    /// <remarks>
    /// The eight task-file registers sit at consecutive port offsets from <see cref="StartPort"/>.
    /// The <see cref="IIODevice"/> surface here is what the Cli <c>chip.*</c> browser reads (a chip's
    /// raw register file). On the TIKI-100 the machine attaches its OWN gated port handlers (mount
    /// check + drive-select shadow + command-execute gate) for live bus I/O; this surface is the
    /// ungated, debug-safe view. Writing the Command register here does NOT auto-execute — the
    /// machine decides when to call <see cref="Execute"/>.
    /// </remarks>
    [Chip(5_000_000,
        Name = "WD1010 HDC",
        Description = "Winchester hard-disk controller — ST-506/412 interface, task-file registers, up to 4 drives",
        Manufacturer = "Western Digital",
        PartNumber = "WD1010",
        Year = 1982)]
    [ChipRegisterMap(typeof(WD1010Register))]
    public class WD1010HDC : ChipBase, IStorageCallbackReceiver, IIODevice
    {
        /// <summary>Base I/O port the eight task-file registers are addressed from (TIKI-100: 0x20).</summary>
        private readonly uint _startPort;
        const ushort SectorSize = 512;
        //const ushort ToalDiskTracks = 78;  //Zero based 0-77
        //const ushort TotalDiskSectors = 27; //zero based 0-26

        const ushort TotalDiskTracks = 256;
        const ushort TotalDiskSectors = 16; //zero based 1-16
        const ushort MaxHeads = 4;

        const ushort MaxDisks = 4; //zero based 0-3


        ExecutingCommand activeCommand = ExecutingCommand.NoActiveCommand;


        // Block-device callbacks wired by the machine's AddController. The chip
        // pulls/pushes sectors through the StorageManager backing store by
        // (ControllerId, PhysicalDrive) — it does NOT hold a Stream.
        private BlockReadDelegate? _readBlock;
        private BlockWriteDelegate? _writeBlock;
        private IsMountedDelegate? _isMounted;
        private DeviceInfoDelegate? _deviceInfo;

        /// <summary>Controller id assigned by the machine via <c>AddController</c> (e.g. <c>"hdd0"</c>).</summary>
        public string ControllerId { get; private set; } = string.Empty;

        /// <inheritdoc/>
        public int StorageSlotCount => 2; // TIKI HDD: two physical drives, selected via the SDH head bits.

        /// <inheritdoc/>
        public void WireStorageCallbacks(
            string controllerId,
            BlockReadDelegate readBlock,
            BlockWriteDelegate writeBlock,
            IsMountedDelegate isMounted,
            DeviceInfoDelegate deviceInfo)
        {
            ControllerId = controllerId;
            _readBlock = readBlock;
            _writeBlock = writeBlock;
            _isMounted = isMounted;
            _deviceInfo = deviceInfo;
        }

        /// <summary>Construct a powered-up WD1010 with the data buffer pre-filled with sequential bytes (matches the original TIKI-100 behaviour).</summary>
        /// <param name="startPort">Base I/O port of the eight task-file registers. Defaults to the TIKI-100's 0x20.</param>
        public WD1010HDC(uint startPort = 0x20)
        {
            _startPort = startPort;
            Name = "WD1010 HDC";

            DriveBusy = false;
            DriveReady = true;

            for (int i = 0; i < SectorSize; i++)
            {
                Data[i] = (byte)i;
            }
        }

        // ─── IIODevice — raw task-file register access for the Cli chip browser ──────────────

        /// <inheritdoc/>
        public uint StartPort => _startPort;

        /// <inheritdoc/>
        public uint EndPort => _startPort + 7;

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port >= _startPort && port <= _startPort + 7;

        /// <inheritdoc/>
        /// <remarks>
        /// Live read: the Data register (offset 0) advances the sector-buffer pointer; everything
        /// else is a pure register read.
        /// </remarks>
        public byte ReadPort(uint port) => ReadRegister(port, peek: false);

        /// <inheritdoc/>
        /// <remarks>
        /// Debug-safe: returns the same value as <see cref="ReadPort"/> but never advances the Data
        /// buffer pointer or mutates any state.
        /// </remarks>
        public byte PeekPort(uint port) => ReadRegister(port, peek: true);

        /// <inheritdoc/>
        /// <remarks>
        /// Writing the Command register (offset 7) latches the command but does NOT execute it — the
        /// owning machine gates and calls <see cref="Execute"/> itself.
        /// </remarks>
        public void WritePort(uint port, byte value)
        {
            uint reg = port - _startPort;
            switch (reg)
            {
                case 0: writeNextByte(value); break;
                case 1: WrPrecompCyl = value; break;
                case 2: NumSectors = value; break;
                case 3: Sector = value; break;
                case 4: Track = value; break;
                case 5: TrackHigh = value; break;
                case 6: SDH = value; break;
                case 7: Command = value; break;
            }
        }

        /// <summary>
        /// Single read implementation shared by <see cref="ReadPort"/> and <see cref="PeekPort"/>.
        /// </summary>
        /// <param name="port">Absolute I/O port.</param>
        /// <param name="peek">When true, no side effects (the Data buffer pointer is not advanced).</param>
        /// <returns>The register value.</returns>
        private byte ReadRegister(uint port, bool peek)
        {
            uint reg = port - _startPort;
            switch (reg)
            {
                case 0:
                    // Data: peek returns the byte at the current pointer without advancing it.
                    if (peek)
                    {
                        return dataPointer < SectorSize ? Data[dataPointer] : (byte)0x00;
                    }

                    return readNextByte();

                case 1: return ReadErrorRegister();
                case 2: return NumSectors;
                case 3: return Sector;
                case 4: return Track;
                case 5: return TrackHigh;
                case 6: return SDH;
                case 7: return StatusRegister();
                default: return 0xFF;
            }
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            DriveBusy = false;
            DriveReady = true;
            DriveDRQ = false;
            SeekComplete = false;
            IntrQ = false;
            SectorCount = 0;
            Sector = 0;
            NumSectors = 0;
            WrPrecompCyl = 0;
            Track = 0;
            TrackHigh = 0;
            SDH = 0;
            LBAMode = 0;
            Command = 0;
            dataPointer = 0;
            activeCommand = ExecutingCommand.NoActiveCommand;

            for (int i = 0; i < SectorSize; i++)
            {
                Data[i] = (byte)i;
            }
        }


        // Status fields read on port 0x0F

        /// <summary>
        /// BSY 0x80
        /// </summary>
        public bool DriveBusy { get; internal set; }

        /// <summary>
        /// DRDY 0x40
        /// </summary>
        public bool DriveReady { get; internal set; }

        /// <summary>
        ///  DRQ 0x08
        /// </summary>
        public bool DriveDRQ { get; internal set; }


        private bool SeekComplete { get; set; }

        /// <summary>
        /// INTRQ
        /// </summary>
        public bool IntrQ { get; internal set; }

        /// <summary>Number of sectors involved in the current transfer (from the Sector Count register).</summary>
        public byte SectorCount { get; set; }
        /// <summary>Target sector for the next I/O command (Sector register).</summary>
        public byte Sector { get; set; }

        /// <summary>Legacy multi-sector count — kept for bit-for-bit TIKI-100 parity, exact semantics not fully characterised.</summary>
        public byte NumSectors { get; set; }

        /// <summary>Write-precompensation cylinder threshold register — software sets it but the emulator currently ignores physical timing.</summary>
        public byte WrPrecompCyl { get; set; }

        /// <summary>
        /// Track/Cylinder LO
        /// </summary>
        public byte Track { get; set; }

        /// <summary>
        /// Cylinder HI (bit 0-1)
        /// </summary>
        public byte TrackHigh { get; set; }

        /// <summary>
        /// 
        /// WD1010 controller can handle up to 4 physical disks
        /// </summary>
        public byte PhysicalDrive { get; internal set; }


        /*  SDH

                76543210
                ||||||||
                |||||+++- Head Nr
                |||++---- Drive Nr
                |++------ Sector Size (256, 512, 1024, 128)
                +-------- Extend Data Field with 7 bytes (for software ECC instead of CRC)
    */
        /// <summary>SDH register — head number (bits 0-2), drive number (bits 3-4), sector size (bits 5-6), extended data field (bit 7).</summary>
        public byte SDH { get; set; }

        /// <summary>
        /// 11100000b = Select host drive 0 (0xE0)
        /// </summary>
        public byte LBAMode { get; set; } // drive/head register


        /// <summary>Command register — the CPU writes a command byte here to kick off a disk operation (0x20 = Read Sector, 0x30 = Write Sector, 0x10 = Restore).</summary>
        public byte Command { get; set; }



        /// <summary>Sector data buffer — filled by the controller during reads, drained during writes.</summary>
        public byte[] Data = new byte[SectorSize];

        /// <summary>Offset into <see cref="Data"/> for the next byte the CPU reads or writes via <see cref="readNextByte"/> / <see cref="writeNextByte"/>.</summary>
        public ushort dataPointer = 0;

        /// <summary>Return the theoretical maximum disc size (tracks * sectors * heads * sector-size) — used for sanity-checking attached images.</summary>
        public long CalculateMaxDiscSize()
        {
            long size = TotalDiskTracks * TotalDiskSectors * SectorSize * MaxHeads;
            return size;
        }

        internal long CalculateOffset()
        {

            long offset = 0;

            int headNo = (byte)(SDH & 0x07);
            int drive_no = (byte)((SDH >> 3) & 0x07);

            int cylinder_offset = TrackHigh * 0x100 + Track;

            int sector_zero = Sector;
            if (sector_zero > 0) sector_zero--; // Sectors are 0 based on the file

            // Tiki specific
            PhysicalDrive = 0;
            if (headNo < 2)
            {
                // HDC_SetHDLight(0,1);
                offset = cylinder_offset * 0x4000 + headNo * 0x2000 + sector_zero * 0x200;
            }

            else
            {
                PhysicalDrive = 1;
                //HDC_SetHDLight(1, 1);
                headNo = headNo - 2;
                offset = cylinder_offset * 0x4000 + headNo * 0x2000 + sector_zero * 0x200;
            }

            //offset = (Track * SectorSize * TotalDiskSectors) + ((Sector - 1) * SectorSize);

            return offset;
        }

        internal bool copyFromPhysicalDisc()
        {
            if (activeCommand != ExecutingCommand.ReadSector) return false;

            DriveReady = false;

            var offset = CalculateOffset();

            if (PhysicalDrive >= MaxDisks) return false;
            // Pull the sector from the StorageManager backing store via the wired
            // block-read callback. No disk mounted on this drive → leave the data
            // buffer untouched (matches the old null-stream behaviour).
            if (_readBlock is null || _isMounted is null) return false;
            if (!_isMounted(ControllerId, PhysicalDrive)) return false;

            byte[] sector = _readBlock(ControllerId, PhysicalDrive, offset, SectorSize);
            if (sector.Length != SectorSize) return false;
            Array.Copy(sector, 0, Data, 0, SectorSize);
            DriveReady = true;
            return true;
        }

        internal bool copyToPhysicalDisc()
        {
            if (activeCommand != ExecutingCommand.WriteSector) return false;

            var offset = CalculateOffset(); // Can in some cases change PhysicalDrive (TIKI emulation)

            if (PhysicalDrive >= MaxDisks) return false;
            if (_writeBlock is null || _isMounted is null) return false;
            if (!_isMounted(ControllerId, PhysicalDrive)) return false;
            // A write-protected disk: the write fails the way a missing disk does (this model has no error bits).
            if (_deviceInfo?.Invoke(ControllerId, PhysicalDrive)?.IsReadOnly == true) return false;

            _writeBlock(ControllerId, PhysicalDrive, offset, Data);
            return true;
        }

        /// <summary>Execute the command currently in the <see cref="Command"/> register (0x10 Restore, 0x20 Read Sector, 0x30 Write Sector). Sets <see cref="DriveDRQ"/> high to signal the CPU when sector data is ready.</summary>
        public void Execute()
        {
            DriveReady = true;

            switch (Command)
            {

                case 0x10: // RESTORE (reset rw head to first track)
                    activeCommand = ExecutingCommand.Restore;
                    Track = 0;
                    Sector = 0;
                    dataPointer = 0;
                    SeekComplete = false;
                    DriveDRQ = false;
                    break;

                case 0x20: // read sector
                    activeCommand = ExecutingCommand.ReadSector;

                    //Logger.Log($"Read sector => HD#:{PhysicalDrive} Track:{Track | TrackHigh << 8}  Sector:{Sector}  Drive:{(SDH >> 3) & 0x03} Head:{SDH & 0x07}",Logger.LogLevel.Device);

                    if ((int)Track > TotalDiskTracks)
                    {
                        Logger.Dbg($"FAIL! Track is bigger than {TotalDiskTracks}", Logger.LogLevel.Device);
                        activeCommand = ExecutingCommand.NoActiveCommand;
                        return;

                    }

                    if (Sector > TotalDiskSectors)
                    {
                        Logger.Log($"FAIL! Sector is bigger than {TotalDiskSectors}", Logger.LogLevel.Device);
                        activeCommand = ExecutingCommand.NoActiveCommand;
                        return;

                    }

                    if (copyFromPhysicalDisc())
                    {
                        dataPointer = 0;
                        SeekComplete = true;
                        DriveDRQ = true; // data is ready, start read!
                    }
                    else
                    {
                        activeCommand = ExecutingCommand.NoActiveCommand;
                    }

                    break;
                case 0x30: // write sector
                    activeCommand = ExecutingCommand.WriteSector;
                    Logger.Log($"WRITE sector => HD#:{PhysicalDrive} Track:{Track | TrackHigh << 8}  Sector:{Sector}  Drive:{(SDH >> 3) & 0x03} Head:{SDH & 0x07}", Logger.LogLevel.Device);
                    dataPointer = 0;
                    SeekComplete = true;
                    DriveDRQ = true; // data is ready to be written, start write!
                    break;
                default:
                    Logger.Log($"Unknown disk command {Command:X2} => DiskNo:{PhysicalDrive} Track:{Track} Sector:{Sector} SectorCount:{SectorCount} LBAMode:{LBAMode:X2}", Logger.LogLevel.Device);
                    break;
            }
        }


        /// <summary>CPU-side write of the next byte into the sector buffer. Once the buffer is full, the controller flushes it to the attached stream and clears <see cref="DriveDRQ"/>.</summary>
        public void writeNextByte(byte data)
        {
            //Logger.Log($"WDC  byte pointer={dataPointer}",Logger.LogLevel.Device);

            if (dataPointer < SectorSize)
            {
                Data[dataPointer] = data;
                dataPointer++;
                if (dataPointer >= SectorSize)
                {
                    DriveDRQ = false; // no more data
                    if (!copyToPhysicalDisc())
                        DriveReady = false;

                    activeCommand = ExecutingCommand.NoActiveCommand;
                }
            }
        }


        /// <summary>CPU-side read of the next byte from the sector buffer. Clears <see cref="DriveDRQ"/> when the buffer is exhausted.</summary>
        public byte readNextByte()
        {
            byte retval = 0x00;
            if (dataPointer < SectorSize)
            {
                retval = Data[dataPointer];
                dataPointer++;
                if (dataPointer >= SectorSize)
                {
                    DriveDRQ = false; // no more data
                    activeCommand = ExecutingCommand.NoActiveCommand;
                }
            }
            return retval;
        }


        /// <summary>Pack the internal drive-state flags (BUSY, READY, SEEK COMPLETE, DRQ) into the byte the CPU sees when it reads port 0x1F / the Status register.</summary>
        public byte StatusRegister()
        {
            byte retval = (byte)(DriveBusy ? 0x80 : 0);
            retval |= (byte)(DriveReady ? 0x40 : 0);
            retval |= (byte)(SeekComplete ? 0x10 : 0);
            retval |= (byte)(DriveDRQ ? 0x08 : 0);

            return retval;
        }


        /// <summary>Return the Error register contents — currently always 0 (no error modelling). Documented bit layout preserved in the source comment below for later implementation.</summary>
        public byte ReadErrorRegister()
        {
            return 0x00;
            /*
                        Error
                                    76543210
                                    ||| | ||
                                    ||| | | +-Bad Block Detected
                                    ||| | +--CRC Data Field
                                    ||| +----ID Not Found
                                    || +------Aborted Command
                                    | +-------Track Zero Error(after restore)
                                    +--------Data Address Mark Not Found
            */
        }
    }
}
