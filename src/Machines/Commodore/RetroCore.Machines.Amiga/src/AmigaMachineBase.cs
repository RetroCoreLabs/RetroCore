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
using RetroCore.Buses.ATA;
using RetroCore.Chips.Commodore.Agnus;
using RetroCore.Chips.Commodore.Bus;
using RetroCore.Chips.Commodore.Denise;
using RetroCore.Chips.Commodore.Paula;
using RetroCore.Chips.MOS.CIA.MOS6526;
using RetroCore.CPU.MC68K;
using RetroCore.Machines.Amiga.Board;
using RetroCore.Machines.Amiga.Expansion;
using RetroCore.Machines.Amiga.Ide;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Scheduler;
using RetroCore.SystemBus;

namespace RetroCore.Machines.Amiga
{
    /// <summary>
    /// The board every Amiga with a 68000 and the original chip set shares: memory map, the three
    /// custom chips, two 8520 CIAs, interrupts and bus timing.
    /// </summary>
    /// <remarks>
    /// The 68000 tells the scheduler of each memory access, so the chips have moved to the exact clock
    /// when a register or a memory word is read or written, and Agnus can make the processor wait.
    /// </remarks>
    public abstract partial class AmigaMachineBase : MachineBase, IGraphicsMachine, IConfigurableMachine
    {
        /// <summary>
        /// PAL processor clock: the 28.37516 MHz crystal divided by 4 (A500/A2000 Technical Reference
        /// Manual, section 3.1).
        /// </summary>
        public const double PalClockHz = 7_093_790;

        private const string KickstartSlot = "kickstart";
        private const string RomOverlay = "Kickstart at 0";
        private const string SlowRamName = "Slow RAM";
        private const uint SlowRamStart = 0xC00000;
        private const int ChipRamBytes = 0x80000;
        private const int RomBytes = 0x80000;
        private const int OverlayBytes = 0x200000;

        private readonly Board _board;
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
        }

        // What is made before the base class can be called.
        private sealed class Board
        {
            public readonly byte[] ChipRam = new byte[ChipRamBytes];
            public readonly byte[] Rom = new byte[RomBytes];
            public readonly byte[] RomAtZero = new byte[OverlayBytes];
            public readonly MOS6526 CiaA = new MOS6526("CIA-A", DeviceType.CIA8520);
            public readonly MOS6526 CiaB = new MOS6526("CIA-B", DeviceType.CIA8520);
            public readonly Paula8364 Paula = new Paula8364();
            public readonly Agnus8371 Agnus;
            public readonly Denise8362 Denise;
            public readonly AmigaRegisterBus Registers;
            public readonly GayleIdePort Ide = new GayleIdePort(new AtaBus(), GayleIdePort.Gayle);
            public readonly AutoconfigChain Expansion = new AutoconfigChain();
            public readonly EmptyAddresses Empty = new EmptyAddresses();
            public readonly SystemBus.SystemBus Bus;

            public Board()
            {
                Agnus = new Agnus8371(ChipRam, (offset, value) => Registers!.WriteFromChip(offset, value));
                Denise = new Denise8362(Agnus.Beam);
                // $DE0000-$DFFFFF always; $C00000-$D7FFFF where no slow memory lies in front of it (the
                // board logic selects the registers there; Kickstart uses that to find the memory).
                Registers = new AmigaRegisterBus(
                    new IAmigaRegisterTarget[] { Agnus, Denise, Paula },
                    (0xDE0000, 0xDFFFFF),
                    (SlowRamStart, 0xD7FFFF));

                Bus = new MachineBuilder()
                    .WithCpuType(CpuArchitecture.MC68000)
                    .Memory()
                        .ROM(0x000000, 0x1FFFFF, RomOverlay).LoadArrayAsOverlay(RomAtZero, enabledAtBoot: true, dropsWrites: true)
                        .Ram(0x000000, 0x07FFFF, ChipRam, "Chip RAM")
                        .Ram(0x080000, 0x1FFFFF, ChipRam, "Chip RAM, repeated")
                        .Device(new AmigaCiaDecoder(CiaA, CiaB), "CIA-A and CIA-B")                 // $A00000-$BFFFFF
                        .Device(Ide, "Gayle IDE port")                                             // $DA0000-$DBFFFF and $DD0000-$DEFFFF, when fitted
                        .Device(Registers, "Custom chip registers")                                 // $C00000-$DFFFFF
                        .Device(Expansion, "Expansion slot")                                        // $E80000-$EFFFFF, and where Kickstart puts a card
                        .Device(Empty, "Nothing")                                                   // $200000-$F7FFFF, what is left; must be the last device
                        .ROM(0xF80000, 0xFFFFFF, "Kickstart").LoadArray(Rom)
                    .Build();
                Bus.SetAddressBusMask(24);
            }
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
                _machine.ResetChips();
            }
        }

        /// <summary>
        /// Builds the machine with the given amount of slow memory.
        /// </summary>
        /// <param name="slowRamKilobytes">
        /// 0, 512, 1024 or 1536.
        /// </param>
        /// <param name="kickstart">
        /// A Kickstart image, or null to look for the file in the machine's ROM folder.
        /// </param>
        protected AmigaMachineBase(int slowRamKilobytes, byte[]? kickstart)
            : this(new Board(), slowRamKilobytes, kickstart)
        {
        }

        private AmigaMachineBase(Board board, int slowRamKilobytes, byte[]? kickstart)
            : base(board.Bus, new MC68KCpu(board.Bus, CpuLevel.M68000))
        {
            _board = board;
            _cpu = (MC68KCpu)Cpu;
            CpuClockHz = PalClockHz;
            _cpu.OnInterruptAcknowledged += OfferInterruptAgain;
            _board.Empty.Connect(board.Bus, _cpu);

            ConnectCias();
            ConnectChips();
            ConnectFloppy();
            ConnectInput();
            ConnectSound();
            ConnectScsi();
            ConnectIde();
            RegisterScheduledDevices();
            _timing = new AmigaBusTiming(DeviceScheduler!, board.Agnus);
            _cpu.AttachAccessClock(new CpuAccessClock(DeviceScheduler!, _timing));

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

        internal Agnus8371 Agnus => _board.Agnus;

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
            base.ColdReset();
        }

        /// <summary>
        /// Takes the options <c>--rom=NAME</c> and <c>--slowram=KB</c>.
        /// </summary>
        /// <param name="args">
        /// The options.
        /// </param>
        public void ConfigureFromArgs(string[] args)
        {
            if (args == null) return;
            bool changed = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].StartsWith("--rom=", StringComparison.Ordinal))
                {
                    LoadKickstart(args[i].Substring("--rom=".Length).Trim());
                    changed = true;
                }
                else if (args[i].StartsWith("--slowram=", StringComparison.Ordinal))
                {
                    string size = args[i].Substring("--slowram=".Length).Trim();
                    if (!int.TryParse(size, out int kilobytes)) throw new ArgumentException("--slowram must be a number of kilobytes, not " + size, nameof(args));
                    InstallSlowRam(kilobytes);
                    changed = true;
                }
                else
                {
                    changed |= TakeFloppyOption(args[i]) || TakeInputOption(args[i]) || TakeSoundOption(args[i])
                        || TakeScsiOption(args[i]) || TakeIdeOption(args[i]) || TakeKeyboardOption(args[i]);
                }
            }
            // The processor reads its first two addresses from the ROM, so it must start again.
            if (changed) ColdReset();
        }

        // ── Wires ───────────────────────────────────────────────────────────

        // Port bits: Amiga Hardware Reference Manual, appendix F, "Port Signal Assignments".
        private void ConnectCias()
        {
            _board.CiaA.OnPortRead += ReadCiaA;
            _board.CiaA.OnPortWrite += CiaAPortChanged;
            _board.CiaB.OnPortWrite += CiaBPortChanged;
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
            // Event counters: CIA-A counts pictures on the A500, CIA-B counts lines. The parts of the A500
            // are the older ones, with the fault at the roll-over. A pin with nothing on it is high, so
            // the lines are put low here, or the first pulse would not be a rising edge.
            _board.CiaA.TodRollOverFault = true;
            _board.CiaB.TodRollOverFault = true;
            _board.CiaA.SetTodInput(false);
            _board.CiaB.SetTodInput(false);
            _board.Agnus.OnVerticalSync += () => Pulse(_board.CiaA);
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
            if (port == PortType.PORT_A) SetRomAtZero((pins & 1) != 0);
        }

        private void CiaBPortChanged(PortType port, byte pins)
        {
            if (port == PortType.PORT_B) SetDriveControlLines(pins);
        }

        private void SetRomAtZero(bool on)
        {
            if (on == _romAtZero) return;
            _romAtZero = on;
            _board.Bus.SetOverlayEnabled(RomOverlay, on);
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
            RegisterDeviceByFrequency(_board.Agnus, CpuClockHz / 2.0, "Agnus");
            RegisterDeviceByFrequency(_board.Denise, CpuClockHz / 2.0, "Denise");
            RegisterDeviceByFrequency(_board.Paula, CpuClockHz / 2.0, "Paula");
            // The CIAs count the 68000's E clock (Hardware Reference Manual, appendix F, "Clock input").
            RegisterDeviceByFrequency(_board.CiaA, CpuClockHz / 10.0, "CIA-A");
            RegisterDeviceByFrequency(_board.CiaB, CpuClockHz / 10.0, "CIA-B");
            RegisterFloppyClocks();
            RegisterInputClocks();
            RegisterSoundClocks();
            RegisterScsiClocks();
            RegisterIdeClocks();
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
            ResetScsi();
            ResetIde();
            _romAtZero = false;
            SetRomAtZero(true);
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
            if (image.Length != 0 && image.Length != RomBytes && image.Length != RomBytes / 2)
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
