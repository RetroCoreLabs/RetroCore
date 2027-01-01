//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Base;
using RetroCore.Common;

namespace RetroCore.Chips.Sun.SCSI
{
    /// <summary>
    /// Raised when the Sun-2 SCSI board's host-side IRQ output changes state.
    /// </summary>
    /// <param name="asserted">New host IRQ pin state — true = asserted, false = released.</param>
    public delegate void Sun2SCSIBoardInterruptChanged(bool asserted);

    /// <summary>
    /// Host DMA read callback — the Sun-2 host adapter calls this to fetch one operand
    /// from system RAM at the supplied physical address during a SCSI write
    /// (memory → SCSI) transfer.
    /// </summary>
    /// <param name="physicalAddress">Physical address (Multibus uses 20 bits, single-board uses 24).</param>
    /// <param name="data">Out parameter receiving the operand read from memory.</param>
    /// <param name="size">Transfer width — BYTE / WORD / LONG.</param>
    /// <returns>True on success, false on bus fault.</returns>
    public delegate bool Sun2SCSIBoardDmaRead(uint physicalAddress, out uint data, Sun2SCSIDmaSize size);

    /// <summary>
    /// Host DMA write callback — the Sun-2 host adapter calls this to deposit one operand
    /// into system RAM at the supplied physical address during a SCSI read
    /// (SCSI → memory) transfer.
    /// </summary>
    /// <param name="physicalAddress">Physical address (Multibus uses 20 bits, single-board uses 24).</param>
    /// <param name="data">Operand being deposited (byte zero-extended for byte transfers).</param>
    /// <param name="size">Transfer width — BYTE / WORD / LONG.</param>
    /// <returns>True on success, false on bus fault.</returns>
    public delegate bool Sun2SCSIBoardDmaWrite(uint physicalAddress, uint data, Sun2SCSIDmaSize size);

    // Sources for the registers and the DMA of this board:
    //  - PM: Sun SCSI Programmers' Manual, W. M. Bradley, July 1983
    //  - TO: Sun SCSI Theory of Operation, August 1983
    //  - AM: Sun-2 Architecture Manual, 15 December 1983
    //
    // Registers, from the board's base address (PM page 8, TO page 2):
    //  - 0  Data, 16 bits, read and write
    //  - 2  Command (write) and status (read), 8 bits, on the upper half of the bus
    //  - 4  Interface control, 16 bits; a write reaches the lower 8 bits only
    //  - 6  Reserved
    //  - 8  DMA address, upper word, write only
    //  - A  DMA address, lower word, write only
    //  - C  DMA count, 16 bits, read and write
    //  - E  Reserved
    //
    // DMA moves the bytes of the data phase only; commands, status and messages go through the
    // command and status register (PM page 5). With word mode on, two bytes on the SCSI bus are one
    // 16-bit access to memory. The data register holds the pair, upper half first, and a flip-flop
    // says which of the two is next (TO page 4). Its state can be read as the odd length bit.
    //
    // The count goes up with the address. A program loads it with minus the number of bytes minus 1, so
    // that it reads -1 when all have gone. While it is -1 the board puts no strobe on the bus: an access
    // for one byte more times out and is a bus error (PM page 4, TO page 7). That stops DMA until the
    // program sets RST in the interface control register.

    /// <summary>
    /// 5 MB/s Sun-2 SCSI host adapter — Multibus card P/N 501-1006 (and the
    /// architecturally-identical Sun-2 single-board variant).
    /// </summary>
    /// <remarks>
    /// Ported from the legacy <c>Emulated.HW.Sun.SCSI.Sun2.SCSIHostAdapter</c>
    /// class. The Sun-2 host adapter is NOT a third-party silicon wrapper —
    /// it is a custom Sun-built initiator state machine
    /// (<see cref="Sun2SCSIController"/>) that talks directly to a
    /// <see cref="SCSIBus"/>. The board exposes a 16-byte programmer-visible
    /// register window (offsets 0x00-0x0F; VME variants extend with interrupt
    /// vector at 0x10/0x11) and delegates DMA against system RAM via the
    /// <see cref="DmaRead"/> / <see cref="DmaWrite"/> callbacks — there is
    /// no on-board DMA buffer to expose as a separate IMemoryDevice surface.
    ///
    /// Capabilities (from Sun SCSI Programmer's Manual):
    /// * Parity support — yes.
    /// * Disconnect/reconnect — no (no arbitration; only one initiator).
    /// * DMA — data only; commands and status use programmed IO.
    /// * Word mode — data transfers may be 8 or 16 bits; command/status always byte.
    /// * Interrupt sources — STATUS, MESSAGE, BUS_ERROR.
    /// </remarks>
    [Chip(0,
        Name = "Sun-2 SCSI Host Adapter",
        Description = "Sun-2 5 MB/s SCSI host adapter — custom Sun-built initiator state machine driving a Buses.SCSI bus with callback-style host DMA. Used on the Sun-2 Multibus card (P/N 501-1006) and the architecturally-identical Sun-2 single-board adapter.",
        Manufacturer = "Sun Microsystems",
        PartNumber = "501-1006",
        Year = 1983)]
    [ChipRegisterMap(typeof(Sun2SCSIBoardWideRegister), RegisterWidthBytes = 2, ByteOrder = RegisterByteOrder.BigEndian)]
    public class Sun2SCSIBoard : ChipBase, IMemoryDevice, ISCSIHostAdapter, IStorageCallbackReceiver, IWakeableDevice
    {
        /// <summary>Sun-2 SCSI host adapter variant — selects the DMA address width.</summary>
        public enum Sun2SCSIBoardType
        {
            /// <summary>
            /// Sun-2 Multibus card (P/N 501-1006). DMA address register has 32 bits
            /// programmer-visible, but only the low 20 are honoured by Multibus DMA.
            /// </summary>
            Multibus,

            /// <summary>
            /// Sun-2 single-board adapter (Sun-2/120, etc.). Same register surface
            /// as the Multibus card, but DMA addresses honour the low 24 bits.
            /// </summary>
            SingleBoard,
        }

        /// <summary>
        /// How many times a second a machine calls <see cref="Tick"/>: the model moves one byte in
        /// four calls, and moves 1.5 million bytes a second.
        /// </summary>
        /// <remarks>
        /// The calls are steps of the model, not a clock of the card. ASSUMPTION: no document at
        /// hand gives this card's own rate, so it gets the asynchronous rate of the SCSI chips of
        /// its day (NCR 5380 SCSI Interface Chip Design Manual, May 1985, "Maximum Transfer Rate").
        /// The devices on the bus use the same figure to turn their delays into calls.
        /// </remarks>
        public const int StepHz = 4 * 1_500_000;

        // ── State ──
        // The scheduler's wake: brings the sleeping card up to this moment before outside work
        // (a register access, a reset, a disk added or removed). Null when not scheduled.
        DeviceWake? _wake;
        readonly SCSIBus _scsiBus;
        readonly Sun2SCSIController _controller;
        readonly Sun2SCSIHostRegisters _regs;
        readonly ScsiTargets _targets;
        readonly Sun2SCSIBoardType _boardType;
        readonly int _maxDevices = 7;     // unit 0-6. 7 = controller
        readonly byte _controllerID = 7;  // SUN Controller ID is 7

        // Address mapping for IMemoryDevice surface
        uint _startAddress;
        uint _endAddress;
        ushort _memoryType;

        // The address lines of the two boards (PM page 3). The address counter itself has 24 bits (TO page 5).
        const uint AddressCounterMask = 0x00FF_FFFF;
        const uint MultibusAddressMask = 0x000F_FFFF;

        // Where the CPU board puts Multibus addresses in the system's virtual addresses (AM page 22).
        const uint MultibusDvmaBase = 0x00F0_0000;

        // The count at which the board puts out no more strobes: -1 (TO page 5).
        const ushort CountUsedUp = 0xFFFF;

        // The pair of bytes of word mode: true when one of the two has gone over the SCSI bus and the
        // other has not (TO page 4, "SecondByte"), and the byte that waits in the data register.
        bool _secondByte;
        byte _waitingByte;

        /// <summary>Raised when the board's host-side IRQ output changes state.</summary>
        public event Sun2SCSIBoardInterruptChanged? OnInterrupt;

        // ── DMA memory access (wired by machine to read/write system RAM) ──
        /// <summary>Host DMA read callback (system RAM → SCSI). Set by the host machine.</summary>
        public Sun2SCSIBoardDmaRead? DmaRead;

        /// <summary>Host DMA write callback (SCSI → system RAM). Set by the host machine.</summary>
        public Sun2SCSIBoardDmaWrite? DmaWrite;

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// SCSI bus backing this host adapter — exposed so target devices can
        /// be attached by the machine after construction.
        /// </summary>
        public SCSIBus Bus => _scsiBus;

        /// <summary>Board variant (Multibus vs single-board).</summary>
        public Sun2SCSIBoardType BoardType => _boardType;

        /// <inheritdoc/>
        public int MaxSCSIDevices => _maxDevices;

        /// <inheritdoc/>
        public int StorageSlotCount => _maxDevices;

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
        /// Controller ID used when wiring devices for storage callbacks. Defaults to <c>scsi0</c>.
        /// </summary>
        public string ControllerId
        {
            get => _targets.ControllerId;
            set => _targets.ControllerId = value;
        }

        /// <summary>
        /// Construct a Sun-2 SCSI host adapter at the supplied bus address.
        /// </summary>
        /// <param name="startAddress">First address of the host adapter's register window.</param>
        /// <param name="length">Length of the register window (typically 0x10 for Multibus, 0x12 with VME-style INTVECTOR pair).</param>
        /// <param name="name">Instance name for diagnostics (e.g., <c>"sc"</c>).</param>
        /// <param name="boardType">Multibus card or Sun-2 single-board variant — selects DMA address width.</param>
        public Sun2SCSIBoard(uint startAddress, uint length, string name,
                             Sun2SCSIBoardType boardType = Sun2SCSIBoardType.Multibus)
        {
            Name = name;
            _startAddress = startAddress;
            _endAddress = startAddress + length - 1;

            _boardType = boardType;
            _regs = new Sun2SCSIHostRegisters();

            #region INIT SCSI Controller

            _scsiBus = new SCSIBus();
            _targets = new ScsiTargets(_scsiBus, _maxDevices, StepHz);


            // Initialize the SUN controller and add it to the SCSI bus
            _controller = new Sun2SCSIController(_scsiBus, _controllerID, StepHz);
            _controller.OnDataRequest += Controller_OnDataRequest;
            _controller.OnInterrupt += Controller_OnInterrupt;

            #endregion INIT SCSI Controller
        }

        // ══════════════════════════════════════════════════════════════════
        //  Address window configuration
        // ══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Reassign the chip's MMIO window after construction. Useful when the
        /// host machine probes the variant at one base address and then
        /// remaps it via MachineBuilder.
        /// </summary>
        /// <param name="startAddress">First address (inclusive).</param>
        /// <param name="endAddress">Last address (inclusive).</param>
        public void SetAddressRange(uint startAddress, uint endAddress)
        {
            _startAddress = startAddress;
            _endAddress = endAddress;
            OnAddressesChanged();
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _endAddress;

        // ══════════════════════════════════════════════════════════════════
        //  ISCSIHostAdapter
        // ══════════════════════════════════════════════════════════════════

        /// <inheritdoc/>
        public SCSIFullDevice? GetSCSIDevice(int scsiId) => _targets.Get(scsiId);

        /// <inheritdoc/>
        public void RemoveSCSIDevice(int scsiId)
        {
            _wake?.Invoke();
            _targets.Remove(scsiId);
        }

        /// <summary>
        /// Create a SCSI device on the bus from a config.
        /// Supports any device type (HDD, CD-ROM, floppy, tape).
        /// </summary>
        /// <param name="scsiId">SCSI ID (0..MaxSCSIDevices-1).</param>
        /// <param name="config">Device configuration.</param>
        public void CreateSCSIDevice(int scsiId, SCSIDeviceConfig config)
        {
            _wake?.Invoke();
            // A device that is there already is replaced.
            _targets.Remove(scsiId);
            _targets.Create(scsiId, config);
        }

        // ══════════════════════════════════════════════════════════════════
        //  Controller event handlers
        // ══════════════════════════════════════════════════════════════════

        private void Controller_OnInterrupt(bool state)
        {
            // A bus error asks for an interrupt by itself until the board is reset (TO page 7), so the
            // controller cannot take the request back.
            if (!state && HasBusError) return;

            _regs.IRQStatus = state;

            // Update Sun machine in the status of IRQ
            UpdateIRQStatus(_regs.IRQStatus && _regs.icr.HasFlag(Sun2SCSICommandStatus.IntEnable));
        }

        // ══════════════════════════════════════════════════════════════════
        //  DMA
        // ══════════════════════════════════════════════════════════════════

        private bool HasBusError => (_regs.icr & Sun2SCSICommandStatus.BusError) != 0;

        /// <summary>
        /// The target asks for a data byte or offers one, and DMA is on.
        /// </summary>
        /// <param name="receive">
        /// True when the byte comes from the target, false when it goes there.
        /// </param>
        /// <remarks>
        /// In word mode only one of the two bytes of a pair needs memory: the second when reading from the
        /// target, the first when writing to it. The other is acknowledged at once (TO page 4 and the table on page 5).
        /// </remarks>
        private void Controller_OnDataRequest(bool receive)
        {
            bool wordMode = (_regs.icr & Sun2SCSICommandStatus.WordMode) != 0;
            bool needsMemory = !wordMode || _secondByte == receive;

            // After a bus error no request for DMA is taken (TO page 7): the target is left waiting.
            if (needsMemory && HasBusError) return;

            if (receive) TakeByte(wordMode, needsMemory);
            else GiveByte(wordMode, needsMemory);

            if (wordMode) SetSecondByte(!_secondByte);
        }

        // A byte from the target. The end of the access to memory acknowledges it, also when the access
        // timed out (TO pages 4 and 7).
        private void TakeByte(bool wordMode, bool needsMemory)
        {
            byte data = _controller.ReadSCSIData();
            if (!needsMemory)
            {
                _waitingByte = data;
                return;
            }

            bool answered = false;
            if (StrobeAllowed)
            {
                uint address = MemoryAddress(wordMode);
                answered = wordMode
                    ? StoreByte(address, _waitingByte) && StoreByte(address | 1, data)
                    : StoreByte(address, data);
            }

            EndMemoryAccess(wordMode, answered);
        }

        // A byte for the target. No document says what goes out when memory does not answer; here it is 0.
        private void GiveByte(bool wordMode, bool needsMemory)
        {
            byte data = _waitingByte;
            if (needsMemory)
            {
                data = 0;
                _waitingByte = 0;
                bool answered = false;
                if (StrobeAllowed)
                {
                    uint address = MemoryAddress(wordMode);
                    answered = FetchByte(address, out data) && (!wordMode || FetchByte(address | 1, out _waitingByte));
                }

                EndMemoryAccess(wordMode, answered);
            }

            _controller.WriteSCSIData(data);
        }

        private bool StrobeAllowed => _regs.DmaCount != CountUsedUp;

        // The address as memory gets it. A word access does not put out bit 0 (equations of chip U300):
        // it is always an even byte, the first on the SCSI bus, and the odd one behind it (TO page 9).
        private uint MemoryAddress(bool wordMode)
        {
            uint address = wordMode ? _regs.DmaAddress & ~1u : _regs.DmaAddress;

            // On the other bus the top megabyte is the same in both kinds of address (AM page 25).
            return _boardType == Sun2SCSIBoardType.Multibus
                ? MultibusDvmaBase | (address & MultibusAddressMask)
                : address & AddressCounterMask;
        }

        // The callbacks take one byte at a time, so a word access is two calls.
        private bool StoreByte(uint address, byte data) => DmaWrite is not null && DmaWrite(address, data, Sun2SCSIDmaSize.Byte);

        private bool FetchByte(uint address, out byte data)
        {
            uint value = 0;
            bool answered = DmaRead is not null && DmaRead(address, out value, Sun2SCSIDmaSize.Byte);
            data = (byte)value;
            return answered;
        }

        // Every access ends with address and count going up, by 2 in word mode, a failed one too (TO page 7).
        private void EndMemoryAccess(bool wordMode, bool answered)
        {
            uint step = wordMode ? 2u : 1u;
            _regs.DmaAddress = (_regs.DmaAddress & ~AddressCounterMask) | ((_regs.DmaAddress + step) & AddressCounterMask);
            _regs.DmaCount = (ushort)(_regs.DmaCount + step);
            if (answered) return;

            _regs.icr |= Sun2SCSICommandStatus.BusError;
            _regs.IRQStatus = true;
            if (_regs.icr.HasFlag(Sun2SCSICommandStatus.IntEnable)) UpdateIRQStatus(true);
        }

        // Sets the flip-flop of word mode, and the odd length bit that shows it (PM page 7).
        private void SetSecondByte(bool secondByte)
        {
            _secondByte = secondByte;
            if (secondByte) _regs.icr |= Sun2SCSICommandStatus.OddLength;
            else _regs.icr &= ~Sun2SCSICommandStatus.OddLength;
        }

        // RST resets the board: the bus error goes, with the interrupt request it made, and so does a waiting byte (PM page 7, TO page 7).
        private void ResetDma()
        {
            SetSecondByte(false);

            // No document gives the count after RST. Here it is -1, as after a transfer that is complete.
            _regs.DmaCount = CountUsedUp;
            if (!HasBusError) return;

            _regs.icr &= ~Sun2SCSICommandStatus.BusError;
            _regs.IRQStatus = false;
            UpdateIRQStatus(false);
        }

        // ══════════════════════════════════════════════════════════════════
        //  Registers
        // ══════════════════════════════════════════════════════════════════

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            _wake?.Invoke();

            Sun2SCSIRegister r = (Sun2SCSIRegister)((address - _startAddress) & 0x0F);
            int shift;

            switch (r)
            {
                case Sun2SCSIRegister.DATA_HI:
                    // Also where the ID bits of a selection go (TO page 3).
                    _controller.WriteSCSIData(value);
                    break;

                case Sun2SCSIRegister.COMMAND_STATUS_HI:
                    _controller.WriteCommandByte(value);
                    scsi_update(true);
                    break;

                case Sun2SCSIRegister.INTERFACE_CONTROL_HI:
                    // The register takes its bits from the lower half of the bus (TO page 2), so nothing is
                    // stored here. PM page 7 calls the odd length bit read/write, but not what a write would do.
                    scsi_update(true);
                    break;

                case Sun2SCSIRegister.INTERFACE_CONTROL_LO:
                    _regs.SetIcrLo((Sun2SCSICommandStatus)value & Sun2SCSICommandStatus.MASK_WRITE_ALLOWED_LO);
#if DEBUG_DETAIL
                    Logger.Log($"Sun2-SCSI: ICR = {_regs.icr}", Logger.LogLevel.Device);
#endif

                    // Word mode off starts the packing of bytes afresh (PM page 5).
                    if (!_regs.icr.HasFlag(Sun2SCSICommandStatus.WordMode)) SetSecondByte(false);
                    if (_regs.icr.HasFlag(Sun2SCSICommandStatus.RST)) ResetDma();
                    scsi_update(true);
                    break;

                case Sun2SCSIRegister.DMA_ADDRESS_HI_WORD_HI:
                case Sun2SCSIRegister.DMA_ADDRESS_HI_WORD_LO:
                case Sun2SCSIRegister.DMA_ADDRESS_LO_WORD_HI:
                case Sun2SCSIRegister.DMA_ADDRESS_LO_WORD_LO:
                    shift = AddressByteShift(r);
                    _regs.DmaAddress = (_regs.DmaAddress & ~(0xFFu << shift)) | ((uint)value << shift);
                    break;

                case Sun2SCSIRegister.DMA_COUNT_WORD_HI:
                    _regs.DmaCount = (ushort)((value << 8) | (_regs.DmaCount & 0x00FF));
                    break;

                case Sun2SCSIRegister.DMA_COUNT_WORD_LO:
                    _regs.DmaCount = (ushort)((_regs.DmaCount & 0xFF00) | value);
                    break;

                default:
                    // The lower byte of the data register is the second byte of word mode. Only DMA is
                    // modelled there, so a write by the program has no effect. The lower byte of the
                    // command register and the reserved places have none on the board either.
                    break;
            }
        }

        // Where a byte of the address register stands in the 32 bits: the upper byte of a word is at the even address.
        private static int AddressByteShift(Sun2SCSIRegister register) => 24 - (((int)register & 3) * 8);

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            _wake?.Invoke();
            return ReadImpl(address, peek: false);
        }

        /// <summary>
        /// Debug-safe read for the chip browser: the same byte <see cref="ReadByte"/> returns,
        /// without the REQ/ACK handshake on the data and status registers, without the
        /// controller refresh (timer kick, mode update) on the ICR high byte, and without
        /// clearing the interrupt on the ICR low byte.
        /// </summary>
        /// <param name="address">
        /// Bus address inside the board's register window.
        /// </param>
        /// <returns>
        /// The same byte <see cref="ReadByte"/> would return.
        /// </returns>
        public byte PeekByte(uint address) => ReadImpl(address, peek: true);

        // One read path for ReadByte and PeekByte. Every side effect is gated
        // on !peek; the value returned is computed the same way in both modes.
        private byte ReadImpl(uint address, bool peek)
        {
            byte value = 0;

            Sun2SCSIRegister r = (Sun2SCSIRegister)((address - _startAddress) & 0x0F);

            string verbose = "";

            switch (r)
            {
                case Sun2SCSIRegister.DATA_HI:
                    value = _controller.ReadSCSIData(peek);
                    break;
                case Sun2SCSIRegister.DATA_LO:
                    // not used!
                    break;
                case Sun2SCSIRegister.COMMAND_STATUS_HI:
                    value = _controller.ReadStatusByte(peek);
                    break;

                case Sun2SCSIRegister.COMMAND_STATUS_LO:
                    // not used?
                    break;

                case Sun2SCSIRegister.INTERFACE_CONTROL_HI:
                    Sun2SCSICommandStatus icr;
                    if (peek)
                    {
                        // The same lines a live refresh would copy in, without storing them.
                        icr = IcrWithBusLines(_regs.icr, _controller.SampleSCSIControl());
                    }
                    else
                    {
                        scsi_update(false);
                        icr = _regs.icr;
                    }
                    verbose = icr.ToString();
                    value = (byte)((ushort)icr >> 8);

                    break;

                case Sun2SCSIRegister.INTERFACE_CONTROL_LO:
                    value = (byte)((ushort)_regs.icr & 0xff);

                    if (_regs.IRQStatus && !peek)
                    {
                        // Clear IRQ
                        _regs.IRQStatus = false;

                        // Clear Interrupt line to Host
                        UpdateIRQStatus(false);
                    }

                    break;


                case Sun2SCSIRegister.DMA_ADDRESS_HI_WORD_HI:
                case Sun2SCSIRegister.DMA_ADDRESS_HI_WORD_LO:
                case Sun2SCSIRegister.DMA_ADDRESS_LO_WORD_HI:
                case Sun2SCSIRegister.DMA_ADDRESS_LO_WORD_LO:
                    // No document says what a read gives: the register is write only (PM page 8).
                    value = (byte)(_regs.DmaAddress >> AddressByteShift(r));
                    break;
                case Sun2SCSIRegister.DMA_COUNT_WORD_HI:
                    value = (byte)(_regs.DmaCount >> 8);
                    break;
                case Sun2SCSIRegister.DMA_COUNT_WORD_LO:
                    value = (byte)_regs.DmaCount;
                    break;
                default:
                    break;
            }


            //scsi_update();

#if DEBUG_DETAIL
            Logger.Log($"Sun2-SCSI: Reading from {r} value 0x{value:X2} {verbose}", Logger.LogLevel.Device);
#endif

            return value;
        }

        /// <summary>
        /// Update information from the SCSI controller.
        /// </summary>
        /// <param name="isWrite">True when this call is driven by a host write to the ICR; false on read refresh.</param>
        private void scsi_update(bool isWrite)
        {


            SCSIControl scsictrl = _controller.UpdateSCSIControl(_regs.icr, isWrite);
            _regs.icr = IcrWithBusLines(_regs.icr, scsictrl);
        }

        /// <summary>
        /// Copy the SCSI bus lines and the interrupt request into an Interface Control Register
        /// value. Changes no state: the caller decides whether to store the result.
        /// </summary>
        /// <param name="icr">The ICR value to update.</param>
        /// <param name="scsictrl">The control-line snapshot from the controller.</param>
        /// <returns>
        /// <paramref name="icr"/> with IntRequest, REQ, MSG, C/D, I/O, BSY, SEL and RST set from the lines.
        /// </returns>
        /// <remarks>
        /// Shared by <see cref="scsi_update"/> (live register refresh) and the debug peek of the
        /// ICR high byte, so both produce the same byte.
        /// </remarks>
        private Sun2SCSICommandStatus IcrWithBusLines(Sun2SCSICommandStatus icr, SCSIControl scsictrl)
        {

            // Clear the SEL and RST bits
            //regs.icr &= ~(CommandStatus.SEL | CommandStatus.RST);

            // Interrupt Request - Bit 12
            if (_regs.IRQStatus)
            {
                icr |= Sun2SCSICommandStatus.IntRequest;
            }
            else
            {
                icr &= ~Sun2SCSICommandStatus.IntRequest;

            }

            #region Update SCSI Bus signals to the devices

            // SCSI REQ/Request - bit 11
            if (scsictrl.HasFlag(SCSIControl.S_REQ))
            {
                icr |= Sun2SCSICommandStatus.REQ;
            }
            else
            {
                icr &= ~Sun2SCSICommandStatus.REQ;

            }

            // SCSI MSG/Message - bit 10
            if (scsictrl.HasFlag(SCSIControl.S_MSG))
            {
                icr |= Sun2SCSICommandStatus.MSG;
            }
            else
            {
                icr &= ~Sun2SCSICommandStatus.MSG;

            }

            // SCSI Command/Data (CTL) - bit 9
            if (scsictrl.HasFlag(SCSIControl.S_CTL))
            {
                icr |= Sun2SCSICommandStatus.CommandData;
            }
            else
            {
                icr &= ~Sun2SCSICommandStatus.CommandData;

            }

            // SCSI I/O (inp) - bit 8
            if (scsictrl.HasFlag(SCSIControl.S_INP))
            {
                icr |= Sun2SCSICommandStatus.InputOutput;
            }
            else
            {
                icr &= ~Sun2SCSICommandStatus.InputOutput;

            }

            // SCSI PAR ( sense the state of the sCSI PARity line) for Testing only.
#if _not_implemented_
            if (scsictrl.HasFlag(SCSIControl.S_PARITY)
            {
                regs.status |= CommandStatus.Parity;
            }
            else
            {
                regs.status &= ~CommandStatus.Parity;

            }
#endif //_not_implemented_

            // SCSI BSY  - bit 6
            if (scsictrl.HasFlag(SCSIControl.S_BSY))
            {
                icr |= Sun2SCSICommandStatus.BSY;
            }
            else
            {
                icr &= ~Sun2SCSICommandStatus.BSY;

            }


            // SCSI SEL  - bit 5
            if (scsictrl.HasFlag(SCSIControl.S_SEL))
            {
                icr |= Sun2SCSICommandStatus.SEL;
            }
            else
            {
                icr &= ~Sun2SCSICommandStatus.SEL;

            }

            // SCSI RST - bit 4
            if (scsictrl.HasFlag(SCSIControl.S_RST))
            {
                icr |= Sun2SCSICommandStatus.RST;
            }
            else
            {
                icr &= ~Sun2SCSICommandStatus.RST;
            }

            #endregion Update SCSI Bus signals to the devices

            return icr;


        }

        /// <summary>
        /// Update IRQ state to SUN machine.
        /// </summary>
        /// <param name="irq_state">True to assert the host IRQ line, false to release it.</param>
        private void UpdateIRQStatus(bool irq_state)
        {
#if DEBUG_DETAIL_IRQ
            Logger.Log($"Sun2-SCSI Host, Raising IRQ {irq_state}", Logger.LogLevel.Device);
#endif
            OnInterrupt?.Invoke(irq_state);
        }

        /// <summary>
        /// Request from the CPU to ack the interrupt request.
        /// </summary>
        /// <param name="interruptId">Interrupt vector / id presented during the acknowledge cycle (ignored — this adapter is single-source).</param>
        /// <returns>True if this device was the IRQ source, false otherwise.</returns>
        public bool InterruptAck(byte interruptId)
        {
            if (_regs.IRQStatus)
            {
                //regs.IRQStatus = false; NOOO.. then isr will fail

                // Remove the pull on the IRQ line to the CPU Interrupt Controller
                OnInterrupt?.Invoke(false);

                // Interrupt come from this device
                return true;
            }

            // Interrupt didnt come from this device
            return false;
        }

        // ══════════════════════════════════════════════════════════════════
        //  Scheduler-driven tick + Reset
        // ══════════════════════════════════════════════════════════════════

        /// <inheritdoc/>
        public override void Tick()
        {
            if (!IsEnabled) return;
            // Tick all devices on the SCSI bus (both the initiator state machine and any targets).
            _scsiBus.Clock();
        }

        /// <summary>
        /// Runs the SCSI bus for the scheduler tick's whole step count.
        /// </summary>
        /// <param name="tick">
        /// The scheduler tick; its clock count is how many steps have passed.
        /// </param>
        public override void Clock(in SchedulerTick tick)
        {
            if (!IsEnabled) return;
            _scsiBus.Run(tick.Clocks);
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
        }

        /// <summary>
        /// The steps before the next one on which a device on the bus does anything.
        /// </summary>
        /// <returns>
        /// The steps to skip, or <see cref="IWakeableDevice.NoWorkUntilWoken"/> when no timer runs.
        /// A disabled card answers 0: it may be enabled again with nothing to wake it.
        /// </returns>
        public long ClocksUntilWork()
        {
            if (!IsEnabled) return 0;
            long idle = _scsiBus.ClocksUntilWork();
            return idle == long.MaxValue ? IWakeableDevice.NoWorkUntilWoken : idle;
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _wake?.Invoke();
            _regs.Clear();
            SetSecondByte(false);
            _controller.DeviceReset();
        }
    }
}

// ─────────────────────────────────────────────────────────────────────────
// Known limits
// ─────────────────────────────────────────────────────────────────────────
//
// 1. The state machine of the SCSI bus is in Sun2SCSIController. Three things in it need care:
//      a) The calls of scsi_bus.DataWrite in COMMAND_SEND_DATA_PHASE and DATA_OUT_WRITE_BYTE
//         are commented out: the byte is put on the bus when the register is written.
//      b) A selection that no target answers never times out: the Sun-2 PROM had trouble
//         with a timeout.
//      c) The MESSAGE_IN branch does not ask for an interrupt, though Sun's manual says that
//         status and message both do.
//
// 2. The host adapter has no memory of its own. DMA goes through the DmaRead and DmaWrite
//    callbacks, one byte a call. The address is already the virtual address the CPU board
//    gives to a DMA access, with 0xF0_0000 added on the Multibus.
//
// 3. Storage is wired through WireStorageCallbacks, which passes the callbacks on to the
//    devices that are there and to those created later.
//
// 4. Tick() is called by the scheduler (ChipBase / ISchedulableDevice). The machine registers
//    the board; it does not call Tick itself.
//
// 5. Word mode without DMA is not modelled. The board then asks the program for every byte,
//    and the lower byte of the data register reads 0.
//
// 6. The DMA address register is write only on the board and what a read gives is not
//    defined (PM page 8). Here it reads back all 32 bits, where the counter has got to.
//
// 7. InterruptAck is a public method and no override: ChipBase has no such hook, so the
//    machine calls it.
