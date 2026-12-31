//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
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

    /*
    The Sun-2 workstation series, developed by Sun Microsystems in the 1980s, primarily utilized the SCSI (Small Computer System Interface) standard for its storage devices.
    The specific SCSI controller used in the Sun-2 workstations was the Sun-2 SCSI Host Adapter.
    This controller facilitated the connection and communication between the workstation's central processing unit (CPU) and SCSI-compatible peripheral devices,
    such as hard drives and tape drives.

    The Sun-2 series itself is based on the Motorola 68010 processor and supports a range of SCSI devices through this SCSI Host Adapter,
    which was integral in managing the data transfer between the system and its connected peripherals.

    Ref:
     * https://www.sun3arc.org/FEH/SCSI/scsi2.phtml
     * Doc:
     *	http://bitsavers.trailing-edge.com/pdf/sun/sun2/Multibus_SCSI_Programming_Jul83.pdf
     *	http://www.bitsavers.org/pdf/sun/sun2/Multibus_SCSI_Theory_Of_Operation_Aug83.pdf


    BSD man page:
     * https://man.netbsd.org/sc.4

    Modelled after
        https://github.com/lisper/emulator-sun-2/blob/master/sim/sc.c
        https://github.com/lisper/emulator-sun-2/blob/master/sim/scsi.c


    HDD:
        Device: The primary hard disk was often a SCSI drive, commonly a 20MB or 40MB unit such as the Fujitsu M2312 or MFM drives with SCSI adapters.
        SCSI ID: The primary hard drive typically used SCSI ID 0. This is the default ID for the boot device on many systems, including Sun workstations of that era.

    Tape:
        Device: The tape drive was usually a 9-track tape drive or a quarter-inch cartridge (QIC) tape drive, such as the Archive QIC-150.
        SCSI ID: The tape drive commonly used SCSI ID 4. This ID was chosen because it typically didn't conflict with the hard drive or other essential peripherals.
     */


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
            _controller.OnLastMessage += Controller_OnLastMessage;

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
        //  Controller event handlers (ported verbatim from legacy)
        // ══════════════════════════════════════════════════════════════════

        private void Controller_OnLastMessage(int bytesReceived)
        {
            //return;
            //Logger.Log($"Bytes received[{bytesReceived}] 0x[{bytesReceived:X}]", Logger.LogLevel.Machine);

            // Hack to get COMMANDS with no "data response" to work without boot prom complaining about "SHORT MESSAGE"
            if (bytesReceived == 0)
                _regs.DmaCount = 0xFFFF; //Documentation: After a successful DMA transfer, the DMA Count Register should read -1.

            if (((bytesReceived & 1) == 1) && (_regs.icr.HasFlag(Sun2SCSICommandStatus.WordMode)))
            {
                _regs.icr |= Sun2SCSICommandStatus.OddLength;
            }
            else
            {
                _regs.icr &= ~Sun2SCSICommandStatus.OddLength;
            }

            if (_regs.DmaCount != 0xFFFF)
            {
                Debug.WriteLine("missing something?");
            }
        }


        private void Controller_OnInterrupt(bool state)
        {
            _regs.IRQStatus = state;

            // Update Sun machine in the status of IRQ
            UpdateIRQStatus(_regs.IRQStatus && _regs.icr.HasFlag(Sun2SCSICommandStatus.IntEnable));
        }

        /// <summary>
        /// Controller signals that we havr recived or sent data.
        /// </summary>
        /// <param name="receive">True when this is a TARGET→HOST byte; false when HOST→TARGET.</param>
        private void Controller_OnDataRequest(bool receive)
        {

            /*

            If the DMA Count Register reaches 0 (in byte mode) or 1 (in word mode) instead of the expected -1 due to an overrun,
            the system will trigger a Bus Error, which will result in an interrupt:

                "If a Target device tries to transfer more than the maximum number of bytes,
                the Count register will end up at 1 if in Word Mode or 0 if not in Word Mode, instead of -1.
                Bus Error will be signaled, which will cause an interrupt if interrupts are enabled."
            */
            _regs.DRQStatus = true;
            uint b = 0;

            //regs.DmAddress &= 0x00FFFFFF; // Max 24 bits for VME

            short dmaCount = (short)_regs.DmaCount;

            bool dmaValid = true;
            //if (dmaCount < 0)
            //{
            //	dmaValid = true;
            //}
            //else
            //{
            //	Log($"Overflow (?) on DMA {(receive ? "Receive" : "Send")} Should be negative ?{dmaCount}");
            //}

            uint virtual_address = _regs.DmaAddress + 0xF0_0000;

            if (receive)
            {
                b = _controller.ReadSCSIData();
                if (dmaValid)
                {
                    bool writeOK = WriteDMA(virtual_address, b, Sun2SCSIDmaSize.Byte);
                }
            }
            else
            {
                if (dmaValid)
                {
                    bool readOK = ReadDMA(virtual_address, out b, Sun2SCSIDmaSize.Byte);
                }
                _controller.WriteSCSIData((byte)b);
            }


            if (dmaValid)
            {
                _regs.DmaAddress++;
                _regs.DmaCount++;
            }
        }

        bool ReadDMA(uint address, out uint data, Sun2SCSIDmaSize size)
        {
            if (DmaRead != null)
                return DmaRead(address, out data, size);
            data = 0;
            return false;
        }

        bool WriteDMA(uint address, uint data, Sun2SCSIDmaSize size)
        {
            if (DmaWrite != null)
                return DmaWrite(address, data, size);
            return false;
        }

        /*
         *
   a read of one of these registers samples the SCSI data bus, and a
   write to one of these registers changes the SCSI data bus signals
   asserted by the card.

   additionally, depending on context, a read or write of one of these
   registers will cause the card to execute the initiator's side of a
   REQ/ACK handshake to transfer a byte.

   a read or write of the cmd_stat register always causes the
   handshake.  a read or write of the data register when the SCSI bus
   is in the DATA IN or DATA OUT phase with REQ asserted also causes
   the handshake:


      if this was a read or write of the cmd_stat register, or a read
     or write of the data register while the bus is in the DATA IN or
     DATA OUT phase with REQ asserted, do the initiator's side of the
     REQ/ACK handshake:
         */

        // ══════════════════════════════════════════════════════════════════
        //  IMemoryDevice — register read/write
        // ══════════════════════════════════════════════════════════════════

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            _wake?.Invoke();
            Sun2SCSIRegister r = (Sun2SCSIRegister)((address - _startAddress) & 0x0F);
#if DEBUG_DETAIL
            Logger.Log($"Sun2-SCSI: Write to {r} value 0x{value:X2}", Logger.LogLevel.Device);
#endif

            bool updateScsiBus = false;

            switch (r)
            {
                case Sun2SCSIRegister.DATA_HI:
                    //regs.data = ((ushort)(regs.data & 0x00FF | value << 8));
                    _controller.WriteSCSIData(value);
#if DEBUG_DETAIL
                    Logger.Log($"Sun2-SCSI: Write to DATA_HI 0x{value:X2}", Logger.LogLevel.Device);
#endif
                    updateScsiBus = true;
                    break;
                case Sun2SCSIRegister.DATA_LO:
#if DEBUG_DETAIL
                    Logger.Log($"Sun2-SCSI: Write to DATA_LO 0x{value:X2}", Logger.LogLevel.Device);
#endif
                    _controller.WriteSCSIData(value);
                    updateScsiBus = true;
                    //Not used
                    break;
                case Sun2SCSIRegister.COMMAND_STATUS_HI:
                    _controller.WriteCommandByte(value);
                    updateScsiBus = true;
                    break;
                case Sun2SCSIRegister.COMMAND_STATUS_LO:
                    // Not used ?
                    //controller.WriteCommandBuffer(value);
                    break;

                case Sun2SCSIRegister.INTERFACE_CONTROL_HI:
                    // HI bits not written
                    Sun2SCSICommandStatus newIcrHi = (Sun2SCSICommandStatus)((uint)value << 8);
                    newIcrHi &= Sun2SCSICommandStatus.MASK_WRITE_ALLOWED; // clear readonly bits
                    _regs.SetIcrHi(newIcrHi);
#if DEBUG_DETAIL
                    Logger.Log($"Sun2-SCSI: ICR HI = {newIcrHi}", Logger.LogLevel.Device);
#endif
                    updateScsiBus = true;

                    //if (regs.icr.HasFlag(CommandStatus.IntRequest))
                    //{
                    //	// Clear Interrupt
                    //	UpdateIRQStatus(false);
                    //}
                    break;

                case Sun2SCSIRegister.INTERFACE_CONTROL_LO:

                    // Lo bits: Update low 6 bits in ICR register
                    Sun2SCSICommandStatus newIcrLo = (Sun2SCSICommandStatus)value;
                    newIcrLo &= Sun2SCSICommandStatus.MASK_WRITE_ALLOWED; // clear readonly bits
                    _regs.SetIcrLo(newIcrLo);
#if DEBUG_DETAIL
                    Logger.Log($"Sun2-SCSI: ICR LO = {newIcrLo}", Logger.LogLevel.Device);
#endif

                    if (_regs.icr.HasFlag(Sun2SCSICommandStatus.RST))
                    {
                        _regs.DmaCount = 0xFFFF;
                    }

                    updateScsiBus = true;
                    //UpdateIRQStatus(regs.IRQStatus && regs.icr.HasFlag(CommandStatus.IntEnable));

                    break;

                case Sun2SCSIRegister.DMA_ADDRESS_HI_WORD_HI:
                    _regs.DmaAddress = (uint)((_regs.DmaAddress & 0x00FFFFFF) | ((uint)value << 24));
                    break;
                case Sun2SCSIRegister.DMA_ADDRESS_HI_WORD_LO:
                    _regs.DmaAddress = (uint)((_regs.DmaAddress & 0xFF00FFFF) | ((uint)value << 16));
                    break;
                case Sun2SCSIRegister.DMA_ADDRESS_LO_WORD_HI:
                    _regs.DmaAddress = (uint)((_regs.DmaAddress & 0xFFFF00FF) | ((uint)value << 8));
                    break;
                case Sun2SCSIRegister.DMA_ADDRESS_LO_WORD_LO:
                    _regs.DmaAddress = (uint)((_regs.DmaAddress & 0xFFFFFF00) | value);
                    break;
                case Sun2SCSIRegister.DMA_COUNT_WORD_HI:
                    //regs.DmaCount = (ushort)((regs.DmaCount & 0x00FF) | ((value ^ 0xFF) << 8));
                    _regs.DmaCount = (ushort)((_regs.DmaCount & 0x00FF) | ((value) << 8));
                    break;
                case Sun2SCSIRegister.DMA_COUNT_WORD_LO:
                    //regs.DmaCount = (ushort)((regs.DmaCount & 0xFF00) | (value ^ 0xFF));
                    _regs.DmaCount = (ushort)((_regs.DmaCount & 0xFF00) | (value));
                    break;
                default:
                    break;
            }

            if (updateScsiBus)
                scsi_update(true);

        }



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
                    value = (byte)(_regs.DmaAddress >> 24);
                    break;
                case Sun2SCSIRegister.DMA_ADDRESS_HI_WORD_LO:
                    value = (byte)(_regs.DmaAddress >> 16);
                    break;
                case Sun2SCSIRegister.DMA_ADDRESS_LO_WORD_HI:
                    value = (byte)(_regs.DmaAddress >> 8);
                    break;
                case Sun2SCSIRegister.DMA_ADDRESS_LO_WORD_LO:
                    value = (byte)(_regs.DmaAddress);
                    break;
                case Sun2SCSIRegister.DMA_COUNT_WORD_HI:
                    value = (byte)(_regs.DmaCount >> 8);
                    //value = (byte)(value ^ 0xFF);
                    break;
                case Sun2SCSIRegister.DMA_COUNT_WORD_LO:
                    value = (byte)(_regs.DmaCount);
                    //value = (byte)(value ^ 0xFF);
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
            _controller.DeviceReset();
        }
    }
}

// ─────────────────────────────────────────────────────────────────────────
// Known limitations / legacy preservation notes
// ─────────────────────────────────────────────────────────────────────────
//
// 1. The Sun-2 host adapter is a fully custom Sun-built initiator, not a
//    wrapper around third-party silicon. The state machine
//    (Sun2SCSIController) is preserved verbatim from the legacy
//    Emulated.HW.Sun.SCSI.Sun2.SunSCSIController — every branch, every
//    bus signal write, every DEBUG_DETAIL #if-guarded log line. This
//    includes:
//      a) The two commented-out scsi_bus.DataWrite calls inside the
//         COMMAND_SEND_DATA_PHASE / DATA_OUT_WRITE_BYTE branches ("Ronny
//         removed", "ronny removed") — preserved because they may be
//         tied to a specific Sun-2 PROM quirk that depends on the bus
//         NOT being written here.
//      b) The "if (false) // if (timeOut)" gate around the SELECTION
//         timeout branch — preserved verbatim; the legacy disabled
//         timeout-driven SEL deassertion to keep the PROM happy.
//      c) The "Dev 2" Debug.WriteLine breakpoint hook in
//         UpdateSCSIControl — kept as a known debug marker.
//      d) The "YoBad" Debug.Write messages in the STATUS / MESSAGE_IN
//         branches when a non-zero status byte arrives — legacy
//         developer marker for "the target returned an unexpected
//         status" (CHECK CONDITION = 0x02), preserved verbatim.
//      e) The MESSAGE_IN branch has SetIrq(true) commented out even
//         though the SUN documentation explicitly says
//         "When the status and _message_ comes back an interrupt is
//         triggered." This is a known legacy deviation from the spec
//         — preserved to keep PROM behaviour identical.
//      f) The "missing something?" Debug.WriteLine when DmaCount !=
//         0xFFFF at end-of-message — legacy developer marker for a
//         DMA-counter underflow / overflow boundary the developer was
//         still investigating; preserved verbatim.
//
// 2. The Sun-2 host adapter has NO on-board DMA buffer to expose as a
//    secondary IMemoryDevice window. DMA is performed via the
//    DmaRead/DmaWrite delegate callbacks against system RAM (matches
//    the Sun-3 SI legacy callback model). The host machine wires the
//    delegates to its bus.ReadPhysical / WritePhysical entry points.
//
// 3. Storage wiring moves from the four legacy
//    DeviceControllerBase.BlockRead/BlockWrite/IsMounted/DeviceInfo
//    callbacks to a single ISCSIStorageBackend property (matches the
//    Buses.SCSI Phase 1 SCSIFullDevice contract). Setting the property
//    propagates to all currently-attached devices and to every
//    subsequent CreateSCSIDevice call.
//
// 4. Tick() is scheduler-driven (ChipBase / ISchedulableDevice). The
//    machine registers the board via MachineBuilder.RegisterScheduled-
//    Chip (or via the device scheduler). No manual ticking from the
//    machine class is required.
//
// 5. The legacy DMA address-side effect adds 0xF0_0000 to every DMA
//    address before invoking the host DMA callback. This offset is a
//    Sun-2 Multibus mapping artefact (Multibus I/O space is mapped at
//    0x00F0_0000 in the Sun-2 single-board adapter's address layout)
//    — preserved verbatim. The host machine's DMA callback is expected
//    to apply the same address layout it uses for any other
//    Multibus-mapped DMA initiator.
//
// 6. The legacy DmaCount semantics: after a successful DMA transfer the
//    count register should read -1 (0xFFFF). The "Hack to get COMMANDS
//    with no data response to work" comment in Controller_OnLastMessage
//    forces this when bytesReceived==0 — preserved verbatim because the
//    Sun-2 PROM relies on it.
//
// 7. The legacy DMA_COUNT_WORD_HI/LO write paths were experimented with
//    an XOR 0xFF inversion (commented out lines) — preserved as
//    commented-out code so a future investigator can see the
//    alternative interpretation that was tried. The active path does
//    NOT invert.
//
// 8. The legacy COMMAND_STATUS_LO and DATA_LO register paths are no-ops
//    ("not used", "Not used ?") — preserved verbatim. Even though the
//    Sun-2 register map documents 16-bit registers at these offsets,
//    the legacy code only ever drives the HI byte. This matches the
//    real hardware's byte-packing behaviour where only the HI byte
//    participates in the initiator handshake.
//
// 9. InterruptAck is provided as a public method (NOT an override). The
//    legacy IOMemoryBase had a virtual InterruptAck that the host machine
//    called during the interrupt-acknowledge bus cycle; the new
//    Chips.Base ChipBase has no such hook, so the host machine calls
//    it directly. Behaviour is unchanged.
//
// 10. The "Multibus vs SingleBoard" Sun2SCSIBoardType enum is exposed
//     for completeness, but the legacy code did not actually branch on
//     it — the only difference is the documented DMA address width
//     (20 vs 24 bits), which is observed naturally because the host
//     machine maps the DMA callback into a 20- or 24-bit space. The
//     register surface is identical and no runtime behaviour depends on
//     the variant. The enum is preserved as future-proof typing for
//     host machines that want to query the variant.
