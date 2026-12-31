//
// SPDX-License-Identifier: BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/ncr53c90.cpp
//   license:BSD-3-Clause, copyright-holders:Olivier Galibert
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

/* NCR 53C90 / 53C90A (ESP100/ESP100A) SCSI Controller
 *
 * Ported from MAME src/devices/machine/ncr53c90.cpp
 * https://github.com/mamedev/mame/blob/master/src/devices/machine/ncr53c90.cpp
 *
 * In sync with MAME source as of 2024.
 *
 * license:BSD-3-Clause
 * copyright-holders:Olivier Galibert
 */

#define DEBUG_DETAIL
#define DEBUG_DETAIL_STATE


using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Buses.SCSI;

/*
                              _____   _____
                  VDD     1  |*    \_/     | 48  DB0
                  D7      2  |             | 47  DB1
                  D6      3  |             | 46  DB2
                  D5      4  |             | 45  DB3
                  D4      5  |             | 44  DB4
                  D3      6  |             | 43  DB5
                  D2      7  |             | 42  DB6
                  D1      8  |             | 41  DB7
                  D0      9  |             | 40  DBP
                  /CS    10  |             | 39  /RST
                  /RD    11  |             | 38  BSY
                  /WR    12  |  NCR 53C90  | 37  SEL
                  /READY 13  |             | 36  /REQ
                  /IRQ   14  |             | 35  /ACK
                  /DRQ   15  |             | 34  /ATN
                  /DACK  16  |             | 33  I/O
                  CLK    17  |             | 32  C/D
                  A0     18  |             | 31  MSG
                  A1     19  |             | 30  GND
                  A2     20  |             | 29  (NC)
                  GND    21  |             | 28  (NC)
                  TPWR   22  |             | 27  (NC)
                  TEST   23  |             | 26  (NC)
                  GND    24  |_____________| 25  (NC)

*/

namespace RetroCore.Chips.Ncr.SCSI.NCR53C90
{
    /// <summary>
    /// Raised when the NCR 53C90 IRQ output line changes state.
    /// </summary>
    /// <param name="asserted">New IRQ pin state — true = asserted, false = released.</param>
    public delegate void Ncr53C90InterruptChanged(bool asserted);

    /// <summary>
    /// Raised when the NCR 53C90 DRQ (DMA Request) output line changes state.
    /// </summary>
    /// <param name="asserted">New DRQ pin state — true = asserted, false = released.</param>
    public delegate void Ncr53C90DmaRequestChanged(bool asserted);

    /// <summary>
    /// NCR 53C90 SCSI Protocol Controller (ESP100).
    /// </summary>
    /// <remarks>
    /// Also known as ESP100 (Emulex SCSI Processor). Used in Apple Macintosh,
    /// Sun workstations, and other systems.
    ///
    /// Key differences from NCR 5386:
    ///
    /// - 16-byte FIFO instead of single data register
    /// - Two-deep command buffer (can queue next command)
    /// - Sequence step register for multi-step command progress
    /// - Combined state/sub-state machine architecture
    /// - Status register includes bus phase bits dynamically
    ///
    /// The chip plugs onto a <see cref="SCSIBus"/> from <c>Buses.SCSI</c> and
    /// drives the bus protocol directly. Targets (e.g.
    /// <c>SCSIConfigurableHDD</c>) live on the same bus as separate
    /// <see cref="SCSIDevice"/> instances.
    ///
    /// Exposes <see cref="IMemoryDevice"/> so the host machine can attach the
    /// chip's 16-register window onto the SystemBus via
    /// <c>SystemBus.AttachMemoryDevice()</c>. Also implements
    /// <see cref="ISchedulableDevice"/> so the chip's internal timer can be
    /// driven by <c>MachineBuilder.RegisterScheduledChip()</c> instead of (or
    /// in addition to) the legacy <c>SCSIBus.Clock()</c> pump.
    /// </remarks>
    [Chip(25_000_000,
        Name = "NCR 53C90",
        Description = "ESP100 SCSI Protocol Controller — 16-byte FIFO, two-deep command buffer, full SCSI initiator/target protocol",
        Manufacturer = "NCR Corporation",
        PartNumber = "NCR53C90",
        Year = 1988)]
    [ChipRegisterMap(typeof(Ncr53C90Register))]
    public partial class NCR53C90 : SCSIDevice, IChip, ISchedulableDevice, IMemoryDevice, IMovableDevice
    {
        /// <inheritdoc/>
        public event AddressesChangedHandler? AddressesChanged;

        // Event delegates for interrupt and DMA request

        /// <summary>Raised when the IRQ line changes state. Wire to the CPU interrupt input.</summary>
        public event Ncr53C90InterruptChanged? OnInterruptChanged;

        /// <summary>Raised when the DRQ line changes state. The host DMA controller observes this.</summary>
        public event Ncr53C90DmaRequestChanged? OnDmaRequestChanged;

        Registers _regs;

        // Address mapping for IMemoryDevice surface
        uint _startAddress;
        uint _endAddress;
        ushort _memoryType;

        /// <summary>Width of the chip's register window in bytes.</summary>
        public const uint Window = 16;

        /// <inheritdoc/>
        public string Name { get; set; } = "NCR53C90";

        /// <inheritdoc/>
        public string ChipType => "NCR53C90";

        /// <inheritdoc/>
        public bool IsEnabled { get; set; } = true;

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

        /// <summary>Direct accessor for unit tests / diagnostics — exposes the internal register file.</summary>
        public Registers DebugRegisters => _regs;

        /// <summary>
        /// Construct a new NCR 53C90 controller on the supplied SCSI bus.
        /// </summary>
        /// <param name="bus">SCSI bus the chip plugs into (the chip drives the bus as initiator).</param>
        /// <param name="controllerId">SCSI ID of this controller (typically 7).</param>
        /// <param name="clockSpeed">Chip clock in Hz; used for cycle accounting in <see cref="SCSIDevice.CalcTimeToTicks"/>.</param>
        /// <param name="startAddress">First address of the chip's 16-byte MMIO register window (default 0; the host machine reassigns it after construction).</param>
        public NCR53C90(SCSIBus bus, byte controllerId, int clockSpeed, uint startAddress = 0)
            : base(bus, controllerId, clockSpeed)
        {
            base.device_name = "NCR53C90";
            _startAddress = startAddress;
            _endAddress = startAddress + Window - 1;

            SetLogFilter(LogMask.LOG_COMMAND);

            _regs = new Registers();

            DeviceStart();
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

        #region Abstract SCSIDevice implementation

        /// <summary>
        /// Initialize device — called once at startup
        /// </summary>
        public override void DeviceStart()
        {
            _regs.config = 0;
            _regs.bus_id = 0;
            _regs.select_timeout = 0;

            DeviceReset();
        }

        /// <summary>
        /// Reset the device to power-on state
        /// </summary>
        public override void DeviceReset()
        {
            _regs.fifo_pos = 0;
            for (int i = 0; i < 16; i++)
                _regs.fifo[i] = 0;

            _regs.clock_conv = 2;
            _regs.sync_period = 5;
            _regs.sync_offset = 0;
            _regs.seq = 0;
            _regs.config &= 7; // preserve bus ID bits only
            _regs.status = 0;
            _regs.istatus = 0;
            _regs.irq = false;
            FireInterrupt(false);

            _regs.state = (int)MainState.IDLE;
            if (scsi_bus != null)
            {
                SCSIControl waitMask = SCSIControl.S_SEL | SCSIControl.S_BSY | SCSIControl.S_RST;
                scsi_bus.ControlWait(scsi_refid, waitMask, SCSIControl.S_ALL);
            }

            _regs.drq = false;
            _regs.test_mode = false;
            FireDmaRequest(false);

            if (scsi_bus != null)
                scsi_bus.ControlWrite(scsi_refid, 0, SCSIControl.S_RST);

            _regs.tcount = 0;
            _regs.tcounter = 0;
            _regs.tcounter_mask = 0xFFFF;

            ResetDisconnect();
        }

        /// <inheritdoc/>
        public void Reset() => DeviceReset();

        /// <summary>
        /// SCSI bus control lines changed — called by bus infrastructure
        /// </summary>
        public override void scsi_ctrl_changed()
        {
            if (scsi_bus is null) return;

            uint ctrl = (uint)scsi_bus.ControlRead();
            if ((ctrl & (uint)SCSIControl.S_RST) != 0)
            {
                Log("SCSI bus reset detected");
                return;
            }

            // Disallow further recursion
            if (_regs.stepping == 0)
                Step(false);
        }

        #endregion Abstract SCSIDevice implementation

        #region Clock

        /// <summary>
        /// Called on each clock tick
        /// </summary>
        internal override void Clock()
        {
            Tick();
        }

        // The timer steps on the clock that finds it at 0 or below, TimerTicks + 1 clocks from
        // now; until then a clock only counts it down. A disabled chip neither counts nor
        // steps, but it may be enabled again at any time with no register access to wake the
        // bus, so it keeps the bus on every clock.
        internal override long ClocksUntilStep()
        {
            if (!IsEnabled) return 1;
            if (!_regs.TimerEnabled) return long.MaxValue;
            return _regs.TimerTicks <= 0 ? 1 : (long)_regs.TimerTicks + 1;
        }

        internal override void SkipClocks(long clocks)
        {
            if (IsEnabled && _regs.TimerEnabled) _regs.TimerTicks -= (int)clocks;
        }

        /// <summary>
        /// Scheduler-driven tick — advances the chip's internal timer one cycle.
        /// </summary>
        /// <remarks>
        /// The host can either pump <c>SCSIBus.Clock()</c> (which forwards to
        /// the parameterless <c>Clock()</c>) or register the chip with
        /// <c>MachineBuilder.RegisterScheduledChip</c> so the device scheduler
        /// drives <see cref="Tick"/> directly. Both paths are safe — the timer
        /// simply ticks until it expires and fires the next <c>Step()</c>.
        /// </remarks>
        public void Tick()
        {
            if (!IsEnabled) return;

            if (_regs.TimerEnabled)
            {
                if (_regs.TimerTicks <= 0)
                {
                    _regs.TimerEnabled = false;
                    Step(true);
                }
                else
                {
                    _regs.TimerTicks--;
                }
            }
        }

        /// <inheritdoc/>
        public void Clock(in SchedulerTick tick) => Tick();

        #endregion Clock

        #region External Chip Interface — Read/Write

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            byte offset = (byte)((address - _startAddress) & 0x0F);
            return Read(offset);
        }

        /// <summary>
        /// Debug-safe read used by the Cli chip browser. Returns the same value
        /// <see cref="ReadByte"/> would, but without the side effects: the FIFO
        /// is not popped and the Interrupt-Status register is not cleared.
        /// </summary>
        /// <param name="address">Full bus address.</param>
        /// <returns>Register value, side-effect free.</returns>
        public byte PeekByte(uint address)
        {
            byte offset = (byte)((address - _startAddress) & 0x0F);
            return Read(offset, peek: true);
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            byte offset = (byte)((address - _startAddress) & 0x0F);
            Write(offset, value);
        }

        /// <summary>
        /// Read from NCR 53C90 register (live read — applies hardware side effects).
        /// </summary>
        public byte Read(byte offset) => Read(offset, peek: false);

        /// <summary>
        /// Core register read. When <paramref name="peek"/> is true the FIFO pop
        /// (offset 2) and the Interrupt-Status clear (offset 5) are suppressed so
        /// a debugger can inspect the chip without disturbing the transfer.
        /// </summary>
        /// <param name="offset">Register offset 0..15.</param>
        /// <param name="peek">True for a side-effect-free debug read.</param>
        /// <returns>Register value.</returns>
        private byte Read(byte offset, bool peek)
        {
            switch (offset)
            {
                case 0: return ReadTransferCounterLo();
                case 1: return ReadTransferCounterHi();
                case 2: return peek ? (_regs.fifo_pos > 0 ? _regs.fifo[0] : (byte)0) : ReadFIFO();
                case 3: return ReadCommand();
                case 4: return ReadStatus();
                case 5: return peek ? _regs.istatus : ReadInterruptStatus();
                case 6: return ReadSequenceStep();
                case 7: return ReadFIFOFlags();
                case 8: return ReadConfig();
                default: return 0xFF;
            }
        }

        /// <summary>
        /// Write to NCR 53C90 register
        /// </summary>
        public void Write(byte offset, byte data)
        {
            switch (offset)
            {
                case 0: WriteTransferCountLo(data); break;
                case 1: WriteTransferCountHi(data); break;
                case 2: WriteFIFO(data); break;
                case 3: WriteCommand(data); break;
                case 4: WriteBusId(data); break;
                case 5: WriteTimeout(data); break;
                case 6: WriteSyncPeriod(data); break;
                case 7: WriteSyncOffset(data); break;
                case 8: WriteConfig(data); break;
                case 9: WriteClockConversion(data); break;
                case 10: WriteTest(data); break;
                default: break;
            }
        }

        #endregion External Chip Interface

        #region DMA Interface

        /// <summary>
        /// DMA read — pop byte from FIFO for DMA controller
        /// </summary>
        public byte DmaRead()
        {
            byte r = _regs.FifoPop();

            if ((_regs.sync_offset != 0) ||
                ((scsi_bus!.ControlRead() & (int)SCSIControl.S_PHASE_MASK) != (int)SCSIControl.S_PHASE_DATA_IN))
            {
                DecrementTransferCounter();
            }
            CheckDrq();
            Step(false);
            return r;
        }

        /// <summary>
        /// DMA write — push byte into FIFO from DMA controller
        /// </summary>
        public void DmaWrite(byte val)
        {
            _regs.FifoPush(val);
            DecrementTransferCounter();
            CheckDrq();
            Step(false);
        }

        #endregion DMA Interface

        #region Register Read Methods

        private byte ReadTransferCounterLo()
        {
#if DEBUG_DETAIL
            Log($"tcounter_lo_r 0x{(_regs.tcounter & 0xFF):X2}");
#endif
            return (byte)(_regs.tcounter & 0xFF);
        }

        private byte ReadTransferCounterHi()
        {
#if DEBUG_DETAIL
            Log($"tcounter_hi_r 0x{((_regs.tcounter >> 8) & 0xFF):X2}");
#endif
            return (byte)((_regs.tcounter >> 8) & 0xFF);
        }

        private byte ReadFIFO()
        {
            byte r;
            if (_regs.fifo_pos > 0)
            {
                r = _regs.fifo[0];
                _regs.fifo_pos--;
                for (int i = 0; i < _regs.fifo_pos; i++)
                    _regs.fifo[i] = _regs.fifo[i + 1];
            }
            else
            {
                r = 0;
            }

            CheckDrq();
#if DEBUG_DETAIL
            Log($"fifo_r 0x{r:X2} fifo_pos {_regs.fifo_pos}");
#endif
            return r;
        }

        private byte ReadCommand()
        {
#if DEBUG_DETAIL
            Log($"command_r 0x{_regs.command[0]:X2}");
#endif
            return _regs.command[0];
        }

        private byte ReadStatus()
        {
            uint ctrl = (uint)scsi_bus!.ControlRead();
            byte res = (byte)(_regs.status
                | ((ctrl & (uint)SCSIControl.S_MSG) != 0 ? 4 : 0)
                | ((ctrl & (uint)SCSIControl.S_CTL) != 0 ? 2 : 0)
                | ((ctrl & (uint)SCSIControl.S_INP) != 0 ? 1 : 0));

#if DEBUG_DETAIL
            Log($"status_r 0x{res:X2}");
#endif
            return res;
        }

        private byte ReadInterruptStatus()
        {
            byte res = _regs.istatus;

            if (_regs.irq)
            {
                _regs.status &= unchecked((byte)~((byte)StatusFlags.GrossError | (byte)StatusFlags.ParityError | (byte)StatusFlags.TransferComplete));
                _regs.istatus = 0;
                _regs.seq = 0;
            }
            CheckIrq();
            if (res != 0)
                CommandPopAndChain();

#if DEBUG_DETAIL
            Log($"istatus_r 0x{res:X2}");
#endif
            return res;
        }

        private byte ReadSequenceStep()
        {
#if DEBUG_DETAIL
            Log($"seq_step_r {_regs.seq}");
#endif
            return _regs.seq;
        }

        private byte ReadFIFOFlags()
        {
            return (byte)_regs.fifo_pos;
        }

        private byte ReadConfig()
        {
            return _regs.config;
        }

        #endregion Register Read Methods

        #region Register Write Methods

        private void WriteTransferCountLo(byte data)
        {
            _regs.tcount = (_regs.tcount & ~0xFFu) | data;
#if DEBUG_DETAIL
            Log($"tcount_lo_w 0x{data:X2}");
#endif
        }

        private void WriteTransferCountHi(byte data)
        {
            _regs.tcount = (_regs.tcount & ~0xFF00u) | ((uint)data << 8);
#if DEBUG_DETAIL
            Log($"tcount_hi_w 0x{data:X2}");
#endif
        }

        private void WriteFIFO(byte data)
        {
#if DEBUG_DETAIL
            Log($"fifo_w 0x{data:X2} fifo_pos {_regs.fifo_pos}");
#endif
            if (_regs.fifo_pos != 16)
                _regs.fifo[_regs.fifo_pos++] = data;

            CheckDrq();
            Step(false);
        }

        private void WriteCommand(byte data)
        {
#if DEBUG_DETAIL
            Log($"command_w 0x{data:X2} command_pos {_regs.command_pos}");
#endif
            if (_regs.command_pos == 2)
            {
                _regs.status |= (byte)StatusFlags.GrossError;
                CheckIrq();
                return;
            }

            byte cmd = (byte)(data & 0x7F);
            // Reset chip and Reset SCSI Bus execute immediately when loaded
            if (cmd == (byte)CommandCode.ResetChip || cmd == (byte)CommandCode.ResetSCSIBus)
                _regs.command_pos = 0;

            _regs.command[_regs.command_pos++] = data;
            if (_regs.command_pos == 1)
                StartCommand();
        }

        private void WriteBusId(byte data)
        {
            _regs.bus_id = (byte)(data & 0x07);
#if DEBUG_DETAIL
            Log($"bus_id={_regs.bus_id}");
#endif
        }

        private void WriteTimeout(byte data)
        {
#if DEBUG_DETAIL
            Log($"timeout_w 0x{data:X2}");
#endif
            _regs.select_timeout = data;
        }

        private void WriteSyncPeriod(byte data)
        {
            _regs.sync_period = (byte)(data & 0x1F);
        }

        private void WriteSyncOffset(byte data)
        {
            _regs.sync_offset = (byte)(data & 0x0F);
        }

        private void WriteConfig(byte data)
        {
            _regs.config = data;
            scsi_id = data & 0x07;

            // Test mode can only be cleared by hard/soft reset
            if ((data & 0x08) != 0)
                _regs.test_mode = true;
        }

        private void WriteClockConversion(byte data)
        {
            _regs.clock_conv = (byte)(data & 0x07);
        }

        private void WriteTest(byte data)
        {
            if (_regs.test_mode)
                Log($"test_w 0x{data:X2} — test mode not implemented");
        }

        #endregion Register Write Methods

        #region Internal helpers

        /// <summary>
        /// Reset to disconnected state — release all bus signals except RST
        /// </summary>
        private void ResetDisconnect()
        {
            if (scsi_bus != null)
                scsi_bus.ControlWrite(scsi_refid, 0, ~SCSIControl.S_RST);

            _regs.command_pos = 0;
            _regs.command[0] = 0;
            _regs.command[1] = 0;
            _regs.mode = ChipMode.Disconnected;
        }

        /// <summary>
        /// Set DMA direction
        /// </summary>
        private void DmaSet(DmaDirection dir)
        {
            _regs.dma_dir = dir;
        }

        /// <summary>
        /// Fire IRQ output to host
        /// </summary>
        private void FireInterrupt(bool state)
        {
            OnInterruptChanged?.Invoke(state);
        }

        /// <summary>
        /// Fire DRQ output to host
        /// </summary>
        private void FireDmaRequest(bool state)
        {
            OnDmaRequestChanged?.Invoke(state);
        }

        /// <summary>
        /// Check and update IRQ output
        /// </summary>
        internal void CheckIrq()
        {
            bool oldIrq = _regs.irq;
            _regs.irq = _regs.istatus != 0;
            if (_regs.irq != oldIrq)
                FireInterrupt(_regs.irq);
        }

        /// <summary>
        /// Check and update DRQ output based on DMA direction and FIFO state
        /// </summary>
        internal virtual void CheckDrq()
        {
            bool drqState = _regs.drq;

            switch (_regs.dma_dir)
            {
                case DmaDirection.None:
                    drqState = false;
                    break;

                case DmaDirection.In: // device to memory
                    if (_regs.sync_offset == 0)
                        drqState = _regs.fifo_pos > 0;
                    else
                        drqState = (_regs.status & (byte)StatusFlags.TransferCountZero) == 0 && _regs.fifo_pos > 0;
                    break;

                case DmaDirection.Out: // memory to device
                    drqState = (_regs.status & (byte)StatusFlags.TransferCountZero) == 0 && _regs.fifo_pos < 16;
                    break;
            }

            if (drqState != _regs.drq)
            {
                _regs.drq = drqState;
                FireDmaRequest(_regs.drq);
            }
        }

        /// <summary>
        /// Decrement transfer counter and set TC0 flag when zero
        /// </summary>
        internal void DecrementTransferCounter(int count = 1)
        {
            if (!_regs.dma_command)
                return;

            if ((_regs.status & (byte)StatusFlags.TransferCountZero) == 0)
                _regs.tcounter = (_regs.tcounter - (uint)count) & _regs.tcounter_mask;
            else
                _regs.tcounter = 0;

            if (_regs.tcounter == 0)
                _regs.status |= (byte)StatusFlags.TransferCountZero;

            CheckDrq();
        }

        /// <summary>
        /// Load transfer counter from tcount latch (on DMA command start)
        /// </summary>
        internal virtual void LoadTransferCounter()
        {
            LogMasked(LogMask.LOG_COMMAND, $"DMA command: tcounter reloaded to {_regs.tcount & _regs.tcounter_mask}");
            _regs.tcounter = _regs.tcount & _regs.tcounter_mask;

            // Clear transfer count zero flag when counter is reloaded
            _regs.status &= unchecked((byte)~(byte)StatusFlags.TransferCountZero);
        }

        /// <summary>
        /// Schedule a delay in clock-converted cycles
        /// </summary>
        private void Delay(int cycles)
        {
            int conv = _regs.clock_conv != 0 ? _regs.clock_conv : 8;
            cycles *= conv;
            _regs.AdjustTimer(cycles);
        }

        /// <summary>
        /// Schedule a delay in raw clock cycles
        /// </summary>
        private void DelayCycles(int cycles)
        {
            _regs.AdjustTimer(cycles);
        }

        /// <summary>
        /// Pop completed command and start queued command if any
        /// </summary>
        private void CommandPopAndChain()
        {
            if (_regs.command_pos > 0)
            {
                _regs.command_pos--;
                if (_regs.command_pos > 0)
                {
                    _regs.command[0] = _regs.command[1];
                    StartCommand();
                }
            }
        }

        /// <summary>
        /// Validate that the command is valid for the current chip mode.
        /// Matches MAME check_valid_command for base 53C90.
        /// </summary>
        public virtual bool CheckValidCommand(byte cmd)
        {
            int subcmd = cmd & 0x0F;
            switch ((cmd >> 4) & 0x07)
            {
                case 0: return subcmd <= 3;
                case 4: return _regs.mode == ChipMode.Disconnected && subcmd <= 5;
                case 2: return _regs.mode == ChipMode.Target && subcmd <= 11 && subcmd != 6;
                case 1: return _regs.mode == ChipMode.Initiator && (subcmd <= 2 || subcmd == 8 || subcmd == 10);
            }
            return false;
        }

        #endregion Internal helpers
    }
}

// ─────────────────────────────────────────────────────────────────────────
// Known limitations / legacy preservation notes
// ─────────────────────────────────────────────────────────────────────────
//
// 1. The selection timeout is the data sheet's 8192 x STIMREG x CCF input
//    clocks. The legacy port shortened it to one CCF unit; that shortcut is
//    gone (2026-11-03, SunESPBoardSelectionTimeoutTests in Chips.Sun).
//
// 2. Test mode (Config1 bit 3) is acknowledged but unimplemented — writing
//    register 0x0A (TestMode) only logs. Matches the legacy behaviour.
//
// 3. ChipBase inheritance is NOT used because the chip MUST derive from
//    Buses.SCSI.SCSIDevice in order to plug onto the SCSIBus. IChip /
//    ISchedulableDevice / IMemoryDevice are implemented manually instead.
//    The scheduler-driven Tick() and the SCSIBus-driven Clock() forward to
//    the same internal timer, so a host drives ONE of them: driving both
//    counts every delay down twice per input clock and halves each timeout.
//
// 4. Reselect, target-mode commands (0x20-0x2B), and SelectWithATN3 (0x46)
//    are decoded by CheckValidCommand but the state-machine transitions
//    fall through to the default "unimplemented" log. The legacy port
//    preserves this hole — Sun-3/Sun-4 only exercise initiator mode.
//
// 5. The FIFO uses memmove-style shift on every pop (O(n) per byte). This
//    matches the MAME C++ reference implementation verbatim and is well
//    within budget at 25 MHz chip clock with a 16-byte FIFO.
