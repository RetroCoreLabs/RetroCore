//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Machines;
using RetroCore.Chips.Commodore.Agnus;
using RetroCore.Chips.Commodore.Bus;
using RetroCore.Chips.Commodore.Paula;
using RetroCore.Chips.MOS.CIA.MOS6526;
using RetroCore.CPU.Base;
using RetroCore.CPU.MC68K;
using RetroCore.Machines.Amiga.Board;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Scheduler;
using RetroCore.SystemBus;

namespace RetroCore.Machines.Amiga
{
    /// <summary>
    /// What every Amiga shares: the three custom chips, two 8520 CIAs, interrupts, drives, input, sound and
    /// the ROM. The memory map of each model is in <c>AmigaBoard</c>.
    /// </summary>
    /// <remarks>
    /// The processor tells the scheduler of each memory access, so the chips have moved to the exact clock
    /// when a register or a memory word is read or written, and Agnus can make the processor wait.
    /// </remarks>
    public abstract partial class AmigaMachineBase : MachineBase, IGraphicsMachine, IConfigurableMachine
    {
        /// <summary>
        /// PAL clock of the 68000: the 28.37516 MHz crystal divided by 4 (A500/A2000 Technical Reference
        /// Manual, section 3.1). It is two colour clocks on every model.
        /// </summary>
        public const double PalClockHz = 7_093_790;

        private const string KickstartSlot = "kickstart";
        private const string SlowRamName = "Slow RAM";
        private const uint SlowRamStart = 0xC00000;

        private readonly AmigaModel _model;
        private readonly AmigaBoard _board;
        private readonly MC68KCpu _cpu;
        private readonly AmigaBusTiming _timing;
        private byte[] _slowRam = Array.Empty<byte>();
        private bool _romAtZero;
        private RomSlotResult? _kickstartRom;
        private PortsSources _portsSources;

        // The parts on the INT2 wire.
        [Flags]
        private enum PortsSources
        {
            None = 0,
            CiaA = 1,
            Scsi = 2,
            Ide = 4,
            Network = 8,
        }

        // One 68000 instruction, and the RESET line the instruction of that name pulls.
        private readonly struct Step : IScheduledCpuStep
        {
            private readonly AmigaMachineBase _machine;

            public Step(AmigaMachineBase machine)
            {
                _machine = machine;
            }

            public void Execute()
            {
                MC68KCpu cpu = _machine._cpu;
                cpu.ExecuteOneSafe();
                if (cpu.State.ResetPending == 0) return;
                cpu.State.ResetPending = 0;
                if (!_machine.ChangeProcessor()) _machine.ResetChips();
                // A system that switched the unit of the 68060 on and now starts Kickstart again.
                _machine.SwitchFloatingPointOfThe68060Off();
            }
        }

        /// <summary>
        /// Builds the machine.
        /// </summary>
        /// <param name="model">
        /// Which Amiga it is.
        /// </param>
        /// <param name="slowRamKilobytes">
        /// Memory at <c>$C00000</c>: 0, 512, 1024 or 1536. Only the Amiga 500 has a place for it.
        /// </param>
        /// <param name="kickstart">
        /// A Kickstart image, or null to look for the file in the machine's ROM folder.
        /// </param>
        private protected AmigaMachineBase(AmigaModel model, int slowRamKilobytes, byte[]? kickstart)
            : this(new AmigaBoard(model), model, slowRamKilobytes, kickstart)
        {
        }

        private AmigaMachineBase(AmigaBoard board, AmigaModel model, int slowRamKilobytes, byte[]? kickstart)
            : base(board.Bus, new MC68KCpu(board.Bus, model.Processor, model.AddressMask, new CpuOptions { Timing = CpuTiming.Accurate }))
        {
            _model = model;
            _board = board;
            _cpu = (MC68KCpu)Cpu;
            CpuClockHz = PalClockHz / 2 * model.ClocksPerColorClock;
            _cpu.OnInterruptAcknowledged += OfferInterruptAgain;
            _board.Empty.Connect(board.Bus, _cpu);
            _board.Registers.DataLines = _board.Agnus.DataLines;
            _board.Registers.ProcessorWord = _board.Empty.FetchedFromChipBus;

            ConnectCias();
            ConnectChips();
            ConnectFloppy();
            ConnectInput();
            ConnectSound();
            ConnectScsi();
            ConnectIde();
            RegisterScheduledDevices();
            if (model.BoardChip == AmigaBoardChip.Gary) ConnectClock();
            else
            {
                if (!model.HasScsiPort) FitIdePort(true);
                ConnectFolderDrive();
                if (board.Ricoh != null) ConnectRicohClock(board.Ricoh.Chip);
            }
            _timing = new AmigaBusTiming(DeviceScheduler!, board.Agnus, model);
            if (model.BoardChip == AmigaBoardChip.FatGary) ConnectFatGaryParts();
            else _cpu.AttachAccessClock(new CpuAccessClock(DeviceScheduler!, _timing));

            InstallSlowRam(slowRamKilobytes);
            if (kickstart != null) InstallKickstart(kickstart);
            else LoadKickstart(RomVariantCatalogue.DefaultChoice);
            Reset();
        }

        /// <inheritdoc/>
        public IDisplayChip Display => _board.Denise;

        /// <summary>
        /// The processor.
        /// </summary>
        public MC68KCpu Processor => _cpu;

        internal AmigaRegisterBus Registers => _board.Registers;

        internal AgnusBase Agnus => _board.Agnus;

        internal Paula8364 Paula => _board.Paula;

        /// <inheritdoc/>
        public override long Run(int maxInstructions) => RunScheduled(new Step(this), maxInstructions);

        /// <inheritdoc/>
        public override void Reset()
        {
            ResetChips();
            _timing.Reset();
            _cpu.PendingInterruptLevel = 0;
            _cpu.Reset();
            SwitchFloatingPointOfThe68060Off();
            RunState = MachineRunState.Stopped;
        }

        /// <inheritdoc/>
        public override void ColdReset()
        {
            ResetDeviceScheduler();
            Array.Clear(_board.ChipRam);
            Array.Clear(_slowRam);
            PowerOnInput();
            PowerOnScsi();
            PowerOnFastMemory();
            PowerOnProcessorCard();
            NetworkCard?.PowerOn();
            _board.Gary?.PowerOn();
            PowerOnClock();
            base.ColdReset();
        }

        /// <summary>
        /// Takes the options of the machine, for example <c>--rom=NAME</c>. An option the model does not have is left alone.
        /// </summary>
        /// <param name="args">
        /// The options.
        /// </param>
        public void ConfigureFromArgs(string[] args)
        {
            if (args == null) return;
            bool changed = _model.BoardChip == AmigaBoardChip.Gayle ? TakeTrapdoorOptions(args) : _model.BoardChip == AmigaBoardChip.FatGary && TakeFatGaryOptions(args);
            if (_model.BoardChip == AmigaBoardChip.FatGary) changed |= TakeNetworkOptions(args);
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].StartsWith("--rom=", StringComparison.Ordinal))
                {
                    LoadKickstart(args[i].Substring("--rom=".Length).Trim());
                    changed = true;
                }
                else if (_model.BoardChip == AmigaBoardChip.Gary && args[i].StartsWith("--slowram=", StringComparison.Ordinal))
                {
                    string size = args[i].Substring("--slowram=".Length).Trim();
                    if (!int.TryParse(size, out int kilobytes)) throw new ArgumentException("--slowram must be a number of kilobytes, not " + size, nameof(args));
                    InstallSlowRam(kilobytes);
                    changed = true;
                }
                else
                {
                    changed |= TakeFloppyOption(args[i]) || TakeInputOption(args[i]) || TakeSoundOption(args[i])
                        || TakeKeyboardOption(args[i])
                        || (_model.BoardChip != AmigaBoardChip.Gary && !_model.HasScsiPort && TakeCdRomOption(args[i]))
                        || (_model.BoardChip == AmigaBoardChip.Gary && TakeAmiga500PartOption(args[i]));
                }
            }
            // The processor reads its first two addresses from the ROM, so it must start again.
            if (changed) ColdReset();
        }

        // Parts that the Amiga 1200 has always or never.
        private bool TakeAmiga500PartOption(string option) => TakeScsiOption(option) || TakeIdeOption(option) || TakeClockOption(option);

        // ── Wires ───────────────────────────────────────────────────────────

        // Port bits: Amiga Hardware Reference Manual, appendix F, "Port Signal Assignments".
        private void ConnectCias()
        {
            _board.CiaA.OnPortRead += ReadCiaA;
            _board.CiaA.OnPortWrite += CiaAPortChanged;
            _board.CiaB.OnPortWrite += CiaBPortChanged;
            if (_model.BoardChip == AmigaBoardChip.Gayle) _board.Cias.OnCiaAWritten += () => SetRomAtZero(false);
            _board.CiaA.OnInterruptChanged += asserted => SetPortsSource(PortsSources.CiaA, asserted);
            _board.CiaB.OnInterruptChanged += _board.Paula.SetExternalLine;
        }

        // INT2 is one wire that several parts can pull low; it is high again when all have let go.
        private void SetPortsSource(PortsSources source, bool asserted)
        {
            PortsSources before = _portsSources;
            _portsSources = asserted ? before | source : before & ~source;
            if ((before == PortsSources.None) != (_portsSources == PortsSources.None)) _board.Paula.SetPortsLine(asserted);
        }

        private void ConnectChips()
        {
            _board.Agnus.ConnectPaula(_board.Paula);
            _board.Agnus.OnBlitterFinished += _board.Paula.BlitterFinished;
            _board.Paula.OnInterruptLevelChanged += level => _cpu.PendingInterruptLevel = level;
            // Event counters: CIA-A counts pictures or periods of the mains, CIA-B counts lines. The parts of the A500
            // are the older ones, with the fault at the roll-over. A pin with nothing on it is high, so
            // the lines are put low here, or the first pulse would not be a rising edge.
            _board.CiaA.TodRollOverFault = _model.HasTodRollOverFault;
            _board.CiaB.TodRollOverFault = _model.HasTodRollOverFault;
            _board.CiaA.SetTodInput(false);
            _board.CiaB.SetTodInput(false);
            if (!_model.CountsMainsPeriods) _board.Agnus.OnVerticalSync += () => Pulse(_board.CiaA);
            _board.Agnus.OnHorizontalSync += () => Pulse(_board.CiaB);
        }

        private static void Pulse(MOS6526 cia)
        {
            cia.SetTodInput(true);
            cia.SetTodInput(false);
        }

        // The processor drops the request when it takes the interrupt. Paula's lines stay as they are
        // until the program clears the request bit.
        private void OfferInterruptAgain(int level, int vector) => _cpu.PendingInterruptLevel = _board.Paula.InterruptLevel;

        // Bits 7 and 6 are the fire buttons, high when not pressed; bits 5 to 2 come from the drive.
        private void ReadCiaA(PortType port, ref byte value)
        {
            if (port == PortType.PORT_A) value = (byte)(0x03 | FireButtonLines() | DriveStatusLines());
        }

        // Bit 0 is OVL: high puts the ROM at address 0. The pin is an input after a reset and is then
        // pulled high, so the processor finds its start address in the ROM.
        private void CiaAPortChanged(PortType port, byte pins)
        {
            if (port == PortType.PORT_A && _model.BoardChip != AmigaBoardChip.Gayle) SetRomAtZero((pins & 1) != 0);
        }

        private void CiaBPortChanged(PortType port, byte pins)
        {
            if (port == PortType.PORT_B) SetDriveControlLines(pins);
        }

        private void SetRomAtZero(bool on)
        {
            if (on == _romAtZero) return;
            _romAtZero = on;
            _board.Bus.SetOverlayEnabled(AmigaBoard.RomOverlay, on);
            _board.Empty.RomAtZero = on;
            if (_timing != null) _timing.RomAtZero = on;
        }

        // ── Clocks, reset ───────────────────────────────────────────────────

        // One tick is one processor clock. The order counts: Agnus gives the slot away and puts words
        // in the other chips' registers before they work in the same colour clock.
        private void RegisterScheduledDevices()
        {
            EnableDeviceScheduler(CpuClockHz);
            // The colour clock is the crystal divided by 8 (Technical Reference Manual, section 3.1).
            const double colorClockHz = PalClockHz / 2.0;
            RegisterDeviceByFrequency(_board.Agnus, colorClockHz, "Agnus");
            RegisterDeviceByFrequency(_board.Denise, colorClockHz, "Denise");
            RegisterDeviceByFrequency(_board.Paula, colorClockHz, "Paula");
            // The CIAs count the E clock, a tenth of the 68000's clock (Hardware Reference Manual, appendix F,
            // "Clock input"). The 68EC020 has no E clock; the board makes one of the same rate.
            RegisterDeviceByFrequency(_board.CiaA, PalClockHz / 10.0, "CIA-A");
            RegisterDeviceByFrequency(_board.CiaB, PalClockHz / 10.0, "CIA-B");
            RegisterFloppyClocks();
            RegisterInputClocks();
            RegisterSoundClocks();
            RegisterScsiClocks();
            RegisterIdeClocks();
            if (_model.CountsMainsPeriods) RegisterDeviceByFrequency(new MainsFrequency(() => Pulse(_board.CiaA)), MainsFrequency.Hz, "Mains frequency");
        }

        // What the RESET line of the board does. Memory keeps its contents.
        private void ResetChips()
        {
            _board.Agnus.Reset();
            _board.Denise.Reset();
            _board.Paula.Reset();
            _board.CiaA.Reset();
            _board.CiaB.Reset();
            ResetFloppy();
            ResetInput();
            ResetSound();
            ResetExpansion();
            ResetIde();
            _board.Scsi?.Reset();
            ResetFloatingPoint();
            _romAtZero = false;
            SetRomAtZero(true);
            WaitForKickstartsMemoryList();
        }

        // ── ROM and slow memory ─────────────────────────────────────────────

        private void InstallSlowRam(int kilobytes)
        {
            if (kilobytes < 0 || kilobytes > 1536 || kilobytes % 512 != 0)
                throw new ArgumentOutOfRangeException(nameof(kilobytes), kilobytes, "Slow memory is 0, 512, 1024 or 1536 KB.");
            if (_slowRam.Length > 0) _board.Bus.RemoveFastMemory(SlowRamStart);
            _slowRam = kilobytes == 0 ? Array.Empty<byte>() : new byte[kilobytes * 1024];
            if (_slowRam.Length == 0) return;
            // Memory comes before devices on the bus, so it covers the chip registers that answer here.
            _board.Bus.InstallFastMemory(SlowRamStart, SlowRamStart + (uint)_slowRam.Length - 1, _slowRam, false, SlowRamName);
        }

        private void LoadKickstart(string version)
        {
            _kickstartRom = FindRom(KickstartSlot, version);
            ReportRoms();
            InstallKickstart(_kickstartRom.IsSatisfied ? _kickstartRom.Data : Array.Empty<byte>());
        }

        // The ROMs of the parts that are in the machine.
        private void ReportRoms()
        {
            List<RomSlotResult> report = new List<RomSlotResult>();
            if (_kickstartRom != null) report.Add(_kickstartRom);
            if (_a590Rom != null) report.Add(_a590Rom);
            if (_blizzardRom != null) report.Add(_blizzardRom);
            SetRomReport(report);
        }

        // The usual file of a ROM slot, or the version asked for under any file name.
        private RomSlotResult FindRom(string slotName, string version)
        {
            Type type = GetType();
            IReadOnlyList<RomSlotResult> found = RomManager.Resolve(type);
            int at = 0;
            while (found[at].Slot != slotName) at++;
            RomSlotResult slot = found[at];
            if (!string.Equals(version, RomVariantCatalogue.DefaultChoice, StringComparison.OrdinalIgnoreCase)
                && !IsVersion(type, slot, version))
            {
                return FindVersion(type, slot, version);
            }
            return slot.State == RomSlotState.Missing ? FirstKnownVersion(type, slot) : slot;
        }

        private static bool IsVersion(Type type, RomSlotResult slot, string version)
        {
            if (slot.Data.Length == 0) return false;
            string sha1 = RomVariantCatalogue.ComputeSha1(slot.Data);
            MachineRomVariantAttribute[] known = RomVariantCatalogue.KnownVariants(type, slot.Slot);
            for (int i = 0; i < known.Length; i++)
            {
                if (string.Equals(known[i].Id, version, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(known[i].Sha1, sha1, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        // With no usual file in the folder: the first version of the machine's list that is there
        // under any file name.
        private static RomSlotResult FirstKnownVersion(Type type, RomSlotResult missing)
        {
            MachineRomVariantAttribute[] known = RomVariantCatalogue.KnownVariants(type, missing.Slot);
            for (int i = 0; i < known.Length; i++)
            {
                RomSlotResult found = FindVersion(type, missing, known[i].Id);
                if (found.IsSatisfied) return found;
            }
            return missing;
        }

        private static RomSlotResult FindVersion(Type type, RomSlotResult usual, string version)
        {
            try
            {
                RomVariantChoice choice = RomVariantCatalogue.Find(type, usual.Slot, version);
                return new RomSlotResult(usual.Slot, RomSlotState.Resolved, usual.Required, usual.Description,
                    choice.Path, choice.Data, RomManager.ComputeMd5(choice.Data),
                    "Loaded " + Path.GetFileName(choice.Path) + ", " + usual.Slot + " " + version);
            }
            catch (ArgumentException ex)
            {
                // Said in the ROM report, with the catalogue's own words, and not replaced by another ROM.
                return new RomSlotResult(usual.Slot, RomSlotState.Missing, usual.Required, usual.Description,
                    null, Array.Empty<byte>(), null, ex.Message);
            }
        }

        // A 256 KB ROM is seen twice in $F80000-$FFFFFF. With no ROM the area is empty and the machine
        // is not started by the host.
        private void InstallKickstart(byte[] image)
        {
            if (image.Length != 0 && image.Length != AmigaBoard.RomBytes && image.Length != AmigaBoard.RomBytes / 2)
                throw new ArgumentException("A Kickstart is 256 KB or 512 KB, not " + image.Length + " bytes.", nameof(image));
            Array.Clear(_board.Rom);
            if (image.Length > 0) Repeat(image, _board.Rom);
            Repeat(_board.Rom, _board.RomAtZero);
        }

        private static void Repeat(byte[] source, byte[] target)
        {
            for (int at = 0; at < target.Length; at += source.Length) Array.Copy(source, 0, target, at, source.Length);
        }
    }
}
