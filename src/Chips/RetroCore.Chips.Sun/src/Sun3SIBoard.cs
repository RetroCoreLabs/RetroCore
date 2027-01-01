//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Base;
using RetroCore.Chips.Ncr.SCSI.Legacy.NCR5380;
using RetroCore.Chips.Ncr.SCSI.NCR5380;

namespace RetroCore.Chips.Sun.SCSI
{
    /// <summary>
    /// Receives the interrupt line of the board.
    /// </summary>
    /// <param name="asserted">
    /// True while the board asks for an interrupt.
    /// </param>
    public delegate void Sun3SIBoardInterruptChanged(bool asserted);

    /// <summary>
    /// Reads a byte of memory for the board.
    /// </summary>
    /// <param name="physicalAddress">
    /// The address the DMA logic puts out.
    /// </param>
    /// <returns>
    /// The byte.
    /// </returns>
    public delegate byte Sun3SIBoardDmaRead(uint physicalAddress);

    /// <summary>
    /// Writes a byte of memory for the board.
    /// </summary>
    /// <param name="physicalAddress">
    /// The address the DMA logic puts out.
    /// </param>
    /// <param name="value">
    /// The byte.
    /// </param>
    public delegate void Sun3SIBoardDmaWrite(uint physicalAddress, byte value);

    /// <summary>
    /// The bytes of the registers both kinds of board have.
    /// </summary>
    public enum Sun3SIRegister
    {
        /// <summary>
        /// Upper half of the byte counter.
        /// </summary>
        [Description("Byte counter, bits 15-8: bytes still to go over the SCSI bus")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        FifoCountHigh = 0x16,

        /// <summary>
        /// Lower half of the byte counter.
        /// </summary>
        [Description("Byte counter, bits 7-0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        FifoCountLow = 0x17,

        /// <summary>
        /// Upper half of the status register.
        /// </summary>
        [Description("Status register, bits 15-8: what the board reports")]
        [ChipRegisterBits(typeof(Sun3SICsrHighBits), Access = RegisterAccess.ReadOnly)]
        CsrHigh = 0x18,

        /// <summary>
        /// Lower half of the status register.
        /// </summary>
        [Description("Status register, bits 7-0: what the program sets")]
        [ChipRegisterBits(typeof(Sun3SICsrLowBits), Access = RegisterAccess.ReadWrite)]
        CsrLow = 0x19,
    }

    /// <summary>
    /// The bytes of the registers only the interface on the processor board has.
    /// </summary>
    public enum Sun3SIOnboardRegister
    {
        /// <summary>
        /// Upper half of the DMA controller data port.
        /// </summary>
        [Description("DMA controller data, bits 15-8, for the register the address port names")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        UdcDataHigh = 0x10,

        /// <summary>
        /// Lower half of the DMA controller data port.
        /// </summary>
        [Description("DMA controller data, bits 7-0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        UdcDataLow = 0x11,

        /// <summary>
        /// Upper half of the DMA controller address port.
        /// </summary>
        [Description("DMA controller register number, bits 15-8: not used")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        UdcAddressHigh = 0x12,

        /// <summary>
        /// Lower half of the DMA controller address port.
        /// </summary>
        [Description("DMA controller register number, bits 7-0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        UdcAddressLow = 0x13,

        /// <summary>
        /// Upper half of the word buffer.
        /// </summary>
        [Description("Word buffer, bits 15-8: the last byte of a read of an odd length")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        FifoDataHigh = 0x14,

        /// <summary>
        /// Lower half of the word buffer.
        /// </summary>
        [Description("Word buffer, bits 7-0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        FifoDataLow = 0x15,
    }

    /// <summary>
    /// The bytes of the registers only the VME board has.
    /// </summary>
    public enum Sun3SIVmeRegister
    {
        /// <summary>
        /// DMA address, bits 31-24.
        /// </summary>
        [Description("DMA address, bits 31-24")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DmaAddress0 = 0x08,

        /// <summary>
        /// DMA address, bits 23-16.
        /// </summary>
        [Description("DMA address, bits 23-16")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DmaAddress1 = 0x09,

        /// <summary>
        /// DMA address, bits 15-8.
        /// </summary>
        [Description("DMA address, bits 15-8")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DmaAddress2 = 0x0A,

        /// <summary>
        /// DMA address, bits 7-0.
        /// </summary>
        [Description("DMA address, bits 7-0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DmaAddress3 = 0x0B,

        /// <summary>
        /// DMA count, bits 31-24.
        /// </summary>
        [Description("DMA count, bits 31-24")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DmaCount0 = 0x0C,

        /// <summary>
        /// DMA count, bits 23-16.
        /// </summary>
        [Description("DMA count, bits 23-16")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DmaCount1 = 0x0D,

        /// <summary>
        /// DMA count, bits 15-8.
        /// </summary>
        [Description("DMA count, bits 15-8")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DmaCount2 = 0x0E,

        /// <summary>
        /// DMA count, bits 7-0.
        /// </summary>
        [Description("DMA count, bits 7-0")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        DmaCount3 = 0x0F,

        /// <summary>
        /// Byte pack register, first byte.
        /// </summary>
        [Description("Byte pack register: first byte left over")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        BprHigh0 = 0x1A,

        /// <summary>
        /// Byte pack register, second byte.
        /// </summary>
        [Description("Byte pack register: second byte left over")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        BprHigh1 = 0x1B,

        /// <summary>
        /// Byte pack register, third byte.
        /// </summary>
        [Description("Byte pack register: third byte left over")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        BprLow0 = 0x1C,

        /// <summary>
        /// Byte pack register, fourth byte.
        /// </summary>
        [Description("Byte pack register: fourth byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        BprLow1 = 0x1D,

        /// <summary>
        /// Interrupt vector.
        /// </summary>
        [Description("Interrupt vector, in bits 5-0 of this byte")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        IvAmHigh = 0x1E,

        /// <summary>
        /// VME address modifier.
        /// </summary>
        [Description("VME address modifier of the DMA cycles")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        IvAmLow = 0x1F,

        /// <summary>
        /// Byte counter, bits 31-24.
        /// </summary>
        [Description("Byte counter, bits 31-24")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        FifoCountTop0 = 0x20,

        /// <summary>
        /// Byte counter, bits 23-16.
        /// </summary>
        [Description("Byte counter, bits 23-16")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        FifoCountTop1 = 0x21,
    }

    /// <summary>
    /// Bits 15-8 of the status register, as bits of their byte.
    /// </summary>
    [Flags]
    public enum Sun3SICsrHighBits : byte
    {
        /// <summary>
        /// The DMA logic asks for an interrupt.
        /// </summary>
        [Description("The DMA logic asks for an interrupt")]
        IntDma = 1 << 0,

        /// <summary>
        /// The NCR 5380 asks for an interrupt.
        /// </summary>
        [Description("The NCR 5380 asks for an interrupt")]
        IntNcr5380 = 1 << 1,

        /// <summary>
        /// The buffer is empty.
        /// </summary>
        [Description("The buffer is empty; always 1 on a board without a FIFO chip")]
        FifoEmpty = 1 << 2,

        /// <summary>
        /// The buffer is full.
        /// </summary>
        [Description("The buffer is full")]
        FifoFull = 1 << 3,

        /// <summary>
        /// Which board it is.
        /// </summary>
        [Description("Which board: 1 on the VME board, 0 on the processor board")]
        VmeModified = 1 << 4,

        /// <summary>
        /// A memory cycle of the DMA failed.
        /// </summary>
        [Description("A memory cycle of the DMA failed; the reset bit clears it")]
        DmaBusError = 1 << 5,

        /// <summary>
        /// A register was used during a transfer.
        /// </summary>
        [Description("A register was used during a transfer")]
        DmaConflict = 1 << 6,

        /// <summary>
        /// A transfer runs.
        /// </summary>
        [Description("A transfer runs (processor board)")]
        OnboardDmaActive = 1 << 7,
    }

    /// <summary>
    /// Bits 7-0 of the status register.
    /// </summary>
    [Flags]
    public enum Sun3SICsrLowBits : byte
    {
        /// <summary>
        /// 0 resets the two chips.
        /// </summary>
        [Description("0 holds the NCR 5380 and the DMA controller in reset")]
        ResetController = 1 << 0,

        /// <summary>
        /// 0 empties the buffer.
        /// </summary>
        [Description("0 holds the buffer empty")]
        ResetFifo = 1 << 1,

        /// <summary>
        /// Lets the board interrupt.
        /// </summary>
        [Description("Lets the board interrupt")]
        IntEnable = 1 << 2,

        /// <summary>
        /// Direction of the transfer.
        /// </summary>
        [Description("Direction: 1 from memory to the SCSI bus, 0 from the SCSI bus to memory")]
        DmaSend = 1 << 3,

        /// <summary>
        /// Lets the DMA run, VME board.
        /// </summary>
        [Description("Lets the DMA run (VME board)")]
        DmaEnable = 1 << 4,

        /// <summary>
        /// Width of the memory cycles, VME board.
        /// </summary>
        [Description("Memory cycles: 0 long words, 1 words (VME board)")]
        BpCon = 1 << 5,

        /// <summary>
        /// Bytes left over, low bit, VME board.
        /// </summary>
        [Description("Bytes left over in the byte pack register, low bit (VME board)")]
        Lob0 = 1 << 6,

        /// <summary>
        /// Bytes left over, high bit, VME board.
        /// </summary>
        [Description("Bytes left over in the byte pack register, high bit (VME board)")]
        Lob1 = 1 << 7,
    }

    /// <summary>
    /// The Sun-3 SCSI interface: an NCR 5380 on the SCSI bus and logic that moves its bytes to and
    /// from memory. There are two boards with almost the same registers: the one on the processor
    /// board of the Sun-3/50 and 3/60, and the VME board "SCSI-3".
    /// </summary>
    /// <remarks>
    /// <para><b>Sources</b></para>
    ///  - Sun-3/60 schematic, sheet 6 (SCSI): the on-board interface as it is built here.
    ///  - Sun-3 Architecture Manual 2.0, section 5.15: the registers and how they are programmed.
    ///  - SunOS <c>sundev/sireg.h</c> 1.22: register layout of both boards.
    ///  - AMD Am9516A data sheet: see <see cref="Am9516Controller"/>.
    /// <para><b>The on-board interface</b></para>
    /// The Architecture Manual describes an 8 KB FIFO. The Sun-3/60 has none: two byte latches
    /// (U614, U615) hold one word between the 5380 and the memory. A 16 bit counter (U612, U613)
    /// is loaded by the program and counts each byte on the SCSI bus down. While it is not zero:
    ///  - to memory: two bytes of the 5380 fill the word buffer, then the DMA controller is asked
    ///    to write it. The first byte is the high half.
    ///  - from memory: the DMA controller is asked to fill the word buffer, then the 5380 gets
    ///    its two bytes.
    /// When it reaches zero the 5380 gets EOP with its last byte and no more requests go to the
    /// DMA controller. After a read of an odd length the last byte stays in the word buffer.
    /// "FIFO empty" is tied to 1, "FIFO full", the board number and "conflict" to 0.
    /// <para><b>The VME board</b></para>
    /// No drawing of it was found; only <c>sireg.h</c> describes it. It has its own address and
    /// count registers and no DMA controller chip. Bytes are packed into the byte pack register
    /// and go to memory as long words or words; what does not fill one stays in the register, and
    /// the "left over" bits give its number of bytes. A write of the DMA count also writes the byte
    /// counter, and the other way round. Interrupts and DMA need the DMA enable bit.
    /// <para><b>Time</b></para>
    /// A byte moves at the moment the 5380 asks for it, and the memory cycles take no time. So no
    /// register access can fall inside one, and the "conflict" bit is never set.
    /// </remarks>
    [Chip(0,
        Name = "Sun-3 SI Board",
        Description = "Sun-3 SCSI Interface board - wraps NCR5380SCSI with onboard AM9516 UDC chain-mode DMA (Sun-3/50, Sun-3/60) or VME built-in DMA (Sun-3 Carrera)",
        Manufacturer = "Sun Microsystems",
        PartNumber = "SI",
        Year = 1985)]
    [ChipRegisterMap(typeof(Ncr5380Register), RegionName = "NCR 5380")]
    [ChipRegisterMap(typeof(Sun3SIWideRegister), RegionName = "SI board (both variants)", RegisterWidthBytes = 2, ByteOrder = RegisterByteOrder.BigEndian)]
    [ChipRegisterMap(typeof(Sun3SIOnboardWideRegister), RegionName = OnboardRegion, RegisterWidthBytes = 2, ByteOrder = RegisterByteOrder.BigEndian)]
    [ChipRegisterMap(typeof(Sun3SIVmeWideRegister), RegionName = VmeRegion, RegisterWidthBytes = 2, ByteOrder = RegisterByteOrder.BigEndian)]
    [ChipIndirectRegisterMap(typeof(Am9516Register), RegisterWidthBytes = 2, RegionName = UdcRegion)]
    public class Sun3SIBoard : ChipBase, IWakeableDevice, IMemoryDevice, ISCSIHostAdapter, IStorageCallbackReceiver, IIndirectRegisterFile, IRegisterRegionFilter, IAm9516Board
    {
        private uint _startAddress;
        private uint _endAddress;
        private readonly bool _vme;
        private readonly SCSIBus _bus;
        private readonly NCR5380SCSI _ncr;
        private readonly ScsiTargets _targets;
        private DeviceWake? _wake;

        // The DMA controller chip; the VME board has none.
        private readonly Am9516Controller? _udc;

        // The latch behind the low half of the status register.
        private byte _control;
        private bool _ncrInterrupt;
        private bool _byteRequested;
        private bool _busError;
        private bool _hostInterrupt;

        // The byte counter: 16 bits on the processor board, 32 with its upper half on the VME board.
        private uint _byteCount;

        // The bytes between the 5380 and memory, the first one in bits 31-24. The processor board
        // has room for two, the VME board for four.
        private uint _buffer;
        private int _bufferBytes;

        // VME board only.
        private uint _dmaAddress;
        private uint _dmaCount;
        private ushort _vectorAndModifier;

        // The upper byte of a word the program writes, until its lower byte comes.
        private byte _upperByte;

        // True while bytes are being moved: what the chips signal meanwhile is looked at by the
        // loop that runs already.
        private bool _moving;

        /// <summary>
        /// Reads memory for the board. Null reads 0xFF.
        /// </summary>
        public Sun3SIBoardDmaRead? DmaRead;

        /// <summary>
        /// Writes memory for the board. Null writes nothing.
        /// </summary>
        public Sun3SIBoardDmaWrite? DmaWrite;

        /// <summary>
        /// How often the devices on the SCSI bus are stepped, in Hz.
        /// </summary>
        /// <remarks>
        /// The 5380 has no clock: SCSI is a handshake of two sides that each take their own time.
        /// The classes on the bus count their delays in steps of this rate. It gives the 1.5
        /// million bytes a second of the NCR 5380 data sheet two steps a byte.
        /// </remarks>
        public const int StepHz = 2 * 1_500_000;

        private const string OnboardRegion = "Onboard only (Sun-3/50, Sun-3/60)";
        private const string VmeRegion = "VME only (Sun-3 Carrera)";
        private const string UdcRegion = "Am9516 (onboard only)";

        // The adapter is ID 7, which leaves seven for targets.
        private const byte OwnScsiId = 7;
        private const int TargetCount = 7;

        // Register offsets (sireg.h, struct scsi_si_reg).
        private const uint OffsetDmaAddress = 0x08;
        private const uint OffsetDmaCount = 0x0C;
        private const uint OffsetUdcData = 0x10;
        private const uint OffsetUdcAddress = 0x12;
        private const uint OffsetFifoData = 0x14;
        private const uint OffsetByteCount = 0x16;
        private const uint OffsetStatus = 0x18;
        private const uint OffsetBytePack = 0x1A;
        private const uint OffsetVector = 0x1E;
        private const uint OffsetByteCountTop = 0x20;
        private const uint RegistersEnd = 0x22;

        // The bits a program can set. On the processor board the latch has its inputs 4 to 7 tied to 0
        // (schematic sheet 6, U620).
        private const byte OnboardControlMask = 0x0F;
        private const byte VmeControlMask = 0x3F;

        private const byte ControlReset = (byte)Sun3SICsrLowBits.ResetController;
        private const byte ControlFifoReset = (byte)Sun3SICsrLowBits.ResetFifo;
        private const byte ControlInterruptEnable = (byte)Sun3SICsrLowBits.IntEnable;
        private const byte ControlSend = (byte)Sun3SICsrLowBits.DmaSend;
        private const byte ControlDmaEnable = (byte)Sun3SICsrLowBits.DmaEnable;
        private const byte ControlWords = (byte)Sun3SICsrLowBits.BpCon;

        // What an address without a register reads, and memory that is not connected.
        private const byte NothingThere = 0xFF;

        /// <summary>
        /// Receives every access of the CPU to the board.
        /// </summary>
        /// <param name="offset">
        /// The offset of the byte from the start of the board.
        /// </param>
        /// <param name="value">
        /// The byte read or written.
        /// </param>
        /// <param name="isWrite">
        /// True for a write.
        /// </param>
        public delegate void Sun3SIBoardRegisterTrace(int offset, byte value, bool isWrite);

        /// <summary>
        /// The interrupt line changed.
        /// </summary>
        public event Sun3SIBoardInterruptChanged? OnInterrupt;

        /// <summary>
        /// The CPU read or wrote a byte of the board.
        /// </summary>
        public event Sun3SIBoardRegisterTrace? OnRegisterAccess;

        /// <summary>
        /// Creates the interface, in the state after a system reset.
        /// </summary>
        /// <param name="startAddress">
        /// The address of its first register.
        /// </param>
        /// <param name="length">
        /// The number of bytes it answers.
        /// </param>
        /// <param name="name">
        /// The name shown for it.
        /// </param>
        /// <param name="boardType">
        /// Which of the two boards it is.
        /// </param>
        public Sun3SIBoard(uint startAddress, uint length, string name,
                           SIBoardType boardType = SIBoardType.Onboard)
        {
            Name = name;
            BoardType = boardType;
            _vme = boardType == SIBoardType.VME;
            _startAddress = startAddress;
            _endAddress = startAddress + length - 1;

            _bus = new SCSIBus();
            _targets = new ScsiTargets(_bus, TargetCount, StepHz);
            _ncr = new NCR5380SCSI(_bus, OwnScsiId, StepHz);
            _ncr.OnInterrupt += NcrInterruptChanged;
            _ncr.OnDataRequest += NcrDataRequestChanged;
            if (!_vme) _udc = new Am9516Controller(this);
        }

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <summary>
        /// The space number a bus with several address spaces files the board under.
        /// </summary>
        public ushort MemoryType { get; set; }

        /// <summary>
        /// The SCSI bus.
        /// </summary>
        public SCSIBus Bus => _bus;

        /// <summary>
        /// Which of the two boards it is.
        /// </summary>
        public SIBoardType BoardType { get; }

        /// <summary>
        /// The NCR 5380.
        /// </summary>
        public NCR5380SCSI Ncr => _ncr;

        /// <inheritdoc/>
        public int MaxSCSIDevices => TargetCount;

        /// <inheritdoc/>
        public int StorageSlotCount => TargetCount;

        /// <summary>
        /// The name the storage of the machine knows the targets by.
        /// </summary>
        public string ControllerId
        {
            get => _targets.ControllerId;
            set => _targets.ControllerId = value;
        }

        /// <inheritdoc/>
        public void WireStorageCallbacks(
            string controllerId,
            BlockReadDelegate readBlock,
            BlockWriteDelegate writeBlock,
            IsMountedDelegate isMounted,
            DeviceInfoDelegate deviceInfo)
        {
            _targets.WireStorageCallbacks(controllerId, readBlock, writeBlock, isMounted, deviceInfo);
        }

        /// <summary>
        /// Moves the board to another address.
        /// </summary>
        /// <param name="startAddress">
        /// The address of its first register.
        /// </param>
        /// <param name="endAddress">
        /// The last address it answers.
        /// </param>
        public void SetAddressRange(uint startAddress, uint endAddress)
        {
            _startAddress = startAddress;
            _endAddress = endAddress;
            OnAddressesChanged();
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _endAddress;

        /// <inheritdoc/>
        public SCSIFullDevice? GetSCSIDevice(int scsiId) => _targets.Get(scsiId);

        /// <inheritdoc/>
        public void RemoveSCSIDevice(int scsiId)
        {
            _wake?.Invoke();
            _targets.Remove(scsiId);
        }

        /// <summary>
        /// Puts a hard disc as Sun sold it for the Sun-3 on the SCSI bus.
        /// </summary>
        /// <param name="scsiId">
        /// The SCSI ID, 0 to 6.
        /// </param>
        public void CreateSCSIDevice(int scsiId) => CreateSCSIDevice(scsiId, SCSIDevicePresets.Sun3Disk);

        /// <summary>
        /// Puts a device on the SCSI bus. One that has the ID already is taken off first.
        /// </summary>
        /// <param name="scsiId">
        /// The SCSI ID, 0 to 6.
        /// </param>
        /// <param name="config">
        /// What the device is.
        /// </param>
        public void CreateSCSIDevice(int scsiId, SCSIDeviceConfig config)
        {
            _wake?.Invoke();
            _targets.Remove(scsiId);
            _targets.Create(scsiId, config);
        }

        /// <summary>
        /// Tells which of the register lists of the class this board has.
        /// </summary>
        /// <param name="regionName">
        /// The name of a register list.
        /// </param>
        /// <returns>
        /// False for a list of the other kind of board.
        /// </returns>
        public bool HasRegisterRegion(string? regionName)
        {
            return regionName switch
            {
                OnboardRegion or UdcRegion => !_vme,
                VmeRegion => _vme,
                _ => true,
            };
        }

        /// <summary>
        /// The low byte of a register of the DMA controller, with nothing changed by the look.
        /// </summary>
        /// <param name="channel">
        /// Not used: the register number names the channel.
        /// </param>
        /// <param name="registerIndex">
        /// The register number.
        /// </param>
        /// <returns>
        /// The low byte; 0 on the VME board.
        /// </returns>
        public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)PeekIndirectRegister16(channel, registerIndex);

        /// <summary>
        /// A register of the DMA controller, with nothing changed by the look.
        /// </summary>
        /// <param name="channel">
        /// Not used: the register number names the channel.
        /// </param>
        /// <param name="registerIndex">
        /// The register number.
        /// </param>
        /// <returns>
        /// The register; 0 on the VME board.
        /// </returns>
        public ushort PeekIndirectRegister16(int channel, int registerIndex)
            => _udc == null ? (ushort)0 : _udc.Read(registerIndex);

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            _wake?.Invoke();
            uint offset = address - _startAddress;
            byte value = ReadRegister(offset, false);
            OnRegisterAccess?.Invoke((int)offset, value, false);
            return value;
        }

        /// <inheritdoc/>
        public byte PeekByte(uint address) => ReadRegister(address - _startAddress, true);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            _wake?.Invoke();
            uint offset = address - _startAddress;
            OnRegisterAccess?.Invoke((int)offset, value, true);
            WriteRegister(offset, value);
        }

        /// <summary>
        /// Tells the board that the memory cycle it is doing ended with an error. Called from
        /// inside <see cref="DmaRead"/> or <see cref="DmaWrite"/>.
        /// </summary>
        /// <remarks>
        /// Architecture Manual 2.0, section 5.15: the error bit is set, and the DMA controller gets
        /// EOP from outside, which stops its channel and can interrupt. The transfer stays stopped
        /// until the program resets the interface.
        /// </remarks>
        public void NotifyDmaBusError()
        {
            _busError = true;
            _udc?.EndOfProcess();
            UpdateInterrupt();
        }

        /// <summary>
        /// Tells whether an access to the DMA count of the VME board ends in a bus error.
        /// </summary>
        /// <remarks>
        /// The count registers of the VME board take words and long words only.
        /// </remarks>
        /// <param name="physicalAddress">
        /// The address of the access.
        /// </param>
        /// <param name="sizedBusAccessDepth">
        /// 0 when the processor asked for a single byte, more when the byte is part of a word or
        /// long word.
        /// </param>
        /// <returns>
        /// True for a byte access to the count on the VME board.
        /// </returns>
        public bool IsVmeByteFaultDmaCountAccess(uint physicalAddress, int sizedBusAccessDepth)
        {
            uint offset = physicalAddress - _startAddress;
            return _vme && sizedBusAccessDepth == 0 && offset >= OffsetDmaCount && offset < OffsetDmaCount + 4;
        }

        /// <summary>
        /// Steps the SCSI bus once.
        /// </summary>
        public override void Tick()
        {
            // The 5380 is a device on the bus like the discs, so the bus steps it too.
            if (IsEnabled) _bus.Clock();
        }

        /// <summary>
        /// Steps the SCSI bus as often as the tick says.
        /// </summary>
        /// <param name="tick">
        /// The tick of the scheduler.
        /// </param>
        public override void Clock(in SchedulerTick tick)
        {
            if (IsEnabled) _bus.Run(tick.Clocks);
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
            _ncr.HostWake = wake;
        }

        /// <summary>
        /// The steps before the next one that does something.
        /// </summary>
        /// <returns>
        /// The steps to skip, or <see cref="IWakeableDevice.NoWorkUntilWoken"/> when nothing on the
        /// bus is under way. 0 while the board is switched off: nothing wakes it when it is
        /// switched on.
        /// </returns>
        public long ClocksUntilWork()
        {
            if (!IsEnabled) return 0;
            long idle = _bus.ClocksUntilWork();
            return idle == long.MaxValue ? IWakeableDevice.NoWorkUntilWoken : idle;
        }

        /// <summary>
        /// The system reset: clears the control latch, which holds the two chips in reset.
        /// </summary>
        public override void Reset()
        {
            _wake?.Invoke();
            _dmaAddress = 0;
            _dmaCount = 0;
            _byteCount = 0;
            _vectorAndModifier = 0;
            WriteControl(0);
        }

        private byte ReadRegister(uint offset, bool peek)
        {
            if (offset < OffsetDmaAddress) return _ncr.ReadRegister((byte)offset, peek);
            if (offset >= RegistersEnd) return NothingThere;

            switch (offset & ~1u)
            {
                case OffsetDmaAddress: return Half((ushort)(_dmaAddress >> 16), offset);
                case OffsetDmaAddress + 2: return Half((ushort)_dmaAddress, offset);
                case OffsetDmaCount: return Half((ushort)(_dmaCount >> 16), offset);
                case OffsetDmaCount + 2: return Half((ushort)_dmaCount, offset);
                case OffsetUdcData: return _udc == null ? (byte)0 : Half(_udc.Read(_udc.Pointer), offset);
                case OffsetUdcAddress: return _udc == null ? (byte)0 : Half(_udc.Pointer, offset);
                case OffsetFifoData: return Half((ushort)(_buffer >> 16), offset);
                case OffsetByteCount: return Half((ushort)_byteCount, offset);
                case OffsetStatus: return (offset & 1) != 0 ? StatusLow() : StatusHigh();
                case OffsetBytePack: return _vme ? Half((ushort)(_buffer >> 16), offset) : NothingThere;
                case OffsetBytePack + 2: return _vme ? Half((ushort)_buffer, offset) : NothingThere;
                case OffsetVector: return _vme ? Half(_vectorAndModifier, offset) : NothingThere;
                default: return _vme ? Half((ushort)(_byteCount >> 16), offset) : NothingThere;
            }
        }

        private void WriteRegister(uint offset, byte value)
        {
            if (offset < OffsetDmaAddress)
            {
                // A chip whose reset pin is held low takes no writes.
                if ((_control & ControlReset) == 0) return;
                _ncr.WriteRegister((byte)offset, value);
                MoveBytes();
                return;
            }

            switch (offset & ~1u)
            {
                case OffsetUdcData:
                    WriteUdcData(offset, value);
                    break;
                case OffsetUdcAddress:
                    if (_udc != null && (_control & ControlReset) != 0) _udc.Pointer = WithHalf(_udc.Pointer, offset, value);
                    break;
                case OffsetFifoData:
                    _buffer = ((uint)WithHalf((ushort)(_buffer >> 16), offset, value) << 16) | (ushort)_buffer;
                    break;
                case OffsetByteCount:
                    _byteCount = (_byteCount & 0xFFFF0000) | WithHalf((ushort)_byteCount, offset, value);
                    _dmaCount = _vme ? _byteCount : 0;
                    if ((offset & 1) != 0) MoveBytes();
                    break;
                case OffsetStatus:
                    if ((offset & 1) != 0) WriteControl(value);
                    break;
                default:
                    if (_vme) WriteVmeRegister(offset, value);
                    break;
            }
        }

        // The chip takes a word at once: the upper byte waits for the lower one.
        private void WriteUdcData(uint offset, byte value)
        {
            if (_udc == null || (_control & ControlReset) == 0) return;
            if ((offset & 1) == 0)
            {
                _upperByte = value;
                return;
            }
            _udc.Write(_udc.Pointer, (ushort)((_upperByte << 8) | value));
            MoveBytes();
        }

        private void WriteVmeRegister(uint offset, byte value)
        {
            int shift = 24 - (((int)offset & 3) << 3);
            uint mask = 0xFFu << shift;
            uint bits = (uint)value << shift;
            switch (offset & ~3u)
            {
                case OffsetDmaAddress:
                    _dmaAddress = (_dmaAddress & ~mask) | bits;
                    break;
                case OffsetDmaCount:
                    _dmaCount = (_dmaCount & ~mask) | bits;
                    _byteCount = _dmaCount;
                    break;
                case OffsetVector & ~3u:
                    if (offset >= OffsetVector) _vectorAndModifier = WithHalf(_vectorAndModifier, offset, value);
                    break;
                case OffsetByteCountTop:
                    if (offset >= RegistersEnd) break;
                    _byteCount = (_byteCount & 0xFFFF) | ((uint)WithHalf((ushort)(_byteCount >> 16), offset, value) << 16);
                    _dmaCount = _byteCount;
                    break;
                default:
                    break;
            }
        }

        private void WriteControl(byte value)
        {
            _control = (byte)(value & (_vme ? VmeControlMask : OnboardControlMask));
            if ((_control & ControlReset) == 0)
            {
                _ncr.DeviceReset();
                _udc?.Reset();
                _busError = false;
            }
            if ((_control & ControlFifoReset) == 0)
            {
                _buffer = 0;
                _bufferBytes = 0;
            }
            MoveBytes();
            UpdateInterrupt();
        }

        private byte StatusLow()
        {
            return _vme ? (byte)(_control | ((_bufferBytes & 3) << 6)) : _control;
        }

        private byte StatusHigh()
        {
            int status = 0;
            if (DmaAsksForInterrupt()) status |= (int)Sun3SICsrHighBits.IntDma;
            if (_ncrInterrupt) status |= (int)Sun3SICsrHighBits.IntNcr5380;
            if (_busError) status |= (int)Sun3SICsrHighBits.DmaBusError;
            if (_vme)
            {
                status |= (int)Sun3SICsrHighBits.VmeModified;
                if (_bufferBytes == 0) status |= (int)Sun3SICsrHighBits.FifoEmpty;
                if (_bufferBytes == 4) status |= (int)Sun3SICsrHighBits.FifoFull;
            }
            else
            {
                status |= (int)Sun3SICsrHighBits.FifoEmpty;
                if (TransferRuns()) status |= (int)Sun3SICsrHighBits.OnboardDmaActive;
            }
            return (byte)status;
        }

        // The equation of the "transfer active" output (PAL SCSI4) is not published. The manual says
        // the 5380 is moving data then: it is in DMA mode, the count has not run out, and it has not
        // stopped to report something.
        private bool TransferRuns() => _byteCount != 0 && !_ncrInterrupt && _ncr.IsDmaModeActive;

        // On the VME board the only thing the DMA logic has to report is the bus error.
        private bool DmaAsksForInterrupt() => _udc == null ? _busError : _udc.InterruptOutput;

        private void UpdateInterrupt()
        {
            byte needed = _vme ? (byte)(ControlInterruptEnable | ControlDmaEnable) : ControlInterruptEnable;
            bool interrupt = (_ncrInterrupt || DmaAsksForInterrupt()) && (_control & needed) == needed;
            if (interrupt == _hostInterrupt) return;
            _hostInterrupt = interrupt;
            OnInterrupt?.Invoke(interrupt);
        }

        private void NcrInterruptChanged(bool asserted)
        {
            _ncrInterrupt = asserted;
            UpdateInterrupt();
        }

        // The 5380 asks for a byte, or takes its request back.
        private void NcrDataRequestChanged(bool requested)
        {
            _byteRequested = requested;
            if (_byteRequested) MoveBytes();
        }

        // Moves bytes for as long as either end can go on: a byte when the 5380 asks for one, a
        // word when the buffer needs the memory.
        private void MoveBytes()
        {
            if (_moving) return;
            const byte ResetsOff = ControlReset | ControlFifoReset;
            byte needed = _vme ? (byte)(ResetsOff | ControlDmaEnable) : ResetsOff;

            _moving = true;
            while ((_control & needed) == needed && !_busError)
            {
                bool send = (_control & ControlSend) != 0;
                bool moved = send ? GiveByte() : TakeByte();
                moved |= _vme ? MoveVmeUnit(send) : ServeWordBuffer(send);
                if (!moved) break;
            }
            _moving = false;
        }

        // SCSI bus to buffer. The buffer is full at two bytes, or on the VME board at a whole
        // memory unit.
        private bool TakeByte()
        {
            if (_byteCount == 0 || _bufferBytes >= BufferSize() || !_byteRequested) return false;
            if (_bufferBytes == 0) _buffer = 0;
            _buffer |= (uint)_ncr.dma_r() << (24 - (_bufferBytes << 3));
            _bufferBytes++;
            CountByte();
            return true;
        }

        // Buffer to SCSI bus. The next byte moves up into the top of the buffer.
        private bool GiveByte()
        {
            if (_byteCount == 0 || _bufferBytes == 0 || !_byteRequested) return false;
            byte value = (byte)(_buffer >> 24);
            _buffer <<= 8;
            _bufferBytes--;
            _ncr.dma_w(value);
            CountByte();
            return true;
        }

        // The counter takes the byte off; at zero the 5380 gets EOP with this byte.
        private void CountByte()
        {
            _byteCount--;
            if (_byteCount != 0) return;
            _ncr.eop_w(1);
            _ncr.eop_w(0);
        }

        private int BufferSize() => _vme && (_control & ControlWords) == 0 ? 4 : 2;

        // Processor board: asks the DMA controller to empty a full buffer or to fill an empty one
        // while the 5380 waits for a byte.
        private bool ServeWordBuffer(bool send)
        {
            bool request = send
                ? _bufferBytes == 0 && _byteCount != 0 && _byteRequested
                : _bufferBytes == 2;
            _udc!.SetRequest(request);
            return request && _udc.ServeRequest();
        }

        // VME board: the same with its own address and count.
        private bool MoveVmeUnit(bool send)
        {
            int unit = BufferSize();
            if (send)
            {
                if (_bufferBytes != 0 || _byteCount == 0 || _dmaCount == 0 || !_byteRequested) return false;
                uint word = 0;
                for (int i = 0; i < unit; i++) word |= (uint)ReadMemoryByte(_dmaAddress + (uint)i) << (24 - (i << 3));
                if (_busError) return false;
                _buffer = word;
                _bufferBytes = _dmaCount < (uint)unit ? (int)_dmaCount : unit;
                AdvanceVmeAddress(_bufferBytes);
                return true;
            }

            if (_bufferBytes < unit) return false;
            for (int i = 0; i < unit; i++) DmaWrite?.Invoke(_dmaAddress + (uint)i, (byte)(_buffer >> (24 - (i << 3))));
            if (_busError) return false;
            _bufferBytes = 0;
            AdvanceVmeAddress(unit);
            return true;
        }

        private void AdvanceVmeAddress(int bytes)
        {
            _dmaAddress += (uint)bytes;
            _dmaCount -= (uint)bytes;
        }

        private byte ReadMemoryByte(uint address) => DmaRead == null ? NothingThere : DmaRead(address);

        private static byte Half(ushort word, uint offset) => (offset & 1) != 0 ? (byte)word : (byte)(word >> 8);

        private static ushort WithHalf(ushort word, uint offset, byte value)
            => (offset & 1) != 0 ? (ushort)((word & 0xFF00) | value) : (ushort)((word & 0x00FF) | (value << 8));

        ushort IAm9516Board.ReadMemory(uint address)
            => (ushort)((ReadMemoryByte(address) << 8) | ReadMemoryByte(address + 1));

        void IAm9516Board.DeviceToMemory(uint address)
        {
            DmaWrite?.Invoke(address, (byte)(_buffer >> 24));
            DmaWrite?.Invoke(address + 1, (byte)(_buffer >> 16));
            if (!_busError) _bufferBytes = 0;
        }

        void IAm9516Board.MemoryToDevice(uint address)
        {
            uint word = ((IAm9516Board)this).ReadMemory(address);
            if (_busError) return;
            _buffer = word << 16;
            _bufferBytes = 2;
        }

        void IAm9516Board.InterruptOutputChanged() => UpdateInterrupt();

        /// <summary>
        /// The two boards.
        /// </summary>
        public enum SIBoardType
        {
            /// <summary>
            /// The interface on the processor board of the Sun-3/50 and Sun-3/60, with an Am9516.
            /// </summary>
            Onboard = 0,

            /// <summary>
            /// The VME board "SCSI-3", with its own DMA logic.
            /// </summary>
            VME = 1,
        }
    }
}
