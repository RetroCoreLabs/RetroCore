//
// SPDX-License-Identifier: BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/ncr5380.cpp
//   license:BSD-3-Clause, copyright-holders:Patrick Mackinlay
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/ncr5380.h
//   license:BSD-3-Clause, copyright-holders:Patrick Mackinlay
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//
//

#define DEBUG_DETAIL

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Common;

// Ported from
//	https://github.com/mamedev/mame/blob/master/src/devices/machine/ncr5380.cpp
//	https://github.com/mamedev/mame/blob/master/src/devices/machine/ncr5380.h


#region SCSI Documentation

/*

******* NCR 5380 DETAILS *****************

The NCR 5380 SCSI interface device is a 40 pin NMOS device designed to accommodate the Small  Computer Systems Interface (SCSI) as defined by the  ANSI X3T9.2 committee.
The NCR 5380 operates in both the initiator and target roles and can therefore be used in host adapter, host port and formatter designs.
This device supports arbitration, including reselection.
Special high-current open collector output drivers, capable of sinking 48mA at 0.5V, allow for direct connection to the SCSI bus.
Differential pair operation is  supported using a 48 pin version of this part, designated the NCR 5381 (refer to Appendix A4).

The NCR 5380 communicates with the system microprocessor as a peripheral device.
The chip is controlled by reading and writing several internal registers which may be addressed as standard or memory mapped I/O.
Minimal processor intervention is required for DMA transfers because the 5380 controls  the necessary handshake signals.

The NCR 5380 interrupts the MPU when it detects a bus condition that requires attention.
Normal and block mode DMA is provided to match many popular DMA controllers.

SCSI INTERFACE
* Asynchronous, interface to 1.5 MBPS
* Supports initiator and target roles
* Parity generation wi optional checking
* Supports arbitration
* Direct control of all bus signals
* High current outputs drive SCSI bus directly

MPU INTERFACE
* Memory or I/O mapped interface
* DMA or programmed I/O
* Normal or block mode DMA
* Optional MPU interrupts

******** References ******************

MAME doc for SCSI
	https://docs.mamedev.org/techspecs/nscsi.html
	https://github.com/mamedev/mame/blob/master/docs/source/techspecs/nscsi.rst

MAME source code for emulating the device (BSD-3-Clause)
	https://github.com/mamedev/mame/blob/master/src/devices/machine/ncr5380.cpp
    https://github.com/mamedev/mame/blob/master/src/devices/machine/ncr5380.h
	https://github.com/mamedev/mame/blob/master/src/devices/machine/nscsi_bus.h

NCR 5380
	First generation (NCR 5380) SCSI devices are register oriented and require processor intervention to make the most fundamental protocol decisions.
    Users like the flexibility of these devices because the low-level firmware interface provides specific real time information about the SCSI bus and improved testability of the SCSI device.
    This generation of devices typically requires more than 4,000 lines of code to specify a SCSI-1 device implementation.

	NCR 5380 Interface Chip Design Manual
	https://cdn.hackaday.io/files/18974811783616/NCR_5380_SCSI_Interface_Chip_Design_Manual_May85.pdf
	https://archive.org/details/bitsavers_ncrscsiNCRipDesignManualMay85_3133850

	SCSI Engineering Notebook
	https://bitsavers.org/components/ncr_symbios/scsi/NCR_SCSI_Engineering_Notebook_1985.pdf

	SCSI Draft spec SCSI-2
	https://www.staff.uni-mainz.de/tacke/scsi/SCSI2.html


BUS DESCRIPTION
===============

Commmunication on the SCSI bus is allowed between only two SCSI devices at any given time.
There is a maximm of eight SCSI devices. They can be any combination of initiators and targets.

When two SCSI devices communicate on the SCSI bus, one acts as an initiator and the other acts as a target.
The initiator originates an operation and the target performs the operation.

SCSI bus signals (HW)
=====================

There are 18 signals. There are nine control signals and nine data signals.

* BSY - busy           — bus is being used.
* SEL - select         — initiator selects target / target reselects initiator.
* C/D - control/data   — true means control (command/status/message), not data.
* I/O - input/output   — true = input to initiator (target → initiator).
* MSG - message        — driven by target during message phase.
* REQ - request        — target asks for REQ/ACK handshake.
* ACK - acknowledge    — initiator acknowledges handshake.
* ATN - attention      — initiator wants to send a message.
* RST - reset          — wired-OR reset condition.
* DB(0-7), DB(P)       — eight data bits + odd parity.

 */
#endregion
namespace RetroCore.Chips.Ncr.SCSI.NCR5380
{
    /// <summary>
    /// Raised when the NCR 5380 IRQ output line changes state. The host wires this
    /// to the CPU interrupt input — true = asserted, false = released.
    /// </summary>
    /// <param name="asserted">New IRQ pin state.</param>
    public delegate void Ncr5380InterruptChanged(bool asserted);

    /// <summary>
    /// Raised when the NCR 5380 DRQ (DMA Request) output line changes state.
    /// The host's pseudo-DMA glue reads this to decide when to feed/drain bytes.
    /// </summary>
    /// <param name="asserted">New DRQ pin state.</param>
    public delegate void Ncr5380DataRequestChanged(bool asserted);

    /// <summary>
    /// Raised when the initiator successfully selects a SCSI target.
    /// </summary>
    /// <param name="targetId">SCSI ID (0-7) of the selected target.</param>
    public delegate void Ncr5380TargetSelected(int targetId);

    /// <summary>
    /// Raised when a complete CDB (command descriptor block) has been received
    /// from the initiator during the COMMAND phase, before the chip dispatches
    /// it to the attached <see cref="INcr5380Target"/>. Hosts may snoop this
    /// for tracing or extended SCSI-command handling.
    /// </summary>
    /// <param name="targetId">SCSI ID the command is addressed to.</param>
    /// <param name="cdb">The 6-byte command descriptor block.</param>
    public delegate void Ncr5380CommandPhase(int targetId, ReadOnlySpan<byte> cdb);

    /// <summary>
    /// Holds the chip-side register file plus the cached SCSI bus snapshot.
    /// </summary>
    internal class Registers
    {
        // Registers
        internal byte odata;
        internal icmd_mask icmd;
        internal mode_mask mode;
        internal tcmd_mask tcmd;
        internal bas_mask bas;
        internal byte idata;
        internal byte ser;

        // timer tick handling
        internal bool timerEnabled;
        internal int timerTicks;

        // State machine
        internal State state;

        // line state
        internal SCSIControl scsi_ctrl;
        internal bool IrqState;
        internal bool DrqState;

        internal bool has_lbs;

        internal void Clear()
        {
            IrqState = false;
            DrqState = false;
            DeviceReset();

            timerEnabled = false;
        }

        internal void DeviceReset()
        {
            state = State.IDLE;

            odata = 0;
            icmd = 0;
            mode = 0;
            tcmd = 0;
            bas = 0;
            idata = 0;
            ser = 0;

            timerEnabled = false;
            timerTicks = 0;
        }

        /// <summary>
        /// Fire the state machine immediately (0 ticks delay).
        /// Used by register writes that trigger DMA/arbitration.
        /// </summary>
        internal void AdjustTimer(int nsdelay)
        {
            timerEnabled = true;
            timerTicks = nsdelay; // all current callers pass 0
        }

        /// <summary>
        /// Set timer with pre-calculated clock ticks (from CalcTimeToTicks).
        /// Used by ExecuteTimerTick for nonzero delays from state_step().
        /// </summary>
        internal void AdjustTimerTicks(int ticks)
        {
            timerEnabled = true;
            timerTicks = ticks;
        }

        internal void DisableTimer()
        {
            timerEnabled = false;
        }
    }

    /// <summary>
    /// NCR 5380 SCSI Bus Interface Controller.
    /// </summary>
    /// <remarks>
    /// 8 byte-wide registers (R0..R7) with read/write semantics that differ per
    /// register. The chip drives nine SCSI control signals (BSY/SEL/REQ/ACK/ATN/
    /// RST/MSG/CD/IO) plus the 8-bit data bus, exposing IRQ and DRQ output
    /// lines to the host. Used by the Apple Macintosh Plus/SE/SE-30/II family,
    /// the Sun-3 onboard SCSI option, and many other 1985-era systems.
    ///
    /// Targets plug in via <see cref="INcr5380Target"/>; the chip handles the
    /// arbitration and REQ/ACK handshake internally. A small bus inside the chip
    /// takes the place of <c>SCSIBus</c>/<c>SCSIDevice</c>, which
    /// <c>NCR5380SCSI</c> uses. They are not used here.
    /// </remarks>
    [Chip(0,
        Name = "NCR 5380",
        Description = "SCSI Bus Interface Controller — 8 registers, arbitration, pseudo-DMA, IRQ/DRQ output",
        Manufacturer = "NCR Corporation",
        PartNumber = "NCR5380",
        Year = 1985)]
    [ChipRegisterMap(typeof(Ncr5380Register))]
    public class NCR5380 : ChipBase, IMemoryDevice
    {
        readonly Registers regs;

        /// <summary>Runtime-configurable trace verbosity. Change without recompiling.</summary>
        public NCR5380Trace Trace { get; set; } = NCR5380Trace.Default;

        /// <summary>
        /// Raised when the IRQ line changes state. Wire to the CPU interrupt input.
        /// </summary>
        public event Ncr5380InterruptChanged? OnInterruptChanged;

        /// <summary>
        /// Raised when the DRQ line changes state. The host pseudo-DMA glue
        /// uses this to decide when to feed/drain bytes via <see cref="dma_r"/>
        /// and <see cref="dma_w"/>.
        /// </summary>
        public event Ncr5380DataRequestChanged? OnDataRequest;

        /// <summary>Raised when an initiator-driven selection picks a target.</summary>
        public event Ncr5380TargetSelected? OnTargetSelected;

        /// <summary>Raised when a complete 6-byte CDB has been received in COMMAND phase.</summary>
        public event Ncr5380CommandPhase? OnCommandPhase;

        // Mini in-chip SCSI bus state, in place of a SCSIBus.
        // The chip plays the initiator role; the currently selected target is
        // logically the only other device on the bus.
        SCSIControl _busCtrl;
        byte _busData;

        // Target table (SCSI IDs 0..7).
        readonly INcr5380Target?[] _targets = new INcr5380Target?[8];

        // The currently selected target during a transaction (null when idle).
        INcr5380Target? _selected;

        // CDB capture during COMMAND phase (6 bytes for group-0 commands).
        readonly byte[] _cdb = new byte[6];
        int _cdbCount;

        // Address mapping
        uint _startAddress;
        uint _endAddress;
        ushort _memoryType;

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

        /// <summary>True when MR.DMA (MODE_DMA) is currently set.</summary>
        public bool IsDmaModeActive => regs.mode.HasFlag(mode_mask.MODE_DMA);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        void TraceLog(NCR5380Trace category, string message)
        {
            if (TraceOn(category)) Logger.Log($"{Name}: {message}", Logger.LogLevel.Device);
        }

        /// <summary>
        /// True when a trace line of <paramref name="category"/> would be written: the category is
        /// switched on in <see cref="Trace"/> AND the log takes device-level lines. Every call site
        /// that builds its text with interpolation asks this first, so the text is never built for
        /// a line nobody writes.
        /// </summary>
        /// <param name="category">
        /// The trace category.
        /// </param>
        /// <returns>
        /// True when the line would reach the log.
        /// </returns>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private bool TraceOn(NCR5380Trace category)
        {
            return (Trace & category) != 0 && Logger.IsLogEnabled(Logger.LogLevel.Device);
        }

        /// <summary>
        /// Construct a new NCR 5380 controller.
        /// </summary>
        /// <remarks>
        /// The chip occupies an 8-byte register window (R0..R7). Pass
        /// <paramref name="startAddress"/> to place the window on the host
        /// SystemBus; the default value of 0 is fine for unit tests that
        /// mount the chip standalone. The host then attaches via
        /// <c>bus.AttachMemoryDevice(scsi)</c> and the chip self-reports
        /// its address range through <see cref="StartAddress"/> /
        /// <see cref="EndAddress"/>.
        /// </remarks>
        /// <param name="startAddress">First address of the 8-byte register window.</param>
        /// <param name="name">Diagnostic instance name shown in logs / UI.</param>
        public NCR5380(uint startAddress = 0, string name = "NCR5380")
        {
            Name = name;
            regs = new Registers();
            regs.Clear();
            _startAddress = startAddress;
            _endAddress = startAddress + Window - 1;
        }

        /// <summary>
        /// Constructor without a base address. Equivalent to
        /// <c>new NCR5380(0, name)</c>.
        /// </summary>
        /// <param name="name">Diagnostic instance name shown in logs / UI.</param>
        public NCR5380(string name) : this(0, name) { }

        /// <summary>Width of the chip's register window in bytes.</summary>
        public const uint Window = 8;

        /// <summary>
        /// Configure the address window owned by this chip. Called by the host
        /// machine after attaching the chip to its SystemBus.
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
        /// Plug a SCSI target into the chip. The target's <see cref="INcr5380Target.TargetId"/>
        /// must be unique within 0..7. Replaces any existing target at that ID.
        /// </summary>
        /// <param name="target">Target to attach.</param>
        public void AttachTarget(INcr5380Target target)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            int id = target.TargetId;
            if (id < 0 || id >= _targets.Length)
                throw new ArgumentOutOfRangeException(nameof(target), $"TargetId {id} out of range 0..7");
            _targets[id] = target;
        }

        /// <summary>
        /// Detach the target plugged in at the given SCSI ID. No-op if the slot is empty.
        /// </summary>
        /// <param name="targetId">SCSI ID (0-7) to remove.</param>
        public void DetachTarget(int targetId)
        {
            if (targetId < 0 || targetId >= _targets.Length) return;
            _targets[targetId] = null;
        }

        /// <summary>
        /// Returns the target attached at <paramref name="targetId"/>, or null
        /// when nothing is plugged in there. Mainly intended for diagnostics.
        /// </summary>
        public INcr5380Target? GetTarget(int targetId)
        {
            if (targetId < 0 || targetId >= _targets.Length) return null;
            return _targets[targetId];
        }

        /// <inheritdoc/>
        public override void Tick()
        {
            if (regs.timerEnabled)
            {
                if (regs.timerTicks <= 0)
                {
                    regs.timerEnabled = false;
                    ExecuteTimerTick();
                }
                else
                    regs.timerTicks--;
            }
        }

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            // 8 registers, low 3 bits = register select. Host glue may decode
            // higher bits (e.g. Mac Plus uses (addr>>3)&7); we expose the simple
            // case — host translates for funky decodes before calling us.
            byte reg = (byte)((address - _startAddress) & 0x7);
            return ReadRegister(reg);
        }

        /// <summary>
        /// Debug-safe read used by the Cli chip browser. Returns the same value
        /// <see cref="ReadByte"/> would, but does not clear parity/busy errors or
        /// de-assert IRQ when register 7 (Reset Parity/Interrupts) is read.
        /// </summary>
        /// <param name="address">Full bus address.</param>
        /// <returns>Register byte, side-effect free.</returns>
        public override byte PeekByte(uint address)
        {
            byte reg = (byte)((address - _startAddress) & 0x7);
            return ReadRegister(reg, peek: true);
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            byte reg = (byte)((address - _startAddress) & 0x7);
            WriteRegister(reg, value);
        }

        /// <summary>
        /// Read NCR 5380 register by index (0..7). Exposed in addition to
        /// <see cref="ReadByte"/> for hosts whose decode logic is independent
        /// of the chip's address window.
        /// </summary>
        /// <param name="reg">Register index 0..7.</param>
        /// <returns>Register byte value.</returns>
        public byte ReadRegister(byte reg) => ReadRegister(reg, peek: false);

        /// <summary>
        /// Read NCR 5380 register by index, optionally side-effect-free. When
        /// <paramref name="peek"/> is true the register-7 read does not clear the
        /// parity/busy-error flags or de-assert IRQ.
        /// </summary>
        /// <param name="reg">Register index 0..7.</param>
        /// <param name="peek">True for a debug-safe read.</param>
        /// <returns>Register byte value.</returns>
        public byte ReadRegister(byte reg, bool peek)
        {
            byte retval = 0;
            SCSIControl ctrl;
            RegistersRead5380 rr = (RegistersRead5380)(reg & 0x7);

            switch (rr)
            {
                case RegistersRead5380.CurrentData:
                    retval = _busData;
                    break;
                case RegistersRead5380.InitiatorCommand:
                    retval = (byte)regs.icmd;
                    break;
                case RegistersRead5380.Mode:
                    retval = (byte)regs.mode;
                    break;
                case RegistersRead5380.TargetCommand:
                    retval = (byte)regs.tcmd;
                    break;
                case RegistersRead5380.CurrentSCSIBusStatus:
                    ctrl = _busCtrl;
                    csstat_mask stat = 0;

                    stat =
                        (ctrl.HasFlag(SCSIControl.S_RST) ? stat |= csstat_mask.ST_RST : 0) |
                        (ctrl.HasFlag(SCSIControl.S_BSY) ? stat |= csstat_mask.ST_BSY : 0) |
                        (ctrl.HasFlag(SCSIControl.S_REQ) ? stat |= csstat_mask.ST_REQ : 0) |
                        (ctrl.HasFlag(SCSIControl.S_MSG) ? stat |= csstat_mask.ST_MSG : 0) |
                        (ctrl.HasFlag(SCSIControl.S_CTL) ? stat |= csstat_mask.ST_CD : 0) |
                        (ctrl.HasFlag(SCSIControl.S_INP) ? stat |= csstat_mask.ST_IO : 0) |
                        (ctrl.HasFlag(SCSIControl.S_SEL) ? stat |= csstat_mask.ST_SEL : 0);

                    retval = (byte)stat;
                    break;
                case RegistersRead5380.BusAndStatus:
                    ctrl = _busCtrl;

                    // Check for bits in a mask..
                    uint pmask = (uint)ctrl;
                    pmask &= (uint)(SCSIControl.S_PHASE_MASK);

                    uint tmask = (uint)regs.tcmd;
                    tmask &= (uint)(tcmd_mask.TC_PHASE);

                    // Set bits for bus status return value
                    bas_mask bas_data = regs.bas;
                    // The PHASE MATCH bit says whether MSG, C/D and I/O match the lower three bits of the
                    // Target Command Register (NCR 5380-53C80 Design Manual, page 16, section 6.7, bit 3).
                    // So all three must be equal; an AND would also match phases that share a bit
                    // (STATUS has I/O and C/D, DATA IN has I/O only).
                    if (pmask == tmask)
                        bas_data |= bas_mask.BAS_PHASEMATCH;

                    if (ctrl.HasFlag(SCSIControl.S_ATN))
                        bas_data |= bas_mask.BAS_ATN;

                    if (ctrl.HasFlag(SCSIControl.S_ACK))
                        bas_data |= bas_mask.BAS_ACK;

                    retval = (byte)bas_data;
                    break;

                case RegistersRead5380.InputData:
                    retval = regs.idata;
                    break;

                case RegistersRead5380.ResetParityInterrupts:
                    if (!peek)
                    {
                        regs.bas &= ~(bas_mask.BAS_PARITYERROR | bas_mask.BAS_BUSYERROR);
                        set_irq(false);
                    }
                    retval = 0;
                    break;
                default:
                    break;
            }

#if DEBUG_DETAIL
            if (TraceOn(NCR5380Trace.Registers)) TraceLog(NCR5380Trace.Registers, $"Reading from {rr} value 0x{retval:X2}");
#endif

            return retval;
        }

        /// <summary>
        /// Write NCR 5380 register by index (0..7).
        /// </summary>
        /// <param name="reg">Register index 0..7.</param>
        /// <param name="data">Byte value to write.</param>
        public void WriteRegister(byte reg, byte data)
        {
            RegistersWrite5380 wr = (RegistersWrite5380)(reg & 0x7);

#if DEBUG_DETAIL
            if (TraceOn(NCR5380Trace.Registers)) TraceLog(NCR5380Trace.Registers, $"Write to {wr} value 0x{data:X2}");
#endif

            switch (wr)
            {
                case RegistersWrite5380.OutputData:
                    // drive scsi data
                    if (regs.icmd.HasFlag(icmd_mask.IC_DBUS))
                        scsi_data_w(data);

                    regs.odata = data;
                    break;
                case RegistersWrite5380.InitiatorCommand:
                    InitiatorCommandWrite(data);
                    break;
                case RegistersWrite5380.Mode:
                    ModeWrite(data);
                    break;
                case RegistersWrite5380.TargetCommand:
                    if (regs.has_lbs)
                    {
                        // not sure if this masking is really necessary..
                        byte mask = (byte)tcmd_mask.TC_LBS;
                        mask = (byte)~mask;

                        // Set TC_LBS flag
                        regs.tcmd = (regs.tcmd & tcmd_mask.TC_LBS) | (tcmd_mask)(data & mask);
                    }
                    else
                        regs.tcmd = (tcmd_mask)data;
                    break;
                case RegistersWrite5380.SelectEnable:
                    regs.ser = data;
                    break;
                case RegistersWrite5380.StartDMASend:
                    //sds_w
                    if (regs.mode.HasFlag(mode_mask.MODE_DMA))
                    {
                        regs.state = State.DMA_OUT_DRQ;
                        regs.AdjustTimer(0); // Fire immediately — same as sdir_w
                    }
                    break;
                case RegistersWrite5380.StartDMATargetReceive:
                    // sdtr_w
                    // nop ?
                    break;
                case RegistersWrite5380.StartDMAInitiatorReceive:
                    // sdir_w
                    if (TraceOn(NCR5380Trace.Registers)) TraceLog(NCR5380Trace.Registers, $"sdir_w 0x{data:X2}");

                    if (regs.mode.HasFlag(mode_mask.MODE_DMA) && !(regs.mode.HasFlag(mode_mask.MODE_TARGET)))
                    {
                        regs.state = State.DMA_IN_REQ;
                        regs.AdjustTimer(0);
                    }
                    break;
                default:
                    break;
            }
        }

        void ModeWrite(byte data)
        {
            if (TraceOn(NCR5380Trace.Registers)) TraceLog(NCR5380Trace.Registers, $"Mode Write 0x{data:X2}");

            mode_mask mData = (mode_mask)data;

            if (!(mData.HasFlag(mode_mask.MODE_BSYIRQ)))
                regs.bas &= ~bas_mask.BAS_BUSYERROR;

            // disable dma
            if ((regs.mode.HasFlag(mode_mask.MODE_DMA)) && !(mData.HasFlag(mode_mask.MODE_DMA)))
            {
                regs.state = State.IDLE;
                regs.timerEnabled = false;

                regs.bas &= ~bas_mask.BAS_ENDOFDMA;

                if (regs.has_lbs)
                    regs.tcmd &= ~tcmd_mask.TC_LBS;

                set_drq(false);

                // clear ACK
                BusControlWrite(0, SCSIControl.S_ACK);
            }

            // start/stop arbitration
            mode_mask dataX = regs.mode ^ mData;

            if (dataX.HasFlag(mode_mask.MODE_ARBITRATE))
            {
                if (mData.HasFlag(mode_mask.MODE_ARBITRATE))
                {
                    // start arbitration
                    regs.icmd &= ~icmd_mask.IC_LA;
                    regs.state = State.ARB_BUS_FREE;
                    regs.AdjustTimer(0);
                }
                else
                {
                    // stop arbitration
                    regs.state = State.IDLE;
                    regs.icmd &= ~(icmd_mask.IC_AIP | icmd_mask.IC_LA);
                }
            }

            regs.mode = (mode_mask)data;
        }

        void InitiatorCommandWrite(byte data)
        {
            if (TraceOn(NCR5380Trace.Registers)) TraceLog(NCR5380Trace.Registers, $"InitiatorCommandWrite 0x{data:X2}");

            icmd_mask iData = (icmd_mask)data;
            if (iData.HasFlag(icmd_mask.IC_RST))
            {
                TraceLog(NCR5380Trace.Phases, "scsi reset issued");

                Reset();
                BusControlWrite(SCSIControl.S_RST, SCSIControl.S_RST);
                set_irq(true);
            }
            else
            {
                // drive scsi data
                icmd_mask dataX = iData ^ regs.icmd;
                if (dataX.HasFlag(icmd_mask.IC_DBUS))
                    scsi_data_w(iData.HasFlag(icmd_mask.IC_DBUS) ? regs.odata : (byte)0);

                // check for control line changes
                icmd_mask m1 = iData & icmd_mask.IC_PHASE;
                icmd_mask m2 = regs.icmd & icmd_mask.IC_PHASE;

                if (((byte)m1 ^ (byte)m2) != 0)
                {
                    SCSIControl mask = (regs.mode.HasFlag(mode_mask.MODE_TARGET)) ?
                        (SCSIControl.S_RST | SCSIControl.S_BSY | SCSIControl.S_SEL) :
                        (SCSIControl.S_RST | SCSIControl.S_BSY | SCSIControl.S_SEL | SCSIControl.S_ACK | SCSIControl.S_ATN);

                    SCSIControl ctrl = 0;

                    ctrl =
                        (iData.HasFlag(icmd_mask.IC_RST) ? SCSIControl.S_RST : 0) |
                        (iData.HasFlag(icmd_mask.IC_ACK) ? SCSIControl.S_ACK : 0) |
                        (iData.HasFlag(icmd_mask.IC_BSY) ? SCSIControl.S_BSY : 0) |
                        (iData.HasFlag(icmd_mask.IC_SEL) ? SCSIControl.S_SEL : 0) |
                        (iData.HasFlag(icmd_mask.IC_ATN) ? SCSIControl.S_ATN : 0);

                    if (TraceOn(NCR5380Trace.BusSignals)) TraceLog(NCR5380Trace.BusSignals, $"changing control lines 0x{(uint)ctrl:X4}");

                    BusControlWrite(ctrl, mask);

                    // Selection: SEL asserted with BSY released — pick a target if its ID
                    // bit is set on the data bus (excluding our own initiator ID, which is
                    // typically 7). NCR5380SCSI leaves this to the SCSI bus; here the chip
                    // itself selects, from the target table.
                    if (iData.HasFlag(icmd_mask.IC_SEL) && !iData.HasFlag(icmd_mask.IC_BSY))
                        TrySelectTarget();
                }
            }
            regs.icmd = (regs.icmd & ~icmd_mask.IC_WRITE) | (iData & icmd_mask.IC_WRITE);
        }

        // -- Selection / CDB dispatch ------------------------------------------------

        /// <summary>
        /// Attempt to select a target based on the bits asserted on the data bus.
        /// On success, raises BSY (target answers), fires <see cref="OnTargetSelected"/>,
        /// and moves the bus into COMMAND phase. On failure (no target), raises a
        /// busy-error IRQ when MODE_BSYIRQ is set so the host driver can time out.
        /// </summary>
        void TrySelectTarget()
        {
            // Initiator's own ID bit is the high bit (typically 0x80 for ID 7).
            byte idMask = regs.odata;
            int picked = -1;
            for (int i = 0; i < _targets.Length; i++)
            {
                if (((idMask >> i) & 1) == 0) continue;
                if (_targets[i] == null) continue;
                // Skip the initiator's own ID — initiator wouldn't address itself.
                if (i == 7 && (idMask & 0x80) != 0 && _selected == null && _targets[i] == null) continue;
                picked = i;
                break;
            }

            if (picked < 0)
            {
                if (TraceOn(NCR5380Trace.Phases)) TraceLog(NCR5380Trace.Phases, $"selection: no target for mask 0x{idMask:X2}");
                if (regs.mode.HasFlag(mode_mask.MODE_BSYIRQ))
                {
                    regs.bas |= bas_mask.BAS_BUSYERROR;
                    set_irq(true);
                }
                return;
            }

            _selected = _targets[picked];
            if (TraceOn(NCR5380Trace.Phases)) TraceLog(NCR5380Trace.Phases, $"selection: target {picked} answered");
            // Target raises BSY in response to selection.
            BusControlWrite(SCSIControl.S_BSY, SCSIControl.S_BSY);
            // Move into COMMAND phase: C/D high, I/O low, MSG low.
            BusControlWrite(SCSIControl.S_CTL, SCSIControl.S_PHASE_MASK);
            _cdbCount = 0;
            if (OnTargetSelected != null)
                OnTargetSelected(picked);
        }

        /// <summary>
        /// Push one CDB byte into the in-progress command buffer. When 6 bytes
        /// have been collected (all group-0 commands), the CDB is dispatched
        /// to the selected target.
        /// </summary>
        /// <param name="b">Command byte from initiator.</param>
        public void PushCommandByte(byte b)
        {
            if (_selected == null || _cdbCount >= _cdb.Length) return;
            _cdb[_cdbCount++] = b;
            if (_cdbCount == 6)
            {
                if (OnCommandPhase != null)
                    OnCommandPhase(_selected.TargetId, _cdb);
                DispatchCdb();
            }
        }

        /// <summary>
        /// Dispatch the captured 6-byte CDB to the selected target.
        /// Recognises a small subset (TEST UNIT READY, REQUEST SENSE, INQUIRY,
        /// READ(6), WRITE(6)). Anything else returns CHECK CONDITION.
        /// </summary>
        void DispatchCdb()
        {
            if (_selected == null) return;
            byte op = _cdb[0];
            switch (op)
            {
                case 0x00: // TEST UNIT READY
                    SetStatusPhase(_selected.IsReady ? (byte)0x00 : (byte)0x02);
                    break;
                case 0x03: // REQUEST SENSE
                    // Minimal sense data: byte 0=0x70 valid+current, rest zero.
                    SetDataInPhase();
                    regs.idata = 0x70;
                    break;
                case 0x08: // READ(6)
                {
                    uint lba = (uint)(((_cdb[1] & 0x1f) << 16) | (_cdb[2] << 8) | _cdb[3]);
                    Span<byte> tmp = stackalloc byte[1];
                    bool ok = _selected.ReadBlock(lba, tmp);
                    if (ok) regs.idata = tmp[0];
                    SetDataInPhase();
                }
                break;
                case 0x0A: // WRITE(6)
                    SetDataOutPhase();
                    break;
                case 0x12: // INQUIRY
                    regs.idata = _selected.InquiryByte(0);
                    SetDataInPhase();
                    break;
                default:
                    SetStatusPhase(0x02); // CHECK CONDITION
                    break;
            }
            _cdbCount = 0;
        }

        void SetDataInPhase()
        {
            BusControlWrite(SCSIControl.S_INP, SCSIControl.S_PHASE_MASK);
        }

        void SetDataOutPhase()
        {
            BusControlWrite(0, SCSIControl.S_PHASE_MASK);
        }

        void SetStatusPhase(byte status)
        {
            regs.idata = status;
            BusControlWrite(SCSIControl.S_CTL | SCSIControl.S_INP, SCSIControl.S_PHASE_MASK);
        }

        // -- Timer-driven state machine ---------------------------------------------

        void ExecuteTimerTick()
        {
            // step state machine — returns delay in nanoseconds, or -1 for stall
            int delay_ns = state_step();

            // check for data stall
            if (delay_ns < 0)
                return;

            // repeat until idle
            if (regs.state != State.IDLE)
            {
                // Every delay in nanoseconds becomes one tick here: the
                // host scheduler decides the actual chip clock. Tests can pump
                // Tick() repeatedly to drain any pending state.
                int ticks = (delay_ns == 0) ? 0 : 1;
                regs.AdjustTimerTicks(ticks);
            }
        }

        int state_step()
        {
            SCSIControl ctrl = _busCtrl;
            int delay = 0;

            switch (regs.state)
            {
                case State.IDLE:
                    break;

                case State.ARB_BUS_FREE:
                    if (((uint)ctrl & (uint)(SCSIControl.S_SEL | SCSIControl.S_BSY | SCSIControl.S_RST)) == 0)
                    {
                        TraceLog(NCR5380Trace.Phases, "arbitration: bus free");

                        // FIXME: AIP should only be set when arbitration begins
                        regs.icmd |= icmd_mask.IC_AIP;
                        regs.state = State.ARB_START;
                        delay = 1700;
                    }
                    else
                    {
                        TraceLog(NCR5380Trace.Phases, "arbitration: bus not free");
                        regs.state = State.IDLE;
                    }
                    break;
                case State.ARB_START:
                    TraceLog(NCR5380Trace.Phases, "arbitration: started");

                    regs.icmd |= icmd_mask.IC_BSY;
                    regs.state = State.ARB_EVALUATE;
                    delay = 2200;

                    // assert own ID and BSY
                    BusDataWrite(regs.odata);
                    BusControlWrite(SCSIControl.S_BSY, SCSIControl.S_BSY);
                    break;
                case State.ARB_EVALUATE:
                    // check if SEL asserted, or if there's a higher-priority ID on the bus
                    // Mask: ~((odata-1) | odata) keeps only bits above our ID.
                    // If any are set, a higher-priority initiator is present → we lose.
                    if (ctrl.HasFlag(SCSIControl.S_SEL) || (_busData & ~((regs.odata - 1) | regs.odata)) != 0)
                    {
                        TraceLog(NCR5380Trace.Errors, "arbitration: lost");

                        regs.icmd &= ~icmd_mask.IC_BSY;
                        regs.icmd |= icmd_mask.IC_LA;

                        regs.state = State.IDLE;

                        // clear data and BSY
                        BusDataWrite(0);
                        BusControlWrite(0, SCSIControl.S_BSY);
                    }
                    else
                    {
                        TraceLog(NCR5380Trace.Phases, "arbitration: won");
                        regs.state = State.IDLE;
                    }
                    break;

                case State.DMA_IN_REQ:
                    if (ctrl.HasFlag(SCSIControl.S_REQ))
                    {
                        SCSIControl cmp1 = ctrl & SCSIControl.S_PHASE_MASK;
                        tcmd_mask cmp2 = regs.tcmd & tcmd_mask.TC_PHASE;

                        if ((uint)cmp1 == (uint)cmp2)
                        {
                            regs.idata = _busData;

                            regs.state = State.DMA_IN_ACK;
                            set_drq(true);

                            // assert ACK
                            BusControlWrite(SCSIControl.S_ACK, SCSIControl.S_ACK);
                        }

                        delay = -1;
                    }
                    break;
                case State.DMA_IN_ACK:
                    if (!(ctrl.HasFlag(SCSIControl.S_REQ)))
                    {
                        regs.state = (regs.bas.HasFlag(bas_mask.BAS_ENDOFDMA)) ? State.IDLE : State.DMA_IN_REQ;

                        // clear ACK
                        BusControlWrite(0, SCSIControl.S_ACK);
                    }
                    break;

                case State.DMA_OUT_DRQ:
                    regs.state = State.DMA_OUT_REQ;
                    set_drq(true);

                    delay = -1;
                    break;
                case State.DMA_OUT_REQ:
                    if (ctrl.HasFlag(SCSIControl.S_REQ))
                    {
                        SCSIControl cmp1 = ctrl & SCSIControl.S_PHASE_MASK;
                        tcmd_mask cmp2 = regs.tcmd & tcmd_mask.TC_PHASE;

                        if ((uint)cmp1 == (uint)cmp2)
                        {
                            if (TraceOn(NCR5380Trace.DmaData)) TraceLog(NCR5380Trace.DmaData, $"dma out: 0x{regs.odata:X2}");

                            regs.state = State.DMA_OUT_ACK;

                            // assert data and ACK
                            BusDataWrite(regs.odata);
                            BusControlWrite(SCSIControl.S_ACK, SCSIControl.S_ACK);
                        }
                    }
                    break;
                case State.DMA_OUT_ACK:
                    if (!(ctrl.HasFlag(SCSIControl.S_REQ)))
                    {
                        if (regs.bas.HasFlag(bas_mask.BAS_ENDOFDMA))
                        {
                            regs.state = State.IDLE;

                            if (regs.has_lbs)
                                regs.tcmd |= tcmd_mask.TC_LBS;
                        }
                        else
                            regs.state = State.DMA_OUT_DRQ;

                        // clear data and ACK
                        BusDataWrite(0);
                        BusControlWrite(0, SCSIControl.S_ACK);
                    }
                    break;
            }

            return delay;
        }

        /// <summary>
        /// Pulse the EOP (End Of Process) input from the host DMA controller.
        /// Sets the BAS end-of-DMA flag and optionally raises an IRQ.
        /// </summary>
        /// <param name="state">Non-zero asserts EOP.</param>
        public void eop_w(int state)
        {
            if (TraceOn(NCR5380Trace.Interrupts)) TraceLog(NCR5380Trace.Interrupts, $"eop_w {state}");

            if (state != 0 && (regs.mode.HasFlag(mode_mask.MODE_DMA)))
            {
                regs.bas |= bas_mask.BAS_ENDOFDMA;

                if (regs.mode.HasFlag(mode_mask.MODE_EOPIRQ))
                {
                    // FIXME: should only trigger when combined with dma_r/dma_w
                    TraceLog(NCR5380Trace.Interrupts, "eop irq asserted");
                    set_irq(true);
                }
            }
        }

        /// <summary>
        /// Host pseudo-DMA write — push one byte through the DMA path. The chip
        /// drops DRQ, latches the byte as the next outgoing odata, and re-arms
        /// the state machine.
        /// </summary>
        /// <param name="data">Byte to send to the target.</param>
        public void dma_w(byte data)
        {
            set_drq(false);

            if (regs.mode.HasFlag(mode_mask.MODE_DMA))
            {
                regs.odata = data;
                regs.AdjustTimer(0);
            }
        }

        /// <summary>
        /// Host pseudo-DMA read — pull the most recently latched input data byte
        /// and re-arm the state machine for the next REQ/ACK cycle.
        /// </summary>
        /// <returns>The byte previously latched by the chip from the SCSI bus.</returns>
        public byte dma_r()
        {
            set_drq(false);

            if (regs.mode.HasFlag(mode_mask.MODE_DMA))
            {
                regs.AdjustTimer(0);
            }

            return regs.idata;
        }

        void scsi_data_w(byte data)
        {
            // TODO: release data bus when any of the prerequisite conditions expire
            SCSIControl ctrl = _busCtrl;

            SCSIControl ctrl_m = ctrl & SCSIControl.S_PHASE_MASK;
            SCSIControl tcmd_m = (SCSIControl)regs.tcmd & SCSIControl.S_PHASE_MASK;

            if (
                    (regs.mode.HasFlag(mode_mask.MODE_TARGET)) ||
                    (!ctrl.HasFlag(SCSIControl.S_INP)) && (ctrl_m == tcmd_m)  // Output and phase match
                    )
            {
                if (TraceOn(NCR5380Trace.BusSignals)) TraceLog(NCR5380Trace.BusSignals, $"scsi data 0x{data:X2}");
                BusDataWrite(data);

                // If we're in COMMAND phase against a selected target, capture into the CDB.
                if (_selected != null && (ctrl & SCSIControl.S_PHASE_MASK) == SCSIControl.S_PHASE_COMMAND)
                    PushCommandByte(data);
            }
        }

        void set_irq(bool irq_state)
        {
            if (irq_state != regs.IrqState)
            {
                if (TraceOn(NCR5380Trace.Interrupts)) TraceLog(NCR5380Trace.Interrupts, $"set_irq {irq_state}");

                if (irq_state)
                    regs.bas |= bas_mask.BAS_IRQACTIVE;
                else
                    regs.bas &= ~bas_mask.BAS_IRQACTIVE;

                regs.IrqState = irq_state;
                if (OnInterruptChanged != null)
                    OnInterruptChanged(regs.IrqState);
            }
        }

        void set_drq(bool drq_state)
        {
            if (drq_state != regs.DrqState)
            {
                if (drq_state)
                    regs.bas |= bas_mask.BAS_DMAREQUEST;
                else
                    regs.bas &= ~bas_mask.BAS_DMAREQUEST;

                regs.DrqState = drq_state;
                if (OnDataRequest != null)
                    OnDataRequest(regs.DrqState);
            }
        }

        // -- In-chip mini SCSI bus ---------------------------------------------------

        /// <summary>
        /// Update the in-chip SCSI control bus snapshot. Keeps the chip
        /// self-contained.
        /// </summary>
        void BusControlWrite(SCSIControl lines, SCSIControl mask)
        {
            SCSIControl previous = _busCtrl;
            _busCtrl = (_busCtrl & ~mask) | (lines & mask);
            if (previous != _busCtrl)
                ProcessControlChange(previous, _busCtrl);
        }

        /// <summary>Update the in-chip SCSI data bus snapshot.</summary>
        void BusDataWrite(byte data)
        {
            _busData = data;
        }

        void ProcessControlChange(SCSIControl previous, SCSIControl current)
        {
            // What the chip does when the control lines change; NCR5380SCSI does it in scsi_ctrl_changed.

            // Bus reset.
            if (current.HasFlag(SCSIControl.S_RST) && !previous.HasFlag(SCSIControl.S_RST))
            {
                TraceLog(NCR5380Trace.Phases, "scsi reset received");
                Reset();
                set_irq(true);
                return;
            }

            regs.bas &= ~bas_mask.BAS_BUSYERROR;

            // Target disconnect (BSY released by the bus).
            if (!(regs.mode.HasFlag(mode_mask.MODE_TARGET))
                && previous.HasFlag(SCSIControl.S_BSY)
                && !current.HasFlag(SCSIControl.S_BSY))
            {
                TraceLog(NCR5380Trace.Phases, "target disconnected");
                regs.icmd &= (icmd_mask.IC_RST | icmd_mask.IC_AIP);

                if (regs.mode.HasFlag(mode_mask.MODE_DMA))
                {
                    // stop dma
                    regs.mode &= ~mode_mask.MODE_DMA;
                    regs.bas &= ~bas_mask.BAS_ENDOFDMA;
                    set_drq(false);
                }

                if (regs.mode.HasFlag(mode_mask.MODE_BSYIRQ))
                {
                    regs.bas |= bas_mask.BAS_BUSYERROR;
                    set_irq(true);
                }

                regs.state = State.IDLE;
                regs.DisableTimer();
                _selected = null;
            }
            else if (previous.HasFlag(SCSIControl.S_REQ) && !current.HasFlag(SCSIControl.S_REQ))
            {
                // REQ falling edge — advance DMA ACK states.
                if (regs.mode.HasFlag(mode_mask.MODE_DMA)
                    && (regs.state == State.DMA_IN_ACK || regs.state == State.DMA_OUT_ACK)
                    && !regs.timerEnabled)
                {
                    regs.AdjustTimer(0);
                }
            }
            else if (!previous.HasFlag(SCSIControl.S_REQ) && current.HasFlag(SCSIControl.S_REQ))
            {
                // target asserted REQ
                if (regs.mode.HasFlag(mode_mask.MODE_DMA))
                {
                    uint ctrlm = (uint)((uint)current & (uint)SCSIControl.S_PHASE_MASK);
                    uint tcmdm = (uint)((uint)regs.tcmd & (uint)tcmd_mask.TC_PHASE);
                    if (ctrlm == tcmdm)
                    {
                        // transfer cycle
                        if (regs.state != State.IDLE && !regs.timerEnabled)
                            regs.AdjustTimer(0);
                    }
                    else
                    {
                        if (TraceOn(NCR5380Trace.Errors)) TraceLog(NCR5380Trace.Errors, $"phase mismatch {ctrlm} != {tcmdm}");
                        regs.state = State.IDLE;
                        regs.DisableTimer();

                        set_drq(true);
                        set_irq(true);
                    }
                }
                else if (regs.ser != 0)
                {
                    // An interrupt on a phase change without DMA, when the Select Enable Register is not 0.
                    // THE CHIP DOES NOT DO THIS: a phase mismatch interrupts with the DMA MODE bit set only
                    // (NCR 5380-53C80 Design Manual, page 22, section 8.5), and the Select Enable Register
                    // enables the interrupt for selection and reselection only (pages 15 and 19).
                    uint ctrlm = (uint)((uint)current & (uint)SCSIControl.S_PHASE_MASK);
                    uint tcmdm = (uint)((uint)regs.tcmd & (uint)tcmd_mask.TC_PHASE);
                    if (ctrlm != tcmdm)
                    {
                        if (TraceOn(NCR5380Trace.Errors)) TraceLog(NCR5380Trace.Errors, $"non-DMA phase change IRQ: {ctrlm} != {tcmdm} (SER=0x{regs.ser:X2})");
                        set_irq(true);
                    }
                }
            }
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            regs.DeviceReset();

            // Clear in-chip SCSI bus snapshot.
            _busData = 0;
            _busCtrl = 0;
            _selected = null;
            _cdbCount = 0;

            regs.scsi_ctrl = 0;

            set_irq(false);
            set_drq(false);
        }
    }
}
