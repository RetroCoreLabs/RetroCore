//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

/* Sun ESP (NCR 53C90) SCSI Host Adapter
 *
 * Board-level wrapper around the NCR 53C90 SCSI chip with an integrated
 * DMA gate array. Used in Sun-3x/80 (Hydra) and SPARCstation 1/2.
 *

 * Memory layout:
 *   Both Sun-3x and SPARCstation map ESP registers at 4-byte stride
 *   in the upper byte lane of 32-bit words (umask32 0xff000000).
 *   The DMA gate array sits at a separate base address.
 *
 * Sun-3x/80:     ESP 0x66000000, DMA 0x66001000, 10 MHz clock
 * SPARCstation:   ESP 0x08800000, DMA 0x08400000, 10 MHz clock
 */

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Base;
using RetroCore.Chips.Ncr.SCSI.NCR53C90;
using RetroCore.Common;

namespace RetroCore.Chips.Sun.SCSI
{
    /// <summary>
    /// Raised when the Sun ESP board's host IRQ output line changes state.
    /// </summary>
    /// <param name="asserted">New host IRQ pin state — true = asserted, false = released.</param>
    public delegate void SunESPBoardInterruptChanged(bool asserted);

    /// <summary>
    /// Host DMA read callback — the ESP board calls this to fetch one byte from system RAM
    /// at the supplied physical address during a SCSI write (memory → SCSI) transfer.
    /// </summary>
    /// <param name="physicalAddress">DVMA / physical address.</param>
    /// <param name="value">The byte at the supplied address; 0 when the access failed.</param>
    /// <returns>
    /// <c>true</c> when the memory access worked; <c>false</c> on a memory error (translation,
    /// protection or time-out), which sets ERR_PEND in the DMA CSR and stops the transfer.
    /// </returns>
    public delegate bool SunESPBoardDmaRead(uint physicalAddress, out byte value);

    /// <summary>
    /// Host DMA write callback — the ESP board calls this to deposit one byte into system RAM
    /// at the supplied physical address during a SCSI read (SCSI → memory) transfer.
    /// </summary>
    /// <param name="physicalAddress">DVMA / physical address.</param>
    /// <param name="value">Byte to store.</param>
    /// <returns>
    /// <c>true</c> when the memory access worked; <c>false</c> on a memory error (translation,
    /// protection or time-out), which sets ERR_PEND in the DMA CSR and stops the transfer.
    /// </returns>
    public delegate bool SunESPBoardDmaWrite(uint physicalAddress, byte value);

    /// <summary>
    /// DMA gate array register offsets (relative to DMA base address).
    /// Each register is 32 bits wide.
    /// </summary>
    public enum SunESPDmaRegister
    {
        /// <summary>
        /// DMA Control/Status Register.
        /// </summary>
        CSR = 0,

        /// <summary>
        /// DMA Address Register — system memory address for transfer.
        /// </summary>
        Address = 4,

        /// <summary>
        /// DMA Byte Count Register.
        /// </summary>
        ByteCount = 8,
    }

    /// <summary>
    /// The DMA2 SCSI channel registers (NCR89C100 Table 3-1), as offsets from D_CSR.
    /// </summary>
    /// <remarks>
    /// Each is an on-chip register, and "a byte or half-word access to an on-chip register" gets
    /// an SBus error acknowledge (page 3-11), so each takes a word access only. D_BCNT is 24 bits
    /// wide but is still accessed as a word ("When reading this register as a word, bits 31:24
    /// will read as 0's", page 3-31). The S4-DMA of the older boards does not use this map.
    /// </remarks>
    public enum SunEspDma2Register
    {
        /// <summary>
        /// D_CSR, the SCSI control/status register.
        /// </summary>
        [ChipRegisterAccessWidth(4, AccessWidths.Bits32)]
        [System.ComponentModel.Description("D_CSR: state and control of the transfer")]
        [ChipRegisterBits(typeof(SunEspDma2CsrBits), Access = RegisterAccess.ReadWrite)]
        ControlStatus = 0x0,

        /// <summary>
        /// D_ADDR, the SCSI DMA address register.
        /// </summary>
        [ChipRegisterAccessWidth(4, AccessWidths.Bits32)]
        [System.ComponentModel.Description("D_ADDR: memory address of the transfer")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        Address = 0x4,

        /// <summary>
        /// D_BCNT, the SCSI DMA byte count register.
        /// </summary>
        [ChipRegisterAccessWidth(4, AccessWidths.Bits32)]
        [System.ComponentModel.Description("D_BCNT: bytes left to transfer")]
        [ChipRegisterBits(typeof(SunEspDmaByteCountBits), Access = RegisterAccess.ReadWrite)]
        ByteCount = 0x8,
    }

    /// <summary>
    /// DMA Control/Status Register flags. DMA constants as in the SPARCstation ESP DMA gate array.
    /// </summary>
    [Flags]
    public enum SunESPDmaCSRFlags : uint
    {
        /// <summary>
        /// Interrupt pending (read-only, set while the ESP raises its interrupt, whatever INT_EN says).
        /// </summary>
        IntPending = 0x00000001,

        /// <summary>
        /// Error pending (read-only).
        /// </summary>
        ErrorPending = 0x00000002,

        /// <summary>
        /// Pack count bits 0-1 (for partial word transfers).
        /// </summary>
        PackCount = 0x0000000C,

        /// <summary>
        /// Interrupt enable — gate ESP IRQ to CPU.
        /// </summary>
        IntEnable = 0x00000010,

        /// <summary>
        /// Flush DMA — clear FIFO/pack register.
        /// </summary>
        Flush = 0x00000020,

        /// <summary>
        /// Drain DMA — drain pack register to memory.
        /// </summary>
        Drain = 0x00000040,

        /// <summary>
        /// Reset — bit 7 in both the S4-DMA (SPARCstation 1 S4 Chip Set, S4-DMA 5.3) and the
        /// NCR89C100 DMA2 (D_RESET). Both documents say it clears ERR_PEND.
        /// </summary>
        Reset = 0x00000080,

        /// <summary>
        /// DMA direction: 1 = device to memory, 0 = memory to device. S4-DMA WRITE and NCR89C100
        /// D_WRITE (page 3-26): "DMA direction for SCSI transfers; 1 = to memory".
        /// </summary>
        Write = 0x00000100,

        /// <summary>
        /// DMA enable — start/enable DMA engine.
        /// </summary>
        EnableDMA = 0x00000200,

        /// <summary>
        /// Request pending (read-only).
        /// </summary>
        RequestPending = 0x00000800,

        /// <summary>
        /// Byte count (read-only status in some variants).
        /// </summary>
        ByteAddr = 0x00001800,

        /// <summary>
        /// EN_CNT / DMA2 D_EN_CNT, bit 13: the byte counter counts down on each SCSI byte. With the
        /// bit clear the counter does nothing and the SCSI chip alone ends a transfer.
        /// </summary>
        EnableCount = 0x00002000,

        /// <summary>
        /// Terminal count (read-only) — the byte counter went from 1 to 0 with EN_CNT set.
        /// </summary>
        TerminalCount = 0x00004000,

        /// <summary>
        /// DMA2 D_DSBL_CSR_DRN, bit 16: no D-FIFO drain on slave writes to D_CSR.
        /// </summary>
        DisableCsrDrain = 0x00010000,

        /// <summary>
        /// DMA2 D_DSBL_SCSI_DRN, bit 17: no D-FIFO drain on slave accesses to the SCSI chip.
        /// </summary>
        DisableScsiDrain = 0x00020000,

        /// <summary>
        /// DMA2 D_BURST_SIZE, bits 19:18: 00 = 4 words, 01 = 8 words, 10 = no bursts, 11 reserved.
        /// </summary>
        BurstSize = 0x000C0000,

        /// <summary>
        /// DMA2 D_DIAG, bit 20: no D-FIFO drain or reset when D_ADDR is written.
        /// </summary>
        Diag = 0x00100000,

        /// <summary>
        /// DMA2 D_TWO_CYCLE, bit 21: one SCSI byte every two SBus clocks.
        /// </summary>
        TwoCycle = 0x00200000,

        /// <summary>
        /// DMA2 D_FASTER, bit 22: one SCSI byte every three SBus clocks.
        /// </summary>
        Faster = 0x00400000,

        /// <summary>
        /// DMA2 D_TCI_DIS, bit 23: D_TC does not raise D_INT_PEND.
        /// </summary>
        TcInterruptDisable = 0x00800000,

        /// <summary>
        /// DMA2 D_EN_NEXT, bit 24: the next address and next byte count auto-load.
        /// </summary>
        EnableNext = 0x01000000,

        /// <summary>
        /// DMA2 D_DMA_ON, bit 25 (read-only): DMA2 answers DMA requests from the SCSI chip.
        /// </summary>
        DmaOn = 0x02000000,

        /// <summary>
        /// DMA2 D_A_LOADED, bit 26 (read-only): D_ADDR holds a valid address.
        /// </summary>
        AddressLoaded = 0x04000000,

        /// <summary>
        /// DMA2 D_NA_LOADED, bit 27 (read-only): D_NEXT_ADDR holds a valid address.
        /// </summary>
        NextAddressLoaded = 0x08000000,

        /// <summary>
        /// Device ID, bits 31:28 (read-only): 1000 for the S4-DMA, 1010 for the NCR89C100 DMA2.
        /// </summary>
        DeviceID = 0xF0000000,
    }

    /// <summary>
    /// Sun ESP SCSI host adapter board — wraps an NCR 53C90 chip with a DMA gate array for Sun workstations.
    /// </summary>
    /// <remarks>
    /// Used in Sun-3x/80 (Hydra) and SPARCstation 1/2.
    ///
    /// The board exposes two non-contiguous memory windows the host machine attaches separately:
    /// <list type="bullet">
    ///   <item>
    ///     <description>
    ///     The board itself (<c>IMemoryDevice</c>) covers the ESP chip's 16 registers at 4-byte stride in
    ///     the upper byte lane of 32-bit big-endian words (umask32 0xff000000). Window size is 16 × 4 = 64 bytes.
    ///     </description>
    ///   </item>
    ///   <item>
    ///     <description>
    ///     The DMA gate array, exposed via the <see cref="DmaRegisters"/> property as a separate
    ///     <c>IMemoryDevice</c>, covers the three 32-bit DMA registers (CSR / Address / ByteCount).
    ///     </description>
    ///   </item>
    /// </list>
    ///
    /// DMA into and out of system RAM is performed through the
    /// <see cref="DmaRead"/> / <see cref="DmaWrite"/> callback delegates — the host machine wires these
    /// to its bus's physical read/write entry points. There is no on-board DMA buffer to expose as a
    /// memory-mapped region; that mirrors the Sun-3 SI board's wiring.
    ///
    /// Variant base addresses:
    ///
    /// Sun-3x/80 (Hydra): ESP 0x66000000, DMA 0x66001000.
    /// SPARCstation 1/2: ESP 0x08800000, DMA 0x08400000.
    ///
    /// </remarks>
    [Chip(EspClockSpeed,
        Name = "Sun ESP Board",
        Description = "Sun ESP (NCR 53C90) SCSI host adapter — wraps the NCR53C90 ESP chip with a DMA gate array. Used in Sun-3x/80 and SPARCstation 1/2",
        Manufacturer = "Sun Microsystems",
        PartNumber = "ESP",
        Year = 1989)]
    [ChipRegisterMap(typeof(Ncr53C90Register), Stride = 4)]
    public class SunESPBoard : ChipBase, IWakeableDevice, IMemoryDevice, ISCSIHostAdapter, IStorageCallbackReceiver
    {
        // ── Constants ──
        const int EspClockSpeed = 10_000_000; // 10 MHz (20 MHz / 2 for Sun-3x, 10 MHz direct for SS)
        const byte EspControllerID = 7;       // Standard SCSI initiator ID
        const int MaxDevices = 7;             // SCSI IDs 0-6 (7 = controller)

        // ESP register window: 16 NCR53C90 registers at 4-byte stride.
        const uint EspRegStride = 4;
        const uint EspRegCount = 16;
        const uint EspWindowSize = EspRegStride * EspRegCount; // 0x40

        // DMA register window: three 32-bit registers (CSR + Address + ByteCount).
        const uint DmaWindowSize = 12; // 3 × 4 bytes

        // The byte counter is 24 bits in both: "When reading this register as a word, bits 31:24
        // will read as 0's" (NCR89C100 page 3-31), "the most significant 8 bits read all 0"
        // (S4-DMA 5.5).
        const uint ByteCountMask = 0x00FF_FFFF;

        // The S4-DMA address counter counts in 24 bits; the high byte is a register that stays
        // (S4-DMA 5.4).
        const uint S4AddressCountMask = 0x00FF_FFFF;

        // S4-DMA DMA_CSR bits a write stores (S4-DMA 5.3). FLUSH and DRAIN reset themselves, and
        // the rest is read-only. ILACC belongs to the Ethernet side and is not modelled.
        const uint S4StoredBits = (uint)(SunESPDmaCSRFlags.IntEnable | SunESPDmaCSRFlags.Reset
            | SunESPDmaCSRFlags.Write | SunESPDmaCSRFlags.EnableDMA | SunESPDmaCSRFlags.EnableCount);

        // DMA2 D_SLAVE_ERR, bit 6 (the bit the S4-DMA calls DRAIN): "Set on slave access size
        // error to a SCSI-related register. Reset on write of 1" (NCR89C100 page 3-26).
        const uint Dma2SlaveErr = (uint)SunESPDmaCSRFlags.Drain;

        // DMA2 D_CSR bits a write stores. D_INVALIDATE resets itself, D_SLAVE_ERR and D_TC are
        // write-1-to-clear, and 12:10, 15 and the read-only bits are not stored.
        const uint Dma2StoredBits = (uint)(SunESPDmaCSRFlags.IntEnable | SunESPDmaCSRFlags.Reset
            | SunESPDmaCSRFlags.Write | SunESPDmaCSRFlags.EnableDMA | SunESPDmaCSRFlags.EnableCount
            | SunESPDmaCSRFlags.DisableCsrDrain | SunESPDmaCSRFlags.DisableScsiDrain
            | SunESPDmaCSRFlags.BurstSize | SunESPDmaCSRFlags.Diag | SunESPDmaCSRFlags.TwoCycle
            | SunESPDmaCSRFlags.Faster | SunESPDmaCSRFlags.TcInterruptDisable | SunESPDmaCSRFlags.EnableNext);

        /// <summary>
        /// D_DEV_ID of the S4-DMA (SPARCstation 1 and 2), bits 31:28 = 1000.
        /// </summary>
        public const uint DmaRevisionS4 = 0x8;

        /// <summary>
        /// D_DEV_ID of the NCR89C100 DMA2, "hard-wired to 1010" (NCR89C100 page 3-27).
        /// </summary>
        public const uint DmaRevisionDma2 = 0xA;

        // ── Fields ──
        readonly SCSIBus _scsiBus;
        readonly NCR53C90 _esp;
        readonly ScsiTargets _targets;
        readonly DmaRegisterWindow _dmaWindow;
        readonly uint _dmaDeviceId;
        readonly int _clockHz;

        bool _irqState;

        // The scheduler's wake: the board sleeps while no SCSI timer runs (see Clock).
        DeviceWake? _wake;

        // The ESP's DMA request level, and a guard so a request raised from inside a transfer
        // is picked up by the serving loop instead of starting a second one.
        bool _espDrq;
        bool _servingDma;

        // DMA2 D_A_LOADED: set by a D_ADDR write or a copy from D_NEXT_ADDR, reset by D_RESET,
        // D_INVALIDATE with D_EN_NEXT, or D_BCNT expiring (NCR89C100 page 3-30).
        bool _dma2AddressLoaded;

        // DMA2 next address feature (pages 3-30 and 3-31): with D_EN_NEXT set, a D_ADDR write
        // goes to D_NEXT_ADDR and a D_BCNT write to D_NEXT_BCNT. D_NA_LOADED is set by a
        // D_NEXT_ADDR write and reset by D_RESET, D_EN_CNT = 0, D_EN_NEXT = 0, D_INVALIDATE with
        // D_EN_NEXT, or the copy to D_ADDR.
        uint _dmaNextAddress;
        uint _dmaNextByteCount;
        bool _dma2NextAddressLoaded;

        // Address mapping for the ESP register window (IMemoryDevice surface).
        uint _startAddress;
        uint _endAddress;
        ushort _memoryType;

        // DMA gate array state
        uint _dmaCsr;
        uint _dmaAddress;
        uint _dmaByteCount;

        // S4-DMA: the byte counter ran out. "The Byte Counter will remain locked until written to
        // again" (S4-DMA, "Use of Internal Byte Counter").
        bool _s4CountExpired;

        // S4-DMA: TC raised INT_PEND and nobody has read it yet. "Cleared when read (if TC=1 is
        // the cause)" (SPARCstation-1 Programmer's Model, Draft 8.4, DMA CSR, page 17).
        bool _s4CountInterrupt;

        /// <summary>Raised when the board's host IRQ output changes state.</summary>
        public event SunESPBoardInterruptChanged? OnInterrupt;

        /// <summary>Host DMA read callback (system RAM → SCSI). Set by the host machine.</summary>
        public SunESPBoardDmaRead? DmaRead;

        /// <summary>Host DMA write callback (SCSI → system RAM). Set by the host machine.</summary>
        public SunESPBoardDmaWrite? DmaWrite;

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <summary>
        /// The number of bytes the DMA engine has moved from the SCSI chip to memory.
        /// </summary>
        public long DmaBytesToMemory { get; private set; }

        /// <summary>
        /// The number of bytes the DMA engine has moved from memory to the SCSI chip.
        /// </summary>
        public long DmaBytesToDevice { get; private set; }

        /// <summary>
        /// The number of DMA memory errors the engine has raised.
        /// </summary>
        public long DmaMemoryErrors { get; private set; }

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// SCSI bus backing this host adapter — exposed so target devices can be attached by
        /// the machine after construction.
        /// </summary>
        public SCSIBus Bus => _scsiBus;

        /// <summary>The NCR 53C90 chip embedded in this board.</summary>
        public NCR53C90 Esp => _esp;

        /// <summary>
        /// The NCR53C90's input clock in Hz, the one the board was built with.
        /// </summary>
        /// <remarks>
        /// The chip's timers count this clock, one count per tick, so a machine schedules the
        /// board at this rate.
        /// </remarks>
        public int ClockHz => _clockHz;

        /// <summary>
        /// Separate <c>IMemoryDevice</c> covering the DMA gate array's three 32-bit registers
        /// (CSR / Address / ByteCount). The host machine attaches this independently of the ESP
        /// register window — the two regions are not contiguous on real Sun boards.
        /// </summary>
        public IMemoryDevice DmaRegisters => _dmaWindow;

        /// <inheritdoc/>
        public int MaxSCSIDevices => MaxDevices;

        /// <summary>
        /// The DMA engine's D_DEV_ID: <see cref="DmaRevisionS4"/> or <see cref="DmaRevisionDma2"/>.
        /// </summary>
        public uint DmaDeviceId => _dmaDeviceId;

        // The S4-DMA comes out of a power-on reset with RESET = 1 (S4-DMA 5.3, "* RESET").
        uint DmaCsrAtPowerOn => _dmaDeviceId == DmaRevisionS4 ? (uint)SunESPDmaCSRFlags.Reset : 0;

        // TC raises INT_PEND. On DMA2 as long as D_TC is set, unless D_TCI_DIS is ("Set when d_irq
        // active, or when D_TC set and D_TCI_DIS not set", NCR89C100 page 3-26); on the S4-DMA
        // until the CSR is read.
        bool DmaTcInterrupt => _dmaDeviceId == DmaRevisionDma2
            ? (_dmaCsr & (uint)(SunESPDmaCSRFlags.TerminalCount | SunESPDmaCSRFlags.TcInterruptDisable))
                == (uint)SunESPDmaCSRFlags.TerminalCount
            : _s4CountInterrupt;

        // The S4-DMA answers the SCSI chip with EN_DMA set, outside RESET ("acts as a hardware
        // reset"), without an error ("DMA activity stops until reset") and, when the byte counter
        // is on, until that has run out. With EN_CNT clear the counter plays no part: "This register
        // is only used when EN_CNT is on in the DMA Control/Status Register, and so is not used in
        // normal SPARCstation-1 operation" (Programmer's Model, Draft 8.4, page 17).
        bool S4DmaOn => (_dmaCsr & (uint)(SunESPDmaCSRFlags.EnableDMA | SunESPDmaCSRFlags.Reset | SunESPDmaCSRFlags.ErrorPending))
                == (uint)SunESPDmaCSRFlags.EnableDMA
            && !(_s4CountExpired && (_dmaCsr & (uint)SunESPDmaCSRFlags.EnableCount) != 0);

        // DMA2 D_DMA_ON: "(D_A_LOADED or D_NA_LOADED) AND D_EN_DMA AND NOT (D_ERR_PEND)"
        // (NCR89C100 page 3-29).
        bool Dma2On => (_dma2AddressLoaded || _dma2NextAddressLoaded)
            && (_dmaCsr & (uint)(SunESPDmaCSRFlags.EnableDMA | SunESPDmaCSRFlags.ErrorPending))
                == (uint)SunESPDmaCSRFlags.EnableDMA;

        // DMA2 D_EN_NEXT: D_ADDR and D_BCNT writes go to the next registers.
        bool Dma2NextEnabled => _dmaDeviceId == DmaRevisionDma2
            && (_dmaCsr & (uint)SunESPDmaCSRFlags.EnableNext) != 0;

        // DMA2 D_RESET asserts d_reset to the SCSI chip "for as long as D_RESET ... remains
        // active" (NCR89C100 page 3-28).
        bool EspHeldInDma2Reset => _dmaDeviceId == DmaRevisionDma2
            && (_dmaCsr & (uint)SunESPDmaCSRFlags.Reset) != 0;

        /// <inheritdoc/>
        public int StorageSlotCount => MaxDevices;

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
        /// Construct a Sun ESP board.
        /// </summary>
        /// <param name="startAddress">
        /// First address of the ESP register window (16 NCR53C90 registers × 4-byte stride = 64 bytes).
        /// </param>
        /// <param name="length">
        /// Length of the ESP register window. Typically the natural <c>0x40</c> decode window; larger
        /// values are accepted for backwards compatibility with legacy machines that decode a wider
        /// region around the ESP.
        /// </param>
        /// <param name="name">Instance name for diagnostics (for example <c>"esp"</c>).</param>
        /// <param name="dmaBaseAddress">
        /// Optional base address for the separate DMA gate array window. Defaults to <c>0</c>;
        /// the host machine assigns the real address (e.g. <c>0x66001000</c> on Sun-3x/80) via
        /// <see cref="SetDmaAddressRange"/>.
        /// </param>
        /// <param name="espClockHz">
        /// The NCR53C90's input clock in Hz, which the chip uses for its own time accounting.
        /// Defaults to the board's historical 10 MHz. A machine passes the rate it ticks the board
        /// at, so the chip's sense of time matches the scheduler's; the real clock of each Sun board
        /// is not yet taken from a data sheet (Nuget/BUGS.md, "SunESPBoard chip clock").
        /// </param>
        /// <param name="dmaDeviceId">
        /// The DMA engine's D_DEV_ID, bits 31:28 of the CSR: <see cref="DmaRevisionS4"/> (the default)
        /// or <see cref="DmaRevisionDma2"/>, which also selects the DMA2 D_CSR behaviour.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="dmaDeviceId"/> names a DMA revision that is not modelled.
        /// </exception>
        public SunESPBoard(uint startAddress, uint length, string name, uint dmaBaseAddress = 0, int espClockHz = EspClockSpeed,
            uint dmaDeviceId = DmaRevisionS4)
        {
            if (dmaDeviceId != DmaRevisionS4 && dmaDeviceId != DmaRevisionDma2)
            {
                throw new ArgumentOutOfRangeException(nameof(dmaDeviceId), dmaDeviceId,
                    "Only the S4-DMA (0x8) and the NCR89C100 DMA2 (0xA) are modelled.");
            }
            _dmaDeviceId = dmaDeviceId;
            _dmaCsr = DmaCsrAtPowerOn;
            _clockHz = espClockHz;
            Name = name;
            _startAddress = startAddress;
            _endAddress = startAddress + length - 1;

            _scsiBus = new SCSIBus();
            _esp = new NCR53C90(_scsiBus, EspControllerID, espClockHz);
            _esp.OnInterruptChanged += Esp_OnInterruptChanged;
            _esp.OnDmaRequestChanged += Esp_OnDmaRequestChanged;
            _targets = new ScsiTargets(_scsiBus, MaxDevices);

            // The DMA2 registers take a word access only; the S4-DMA window has no such rule.
            _dmaWindow = dmaDeviceId == DmaRevisionDma2
                ? new Dma2RegisterWindow(this, dmaBaseAddress, DmaWindowSize)
                : new DmaRegisterWindow(this, dmaBaseAddress, DmaWindowSize);
        }

        // ══════════════════════════════════════════════════════════════════
        //  Address window configuration
        // ══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Reassign the ESP register window after construction.
        /// </summary>
        /// <param name="startAddress">First address (inclusive).</param>
        /// <param name="endAddress">Last address (inclusive).</param>
        public void SetAddressRange(uint startAddress, uint endAddress)
        {
            _startAddress = startAddress;
            _endAddress = endAddress;
            OnAddressesChanged();
        }

        /// <summary>
        /// Reassign the DMA gate array window after construction.
        /// </summary>
        /// <param name="startAddress">First address (inclusive).</param>
        /// <param name="endAddress">Last address (inclusive).</param>
        public void SetDmaAddressRange(uint startAddress, uint endAddress)
        {
            _dmaWindow.SetAddressRange(startAddress, endAddress);
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _endAddress;

        // ══════════════════════════════════════════════════════════════════
        //  Public methods — typed register access (legacy contract)
        // ══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Read an ESP register by register number. The caller provides the register
        /// offset (0..15). For memory-mapped access the machine extracts the register
        /// number from the physical address via 4-byte stride.
        /// </summary>
        /// <param name="offset">Register number (0..15).</param>
        /// <returns>The current register value.</returns>
        public byte ReadEspRegister(byte offset)
        {
            Wake();
            ThrowIfEspReadInDma2Reset(offset);
            return _esp.Read(offset);
        }

        /// <summary>
        /// Write an ESP register by register number.
        /// </summary>
        /// <param name="offset">Register number (0..15).</param>
        /// <param name="value">Byte to write.</param>
        public void WriteEspRegister(byte offset, byte value)
        {
            Wake();
            if (EspHeldInDma2Reset)
            {
                // "no data will actually be transferred since the d_reset output is being
                // asserted throughout the access" (NCR89C100 page 3-28, D_RESET).
                return;
            }
            _esp.Write(offset, value);
        }

        /// <summary>
        /// Read a 32-bit DMA register by offset.
        /// </summary>
        /// <param name="offset">Offset within the DMA register window (0, 4 or 8).</param>
        /// <returns>The current 32-bit register value.</returns>
        public uint ReadDmaRegister(uint offset)
        {
            Wake();
            uint value = PeekDmaRegister(offset);
            if (_s4CountInterrupt && (SunESPDmaRegister)offset == SunESPDmaRegister.CSR)
            {
                _s4CountInterrupt = false;
                EvaluateInterrupt();
            }
            return value;
        }

        /// <summary>
        /// Reads a 32-bit DMA register for a debugger. A read by the CPU wakes the sleeping board and
        /// takes back the S4-DMA's byte counter interrupt; a look does neither.
        /// </summary>
        /// <param name="offset">
        /// Offset within the DMA register window (0, 4 or 8).
        /// </param>
        /// <returns>
        /// The current 32-bit register value.
        /// </returns>
        public uint PeekDmaRegister(uint offset)
        {
            switch ((SunESPDmaRegister)offset)
            {
                case SunESPDmaRegister.CSR:
                    return BuildDmaCsr();

                case SunESPDmaRegister.Address:
                    return _dmaAddress;

                case SunESPDmaRegister.ByteCount:
                    return _dmaByteCount;

                default:
                    return 0;
            }
        }

        /// <summary>
        /// Write a 32-bit DMA register by offset.
        /// </summary>
        /// <param name="offset">Offset within the DMA register window (0, 4 or 8).</param>
        /// <param name="value">Value to write.</param>
        public void WriteDmaRegister(uint offset, uint value)
        {
            Wake();
            switch ((SunESPDmaRegister)offset)
            {
                case SunESPDmaRegister.CSR:
                    WriteDmaCsr(value);
                    break;

                case SunESPDmaRegister.Address:
                    if (Dma2NextEnabled)
                    {
                        // "If the D_EN_NEXT ... bit in the D_CSR is set, then a write to the D_ADDR
                        // register will write to the D_NEXT_ADDR register instead" (page 3-30).
                        _dmaNextAddress = value;
                        _dma2NextAddressLoaded = true;
                        CopyNextAddressWhenDue();
                        break;
                    }
                    _dmaAddress = value;
                    // "D_A_LOADED is set when D_ADDR is written directly" (NCR89C100 page 3-30).
                    // The D-FIFO the write also invalidates is not modelled: bytes go straight
                    // between memory and the SCSI chip.
                    _dma2AddressLoaded = true;
                    break;

                case SunESPDmaRegister.ByteCount:
                    if (Dma2NextEnabled)
                    {
                        // "a write to the D_BCNT register will write to the D_NEXT_BCNT register
                        // instead" (page 3-31).
                        _dmaNextByteCount = value & ByteCountMask;
                        break;
                    }
                    _dmaByteCount = value & ByteCountMask;
                    _s4CountExpired = false;
                    break;
            }

            // A request the ESP raised before the engine could answer it is served now.
            ServeDmaRequest();
        }

        // ══════════════════════════════════════════════════════════════════
        //  IMemoryDevice — ESP register window (4-byte stride, upper byte lane)
        // ══════════════════════════════════════════════════════════════════

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            Wake();
            int offset = (int)(address - _startAddress);
            // 4-byte stride, upper byte lane (big-endian: byte 0 of each 32-bit word is the ESP register).
            int regIndex = offset / (int)EspRegStride;
            int byteLane = offset % (int)EspRegStride;
            if (regIndex < 0 || regIndex >= (int)EspRegCount) return 0xFF;
            if (byteLane != 0) return 0xFF;
            ThrowIfEspReadInDma2Reset((byte)regIndex);
            return _esp.Read((byte)regIndex);
        }

        /// <summary>
        /// Reads a byte of the ESP window for a debugger: the interrupt register is not cleared, no byte
        /// leaves the FIFO and the sleeping board is not woken.
        /// </summary>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <returns>
        /// The byte <see cref="ReadByte"/> would return, or 0xFF where nothing drives the bus.
        /// </returns>
        public override byte PeekByte(uint address)
        {
            uint offset = address - _startAddress;
            uint register = offset / (uint)EspRegStride;
            if (offset % (uint)EspRegStride != 0 || register >= (uint)EspRegCount) return 0xFF;

            // While DMA2 holds the chip in reset a read stops with an error; a look shows open bus.
            return EspHeldInDma2Reset ? (byte)0xFF : _esp.PeekByte(_esp.StartAddress + register);
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            int offset = (int)(address - _startAddress);
            int regIndex = offset / (int)EspRegStride;
            int byteLane = offset % (int)EspRegStride;
            if (regIndex < 0 || regIndex >= (int)EspRegCount) return;
            if (byteLane != 0) return;
            WriteEspRegister((byte)regIndex, value);
        }

        // ══════════════════════════════════════════════════════════════════
        //  ISCSIHostAdapter
        // ══════════════════════════════════════════════════════════════════

        /// <inheritdoc/>
        public SCSIFullDevice? GetSCSIDevice(int scsiId) => _targets.Get(scsiId);

        /// <summary>Create a SCSI hard disk at the given SCSI ID using a default ESP-friendly config.</summary>
        /// <param name="scsiId">SCSI target ID (0..<see cref="MaxSCSIDevices"/>-1).</param>
        public void CreateSCSIDevice(int scsiId)
        {
            CreateSCSIDevice(scsiId, SCSIDevicePresets.Sun3Disk);
        }

        /// <inheritdoc/>
        public void CreateSCSIDevice(int scsiId, SCSIDeviceConfig config)
        {
            Wake();
            _targets.Create(scsiId, config);
        }

        /// <inheritdoc/>
        public void RemoveSCSIDevice(int scsiId)
        {
            Wake();
            _targets.Remove(scsiId);
        }

        // ══════════════════════════════════════════════════════════════════
        //  Scheduler-driven tick + Reset
        // ══════════════════════════════════════════════════════════════════

        /// <summary>
        /// One ESP input clock: the SCSI bus clocks every device on it once, the ESP among them.
        /// </summary>
        /// <remarks>
        /// The ESP is a device on its own SCSI bus (the <c>SCSIDevice</c> constructor attaches it,
        /// first, so it is clocked before the targets), and its bus clock and its scheduler tick
        /// count the same timer. The board used to call both, which counted every ESP delay down
        /// twice per clock: a selection of an empty ID timed out after half the data sheet's
        /// 8192 x STIMREG x CCF clocks (SunESPBoardSelectionTimeoutTests, 2026-11-03).
        /// </remarks>
        public override void Tick()
        {
            if (!IsEnabled) return;
            _scsiBus.Clock();
        }

        /// <summary>
        /// The ESP input clocks the call stands for: the SCSI bus runs them all.
        /// </summary>
        /// <remarks>
        /// Every device on the bus (the ESP and the targets) does its work from one countdown
        /// timer, so a clock before the next timer to run out only counts down, and the board
        /// sleeps through such clocks (<see cref="ClocksUntilWork"/>). A register access, a
        /// reset or a target added or removed wakes it first (<see cref="DeviceWake"/>), so the
        /// timers are up to date before the CPU sees or changes anything.
        /// </remarks>
        /// <param name="tick">
        /// The scheduler's tick; <see cref="SchedulerTick.Clocks"/> is the number of ESP clocks.
        /// </param>
        public override void Clock(in SchedulerTick tick)
        {
            if (!IsEnabled) return;
            _scsiBus.Run(tick.Clocks);
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        /// <summary>
        /// The ESP clocks before the next one on which a device on the bus steps.
        /// </summary>
        /// <returns>
        /// The clocks to skip, or <see cref="IWakeableDevice.NoWorkUntilWoken"/> when no timer
        /// runs. A disabled board answers 0: it may be enabled again with nothing to wake it.
        /// </returns>
        public long ClocksUntilWork()
        {
            if (!IsEnabled) return 0;
            long idle = _scsiBus.ClocksUntilWork();
            return idle == long.MaxValue ? IWakeableDevice.NoWorkUntilWoken : idle;
        }

        /// <summary>
        /// Reset the board — resets the ESP chip and clears DMA gate-array state.
        /// </summary>
        public override void Reset()
        {
            Wake();
            _dmaCsr = DmaCsrAtPowerOn;
            _s4CountExpired = false;
            _s4CountInterrupt = false;
            _dmaAddress = 0;
            _dmaByteCount = 0;
            _dma2AddressLoaded = false;
            _dmaNextAddress = 0;
            _dmaNextByteCount = 0;
            _dma2NextAddressLoaded = false;
            _irqState = false;
            _esp.DeviceReset();
            _espDrq = false;
        }

        // ══════════════════════════════════════════════════════════════════
        //  Private methods — DMA gate array
        // ══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Build the DMA CSR value for reads. Includes dynamic bits like IntPending from ESP IRQ state.
        /// </summary>
        // Outside work for the sleeping board: the scheduler first runs the clocks it slept
        // through.
        void Wake() => _wake?.Invoke();

        uint BuildDmaCsr()
        {
            uint csr = _dmaCsr;

            // Bit 0: INT_PEND shows the ESP's interrupt whether INT_EN is set or not. INT_EN only
            // gates the interrupt to the IU (EvaluateInterrupt). SPARCstation-1 Programmer's Model
            // v8.4 p16-17: "INT_PEND ... Set when TC=1 or when external device raises an
            // interrupt"; S4-DMA chapter: "Interrupts from the ESP are visible as INT_PEND in the
            // DMA_CSR. The INT_EN bit is provided to enable or disable the generation of an
            // interrupt to the IU." The SS1+ PROM polls INT_PEND with INT_EN clear after a
            // selection. TC is the other cause (DmaTcInterrupt).
            if (_irqState || DmaTcInterrupt)
                csr |= (uint)SunESPDmaCSRFlags.IntPending;
            else
                csr &= ~(uint)SunESPDmaCSRFlags.IntPending;

            if (_dmaDeviceId == DmaRevisionDma2)
            {
                // D_A_LOADED, and D_DMA_ON: "Reads as 1 when (D_A_LOADED or D_NA_LOADED) AND
                // D_EN_DMA AND NOT (D_ERR_PEND)" (NCR89C100 page 3-29). D_NA_LOADED stays 0:
                // D_EN_NEXT is refused, so D_NEXT_ADDR is never written.
                if (_dma2AddressLoaded)
                    csr |= (uint)SunESPDmaCSRFlags.AddressLoaded;
                if (_dma2NextAddressLoaded)
                    csr |= (uint)SunESPDmaCSRFlags.NextAddressLoaded;
                if (Dma2On)
                    csr |= (uint)SunESPDmaCSRFlags.DmaOn;
            }

            // D_DEV_ID, bits 31:28 (identifies the DMA revision).
            csr |= _dmaDeviceId << 28;

            return csr;
        }

        /// <summary>
        /// Handle DMA CSR write.
        /// </summary>
        void WriteDmaCsr(uint value)
        {
            if (_dmaDeviceId == DmaRevisionDma2)
            {
                WriteDma2Csr(value);
                return;
            }

            // RESET "will generate an external reset signal and reset all DMA interface logic"
            // (S4-DMA chapter 5, page 15): every other bit goes to 0 and RESET "remains at 1, and
            // must be set back to 0 by software to resume operation" (Programmer's Model page 16).
            // Done when the bit goes from 0 to 1, because a word store arrives here byte by byte.
            // What the SCSI chip answers while it is held in reset is not modelled.
            uint reset = (uint)SunESPDmaCSRFlags.Reset;
            if ((value & ~_dmaCsr & reset) != 0)
            {
                _dmaCsr = reset;
                _s4CountExpired = false;
                _s4CountInterrupt = false;
                _esp.DeviceReset();
                // The chip's reset drops its DMA request without raising the change event.
                _espDrq = false;
                EvaluateInterrupt();
                return;
            }

            // FLUSH: "Set to force PACK_CNT and ERR_PEND to zero. Also clears TC and the interrupt
            // TC=1 causes. Always reads as zero" (Programmer's Model page 16).
            if ((value & (uint)SunESPDmaCSRFlags.Flush) != 0)
            {
                _dmaCsr &= ~(uint)(SunESPDmaCSRFlags.ErrorPending | SunESPDmaCSRFlags.TerminalCount);
                _s4CountInterrupt = false;
            }

            // DRAIN has nothing to do: bytes go straight between memory and the SCSI chip, so the
            // pack register is always empty.
            _dmaCsr = (_dmaCsr & ~S4StoredBits) | (value & S4StoredBits);

            // Re-evaluate interrupt after enable change
            EvaluateInterrupt();
        }

        /// <summary>
        /// ESP interrupt state changed.
        /// </summary>
        void Esp_OnInterruptChanged(bool state)
        {
            Logger.Log($"[SunESP] ESP IRQ {(state ? "asserted" : "deasserted")}", Logger.LogLevel.Device);
            _irqState = state;
            EvaluateInterrupt();
        }

        /// <summary>
        /// ESP DMA request changed — record the level and serve it.
        /// </summary>
        void Esp_OnDmaRequestChanged(bool state)
        {
            _espDrq = state;
            ServeDmaRequest();
        }

        /// <summary>
        /// Moves bytes between memory and the ESP FIFO for as long as the ESP holds its DMA
        /// request and the DMA engine is allowed to answer it.
        /// </summary>
        /// <remarks>
        /// The NCR53C90 DMA request is a level: it stays asserted while the FIFO has room (to
        /// the chip) or data (from the chip) and the transfer counter has not reached zero, so
        /// the engine keeps transferring while it is up, not once per rising edge. It is also
        /// served when the engine becomes able to answer a request that is already up (a CSR,
        /// address or byte count write). The bytes move without SBus timing: the transfer rate
        /// (D_FASTER, D_TWO_CYCLE and the default rate) is not modelled. A request raised from
        /// inside a transfer only updates the level; the loop here picks it up.
        /// </remarks>
        void ServeDmaRequest()
        {
            if (_servingDma) return;
            _servingDma = true;
            try
            {
                while (_espDrq && TransferOneDmaByte())
                {
                }
            }
            finally
            {
                _servingDma = false;
            }
        }

        /// <summary>
        /// Moves one byte between memory and the ESP FIFO, when the DMA engine may.
        /// </summary>
        /// <returns>
        /// True when a byte moved; false when the engine is stopped or the access failed.
        /// </returns>
        bool TransferOneDmaByte()
        {
            bool dma2 = _dmaDeviceId == DmaRevisionDma2;
            if (dma2)
            {
                // DMA2 answers the SCSI chip only while D_DMA_ON reads 1 (EN_DMA, ERR_PEND and
                // D_A_LOADED all folded in), and never while D_RESET holds the chip in reset.
                if (!Dma2On || EspHeldInDma2Reset) return false;
            }
            else if (!S4DmaOn)
            {
                return false;
            }

            // Transfer one byte per DRQ. WRITE = 1 is device to memory: S4-DMA "8 WRITE
            // (1 = device to memory)" and NCR89C100 D_WRITE "1 = to memory" (page 3-26).
            if ((_dmaCsr & (uint)SunESPDmaCSRFlags.Write) != 0)
            {
                // Device → memory (DMA read from ESP)
                byte data = _esp.DmaRead();
                if (DmaWrite == null || !DmaWrite(_dmaAddress, data))
                {
                    RaiseMemoryError();
                    return false;
                }
                DmaBytesToMemory++;
            }
            else
            {
                // Memory → device (DMA write to ESP). On a memory error the data
                // "will not be written to the SCSI" (NCR89C100, Memory Errors).
                if (DmaRead == null || !DmaRead(_dmaAddress, out byte data))
                {
                    RaiseMemoryError();
                    return false;
                }
                _esp.DmaWrite(data);
                DmaBytesToDevice++;
            }

            _dmaAddress = dma2
                ? _dmaAddress + 1
                : (_dmaAddress & ~S4AddressCountMask) | ((_dmaAddress + 1) & S4AddressCountMask);
            CountByte();
            return true;
        }

        /// <summary>
        /// Counts one SCSI DMA byte on the byte counter, when EN_CNT (DMA2: D_EN_CNT) enables it.
        /// </summary>
        /// <remarks>
        /// NCR89C100 page 3-31: "the Byte Counter is decremented every time a byte is
        /// transferred between the DMA2 and the SCSI". When D_BCNT goes from 1 to 0, D_TC is set
        /// (page 3-29) and, with D_EN_NEXT clear, "DMA activity between the SCSI and the DMA2
        /// will be stopped and the D_DMA_ON bit will read as 0 until D_ADDR is written": that is
        /// D_A_LOADED being reset by "D_BCNT expiring" (page 3-30). A count loaded as 0 runs
        /// 2^24 bytes, which the 24-bit wrap gives. The S4-DMA sets TC at the same step (5.3, note
        /// **) and locks its counter until it is written again. What it does with a count loaded as
        /// 0 is in no document; it is taken to wrap as in the DMA2.
        /// </remarks>
        void CountByte()
        {
            if ((_dmaCsr & (uint)SunESPDmaCSRFlags.EnableCount) == 0)
            {
                return;
            }
            uint before = _dmaByteCount;
            _dmaByteCount = (before - 1) & ByteCountMask;
            if (before == 1)
            {
                _dmaCsr |= (uint)SunESPDmaCSRFlags.TerminalCount;
                if (_dmaDeviceId != DmaRevisionDma2)
                {
                    _s4CountExpired = true;
                    _s4CountInterrupt = true;
                    EvaluateInterrupt();
                    return;
                }
                _dma2AddressLoaded = false;
                // With D_EN_NEXT and a loaded D_NEXT_ADDR the next address and count take over;
                // without one, DMA stops until D_NEXT_ADDR is written (page 3-30).
                CopyNextAddressWhenDue();
                EvaluateInterrupt();
            }
        }

        /// <summary>
        /// Copies D_NEXT_ADDR and D_NEXT_BCNT into D_ADDR and D_BCNT once D_NA_LOADED is set and
        /// D_A_LOADED is clear (NCR89C100 page 3-30).
        /// </summary>
        /// <remarks>
        /// "When the state is reached where a valid D_NEXT_ADDR has been loaded and the current
        /// D_ADDR has been marked as invalid (D_NA_LOADED = 1 and D_A_LOADED = 0), then the
        /// contents of the D_NEXT_ADDR register are copied to the D_ADDR register", and
        /// "Whenever the D_NEXT_ADDR register is copied into the D_ADDR register, the D_NEXT_BCNT
        /// register is copied into the D_BCNT register at the same time" (page 3-31). A
        /// D_NEXT_BCNT not written since the last copy is copied again: it keeps its value. The
        /// condition is checked wherever one of the two flags changes: a D_NEXT_ADDR write and
        /// D_BCNT expiring. The D-FIFO drain the copy causes is not modelled.
        /// </remarks>
        void CopyNextAddressWhenDue()
        {
            if (!_dma2NextAddressLoaded || _dma2AddressLoaded)
            {
                return;
            }
            _dmaAddress = _dmaNextAddress;
            _dmaByteCount = _dmaNextByteCount;
            _dma2AddressLoaded = true;
            _dma2NextAddressLoaded = false;
        }

        /// <summary>
        /// Handles a D_CSR write on the NCR89C100 DMA2 (pages 3-26 to 3-29).
        /// </summary>
        /// <remarks>
        /// What a write does:
        ///  - D_RESET (bit 7) stays set until written 0. Setting it returns every D_CSR bit and
        ///    D_A_LOADED to 0, resets the SCSI chip and holds it in reset while the bit stays set.
        ///  - D_INVALIDATE (bit 5) resets itself and clears D_ERR_PEND and D_TC.
        ///  - D_SLAVE_ERR (bit 6) is write-1-to-clear. A byte or half-word access to D_CSR,
        ///    D_ADDR or D_BCNT sets it: the bus refuses the access for its width
        ///    (<see cref="SunEspDma2Register"/>) and the DMA window sets the bit.
        ///  - D_TC written 1 clears it only when D_EN_NEXT is set (page 3-29).
        ///  - D_EN_NEXT turns on the next address registers (pages 3-30 and 3-31). D_EN_NEXT
        ///    without D_EN_CNT is "Illegal mode. Do not use" (page 3-28) and throws. Clearing
        ///    either resets D_NA_LOADED, and D_INVALIDATE with D_EN_NEXT resets D_A_LOADED and
        ///    D_NA_LOADED. ASSUMPTION: "D_INVALIDATE and D_EN_NEXT" and the D_TC clear look at
        ///    the D_EN_NEXT the same write leaves in the register; the manual does not say whether
        ///    the value before or after the write counts (Nuget/BUGS.md).
        ///  - D_BURST_SIZE 11 is reserved, and D_TWO_CYCLE with D_FASTER is excluded ("This bit
        ///    should ONLY be set when D_FASTER=0"); both throw.
        /// The burst size, drain-disable, D_DIAG and transfer-rate bits are stored and read back.
        /// What they change, the D-FIFO and the SBus timing, is not modelled: bytes move straight
        /// between memory and the SCSI chip, one per DMA request.
        /// </remarks>
        /// <param name="value">
        /// The value written.
        /// </param>
        void WriteDma2Csr(uint value)
        {
            bool enableNext = (value & (uint)SunESPDmaCSRFlags.EnableNext) != 0;
            if (enableNext && (value & (uint)SunESPDmaCSRFlags.EnableCount) == 0)
            {
                throw new NotSupportedException(
                    $"{Name}: DMA2 D_EN_NEXT set without D_EN_CNT (D_CSR write 0x{value:X8}); the manual calls that mode illegal (page 3-28).");
            }
            if ((value & (uint)SunESPDmaCSRFlags.BurstSize) == (uint)SunESPDmaCSRFlags.BurstSize)
            {
                throw new NotSupportedException(
                    $"{Name}: DMA2 D_BURST_SIZE 11 written (D_CSR write 0x{value:X8}); the manual calls it reserved.");
            }
            uint rate = (uint)(SunESPDmaCSRFlags.TwoCycle | SunESPDmaCSRFlags.Faster);
            if ((value & rate) == rate)
            {
                throw new NotSupportedException(
                    $"{Name}: DMA2 D_TWO_CYCLE and D_FASTER both set (D_CSR write 0x{value:X8}); the manual allows only one.");
            }

            bool resetWasHeld = (_dmaCsr & (uint)SunESPDmaCSRFlags.Reset) != 0;
            bool resetHeld = (value & (uint)SunESPDmaCSRFlags.Reset) != 0;
            if (resetHeld && !resetWasHeld)
            {
                // "All bits in the D_CSR default to 0 on a D_RESET" (page 3-27); "reset all SCSI
                // interface state machines to their idle states, and assert the d_reset output".
                _dmaCsr = 0;
                _dma2AddressLoaded = false;
                _dma2NextAddressLoaded = false;
                _esp.DeviceReset();
                // The chip's reset drops its DMA request without raising the change event.
                _espDrq = false;
            }

            if ((value & (uint)SunESPDmaCSRFlags.Flush) != 0)
            {
                // D_INVALIDATE: "setting this bit causes D_ERR_PEND and D_TC to be reset".
                _dmaCsr &= ~(uint)(SunESPDmaCSRFlags.ErrorPending | SunESPDmaCSRFlags.TerminalCount);
                if (enableNext)
                {
                    // "If D_EN_NEXT = 1, D_A_LOADED and D_NA_LOADED will also be reset".
                    _dma2AddressLoaded = false;
                    _dma2NextAddressLoaded = false;
                }
            }

            if (enableNext && (value & (uint)SunESPDmaCSRFlags.TerminalCount) != 0)
            {
                // "When D_EN_NEXT = 1, D_TC can also be cleared by writing a 1 to it".
                _dmaCsr &= ~(uint)SunESPDmaCSRFlags.TerminalCount;
            }

            if (!enableNext)
            {
                // D_NA_LOADED "is reset by ... D_EN_CNT = 0, D_EN_NEXT = 0" (page 3-30); D_EN_NEXT
                // without D_EN_CNT is refused above, so D_EN_CNT = 0 always comes with this case.
                _dma2NextAddressLoaded = false;
            }

            if ((value & Dma2SlaveErr) != 0)
            {
                _dmaCsr &= ~Dma2SlaveErr;
            }

            _dmaCsr = (_dmaCsr & ~Dma2StoredBits) | (value & Dma2StoredBits);
            EvaluateInterrupt();
        }

        /// <summary>
        /// Throws when a read of SCSI chip register <paramref name="offset"/> reaches a chip that
        /// the DMA2 holds in reset.
        /// </summary>
        /// <param name="offset">
        /// The SCSI chip register.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// Thrown while DMA2 D_RESET is set: the manual says the access completes without error
        /// but transfers no data, and it does not say what the read returns.
        /// </exception>
        void ThrowIfEspReadInDma2Reset(byte offset)
        {
            if (EspHeldInDma2Reset)
            {
                throw new InvalidOperationException(
                    $"{Name}: read of SCSI register {offset} while DMA2 D_RESET holds the chip in reset; the value on the bus is not documented.");
            }
        }

        /// <summary>
        /// A DMA memory access failed: latch ERR_PEND and raise the interrupt if INT_EN is set.
        /// </summary>
        /// <remarks>
        /// NCR89C100 DMA2, Memory Errors: "The D_ERR_PEND bit in the D_CSR is set as soon as
        /// the error is detected, causing the DMA2 to generate an interrupt ... if interrupts
        /// are enabled by D_INT_EN being set." The S4-DMA (S4-DMA 5.3) does the same with
        /// ERR_PEND. The address and byte count are left where they were; neither document
        /// says whether the failed byte advances them.
        /// </remarks>
        void RaiseMemoryError()
        {
            Logger.Log($"[SunESP] DMA memory error at 0x{_dmaAddress:X8}", Logger.LogLevel.Device);
            DmaMemoryErrors++;
            _dmaCsr |= (uint)SunESPDmaCSRFlags.ErrorPending;
            EvaluateInterrupt();
        }

        /// <summary>
        /// Evaluate and propagate interrupt to machine.
        /// IRQ fires when DMA INT_EN is set AND (the ESP has an interrupt OR ERR_PEND is set).
        /// </summary>
        void EvaluateInterrupt()
        {
            bool pending = _irqState || DmaTcInterrupt || (_dmaCsr & (uint)SunESPDmaCSRFlags.ErrorPending) != 0;
            bool asserted = pending && (_dmaCsr & (uint)SunESPDmaCSRFlags.IntEnable) != 0;

            // The board-level IRQ output tracks ESP IRQ gated by DMA INT_EN
            OnInterrupt?.Invoke(asserted);
        }

        // ══════════════════════════════════════════════════════════════════
        //  Nested type — DMA gate array IMemoryDevice surface (Path C)
        // ══════════════════════════════════════════════════════════════════

        /// <summary>
        /// Secondary <c>IMemoryDevice</c> exposing the DMA gate array's three 32-bit registers
        /// at a base address chosen by the host machine. Backed by the parent <see cref="SunESPBoard"/>
        /// so all DMA state stays in a single place.
        /// </summary>
        [Chip(0,
            Name = "S4-DMA",
            Description = "SCSI transfers to memory",
            Manufacturer = "Sun Microsystems",
            PartNumber = "S4-DMA")]
        [ChipRegisterMap(typeof(SunEspS4DmaRegister), RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
        class DmaRegisterWindow : IMemoryDevice, IMovableDevice
        {
            public event AddressesChangedHandler? AddressesChanged;

            readonly SunESPBoard _parent;
            uint _start;
            uint _end;
            ushort _memoryType;

            public DmaRegisterWindow(SunESPBoard parent, uint startAddress, uint length)
            {
                _parent = parent;
                _start = startAddress;
                _end = startAddress + length - 1;
            }

            public string Name { get; set; } = "Sun ESP DMA";
            public string ChipType => "SunESPDMA";
            public bool IsEnabled { get; set; } = true;

            public uint StartAddress => _start;
            public uint EndAddress => _end;
            public uint Size => _end - _start + 1;
            public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

            public bool IsMappedAddress(uint address) => address >= _start && address <= _end;

            public void Reset()
            {
                // DMA state lives on the parent SunESPBoard. The host machine resets the parent
                // (e.g. via the scheduler / chip enumeration); this nested window is a thin
                // view and intentionally a no-op to avoid duplicate resets through the bus.
            }

            public void SetAddressRange(uint startAddress, uint endAddress)
            {
                _start = startAddress;
                _end = endAddress;
                AddressesChanged?.Invoke();
            }

            public byte ReadByte(uint address)
            {
                uint offset = address - _start;
                // Each DMA register is 32 bits, big-endian on Sun.
                uint regBase = offset & ~3u;
                int shift = (3 - (int)(offset & 3)) * 8;
                // A word read arrives as four bytes. INT_PEND is in the last one, and reading it is
                // what takes back the byte counter's interrupt.
                uint value = (offset & 3) == 3 ? _parent.ReadDmaRegister(regBase) : _parent.PeekDmaRegister(regBase);
                return (byte)(value >> shift);
            }

            /// <summary>
            /// Reads a byte for a debugger, without waking the board.
            /// </summary>
            /// <param name="address">
            /// The bus address.
            /// </param>
            /// <returns>
            /// The byte <see cref="ReadByte"/> would return.
            /// </returns>
            public byte PeekByte(uint address)
            {
                uint offset = address - _start;
                return (byte)(_parent.PeekDmaRegister(offset & ~3u) >> ((3 - (int)(offset & 3)) * 8));
            }

            public virtual void WriteByte(uint address, byte value)
            {
                uint offset = address - _start;
                uint regBase = offset & ~3u;
                int shift = (3 - (int)(offset & 3)) * 8;
                // Read-modify-write the 32-bit register so byte-granular writes accumulate.
                // BuildDmaCsr() injects dynamic bits on read; mask those off when assembling the
                // base value to avoid latching them into the writable CSR state.
                uint current;
                if ((SunESPDmaRegister)regBase == SunESPDmaRegister.CSR)
                {
                    current = _parent._dmaCsr;
                }
                else
                {
                    current = _parent.ReadDmaRegister(regBase);
                }
                uint mask = 0xFFu << shift;
                uint updated = (current & ~mask) | ((uint)value << shift);
                _parent.WriteDmaRegister(regBase, updated);
            }
        }

        /// <summary>
        /// The NCR89C100 DMA2 register window: word accesses only (page 3-11), and a refused
        /// access sets D_SLAVE_ERR.
        /// </summary>
        [Chip(0,
            Name = "DMA2 SCSI",
            Description = "SCSI transfers to memory",
            Manufacturer = "NCR",
            PartNumber = "NCR89C100")]
        [ChipRegisterMap(typeof(SunEspDma2Register), RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
        sealed class Dma2RegisterWindow : DmaRegisterWindow, IWrongWidthAccessDevice
        {
            readonly SunESPBoard _owner;
            uint _pendingWord;
            uint _pendingOffset;
            int _pendingBytes;

            public Dma2RegisterWindow(SunESPBoard parent, uint startAddress, uint length)
                : base(parent, startAddress, length)
            {
                _owner = parent;
            }

            // Only a whole word reaches these registers (the width rule refuses anything else),
            // and the bus hands it over as four bytes in rising address order. The register is
            // written once, with the whole word: a byte-at-a-time read-modify-write would show
            // the register a value the CPU never wrote (the new top byte over the old low bytes).
            public override void WriteByte(uint address, byte value)
            {
                uint offset = address - StartAddress;
                int lane = (int)(offset & 3);
                if (lane != _pendingBytes || (lane != 0 && (offset & ~3u) != _pendingOffset))
                {
                    throw new InvalidOperationException(
                        $"DMA2 register window: byte {lane} of the word at offset 0x{offset & ~3u:X} arrived out of order; " +
                        "only a whole word store in rising byte order can reach a DMA2 register.");
                }
                _pendingOffset = offset & ~3u;
                _pendingWord = (_pendingWord << 8) | value;
                _pendingBytes++;
                if (_pendingBytes == 4)
                {
                    uint word = _pendingWord;
                    _pendingBytes = 0;
                    _pendingWord = 0;
                    _owner.WriteDmaRegister(_pendingOffset, word);
                }
            }

            // The access moved no data; what the CPU sees (the error acknowledge) is the
            // machine's part.
            public void OnWrongWidthAccess(uint address, int widthBytes, bool isWrite) => _owner._dmaCsr |= Dma2SlaveErr;
        }
    }
}

// ─────────────────────────────────────────────────────────────────────────
// Known limitations / legacy preservation notes
// ─────────────────────────────────────────────────────────────────────────
//
// 1. Inherits ChipBase + IMemoryDevice + ISCSIHostAdapter — the legacy
//    base classes IOMemoryBase / DeviceControllerBase /
//    IStorageCallbackReceiver from Emulated.HW.Common don't have NuGet
//    equivalents and the new ChipBase + IMemoryDevice surface fully
//    replaces them.
//
// 2. DMA model is the legacy callback delegate pattern (DmaRead /
//    DmaWrite), NOT a secondary IMemoryDevice "DVMA buffer" window.
//    Sun-3x/SS ESP DMA reaches into system RAM by physical address; there
//    is no on-board DMA buffer to expose as a separate memory-mapped
//    region. This mirrors Sun3SIBoard.
//
// 3. The legacy SunESPBoard.Read(uint)/Write(uint) overrides were stubs —
//    they returned 0xFF and discarded writes (lines 222-237 of the
//    legacy file). The legacy Sun-4 machine routed reads/writes through
//    those stubs, so the memory-mapped surface was effectively
//    unimplemented on master. This port now provides a proper
//    IMemoryDevice surface for the ESP register window with 4-byte
//    stride decode (upper byte lane only), and exposes the DMA gate
//    array as a separate IMemoryDevice via the DmaRegisters property.
//    The host machine attaches each window independently because they
//    live at non-contiguous bus addresses on every real Sun board (ESP
//    0x66000000 / DMA 0x66001000 on Sun-3x/80; ESP 0x08800000 / DMA
//    0x08400000 on SPARCstation). This is a legacy bug preserved by the
//    typed API (ReadEspRegister/WriteEspRegister/ReadDmaRegister/
//    WriteDmaRegister), which is what the legacy unit tests used to
//    exercise the board directly.
//
// 4. Storage wiring moves from four BlockRead/BlockWrite/IsMounted/
//    DeviceInfo callbacks to a single ISCSIStorageBackend property —
//    same shape as Sun3SIBoard.
//
// 5. The legacy InterruptAck override (which directly invoked
//    OnInterrupt(false) and toggled _irqState) is dropped — the new
//    consumer pattern is for the host IRQ source to track its own
//    acknowledge state. OnInterrupt is the only host-side signal.
//
// 6. Tick() is scheduler-driven (ISchedulableDevice / ChipBase). The
//    machine registers the board via MachineBuilder.RegisterScheduled-
//    Chip or by enabling the device scheduler. No manual ticking from
//    the machine class is required.
//
// 7. The board exposes Bus (the SCSIBus) so the host machine can attach
//    target devices via the standard Buses.SCSI / Devices.SCSI factory
//    pattern in addition to (or instead of) the convenience
//    CreateSCSIDevice helpers.
