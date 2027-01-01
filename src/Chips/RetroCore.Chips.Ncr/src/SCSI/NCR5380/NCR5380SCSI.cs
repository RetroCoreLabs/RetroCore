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
using RetroCore.Abstractions.Scheduling;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Ncr.SCSI.NCR5380;
using RetroCore.Common;
using SCSIControl = RetroCore.Buses.SCSI.SCSIControl;

// Ported from
//	https://github.com/mamedev/mame/blob/master/src/devices/machine/ncr5380.cpp
//	https://github.com/mamedev/mame/blob/master/src/devices/machine/ncr5380.h
//
// This is the LEGACY SCSIBus-driven NCR 5380 implementation — it inherits
// RetroCore.Buses.SCSI.SCSIDevice and drives a real SCSIBus
// via ControlRead/Write/Wait and DataRead/Write. The sibling "modern"
// NCR5380 class in the same namespace uses the INcr5380Target plug-in
// model and does not involve a SCSIBus — both coexist intentionally.
//
// Sun-3 / Mac / Sun-2 host adapters that speak the Buses.SCSI bus model
// require this NCR5380SCSI variant (the Sun3SIBoard wrapper is the
// canonical consumer).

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

	SCSI Devices
	https://github.com/mamedev/mame/tree/master/src/devices/bus/nscsi


	Generic HD
		https://github.com/mamedev/mame/blob/master/src/devices/bus/nscsi/hd.cpp
		https://github.com/mamedev/mame/blob/master/src/devices/bus/nscsi/hd.h

	HD - S1410 (Xebec S1410 5.25 Inch Winchester Disk Controller)
		https://github.com/mamedev/mame/blob/master/src/devices/bus/nscsi/s1410.cpp


	Tape
		https://github.com/mamedev/mame/blob/master/src/devices/bus/nscsi/tape.cpp
		https://github.com/mamedev/mame/blob/master/src/devices/bus/nscsi/tape.h

ZuluSCSI Initiator (copy SCSI disk to IMG file)
	https://github.com/ZuluSCSI/ZuluSCSI-firmware/blob/main/src/ZuluSCSI_initiator.cpp


NCR 5380 C interface for Arduino
	https://github.com/mc68020/arduino-NCR5380/blob/master/ncr5380.cpp

TinySCSI (using the NCR 5380 chip)
	Hackaday article: https://hackaday.io/project/18974-tiny-scsi-emulator
	Medium article: https://medium.com/@oshpark/tiny-scsi-emulator-e5185f6cb78c

	Source: https://bitbucket.org/tinyscsi/tinyscsiemulator/src/master/
	Initiator code - https://bitbucket.org/tinyscsi/tinyscsiemulator/src/master/svcInitiator.ino


NCR 5380
	First generation (NCR 5380) SCSI devices are register oriented and require processor intervention to make the most fundamental protocol decisions.
    Users like the flexibility of these devices because the low-level firmware interface provides specific real time information about the SCSI bus and improved testability of the SCSI device.
    This generation of devices typically requires more than 4,000 lines of code to specify a SCSI-1 device implementation.


	NCR 5380 Interface Chip Design Manual
	https://cdn.hackaday.io/files/18974811783616/NCR_5380_SCSI_Interface_Chip_Design_Manual_May85.pdf
	https://ia801705.us.archive.org/13/items/bitsavers_ncrsymbiosInterfaceChipDesignManualMay85_3133850/NCR_5380_SCSI_Interface_Chip_Design_Manual_May85.pdf
	https://archive.org/details/bitsavers_ncrscsiNCRipDesignManualMay85_3133850

	NCR 5385E/5386 SCSI Protocol Controller
	http://www.norsk-data.com/library/libother/extern/NCR5386.pdf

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
A SCSI device usually has a fixed role as initiator or target, but some devices may assume either role.

An initiator can address up to eight peripheral devices connected to a target.
An option allows the addressing of up to 2,048 peripheral devices per target using extended messages.
An initiator can arbitrate for the SCSI bus annd select a particular target.

A target can request the transfer of command, data, status or other information on the date bus,
and in some cases it can arbitrate for the SCSI bus and reselect an initiator for the purpose of continuing an operation.


Information transfers on the data bus are asynchronous and follow a defined RED/ACK handshake protocol.
One byte of information can be transferred with each handshake. An option is defined for synchronous data transfer.

SCSI bus signals (HW)
=====================

There are 18 signals. There are nine control signals and nine data signals. The nine data signals include the parity signal option.
These signals are defined as follows:



* BSY - busy
	A “wired-OR" signal that indicates that the bus is being used.

* SEL - select
	A signal driven by an initiator to select a target or driven by a target to reselect an initiator.

* C/D - control/data
	A signal driven by a target that indicates whether the date bus is used for control or data. True indicates control.

* I/O - input/output
	A signal driven by a target controlling the direction of data movement on the data bus with respect to an initiator. True indicates input to the initiator.
	This signal is also used to distinguish between selection and reselection phases.

* MSG - message
	A signal driven by a target during the message phase.

* REQ - request
	A signal driven by a target to indicates a request for a REG/ACK data transfer handshake.

* ACK - acknowledge
	A signal driven by an initiator to indicate an acknowledgment for a RED/ACK data transfer handshake.

* ATN - attention
	A signal driven by an initiator to indicate the attention condition.



* RST - reset
	A “wired-OR" signal that indicates the reset condition.

* DB(0-7), DB(P) - data bus
	Eight data-bit signals, together with the parity-bit signal form the data bus. DB(7) is the most significant bit and has the highest priocity during the arbitration phase.
	Bit numbe, significance, and priority decrease downward to DB(0). A data bit is defined as one when the signal value is true and is defined as zexo when the signal value is false.

	Data parity DB(P) is odd. The use of parity must be the seme for all devices on the bus. A system is configured so that either all devices generate parity,
	or all devices have parity detection disabled or not implemented. Parity is not valid during the arbitration phase.

 */
#endregion

namespace RetroCore.Chips.Ncr.SCSI.Legacy.NCR5380
{
    /// <summary>
    /// Internal register-file shadow for the legacy SCSIBus-driven NCR 5380.
    /// </summary>
    /// <remarks>
    /// Holds the eight programmer-visible registers (odata, icmd, mode, tcmd,
    /// bas, idata, ser) plus the chip's internal state-machine state and a
    /// software timer used to pace REQ/ACK and arbitration delays.
    /// </remarks>
    internal class RegistersSCSI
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

        //DateTime state_timer;
        //internal Timer state_timer;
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
    /// Raised when the NCR 5380 IRQ output line changes state.
    /// </summary>
    /// <param name="asserted">New IRQ pin state — true = asserted, false = released.</param>
    public delegate void Ncr5380ScsiInterruptChanged(bool asserted);

    /// <summary>
    /// Raised when the NCR 5380 DRQ (DMA Request) output line changes state.
    /// </summary>
    /// <param name="asserted">New DRQ pin state — true = asserted, false = released.</param>
    public delegate void Ncr5380ScsiDmaRequestChanged(bool asserted);

    /// <summary>
    /// Legacy SCSIBus-driven NCR 5380 SCSI controller — 8 registers, plugs
    /// onto a <see cref="SCSIBus"/> as a <see cref="SCSIDevice"/>.
    /// </summary>
    /// <remarks>
    /// This is the verbatim MAME-style port that the Sun-3 / Sun-2 / Mac SE
    /// host adapters need. The sibling <c>NCR5380</c> class in the same
    /// namespace is the modern <c>INcr5380Target</c>-based re-architected
    /// chip — both intentionally coexist.
    ///
    /// Exposes <see cref="IMemoryDevice"/> so the host machine can attach the
    /// chip's 8-register window onto the SystemBus via
    /// <c>SystemBus.AttachMemoryDevice()</c>. Also implements
    /// <see cref="ISchedulableDevice"/> so the chip's internal timer can be
    /// driven by <c>MachineBuilder.RegisterScheduledChip()</c> in addition
    /// to (or instead of) the legacy <c>SCSIBus.Clock()</c> pump.
    /// </remarks>
    [Chip(40_000_000,
        Name = "NCR 5380 (SCSI)",
        Description = "First-generation register-oriented SCSI controller — legacy SCSIBus-driven port for Sun-3 / Mac / Sun-2 host adapters",
        Manufacturer = "NCR Corporation",
        PartNumber = "NCR5380",
        Year = 1981)]
    [ChipRegisterMap(typeof(Ncr5380Register))]
    public class NCR5380SCSI : SCSIDevice, IChip, ISchedulableDevice, IMemoryDevice, IMovableDevice
    {
        /// <inheritdoc/>
        public event AddressesChangedHandler? AddressesChanged;

        // Width of the chip's register window in bytes (eight 8-bit registers).
        /// <summary>Width of the chip's register window in bytes.</summary>
        public const uint Window = 8;

        RegistersSCSI regs;

        // Address mapping for IMemoryDevice surface
        uint _startAddress;
        uint _endAddress;
        ushort _memoryType;

        /// <summary>Runtime-configurable trace verbosity. Change without recompiling.</summary>
        public NCR5380Trace Trace { get; set; } = NCR5380Trace.Default;

        // Diagnostic counters for the SER-based non-DMA phase-change IRQ
        // workaround at scsi_ctrl_changed line ~1162. MAME's NCR5380 does NOT
        // have this code path. We need to know if/when it fires during boot.

        /// <summary>
        /// Number of times the SER-based non-DMA phase-change IRQ workaround has fired.
        /// </summary>
        public int SerIrqFireCount;

        /// <summary>
        /// SCSI control-line state captured the first time the SER-based IRQ fired; <c>-1</c> until then.
        /// </summary>
        public int SerIrqFireFirstCtrl = -1;

        /// <summary>
        /// Target-command register value captured the first time the SER-based IRQ fired.
        /// </summary>
        public int SerIrqFireFirstTcmd;

        /// <summary>
        /// SER register value captured the first time the SER-based IRQ fired.
        /// </summary>
        public byte SerIrqFireFirstSer;

        /// <summary>
        /// SCSI control-line state captured the last time the SER-based IRQ fired.
        /// </summary>
        public int SerIrqFireLastCtrl;

        /// <summary>
        /// Target-command register value captured the last time the SER-based IRQ fired.
        /// </summary>
        public int SerIrqFireLastTcmd;

        /// <summary>
        /// SER register value captured the last time the SER-based IRQ fired.
        /// </summary>
        public byte SerIrqFireLastSer;

        /// <summary>Raised when the IRQ line changes state. Wire to the CPU interrupt input.</summary>
        public event Ncr5380ScsiInterruptChanged? OnInterrupt;

        /// <summary>Raised when the DRQ line changes state. The host DMA controller observes this.</summary>
        public event Ncr5380ScsiDmaRequestChanged? OnDataRequest;

        /// <inheritdoc/>
        public string Name { get; set; } = "NCR5380SCSI";

        /// <inheritdoc/>
        public string ChipType => "NCR5380SCSI";

        /// <inheritdoc/>
        public bool IsEnabled { get; set; } = true;

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// True when MR.DMA (SBC_MR_DMA) is set. SunOS onboard SI never sets SI_CSR_DMA_EN in the
        /// board CSR during DMA — only VME does (see si_sbc_dma_setup, IS_VME branch). Host glue uses
        /// this bit together with UDC start-chain for OBIO.
        /// </summary>
        public bool IsDmaModeActive => regs.mode.HasFlag(mode_mask.MODE_DMA);

        /// <summary>
        /// True when the chip has a fresh pseudo-DMA byte ready (DRQ asserted).
        /// </summary>
        /// <remarks>
        /// A host with no real DMA controller (e.g. the Mac IIci, which maps a DRQ window straight
        /// onto this chip) polls this to know when <see cref="dma_r"/> will return a freshly latched
        /// byte. The chip itself never clocks the bus, so the host glue must advance both this chip
        /// and the SCSI bus until DRQ rises (see <c>MacScsiController.PseudoDmaReadByte</c>).
        /// </remarks>
        public bool DrqAsserted => regs.DrqState;

        /// <summary>
        /// Construct a new legacy NCR 5380 controller on the supplied SCSI bus.
        /// </summary>
        /// <param name="bus">SCSI bus the chip plugs into (the chip drives the bus as initiator).</param>
        /// <param name="controller_id">SCSI ID of this controller (typically 7).</param>
        /// <param name="clockspeed">Chip clock in Hz; used for cycle accounting in <see cref="SCSIDevice.CalcTimeToTicks"/>.</param>
        /// <param name="hasLbs">When true the TCR exposes the "last byte sent" (LBS) status bit (Sun-3 SI variant).</param>
        /// <param name="startAddress">First address of the chip's 8-byte MMIO register window (default 0; the host machine reassigns it after construction).</param>
        public NCR5380SCSI(SCSIBus bus, byte controller_id, int clockspeed, bool hasLbs = false, uint startAddress = 0)
            : base(bus, controller_id, clockspeed)
        {
            base.device_name = "NCR5380";
            _startAddress = startAddress;
            _endAddress = startAddress + Window - 1;

            regs = new RegistersSCSI();
            regs.Clear();

            regs.has_lbs = hasLbs;
        }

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
            AddressesChanged?.Invoke();
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _endAddress;

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            byte offset = (byte)((address - _startAddress) & 0x07);
            return ReadRegister(offset);
        }

        /// <summary>
        /// Debug-safe read used by the Cli chip browser. Returns the same value
        /// <see cref="ReadByte"/> would, but reading register 7 does not clear
        /// the parity/busy-error flags or de-assert IRQ.
        /// </summary>
        /// <param name="address">Full bus address.</param>
        /// <returns>Register byte, side-effect free.</returns>
        public byte PeekByte(uint address)
        {
            byte offset = (byte)((address - _startAddress) & 0x07);
            return ReadRegister(offset, peek: true);
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            byte offset = (byte)((address - _startAddress) & 0x07);
            WriteRegister(offset, value);
        }

        /// <inheritdoc/>
        public void Reset() => DeviceReset();

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        void TraceLog(NCR5380Trace category, string message)
        {
            if (TraceOn(category)) Log(message);
        }

        /// <summary>
        /// True when a trace line of <paramref name="category"/> would be written: the category is
        /// switched on in <see cref="Trace"/> AND the log takes device-level lines. Every call site
        /// that builds its text with interpolation asks this first, so the text (and the register
        /// names it formats) is never built for a line nobody writes.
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
        /// The wake of the card that clocks this chip, called before every access from outside the
        /// chip's clock: a register read or write (not a peek) and a pseudo-DMA byte.
        /// </summary>
        /// <remarks>
        /// The card sleeps while no timer on its SCSI bus runs (<see cref="IWakeableDevice"/>); the
        /// wake brings the bus up to this moment before the CPU sees or changes anything. Null when
        /// the chip is clocked without sleeping.
        /// </remarks>
        public DeviceWake? HostWake { get; set; }

        // The timer steps on the clock that finds it at 0 or below, timerTicks + 1 clocks from
        // now; until then a clock only counts it down. With no timer running the chip has no
        // work until a register access starts one (and that access wakes the card first).
        internal override long ClocksUntilStep()
        {
            if (!regs.timerEnabled) return long.MaxValue;
            return regs.timerTicks <= 0 ? 1 : (long)regs.timerTicks + 1;
        }

        internal override void SkipClocks(long clocks)
        {
            if (regs.timerEnabled) regs.timerTicks -= (int)clocks;
        }

        internal override void Clock()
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

        /// <summary>
        /// Scheduler-driven tick — advances the chip's internal timer one cycle.
        /// </summary>
        /// <remarks>
        /// Forwards to the same internal timer logic as <see cref="Clock()"/>.
        /// Registering the chip with both <c>SCSIBus.Clock()</c> and the
        /// device scheduler is safe — the timer simply ticks until it expires.
        /// </remarks>
        public void Tick()
        {
            if (!IsEnabled) return;
            Clock();
        }

        /// <inheritdoc/>
        public void Clock(in SchedulerTick tick) => Tick();

        /// <summary>
        /// Read NCR register.
        /// </summary>
        /// <param name="reg">Register offset 0..7.</param>
        /// <returns>The register's current value.</returns>
        public byte ReadRegister(byte reg) => ReadRegister(reg, peek: false);

        /// <summary>
        /// Read NCR register, optionally side-effect-free. When
        /// <paramref name="peek"/> is true the register-7 read does not clear the
        /// parity/busy-error flags or de-assert IRQ.
        /// </summary>
        /// <param name="reg">Register offset 0..7.</param>
        /// <param name="peek">True for a debug-safe read.</param>
        /// <returns>The register's current value.</returns>
        public byte ReadRegister(byte reg, bool peek)
        {
            if (!peek) HostWake?.Invoke();
            byte retval = 0;
            SCSIControl ctrl;
            RegistersRead5380 rr = (RegistersRead5380)reg;


            if (scsi_bus == null) return 0;


            switch (rr)
            {
                case RegistersRead5380.CurrentData:
                    retval = scsi_bus.DataRead();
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
                    ctrl = (SCSIControl)scsi_bus.ControlRead();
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

                    ctrl = (SCSIControl)scsi_bus.ControlRead();

                    // Check for bits in a mask..
                    uint pmask = (uint)ctrl;
                    pmask &= (uint)(SCSIControl.S_PHASE_MASK);

                    uint tmask = (uint)regs.tcmd;
                    tmask &= (uint)(tcmd_mask.TC_PHASE);


                    // Set bits for bus status return value
                    bas_mask bas_data = regs.bas;
                    // MAME uses equality, not bit-AND. AND falsely reports phase match
                    // when phases share bits (e.g., STATUS IO+CD vs DATA_IN IO only).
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
            if (TraceOn(NCR5380Trace.Registers)) TraceLog(NCR5380Trace.Registers, $"Reading from {rr} value {Numeric.Num2Str(retval)}");
#endif

            return retval;
        }


        /// <summary>
        /// Write to NCR register.
        /// </summary>
        /// <param name="reg">Register offset 0..7.</param>
        /// <param name="data">Byte value to write.</param>
        public void WriteRegister(byte reg, byte data)
        {
            HostWake?.Invoke();
            RegistersWrite5380 wr = (RegistersWrite5380)reg;

#if DEBUG_DETAIL
            if (TraceOn(NCR5380Trace.Registers)) TraceLog(NCR5380Trace.Registers, $"Write to {wr} value {Numeric.Num2Str(data)}");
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
                        //m_state_timer->adjust(attotime::zero);
                        regs.AdjustTimer(0);
                    }
                    break;
                default:
                    break;
            }

        }

        private void ModeWrite(byte data)
        {
            //LOGMASKED(LOG_REGW, "mode_w 0x%02x (%s)\n", data, machine().describe_context());
            if (TraceOn(NCR5380Trace.Registers)) TraceLog(NCR5380Trace.Registers, $"Mode Write 0x{data:X2}");

            mode_mask mData = (mode_mask)data;

            if (!(mData.HasFlag(mode_mask.MODE_BSYIRQ)))
                regs.bas &= ~bas_mask.BAS_BUSYERROR;

            // disable dma
            if ((regs.mode.HasFlag(mode_mask.MODE_DMA)) && !(mData.HasFlag(mode_mask.MODE_DMA)))
            {
                regs.state = State.IDLE;
                //state_timer->enable(false);
                regs.timerEnabled = false;

                regs.bas &= ~bas_mask.BAS_ENDOFDMA;

                if (regs.has_lbs)
                    regs.tcmd &= ~tcmd_mask.TC_LBS;

                set_drq(false);

                // clear ACK
                scsi_bus?.ControlWrite(scsi_refid, 0, SCSIControl.S_ACK);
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
                    //m_state_timer->adjust(attotime::zero);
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

        private void InitiatorCommandWrite(byte data)
        {
            if (TraceOn(NCR5380Trace.Registers)) TraceLog(NCR5380Trace.Registers, $"InitiatorCommandWrite 0x{data:X2}");


            icmd_mask iData = (icmd_mask)data;
            if (iData.HasFlag(icmd_mask.IC_RST))
            {
                TraceLog(NCR5380Trace.Phases, "scsi reset issued");

                DeviceReset();
                scsi_bus?.ControlWrite(scsi_refid, SCSIControl.S_RST, SCSIControl.S_RST);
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

                    scsi_bus?.ControlWrite(scsi_refid, ctrl, mask);
                }
            }
            regs.icmd = (regs.icmd & ~icmd_mask.IC_WRITE) | (iData & icmd_mask.IC_WRITE);

        }

        // Timer tick ?
        void ExecuteTimerTick()
        {
            // step state machine — returns delay in nanoseconds, or -1 for stall
            int delay_ns = state_step();

            // check for data stall
            if (delay_ns < 0)
                return;

            // repeat until idle — convert nanoseconds to clock ticks
            if (regs.state != State.IDLE)
            {
                int ticks = (delay_ns == 0) ? 0 : CalcTimeToTicks(delay_ns, TimeScale.NanoSecond);
                regs.AdjustTimerTicks(ticks);
            }
        }


        int state_step()
        {
            SCSIControl ctrl = (SCSIControl)scsi_bus!.ControlRead();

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
                    scsi_bus.DataWrite(scsi_refid, regs.odata);
                    scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_BSY, SCSIControl.S_BSY);
                    break;
                case State.ARB_EVALUATE:
                    // check if SEL asserted, or if there's a higher-priority ID on the bus
                    // Mask: ~((odata-1) | odata) keeps only bits above our ID.
                    // If any are set, a higher-priority initiator is present → we lose.
                    if (ctrl.HasFlag(SCSIControl.S_SEL) || (scsi_bus.DataRead() & ~((regs.odata - 1) | regs.odata)) != 0)
                    {
                        TraceLog(NCR5380Trace.Errors, "arbitration: lost");

                        regs.icmd &= ~icmd_mask.IC_BSY;
                        regs.icmd |= icmd_mask.IC_LA;

                        regs.state = State.IDLE;

                        // clear data and BSY
                        scsi_bus.DataWrite(scsi_refid, 0);
                        scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_BSY);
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
                            regs.idata = scsi_bus.DataRead();
                            //Log($"dma in: 0x{regs.idata:X2}"); // disabled — too verbose for tape boot (800K lines per 32KB)

                            regs.state = State.DMA_IN_ACK;
                            set_drq(true);

                            // NOTE: ACK is deliberately NOT asserted here. Asserting it now would
                            // tell the target "byte consumed — send the next one" before the host has
                            // actually read it. With a free-running scheduler clocking the bus, the
                            // target would then race through the whole DATA-IN burst, latching and
                            // overwriting regs.idata faster than a pseudo-DMA host (the IIci CPU
                            // polling DRQ) can read it — so every host read returned 0 even though the
                            // chip latched 'ER...' correctly. ACK is now asserted in dma_r() (the
                            // DACK), so the target only advances once the host has consumed the byte.
                            // For a real DMA controller (Sun-3 UDC) this is unchanged in effect: it
                            // calls dma_r per byte, so ACK still follows each byte immediately.
                        }

                        delay = -1;
                    }
                    break;
                case State.DMA_IN_ACK:
                    if (!(ctrl.HasFlag(SCSIControl.S_REQ)))
                    {
                        regs.state = (regs.bas.HasFlag(bas_mask.BAS_ENDOFDMA)) ? State.IDLE : State.DMA_IN_REQ;

                        // clear ACK
                        scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_ACK);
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
                            scsi_bus.DataWrite(scsi_refid, regs.odata);
                            scsi_bus.ControlWrite(scsi_refid, SCSIControl.S_ACK, SCSIControl.S_ACK);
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
                        scsi_bus.DataWrite(scsi_refid, 0);
                        scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_ACK);
                    }
                    break;
            }

            return delay;
        }

        /// <summary>
        /// External EOP (End-Of-Process) signal from the host DMA controller.
        /// </summary>
        /// <param name="state">Non-zero when EOP is asserted.</param>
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
        /// Host DMA writes one byte into the chip.
        /// </summary>
        /// <param name="data">Byte to send to the SCSI bus.</param>
        public void dma_w(byte data)
        {
            HostWake?.Invoke();
            set_drq(false);

            if (regs.mode.HasFlag(mode_mask.MODE_DMA))
            {
                regs.odata = data;

                //m_state_timer->adjust(attotime::zero);
                regs.AdjustTimer(0);
            }
        }

        /// <summary>
        /// Host DMA reads one byte from the chip.
        /// </summary>
        /// <returns>The byte most recently latched from the SCSI bus.</returns>
        public byte dma_r()
        {
            HostWake?.Invoke();
            byte data = regs.idata; // capture BEFORE asserting ACK (which lets the target advance)

            set_drq(false);

            if (regs.mode.HasFlag(mode_mask.MODE_DMA))
            {
                // DACK: now that the host has consumed the latched byte, acknowledge it to the target
                // so it may present the next one. Deferred to here (instead of the DMA_IN_REQ latch)
                // so a free-running scheduler can't race the target ahead of a pseudo-DMA host read.
                if (regs.state == State.DMA_IN_ACK)
                {
                    scsi_bus?.ControlWrite(scsi_refid, SCSIControl.S_ACK, SCSIControl.S_ACK);
                }

                regs.AdjustTimer(0);
            }

            return data;
        }

        void scsi_data_w(byte data)
        {
            if (scsi_bus == null) return;

            // TODO: release data bus when any of the prerequisite conditions expire
            SCSIControl ctrl = (SCSIControl)scsi_bus.ControlRead();

            // if ((m_mode & MODE_TARGET) || (!(ctrl & S_INP) && (ctrl & S_PHASE_MASK) == (m_tcmd & S_PHASE_MASK)))

            SCSIControl ctrl_m = ctrl & SCSIControl.S_PHASE_MASK;
            SCSIControl tcmd_m = (SCSIControl)regs.tcmd & SCSIControl.S_PHASE_MASK;

            if (
                    (regs.mode.HasFlag(mode_mask.MODE_TARGET)) ||
                    (!ctrl.HasFlag(SCSIControl.S_INP)) && (ctrl_m == tcmd_m)  // Output and phase match
                    )
            {
                if (TraceOn(NCR5380Trace.BusSignals)) TraceLog(NCR5380Trace.BusSignals, $"scsi data 0x{data:X2}");
                scsi_bus.DataWrite(scsi_refid, data);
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
                m_irq_handler(regs.IrqState);
            }
        }



        void set_drq(bool drq_state)
        {
            if (drq_state != regs.DrqState)
            {
                //Log($"set_drq {drq_state}"); // disabled — too verbose for tape boot

                if (drq_state)
                    regs.bas |= bas_mask.BAS_DMAREQUEST;
                else
                    regs.bas &= ~bas_mask.BAS_DMAREQUEST;

                regs.DrqState = drq_state;
                m_drq_handler(regs.DrqState);
            }
        }



        /// <inheritdoc/>
        public override void DeviceReset()
        {
            regs.DeviceReset();

            //Clear SCSI bus
            scsi_bus?.DataWrite(scsi_refid, 0);
            scsi_bus?.ControlWrite(scsi_refid, 0, SCSIControl.S_ALL);

            // Monitor all control lines
            regs.scsi_ctrl = 0;
            scsi_bus?.ControlWait(scsi_refid, SCSIControl.S_ALL, SCSIControl.S_ALL);


            set_irq(false);
            set_drq(false);
        }

        /// <inheritdoc/>
        public override void DeviceStart()
        {

        }

        string[] nscsi_phase = { "DATA OUT", "DATA IN", "COMMAND", "STATUS", "*", "*", "MESSAGE OUT", "MESSAGE IN" };

        /// <summary>VME host adapter DMA acknowledge signal. No-op for NCR5380 (protocol uses MR.DMA).</summary>
        /// <param name="enabled">VME host-adapter DACK strobe — true asserted, false released.</param>
        public void NotifyHostDmaAcknowledge(bool enabled) { }

        /// <inheritdoc/>
        public override void scsi_ctrl_changed()
        {
            if (scsi_bus == null) return;

            SCSIControl ctrl = (SCSIControl)scsi_bus.ControlRead();



            //if (VERBOSE & LOG_SCSI)
            //{


            // Only log non-DMA phase changes to reduce trace size during tape boot.
            // DMA DATA IN/OUT with REQ/ACK cycling generates ~800K lines per 32KB transfer.
            // The whole chain only builds text, so it runs only when the text will be written.
            if (TraceOn(NCR5380Trace.Phases))
            {
                if (ctrl.HasFlag(SCSIControl.S_RST))
                    TraceLog(NCR5380Trace.Phases, $"scsi_ctrl_changed 0x{(int)ctrl:X4} BUS RESET");
                else if (!ctrl.HasFlag(SCSIControl.S_BSY))
                    TraceLog(NCR5380Trace.Phases, $"scsi_ctrl_changed  BUS FREE");
                else if (ctrl.HasFlag(SCSIControl.S_SEL))
                    TraceLog(NCR5380Trace.Phases, $"scsi_ctrl_changed 0x{(int)ctrl:X4} arbitration/selection");
                else
                {
                    SCSIControl pf = ctrl & SCSIControl.S_PHASE_MASK;
                    // Only log phase transitions, not every REQ/ACK toggle in DATA phase
                    if (pf != (regs.scsi_ctrl & SCSIControl.S_PHASE_MASK))
                    {
                        string p = nscsi_phase[(uint)pf];
                        TraceLog(NCR5380Trace.Phases, $"scsi_ctrl_changed 0x{(int)ctrl:X4} phase {p}");
                    }
                }
            }
            //}

            regs.bas &= ~bas_mask.BAS_BUSYERROR;

            if (ctrl.HasFlag(SCSIControl.S_RST))
            {
                TraceLog(NCR5380Trace.Phases, "scsi reset received");
                DeviceReset();

                set_irq(true);
            }
            else if (!(regs.mode.HasFlag(mode_mask.MODE_TARGET)) && (regs.scsi_ctrl.HasFlag(SCSIControl.S_BSY)) && !(ctrl.HasFlag(SCSIControl.S_BSY)))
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
                //m_state_timer->enable(false);
                regs.DisableTimer();

                // clear scsi bus
                scsi_bus.DataWrite(scsi_refid, 0);
                scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_ALL);
            }
            else if ((regs.scsi_ctrl.HasFlag(SCSIControl.S_REQ)) && !(ctrl.HasFlag(SCSIControl.S_REQ)))
            {
                // REQ falling edge — advance DMA ACK states.
                // After the initiator asserts ACK, the target de-asserts REQ.
                // The state machine in DMA_IN_ACK/DMA_OUT_ACK waits for REQ low
                // to clear ACK and transition to the next state. If REQ falls
                // synchronously (before step_dma runs again), the timer may be
                // disabled and the state machine stalls. Arm it now.
                if (regs.mode.HasFlag(mode_mask.MODE_DMA)
                    && (regs.state == State.DMA_IN_ACK || regs.state == State.DMA_OUT_ACK)
                    && !regs.timerEnabled)
                {
                    regs.AdjustTimer(0);
                }
            }
            else if (!(regs.scsi_ctrl.HasFlag(SCSIControl.S_REQ)) && (ctrl.HasFlag(SCSIControl.S_REQ)))
            {
                // target asserted REQ
                if (regs.mode.HasFlag(mode_mask.MODE_DMA))
                {

                    uint ctrlm = (uint)((uint)ctrl & (uint)SCSIControl.S_PHASE_MASK);
                    uint tcmdm = (uint)((uint)regs.tcmd & (uint)tcmd_mask.TC_PHASE);
                    if (ctrlm == tcmdm)
                    {
                        // transfer cycle
                        if (regs.state != State.IDLE && !regs.timerEnabled)  // !m_state_timer->enabled())
                                                                             //m_state_timer->adjust(attotime::zero);
                            regs.AdjustTimer(0);
                    }
                    else
                    {
                        //LOG("phase mismatch %d != %d\n", (ctrl & S_PHASE_MASK), (m_tcmd & TC_PHASE));
                        if (TraceOn(NCR5380Trace.Errors)) TraceLog(NCR5380Trace.Errors, $"phase mismatch {ctrlm} != {tcmdm}");

                        // NCR 5380/53C80 Design Manual (SP-1051, March 1986), section 8.5: a phase mismatch
                        // prevents the recognition of this REQ, so it makes no data request. One that is
                        // there stays (section 6.7, bit 6). When sending, the chip has one after every byte
                        // the target took ("REQ false to DRQ true", section 11.4): REQ has fallen before it
                        // rose again here, so that request is due although the state machine has not got to
                        // it yet. With EOP there is no further request.
                        bool nextByteIsDue = (regs.state == State.DMA_OUT_ACK || regs.state == State.DMA_OUT_DRQ)
                            && !regs.bas.HasFlag(bas_mask.BAS_ENDOFDMA);

                        regs.state = State.IDLE;
                        //m_state_timer->enable(false);
                        regs.DisableTimer();

                        if (nextByteIsDue)
                        {
                            set_drq(true);
                        }
                        set_irq(true);
                    }
                }
                else if (regs.ser != 0)
                {
                    // Non-DMA phase change with SER programmed (interrupts expected).
                    // SunOS si driver uses interrupt-driven mode: after sending CDB,
                    // it enables interrupts (CSR_INTR_EN) and returns. The interrupt
                    // handler (siintr → SYNCHRONIZE_PHASE) detects the bus phase and
                    // sets up DMA. Without this IRQ, the driver hangs waiting for an
                    // interrupt that never comes.
                    //
                    // Real SCSI targets would disconnect/reconnect, triggering an IRQ
                    // via the SER reselection mechanism. Our targets go directly to
                    // DATA_IN without disconnecting, so we generate the IRQ here.
                    //
                    // 2026-05-23 INVESTIGATION: removing this branch did NOT change
                    // the BAS=0x02 poll-loop pattern at multi-user (still 1.5M reads).
                    // Branch is retained because the original "driver hangs without IRQ"
                    // condition may still apply for earlier boot paths. MAME's ncr5380
                    // does NOT have this — a future re-port via MAME-verbatim would
                    // resolve the architectural divergence properly via reselection
                    // support in the targets.
                    uint ctrlm = (uint)((uint)ctrl & (uint)SCSIControl.S_PHASE_MASK);
                    uint tcmdm = (uint)((uint)regs.tcmd & (uint)tcmd_mask.TC_PHASE);
                    if (ctrlm != tcmdm)
                    {
                        if (TraceOn(NCR5380Trace.Errors)) TraceLog(NCR5380Trace.Errors, $"non-DMA phase change IRQ: {ctrlm} != {tcmdm} (SER=0x{regs.ser:X2})");
                        SerIrqFireCount++;
                        if (SerIrqFireFirstCtrl < 0) { SerIrqFireFirstCtrl = (int)ctrlm; SerIrqFireFirstTcmd = (int)tcmdm; SerIrqFireFirstSer = regs.ser; }
                        SerIrqFireLastCtrl = (int)ctrlm; SerIrqFireLastTcmd = (int)tcmdm; SerIrqFireLastSer = regs.ser;
                        set_irq(true);
                    }
                }
            }

            regs.scsi_ctrl = ctrl;

        }


        private void m_irq_handler(bool irq_state)
        {
            if (OnInterrupt != null)
                OnInterrupt(irq_state);
        }

        private void m_drq_handler(bool drq_state)
        {
            if (OnDataRequest != null)
                OnDataRequest(drq_state);
        }
    }
}

// ─────────────────────────────────────────────────────────────────────────
// Known limitations / legacy preservation notes
// ─────────────────────────────────────────────────────────────────────────
//
// 1. The class deliberately does NOT inherit ChipBase — the chip MUST derive
//    from Buses.SCSI.SCSIDevice in order to plug onto the SCSIBus. IChip /
//    ISchedulableDevice / IMemoryDevice are implemented manually instead.
//    Same shape as the NCR53C90 port in the same package.
//
// 2. The constructor signature (bus, controller_id, clockspeed, hasLbs)
//    matches the legacy verbatim. Sun-3 SI variants pass hasLbs=true so
//    the TCR exposes the "last byte sent" status bit.
//
// 3. NotifyHostDmaAcknowledge is preserved as a public no-op. The Sun-3
//    SI board legacy code calls it; the 5380 protocol uses MR.DMA so the
//    method has nothing to do here, but the entry point exists so VME-style
//    host adapters can still hook it.
//
// 4. The state-machine "delay" values (1700ns bus-free settle, 2200ns
//    arbitration evaluate) are ported verbatim from the MAME C++ source.
//    Buses.SCSI's CalcTimeToTicks compiles to 0 when NO_SCSI_DELAY is
//    defined on the bus side, so the chip runs as fast as the bus pump
//    allows under tests.
//
// 5. The DEBUG_DETAIL conditional block is preserved (logs every register
//    read/write through Numeric.Num2Str). It's compile-time gated via the
//    file-local `#define DEBUG_DETAIL` at the top — match the legacy.
//
// 6. The internal RegistersSCSI class shadows the legacy "Registers" class;
//    it's renamed to avoid colliding with the existing NCR53C90 Registers
//    type that already lives in the Chips.Ncr package.
//
// 7. m_irq_handler / m_drq_handler retain the MAME-derived underscore-m
//    naming. They forward to the new named delegates
//    (Ncr5380ScsiInterruptChanged / Ncr5380ScsiDmaRequestChanged) so host
//    code never wires up bare Action<bool>.
//
// 8. SCSIControl is aliased to Buses.SCSI.SCSIControl because the modern
//    NCR5380 sibling at Chips.Ncr.SCSI.NCR5380 also defines a self-contained
//    SCSIControl enum (with identical bit positions). The legacy port lives
//    in the parallel namespace Chips.Ncr.SCSI.Legacy.NCR5380 so the modern
//    namespace's SCSIControl is not automatically in scope; the alias then
//    disambiguates against the enum imported via the explicit using.
