//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Scheduling;
using System;
using System.IO;
using RetroCore.Abstractions.Iec;
using RetroCore.Buses.IEC;
using RetroCore.Chips.MOS.VIA.MOS6522;
using RetroCore.CPU.Base;
using RetroCore.CPU.MOS6502;
using RetroCore.Machines.Base.Scheduler;
using RetroIO.Storage.Formats.Images;

namespace RetroCore.Devices.IEC.Lle
{
    /// <summary>
    /// What the real-ROM 1541 and 1571 boards have in common: a 6502, the serial-bus 6522
    /// (VIA1, $1800), the disk-controller 6522 (VIA2, $1C00) with the GCR disk mechanism behind
    /// it, and the way these are wired to the IEC bus and to the CPU.
    /// </summary>
    /// <remarks>
    /// <para>This was moved out of <see cref="Lle1571Drive"/> when the 1541
    /// (<see cref="Lle1541Drive"/>) was added, so the two drives do not each carry a copy. A
    /// drive model adds its memory map, its ROM and the chips only it has (the 1571: a 6526 CIA
    /// and a WD1770), and calls <see cref="CompleteBoard"/> once its bus is built.</para>
    ///
    /// <para><b>VIA1 port B, the IEC serial port</b></para>
    /// <para>The same on both drives; read from the drive ROMs' serial routines and checked by the
    /// bus tests:</para>
    /// <para>
    /// bit 0 DATA IN, bit 1 DATA OUT, bit 2 CLK IN, bit 3 CLK OUT, bit 4 ATNA (ATN acknowledge
    /// out), bits 5-6 device-number jumpers (00 = #8 … 11 = #11), bit 7 ATN IN. An IN bit reads 1
    /// while its line is pulled low on the bus. An OUT bit written 1 pulls its line low (the
    /// board's open-collector inverter), and so does an OUT pin that DDRB makes an input: an open
    /// pin of port B is high. A real 1541 with DDRB 0 reads $1F here, its own CLK and DATA pulled
    /// low (via10 to via13 programs of the C64 test collection). CA1 is
    /// ATN IN, so an ATN edge can interrupt the ROM. The board gate
    /// (<see cref="LleDriveBoard.AtnAckPullsData"/>) pulls DATA low while ATN and ATNA disagree.
    /// </para>
    ///
    /// <para><b>Clock</b></para>
    /// <para>The CPU reads or writes in every one of its clocks. Before each access it
    /// reports that clock, and the board gives the chips on the <see cref="DeviceScheduler"/> one clock
    /// and lets the disk turn for the same time (<see cref="GcrDriveMechanism.Advance"/>). So a register
    /// is read or written in the clock in which the instruction does it.</para>
    /// </remarks>
    public abstract class LleGcrDriveBoard : LleDriveBoard, IIecDriveStateSource
    {
        // ── Fields ──

        private readonly MOS6522VIA _via1;
        private readonly MOS6522VIA _via2;
        private readonly DeviceScheduler _scheduler;

        // Set by CompleteBoard, which every drive model calls in its constructor.
        private SystemBus.SystemBus _bus = null!;
        private CpuMOS6502 _cpu = null!;
        private GcrDriveMechanism _mechanism = null!;

        /// <summary>
        /// The two device-number jumper bits as they sit on VIA1 PB5-6.
        /// </summary>
        private readonly byte _deviceJumperBits;

        /// <summary>
        /// What VIA1 pulls low on the bus (DATA/CLK, with the ATN-acknowledge gate).
        /// </summary>
        private IECLine _via1Lines;

        // ── Constants ──

        /// <summary>
        /// VIA1 register window base — the IEC serial-port side.
        /// </summary>
        protected const uint Via1Base = 0x1800;

        /// <summary>
        /// VIA1 register window end ($1800-$1BFF; the 6522 decodes the low 4 bits).
        /// </summary>
        protected const uint Via1End = 0x1BFF;

        /// <summary>
        /// VIA2 register window base — the disk-controller side.
        /// </summary>
        protected const uint Via2Base = 0x1C00;

        /// <summary>
        /// VIA2 register window end ($1C00-$1FFF; the 6522 decodes the low 4 bits).
        /// </summary>
        protected const uint Via2End = 0x1FFF;

        /// <summary>
        /// VIA1 PB0 — DATA IN (input; 1 = DATA asserted on the bus).
        /// </summary>
        private const byte Pb0DataIn = 0x01;

        /// <summary>
        /// VIA1 PB1 — DATA OUT (output; 1 = drive pulls DATA low).
        /// </summary>
        private const byte Pb1DataOut = 0x02;

        /// <summary>
        /// VIA1 PB2 — CLK IN (input; 1 = CLK asserted on the bus).
        /// </summary>
        private const byte Pb2ClkIn = 0x04;

        /// <summary>
        /// VIA1 PB3 — CLK OUT (output; 1 = drive pulls CLK low).
        /// </summary>
        private const byte Pb3ClkOut = 0x08;

        /// <summary>
        /// VIA1 PB4 — ATNA, ATN-acknowledge (output; XOR'd with ATN IN gates the DATA auto-pull).
        /// </summary>
        private const byte Pb4Atna = 0x10;

        /// <summary>
        /// VIA1 PB5-6 — device-number jumpers (00 = #8 … 11 = #11).
        /// </summary>
        private const byte Pb56DeviceJumpers = 0x60;

        /// <summary>
        /// VIA1 PB7 — ATN IN (input; 1 = ATN asserted on the bus).
        /// </summary>
        private const byte Pb7AtnIn = 0x80;

        /// <summary>
        /// Lowest device number the jumpers can give (jumpers 00).
        /// </summary>
        private const int MinDeviceNumber = 8;

        /// <summary>
        /// Highest device number the jumpers can give (jumpers 11).
        /// </summary>
        private const int MaxDeviceNumber = 11;

        /// <summary>
        /// VIA1's source number on the board's shared /IRQ line.
        /// </summary>
        protected const int Via1IrqSource = 0;

        /// <summary>
        /// VIA2's source number on the board's shared /IRQ line.
        /// </summary>
        protected const int Via2IrqSource = 1;

        // ── Events ──

        /// <summary>
        /// Diagnostic: raised with the drive 6502 PC immediately before each executed instruction.
        /// </summary>
        public event DriveStepObserved? OnDriveStep;

        /// <summary>
        /// Diagnostic: raised with the GCR byte each time the drive ROM reads the head data port
        /// ($1C01) — every byte the read job takes off the disk. Read <see cref="CurrentTrack"/>
        /// at that moment to sort by track.
        /// </summary>
        public event DriveStepObserved? OnHeadByteRead
        {
            add => _mechanism.OnHeadByteRead += value;
            remove => _mechanism.OnHeadByteRead -= value;
        }

        // ── Constructors ──

        /// <summary>
        /// Makes the two VIAs and their scheduler and seats the board at a device number.
        /// The drive model must build its bus and then call <see cref="CompleteBoard"/>.
        /// </summary>
        /// <param name="deviceNumber">
        /// IEC device number; pulled into 8-11, all the jumpers can say.
        /// </param>
        /// <param name="modelName">
        /// The model, for chip names in diagnostics ("1541", "1571").
        /// </param>
        protected LleGcrDriveBoard(int deviceNumber, string modelName)
            : base(deviceNumber, MinDeviceNumber, MaxDeviceNumber)
        {
            // Device 8 → jumpers 00, 9 → 01, 10 → 10, 11 → 11 (PB5 = bit 0, PB6 = bit 1).
            _deviceJumperBits = (byte)((DeviceJumperValue << 5) & Pb56DeviceJumpers);

            _via1 = new MOS6522VIA(modelName + "-VIA1-IEC");
            _via1.SetAddressRange(Via1Base, Via1End);
            _via2 = new MOS6522VIA(modelName + "-VIA2-DISK");
            _via2.SetAddressRange(Via2Base, Via2End);

            // The 6522s are clocked at the drive CPU rate, so each ticks once per drive CPU
            // cycle. The scheduler owns Tick(); Step() pumps it.
            _scheduler = new DeviceScheduler(1_000_000.0);
            _scheduler.RegisterDeviceByInterval(_via1, 1, modelName + "-VIA1");
            _scheduler.RegisterDeviceByInterval(_via2, 1, modelName + "-VIA2");

            // The ROM bit-bangs ATN-ack / CLK / DATA on VIA1 port B; every write of it or of its direction changes
            // what the drive pulls low on the bus.
            _via1.OnPortBOutput += OnVia1PortBOutput;
            _via1.OnPortBDirection += OnVia1PortBOutput;

            // Both 6522 IRQ outputs are tied to the 6502 /IRQ pin. The disk controller is
            // interrupt-driven: VIA2 timer 1 runs the routine that serves the job queue.
            _via1.OnInterruptChanged += OnVia1Irq;
            _via2.OnInterruptChanged += OnVia2Irq;
        }

        // ── Properties ──

        /// <summary>
        /// The drive CPU's current program counter (diagnostic).
        /// </summary>
        public ushort ProgramCounter => _cpu.Registers.State.PC;

        /// <inheritdoc/>
        public override CpuMOS6502 Cpu => _cpu;

        /// <summary>
        /// The drive's internal system bus (diagnostic / test access). Named <c>DriveBus</c> to
        /// avoid colliding with <see cref="IECDevice.Bus"/> (the shared IEC bus the drive is seated on).
        /// </summary>
        public SystemBus.SystemBus DriveBus => _bus;

        /// <summary>
        /// VIA1 — the IEC serial-port-side 6522 (diagnostic / test access).
        /// </summary>
        public MOS6522VIA Via1 => _via1;

        /// <summary>
        /// VIA2 — the disk-controller-side 6522 (diagnostic / test access).
        /// </summary>
        public MOS6522VIA Via2 => _via2;

        /// <summary>
        /// The disk mechanism behind VIA2: head, motor, stepper, speed zone, write protect.
        /// </summary>
        public GcrDriveMechanism Mechanism => _mechanism;

        /// <summary>
        /// The mounted GCR disk, or <c>null</c> when the drive is empty (diagnostic / test access).
        /// </summary>
        public GcrDisk? Disk => _mechanism.Disk;

        /// <summary>
        /// Whether the drive motor is currently spinning (driven by the ROM via VIA2 PB2).
        /// </summary>
        public bool MotorOn => _mechanism.MotorOn;

        /// <summary>
        /// True while the head reads (VIA2 CB2 high), false while it writes.
        /// </summary>
        public bool ReadMode => _mechanism.ReadMode;

        /// <summary>
        /// The head's current 1-based track, or 0 when no disk is mounted (diagnostic).
        /// </summary>
        public int CurrentTrack => _mechanism.CurrentTrack;

        /// <summary>
        /// Diagnostic: total calls that let the disk turn (one per instruction).
        /// </summary>
        public long DiagAdvanceCalls => _mechanism.DiagAdvanceCalls;

        /// <summary>
        /// Diagnostic: such calls that did nothing (motor off or no disk).
        /// </summary>
        public long DiagAdvanceCallsMotorOff => _mechanism.DiagAdvanceCallsMotorOff;

        /// <summary>
        /// Diagnostic: total GCR bits that passed the head.
        /// </summary>
        public long DiagBitsAdvanced => _mechanism.DiagBitsAdvanced;

        /// <summary>
        /// Diagnostic: most bits that passed the head in a single call.
        /// </summary>
        public int DiagMaxBitsPerCall => _mechanism.DiagMaxBitsPerCall;

        /// <summary>
        /// Diagnostic: calls after which the sync line showed a sync mark.
        /// </summary>
        public long DiagSyncPresentedCalls => _mechanism.DiagSyncPresentedCalls;

        /// <summary>
        /// True when the drive CPU has halted (executed a JAM / illegal-stop), which on the
        /// real ROM never happens during normal operation — a useful "the board derailed"
        /// signal for tests.
        /// </summary>
        public override bool IsHalted =>
            (_cpu.Registers.State.stopMode & (StopMode.STOP | StopMode.HALT | StopMode.CRASHED)) != 0;

        /// <summary>
        /// The scheduler that ticks the board's chips, for a drive model to add its own chips to.
        /// </summary>
        protected DeviceScheduler Scheduler => _scheduler;

        // ── Public methods ──

        /// <summary>
        /// Read a byte from the drive's view of memory.
        /// </summary>
        /// <param name="address">
        /// Address in the drive's 16-bit space.
        /// </param>
        /// <returns>
        /// The byte the drive CPU would see.
        /// </returns>
        public byte Peek(uint address) => _bus.ReadMemory(address & 0xFFFF);

        /// <summary>
        /// Write a byte into the drive's view of memory (ROM is read-only).
        /// </summary>
        /// <param name="address">
        /// Address in the drive's 16-bit space.
        /// </param>
        /// <param name="value">
        /// Value to write.
        /// </param>
        public void Poke(uint address, byte value) => _bus.WriteMemory(address & 0xFFFF, value);

        /// <summary>
        /// Hard-reset the drive board: reset the chips, reset the drive CPU, then raise RESET so
        /// the next <see cref="Step"/> services it and fetches the reset vector from the ROM.
        /// The mounted disk stays in.
        /// </summary>
        /// <remarks>
        /// This overrides <see cref="IECDevice.Reset"/> (which releases the device's bus lines);
        /// the lines are released here too — a reset drive must not keep holding CLK/DATA.
        /// </remarks>
        public override void Reset()
        {
            _via1.Reset();
            _via2.Reset();
            ResetModelChips();
            _scheduler.ResetScheduling();
            _cpu.Reset();
            _cpu.RaiseInterrupt(IrqType.RESET);
            // Motor, mode and zone are driven by the ROM through VIA2, whose reset cleared its
            // port latches: the mechanism goes back to "motor off, reading".
            _mechanism.Reset();
            // The VIA resets let go of both IRQ lines; clear the shared state (cycle budget, IRQ
            // sources, last ATN level) and the CPU /IRQ so nothing from before the reset is left.
            ResetSharedState();
            ResetModelState();
            _via1Lines = IECLine.None;
            _cpu.ClearInterrupt(IrqType.IRQ);
            ReleaseAllBusLines();
            // Put the device-number jumpers and the idle bus levels on VIA1's pins, so the ROM
            // reads the right jumpers before the first bus edge arrives. CA1 (ATN IN) is low at
            // rest; the VIA must know that level to see the first ATN as an edge.
            _via1.SetCa1(false);
            PresentBusToVia1();
        }

        /// <inheritdoc/>
        public IecDriveState ReadDriveState()
        {
            GcrDisk? disk = Disk;
            return new IecDriveState
            {
                Track = disk?.CurrentTrack,
                Side = disk != null && disk.HasSecondSide ? disk.Side : null,
                MotorOn = MotorOn,
                LightOn = _mechanism.LightOn,
            };
        }

        /// <summary>
        /// Mount a GCR disk that has no image file behind it, or eject with <c>null</c>. What the
        /// drive writes on such a disk stays on its GCR tracks only.
        /// </summary>
        /// <param name="disk">
        /// The GCR disk to mount, or <c>null</c> to eject.
        /// </param>
        public void MountDisk(GcrDisk? disk)
        {
            _mechanism.Mount(disk, null);
        }

        /// <summary>
        /// Mount a <c>.g64</c> file, the raw tracks of a disk. What the drive writes goes back into the file as
        /// soon as the head stops writing.
        /// </summary>
        /// <remarks>
        /// A disk without a file, or with one the host marks read-only, is write protected.
        /// </remarks>
        /// <param name="file">
        /// The whole file.
        /// </param>
        /// <param name="path">
        /// Where it is, or <c>null</c> for bytes without a file.
        /// </param>
        /// <param name="writeProtected">
        /// Whether the disk is write protected in any case.
        /// </param>
        /// <exception cref="InvalidDataException">
        /// The file is of another kind or is damaged.
        /// </exception>
        public void MountG64(ReadOnlySpan<byte> file, string? path, bool writeProtected)
        {
            GcrDisk disk = G64Disk.Read(file, out G64Image image);
            string[] damaged = G64Disk.DamagedTracks(image);
            for (int i = 0; i < damaged.Length; i++)
            {
                RetroCore.Common.Logger.Log(
                    $"GCR disk: '{path ?? "(no file)"}' has a damaged track, which the drive finds unformatted: {damaged[i]}",
                    RetroCore.Common.Logger.LogLevel.Warning);
            }
            bool canWrite = !writeProtected && path != null && !new FileInfo(path).IsReadOnly;
            _mechanism.Mount(disk, canWrite ? new G64WriteBack(disk, image, path!) : null, !canWrite);
        }

        /// <summary>
        /// Mount a CBM <c>.d64</c> / <c>.d71</c> image: it is converted to GCR tracks for the
        /// head, and every sector the drive writes goes back into the image (and its file) as
        /// soon as the head stops writing. An image that is read-only is a write-protected disk.
        /// </summary>
        /// <param name="image">
        /// The parsed CBM disk image.
        /// </param>
        public void MountD64(CbmDiskImage image)
        {
            _mechanism.Mount(GcrDisk.FromCbmImage(image), image);
        }

        /// <summary>
        /// Runs one drive CPU instruction, or one interrupt entry. The chips and the disk go along clock by
        /// clock: the CPU reports each of its clocks before the bus access of that clock.
        /// </summary>
        /// <returns>
        /// The number of drive CPU cycles it took.
        /// </returns>
        public override int Step()
        {
            OnDriveStep?.Invoke(_cpu.Registers.State.PC);   // diagnostic; null/zero-cost when unused
            return _cpu.ExecuteOne();
        }

        // ── Protected methods ──

        /// <summary>
        /// An instruction that loads, stores or tests a port register does so in its last clock (MCS6500
        /// Hardware Manual, appendix A), so the whole instruction runs when that clock has come. A stored
        /// level is on the serial line only after that clock, so a store runs one clock of the bus later.
        /// </summary>
        /// <remarks>
        /// The openbus programs of the C64 test collection, right on real drives, need both to the clock: the
        /// C64 reads the first two bits 14 clocks after it pulled ATN, and the drive, which stores the next two
        /// 14 clocks after it saw ATN, must neither be too early with those nor too late with the first.
        /// </remarks>
        /// <returns>
        /// The length of the next instruction in clocks, and one bus clock more for a store.
        /// </returns>
        protected override int ClocksUntilStep()
        {
            MOS6502Instruction next = _cpu.NextInstruction;
            return next.WritesMemoryOperand ? next.Cycles + ClockMultiplier : next.Cycles;
        }

        /// <summary>
        /// Finishes the board once the drive model has built its memory bus (with
        /// <see cref="Via1"/> and <see cref="Via2"/> on it): makes the CPU on that bus and the
        /// disk mechanism behind VIA2. Called once, from the drive model's constructor, after the model has put its
        /// own chips on the <see cref="Scheduler"/>: the disk turns after all chips had their clock.
        /// </summary>
        /// <param name="bus">
        /// The drive's own memory bus.
        /// </param>
        protected void CompleteBoard(SystemBus.SystemBus bus)
        {
            _bus = bus;
            _cpu = new CpuMOS6502(bus, CpuLevel6502.NMOS, new CpuOptions { Timing = CpuTiming.Accurate });
            _mechanism = new GcrDriveMechanism(_via2, _cpu);

            // The disk turns with the clock of the board, after the chips had that clock. The CPU reports each of
            // its bus accesses to the board's scheduler, which gives the chips and the disk that clock first.
            _scheduler.RegisterDeviceByInterval(new MechanismClock(this), 1, "disk mechanism");
            _cpu.AttachBusClock(new CpuAccessClock(_scheduler));
        }

        /// <summary>
        /// Resets the chips only this drive model has. Called by <see cref="Reset"/> right after the VIAs.
        /// </summary>
        protected virtual void ResetModelChips()
        {
        }

        /// <summary>
        /// Clears what only this drive model remembers between instructions. Called by <see cref="Reset"/>.
        /// </summary>
        protected virtual void ResetModelState()
        {
        }

        /// <summary>
        /// Called after the bus levels were put on VIA1, with the levels of the two lines a drive
        /// model may also need (the 1571's fast-serial CIA).
        /// </summary>
        /// <param name="srqAsserted">
        /// True when SRQ is pulled low on the bus.
        /// </param>
        /// <param name="dataAsserted">
        /// True when DATA is pulled low on the bus.
        /// </param>
        protected virtual void OnBusPresented(bool srqAsserted, bool dataAsserted)
        {
        }

        /// <summary>
        /// Puts the board's lines on the bus. The base puts VIA1's lines there; a drive model
        /// with more chips on the bus (the 1571's CIA) adds theirs.
        /// </summary>
        /// <param name="via1Lines">
        /// What VIA1 pulls low (DATA/CLK, with the ATN-acknowledge gate).
        /// </param>
        protected virtual void ApplyBusOutput(IECLine via1Lines)
        {
            // Keep a RESET this device may be asserting (it never does; same rule as IecController).
            SetOutput(via1Lines | (OutputLines & IECLine.Reset));
        }

        /// <summary>
        /// Works out again what the board pulls low and puts it on the bus (after a drive model's own line changed).
        /// </summary>
        protected void RefreshBusOutput()
        {
            ApplyBusOutput(_via1Lines);
        }

        /// <summary>
        /// A settled bus change other than RESET (see <see cref="LleDriveBoard.OnBusChanged"/>):
        /// put the new levels on VIA1's pins, signal an ATN edge, and work out the drive's own
        /// lines again (the ATN-acknowledge gate depends on the ATN level).
        /// </summary>
        protected override void PresentBus()
        {
            PresentBusToVia1();
        }

        /// <summary>
        /// The board's shared /IRQ line into the drive 6502: low while any chip pulls it
        /// (<see cref="LleDriveBoard.SetIrqSource"/>), released when all let go.
        /// </summary>
        /// <param name="asserted">
        /// True = at least one chip is pulling /IRQ low.
        /// </param>
        protected override void SetCpuIrq(bool asserted)
        {
            if (asserted)
            {
                _cpu.RaiseInterrupt(IrqType.IRQ);
            }
            else
            {
                _cpu.ClearInterrupt(IrqType.IRQ);
            }
        }

        // ── Private methods ──

        /// <summary>
        /// Puts the bus levels on VIA1's port B input pins (DATA IN / CLK IN / ATN IN and the
        /// device-number jumpers) and signals CA1 on an ATN change.
        /// </summary>
        private void PresentBusToVia1()
        {
            bool atnAsserted = Reads(IECLine.Atn);
            bool clkAsserted = Reads(IECLine.Clk);
            bool dataAsserted = Reads(IECLine.Data);
            bool srqAsserted = Reads(IECLine.Srq);

            // IN bits = 1 when the line is asserted; OUT bits read back high when sampled as
            // inputs; jumpers fixed. A pin the ROM made an output is overlaid from ORB by the 6522.
            byte pb = _deviceJumperBits;
            pb |= (byte)(Pb1DataOut | Pb3ClkOut | Pb4Atna);
            if (dataAsserted)
            {
                pb |= Pb0DataIn;
            }
            if (clkAsserted)
            {
                pb |= Pb2ClkIn;
            }
            if (atnAsserted)
            {
                pb |= Pb7AtnIn;
            }
            _via1.SetPortBInput(pb);

            // CA1 follows ATN IN. The ROM chooses the active edge in the PCR; the level is handed
            // over only when it changed.
            if (AtnChanged(atnAsserted))
            {
                _via1.SetCa1(atnAsserted);
            }

            // The drive's DATA line includes the ATN-acknowledge gate, which depends on the ATN
            // level just read.
            RecomputeIecOutput(_via1.PortBOutputRegister, _via1.PortBDirection);

            OnBusPresented(srqAsserted, dataAsserted);
        }

        /// <summary>
        /// VIA1 port B or its direction was written: work out again what the drive pulls low.
        /// </summary>
        /// <param name="data">
        /// The ORB value written.
        /// </param>
        /// <param name="ddr">
        /// The DDRB mask (set bits = output pins).
        /// </param>
        private void OnVia1PortBOutput(byte data, byte ddr)
        {
            RecomputeIecOutput(data, ddr);
        }

        /// <summary>
        /// Turns VIA1's port B output into the bus lines the drive pulls low: DATA OUT (PB1) and
        /// CLK OUT (PB3), and DATA also while ATN and ATNA (PB4) disagree (the board's ATN-acknowledge
        /// gate). A pin that DDRB makes an input is high, so its inverter pulls.
        /// </summary>
        /// <param name="orb">
        /// The latched port B output register (ORB).
        /// </param>
        /// <param name="ddr">
        /// The DDRB mask (set bits = output pins).
        /// </param>
        private void RecomputeIecOutput(byte orb, byte ddr)
        {
            byte effective = (byte)(orb | ~ddr);

            bool driveDataOut = (effective & Pb1DataOut) != 0;
            bool driveClkOut = (effective & Pb3ClkOut) != 0;
            bool atna = (effective & Pb4Atna) != 0;

            bool atnAck = AtnAckPullsData(Reads(IECLine.Atn), atna);

            IECLine lines = IECLine.None;
            if (driveDataOut || atnAck)
            {
                lines |= IECLine.Data;
            }
            if (driveClkOut)
            {
                lines |= IECLine.Clk;
            }

            _via1Lines = lines;
            ApplyBusOutput(lines);
        }

        private void OnVia1Irq(bool asserted)
        {
            SetIrqSource(Via1IrqSource, asserted);
        }

        private void OnVia2Irq(bool asserted)
        {
            SetIrqSource(Via2IrqSource, asserted);
        }

        // The disk mechanism as a part on the board's scheduler: it turns the disk for each clock of the board.
        // The board's clock can be faster than 1 MHz (the 1571 at 2 MHz), which the mechanism has to be told.
        private sealed class MechanismClock : ISchedulableDevice
        {
            private readonly LleGcrDriveBoard _board;

            public MechanismClock(LleGcrDriveBoard board) => _board = board;

            public void Clock(in SchedulerTick tick)
            {
                _board._mechanism.Advance((int)tick.Clocks, _board.ClockMultiplier);
            }
        }
    }
}
