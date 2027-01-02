//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Printing;
using RetroCore.Abstractions.Storage;
using RetroCore.Chips.Base;
using RetroCore.CPU.Base;
using RetroCore.CPU.MOS6502;
using RetroCore.Machines.Base.Cassette;
using RetroCore.Machines.Base.Help;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Scheduler;
using RetroCore.Machines.Base.Storage;
using RetroCore.SystemBus;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// Apple II / IIe machine composed via the canonical
    /// <see cref="RetroCore.SystemBus.SystemBus"/> + fluent
    /// <see cref="MachineBuilder"/>. Ties together a
    /// <see cref="CpuMOS6502"/>, the <see cref="AppleIIKeyboard"/> and
    /// <see cref="AppleIISoftSwitches"/> I/O chips, and the
    /// <see cref="AppleIIMemoryMap"/> routing chip that owns main RAM, aux RAM,
    /// Language-Card RAM, and the internal ROM window.
    ///
    /// <para><b>Memory map</b> (driven by <see cref="AppleIISoftSwitches"/>):</para>
    /// <list type="bullet">
    ///   <item><description><c>$0000..$01FF</c> — zero page + stack (aux when ALTZP).</description></item>
    ///   <item><description><c>$0200..$BFFF</c> — 48 KB RAM (aux when RAMRD/RAMWRT; 80STORE carves text/hi-res pages).</description></item>
    ///   <item><description><c>$C000..$C01F</c> — keyboard chip.</description></item>
    ///   <item><description><c>$C020..$C0FF</c> — soft-switch chip.</description></item>
    ///   <item><description><c>$C100..$CFFF</c> — internal ROM (INTCXROM) or slot firmware.</description></item>
    ///   <item><description><c>$D000..$DFFF</c> — LC RAM bank 1/2 or internal ROM (LCREADRAM + LCBANK2).</description></item>
    ///   <item><description><c>$E000..$FFFF</c> — LC shared RAM or internal ROM (RESET vector at <c>$FFFC/$FFFD</c>).</description></item>
    /// </list>
    /// </summary>
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "Apple II ROMs: the system ROM (Monitor / Applesoft / IIe) and the optional video character ROM")]
    [MediaDirectory(MachineMediaType.Disks, "Disks", "Floppy disk images (.dsk, .nib, .do, .po, .2mg, .woz)")]
    [MediaDirectory(MachineMediaType.HardDisks, "HardDisks", "Hard disk files for the SCSI card (.hdv, .po)")]
    [MediaDirectory(MachineMediaType.Tapes, "Tapes", "Cassette tape files (.wav, .cas)")]
    [MediaDirectory(MachineMediaType.Programs, "Programs", "Apple II programs (.bas, .prg, .bin)")]
    [MachineOption(Name = AppleIIMonitor.Option, Kind = MachineOptionKind.Enum, Default = AppleIIMonitor.Color, RequiresReset = false,
        Values = AppleIIMonitor.Values, ValueLabels = AppleIIMonitor.Labels,
        Description = "The monitor. A monochrome one shows every dot of the picture lit or dark, so 80-column text and double high resolution are sharp and colours become patterns of dots. In an .ini script: machine.start appleiie --args \"--monitor=green\".")]
    [MachineOption(Name = AppleIICards.Option + "1", Kind = MachineOptionKind.Enum, Tab = MachineOptionTab.Cards, Default = AppleIICards.Empty,
        Values = AppleIICards.SerialValues, ValueLabels = AppleIICards.SerialLabels, Description = AppleIICards.Description)]
    [MachineOption(Name = AppleIICards.Option + "2", Kind = MachineOptionKind.Enum, Tab = MachineOptionTab.Cards, Default = AppleIICards.Empty,
        Values = AppleIICards.SerialValues, ValueLabels = AppleIICards.SerialLabels, Description = AppleIICards.Description)]
    [MachineOption(Name = AppleIICards.Option + "3", Kind = MachineOptionKind.Enum, Tab = MachineOptionTab.Cards, Default = AppleIICards.Empty,
        Values = AppleIICards.Values, ValueLabels = AppleIICards.Labels, Description = AppleIICards.Description)]
    [MachineOption(Name = AppleIICards.Option + "4", Kind = MachineOptionKind.Enum, Tab = MachineOptionTab.Cards, Default = AppleIICards.Empty,
        Values = AppleIICards.Values, ValueLabels = AppleIICards.Labels, Description = AppleIICards.Description)]
    [MachineOption(Name = AppleIICards.Option + "5", Kind = MachineOptionKind.Enum, Tab = MachineOptionTab.Cards, Default = AppleIICards.Empty,
        Values = AppleIICards.Values, ValueLabels = AppleIICards.Labels, Description = AppleIICards.Description)]
    [MachineOption(Name = AppleIICards.Option + "7", Kind = MachineOptionKind.Enum, Tab = MachineOptionTab.Cards, Default = AppleIICards.Empty,
        Values = AppleIICards.Slot7Values, ValueLabels = AppleIICards.Slot7Labels, Description = AppleIICards.Description)]
    [MachineOption(Name = AppleIISerialPorts.Line1, Kind = MachineOptionKind.Choice, Tab = MachineOptionTab.Ports, Default = Base.Console.SerialConnectionSetting.Printer, RequiresReset = false,
        Values = AppleIISerialPorts.Values, ValueLabels = AppleIISerialPorts.Labels, ValueDescriptions = AppleIISerialPorts.ValueDescriptions,
        ValueParameters = AppleIISerialPorts.Parameters, Description = AppleIISerialPorts.Description)]
    [MachineOption(Name = AppleIISerialPorts.Line2, Kind = MachineOptionKind.Choice, Tab = MachineOptionTab.Ports, Default = Base.Console.SerialConnectionSetting.Terminal, RequiresReset = false,
        Values = AppleIISerialPorts.Values, ValueLabels = AppleIISerialPorts.Labels, ValueDescriptions = AppleIISerialPorts.ValueDescriptions,
        ValueParameters = AppleIISerialPorts.Parameters, Description = AppleIISerialPorts.Description)]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = Base.Console.ModemPhoneBookOptions.Name, Default = "",
        Repeatable = true, Kind = MachineOptionKind.PhoneBook, RequiresReset = false,
        ValueCheck = typeof(RetroCore.Abstractions.Machines.Console.ModemPhoneBookEntryCheck), Description = Base.Console.ModemPhoneBookOptions.Help)]
    public abstract class AppleIIMachine : MachineBase, IGraphicsMachine, IInputMachine, IVirtualKeyboardMachine, IAudioMachine, IConfigurableMachine, IScreenTextMachine,
        IConsoleHost, IPrinterMachine, IPrinterPortMachine, IPluggablePointerMachine, IMultiCpuDebugMachine, ITapeDeckMachine, IDisposable
    {
        private const int AudioSampleRate = 44100;
        private const string MonitorArg = "--" + AppleIIMonitor.Option + "=";
        private const string SlotArg = "--" + AppleIICards.Option;
        private const int DiskSlotNumber = 6;

        private readonly AppleIIModelConfig _config;
        private readonly RetroCore.SystemBus.SystemBus _bus;
        private readonly CpuMOS6502 _cpu;
        private readonly SpeedLimiter _speedLimiter;
        private readonly AppleIIKeyboard _keyboard;
        private readonly AppleIIDisplay _display;
        private readonly AppleIISoftSwitches _softSwitches;
        private readonly AppleIIMemoryMap _memory;
        private readonly AppleIISpeaker _speaker;
        private readonly AppleCassette _cassette;
        private readonly AppleIISlotManager _slots;
        private readonly AppleIISlot[] _slotLines;
        private IAppleIIProcessor[] _cardProcessors = Array.Empty<IAppleIIProcessor>();
        private IAppleIIProcessor? _busMaster;      // the card that runs instead of the 6502; null: the 6502 runs
        private readonly SoundMixer _mixer;
        private readonly AppleIISerialPorts _serialPorts;
        private readonly SoftVideoSwitch _videoSwitch;
        private uint _litDot = AppleIIMonitor.WhiteDot;

        private long _ticksBeforePowerOn;    // of earlier power-ons, see ReadClock
        private bool _shiftDown;
        private bool _ctrlDown;

        /// <summary>The Apple II family member this instance emulates.</summary>
        public AppleIIModel Model => _config.Model;

        /// <summary>Strongly-typed accessor for the 6502 CPU.</summary>
        public CpuMOS6502 MOS6502 => _cpu;

        /// <summary>Accessor for the memory routing chip — exposes <see cref="AppleIIMemoryMap.MainRam"/> / <see cref="AppleIIMemoryMap.AuxRam"/> / <see cref="AppleIIMemoryMap.InternalRom"/> for tests and ROM loaders.</summary>
        public AppleIIMemoryMap Memory => _memory;

        /// <summary>Backwards-compatible alias for existing tests that used <c>Ram</c> to reach memory. Now returns the memory-map chip.</summary>
        public AppleIIMemoryMap Ram => _memory;

        /// <summary>Strongly-typed accessor for the keyboard chip (<c>$C000..$C01F</c>).</summary>
        public AppleIIKeyboard Keyboard => _keyboard;

        /// <summary>Strongly-typed accessor for the video display chip — reads text memory at <c>$0400..$07FF</c> (page 1) and renders 280×192 ARGB pixels.</summary>
        public AppleIIDisplay Video => _display;

        /// <summary>Strongly-typed accessor for the soft-switch state machine (<c>$C020..$C0FF</c>).</summary>
        public AppleIISoftSwitches SoftSwitches => _softSwitches;

        /// <summary>Strongly-typed accessor for the 1-bit speaker (<c>$C030</c> toggle).</summary>
        public AppleIISpeaker Speaker => _speaker;

        /// <summary>Strongly-typed accessor for the cassette interface (<c>$C020</c> TAPEOUT / <c>$C060</c> TAPEIN).</summary>
        public AppleCassette Cassette => _cassette;

        /// <summary>The peripheral-slot bus. Install cards with <see cref="InstallCard"/>.</summary>
        public AppleIISlotManager Slots => _slots;

        /// <summary>The serial lines of the cards in slot 1 and slot 2.</summary>
        public AppleIISerialPorts SerialPorts => _serialPorts;

        /// <inheritdoc/>
        IMachineConsole IConsoleHost.PrimaryConsole => _serialPorts.PrimaryConsole;

        /// <inheritdoc/>
        IReadOnlyList<IMachineConsole> IConsoleHost.Consoles => _serialPorts.Consoles;

        /// <inheritdoc/>
        public IReadOnlyList<IPrinterDevice> Printers => _serialPorts.Printers.Printers;

        /// <inheritdoc/>
        public IReadOnlyList<PortPrinter> PrinterPorts => _serialPorts.Printers.PrinterPorts;

        /// <inheritdoc/>
        public event PrinterListChangedHandler PrintersChanged
        {
            add => _serialPorts.Printers.PrintersChanged += value;
            remove => _serialPorts.Printers.PrintersChanged -= value;
        }

        /// <summary>Ends the calls of modems. A host calls it when it lets the machine go.</summary>
        public void Dispose() => _serialPorts.Close();

        /// <summary>Install a peripheral <paramref name="card"/> into expansion <paramref name="slot"/> (1-7).</summary>
        /// <param name="slot">Slot number 1..7 (Disk II conventionally slot 6).</param>
        /// <param name="card">The card to install.</param>
        public void InstallCard(int slot, IAppleIICard card)
        {
            _slots.Install(slot, card);
            CardsChanged();
        }

        /// <summary>Whether there is an AppleMouse II card in a slot.</summary>
        public bool PointerPluggedIn
        {
            get
            {
                for (int slot = 1; slot <= 7; slot++) if (_slots.CardInSlot(slot) is MouseCard) return true;
                return false;
            }
        }

        /// <inheritdoc/>
        public void MovePointer(int deltaX, int deltaY, bool button1, bool button2)
        {
            for (int slot = 1; slot <= 7; slot++) (_slots.CardInSlot(slot) as MouseCard)?.Move(deltaX, deltaY, button1);
        }

        // The machine itself looks at two kinds of cards: one with a picture and one with a processor.
        private void CardsChanged()
        {
            _videoSwitch.Card = _slots.CardInSlot(3) as VideotermCard;

            List<IAppleIIProcessor> processors = new List<IAppleIIProcessor>();
            for (int slot = 1; slot <= 7; slot++)
            {
                if (_slots.CardInSlot(slot) is IAppleIIProcessor processor) processors.Add(processor);
            }
            _cardProcessors = processors.ToArray();
        }

        // A card has taken the bus or given it back. Of two cards that want it the one in the lower slot has it.
        private void FindBusMaster()
        {
            _busMaster = null;
            for (int i = 0; i < _slotLines.Length && _busMaster == null; i++) _busMaster = _slotLines[i].BusMaster;
        }

        /// <summary>The 6502, and the processor of each card that has one.</summary>
        /// <returns>The processors; the 6502 is the first.</returns>
        public IReadOnlyList<DebuggableCpu> GetDebuggableCpus()
        {
            List<DebuggableCpu> cpus = new List<DebuggableCpu>(1 + _cardProcessors.Length)
            {
                new DebuggableCpu("6502", _cpu, true, AppleIIClock.CpuHz),
            };
            for (int i = 0; i < _cardProcessors.Length; i++)
            {
                IAppleIIProcessor processor = _cardProcessors[i];
                string name = i == 0 ? processor.CpuName : processor.CpuName + "-" + (i + 1);
                cpus.Add(new DebuggableCpu(name, processor.Cpu, false, processor.Cpu.ClockSpeed));
            }
            return cpus;
        }

        /// <inheritdoc/>
        public override bool IsCpuAtDebugStop => base.IsCpuAtDebugStop || StoppedCardCpu() != null;

        /// <inheritdoc/>
        bool IMultiCpuDebugMachine.HasBus(CpuBase processor) => ReferenceEquals(processor, _busMaster?.Cpu ?? _cpu);

        // The processor of a card that a debugger or an error has stopped, whether it has the bus or not.
        private CpuBase? StoppedCardCpu()
        {
            for (int i = 0; i < _cardProcessors.Length; i++)
            {
                if (_cardProcessors[i].Cpu.StopMode != StopMode.NONE) return _cardProcessors[i].Cpu;
            }
            return null;
        }

        private bool IsACardHeld()
        {
            for (int i = 0; i < _cardProcessors.Length; i++)
            {
                if (IsHeldByDebugger(_cardProcessors[i].Cpu)) return true;
            }
            return false;
        }

        private DiskIICard? _diskII;

        // The Disk II's name for the storage manager, which holds the files of its disks, and for the user.
        private const string DiskSlot = "disk";

        /// <summary>
        /// Puts a disk of sectors, held in memory, in drive 1 of the Disk II in slot 6. The first disk also brings
        /// the card, with its real ROMs from the machine's <c>ROMs</c> folder.
        /// </summary>
        /// <param name="image">Raw 143,360-byte sector image.</param>
        /// <param name="prodosOrder">True for ProDOS (<c>.po</c>) sector order, false for DOS 3.3.</param>
        /// <param name="readOnly">True for a write protected disk.</param>
        /// <returns><c>true</c> when mounted; otherwise the reason is in the log.</returns>
        public bool LoadDisk(byte[] image, bool prodosOrder, bool readOnly = false) =>
            MountDiskData(0, prodosOrder ? "disk.po" : "disk.dsk", image, readOnly);

        /// <summary>
        /// Puts a <c>.woz</c> bit-stream disk, held in memory, in drive 1 of the Disk II in slot 6.
        /// </summary>
        /// <param name="data">The whole <c>.woz</c> file.</param>
        /// <returns><c>true</c> when mounted; otherwise the reason is in the log.</returns>
        public bool LoadWoz(byte[] data) => MountDiskData(0, "disk.woz", data, readOnly: false);

        private bool MountDiskData(int drive, string name, byte[] data, bool readOnly)
        {
            _diskII?.SaveDisk(drive);
            return data != null && data.Length != 0
                && StorageManager.MountFromData(DiskSlot, drive, name, data, readOnly)
                && DriveFile.Insert(StorageManager, DiskSlot, drive, readOnly, isProtected => InsertDisk(drive, isProtected), () => _diskII?.Eject(drive));
        }

        private bool MountDiskFile(int drive, string path, bool readOnly)
        {
            _diskII?.SaveDisk(drive);
            return DriveFile.Mount(StorageManager, DiskSlot, drive, path, readOnly, isProtected => InsertDisk(drive, isProtected), () => _diskII?.Eject(drive));
        }

        // Put the disk the storage manager holds in its drive. A WOZ disk is known by its header; otherwise it is
        // a disk of sectors whose order the name tells (.po = ProDOS, .dsk/.do = DOS 3.3).
        //
        // The first disk also brings the card, and a card goes into its slot with the power off: the machine is
        // switched off and on, and starts from the disk. After that a disk is changed while the program runs on.
        private bool InsertDisk(int drive, bool readOnly)
        {
            bool cardIsNew = _diskII == null;
            if (!EnsureDiskII()) return false;
            if (!_diskII!.HasSequencerRom)
            {
                RetroCore.Common.Logger.Log(
                    "[Apple II] The Disk II sequencer PROM (341-0028, the P6 chip, 256 bytes) is not in the machine's ROMs folder, so no disk can be read. Put it there as 3410028A.bin and start the machine again.",
                    RetroCore.Common.Logger.LogLevel.Error);
                return false;
            }

            DeviceInfo file = StorageManager.GetDeviceInfo(DiskSlot, drive)!;
            byte[] data = StorageManager.ReadBlock(DiskSlot, drive, 0, (int)file.Size);
            WozImage disk;
            int[]? interleave = null;
            try
            {
                if (WozImage.LooksLikeWoz(data))
                {
                    disk = WozImage.Parse(data);
                }
                else
                {
                    bool prodosOrder = file.FilePath.EndsWith(".po", System.StringComparison.OrdinalIgnoreCase);
                    disk = WozImage.FromSectorImage(data, prodosOrder);
                    interleave = prodosOrder ? DiskIIGcr.ProdosInterleave : DiskIIGcr.Dos33Interleave;
                }
            }
            catch (System.IO.InvalidDataException e)
            {
                RetroCore.Common.Logger.Log("[Apple II] " + e.Message, RetroCore.Common.Logger.LogLevel.Error);
                return false;
            }

            _diskII.MountWoz(disk, drive, readOnly, new DiskIISaver(StorageManager, DiskSlot, drive, interleave).Save);
            if (cardIsNew) ColdReset();
            return true;
        }

        // Create the slot-6 Disk II on first use, with the real boot ROM and, when its dump is
        // there too, the real sequencer PROM, which every disk is read through. Without it the
        // card is still installed (its boot ROM is in the slot) but no disk can be mounted.
        private bool EnsureDiskII()
        {
            if (_diskII != null)
            {
                return true;
            }
            if (!TryFindCardRom(s_diskBootRom, 256, out byte[] bootRom))
            {
                RetroCore.Common.Logger.Log(
                    "[Apple II] Disk II boot ROM (341-0027 / DISK2.ROM) not found in the machine's ROMs folder — cannot mount a floppy.",
                    RetroCore.Common.Logger.LogLevel.Error);
                return false;
            }
            _diskII = TryFindCardRom(s_diskSequencerRom, DiskIISequencer.RomSize, out byte[] sequencerRom)
                ? new DiskIICard(bootRom, sequencerRom, ReadClock, (int)System.Math.Round(AppleIIClock.CpuHz))
                : new DiskIICard(bootRom);
            // Forward the drive motor state to the block manager's drive-active lamp so the host
            // shows a steady "in use" LED while the motor spins (read + write), dark when idle.
            _diskII.MotorChanged += OnDiskMotorChanged;
            _slots.Install(DiskSlotNumber, _diskII);
            return true;
        }

        // The time in CPU cycles, for the tape, the paddles and the Disk II. It only goes up: the CPU's own
        // count starts again at a reset and the scheduler's at power-on, and a tape would then stand still
        // until the count had come back to where it was.
        private long ReadClock() => _ticksBeforePowerOn + DeviceScheduler!.CurrentTick;

        // Declare the two drives of the Disk II in slot 6. They take sector images (.dsk/.do = DOS
        // 3.3 order, .po = ProDOS order) and WOZ bit-stream images (.woz); both are read through the
        // card's real sequencer PROM. Nibble images (.nib) are not read.
        private void RegisterStorageSlots()
        {
            Storage.RegisterSlot(
                new RetroCore.Abstractions.Storage.StorageSlotDescriptor(
                    DiskSlot, RetroCore.Abstractions.Machines.MachineMediaType.Disks, DiskIICard.DriveCount,
                    "Disk II drive (slot 6)", new[] { ".dsk", ".do", ".po", ".woz" },
                    unitLabels: new[] { "Drive 1", "Drive 2" }),
                mountHandler: (unit, stream, name, readOnly) => MountDiskData(unit, name ?? "disk.dsk", ReadAllBytes(stream), readOnly),
                mountFileHandler: MountDiskFile,
                unmountHandler: unit =>
                {
                    DriveFile.Eject(StorageManager, DiskSlot, unit, () => _diskII?.Eject(unit));
                    return true;
                },
                isMountedHandler: unit => _diskII?.DiskIn(unit) != null);
            Storage.SetMountNote(DiskSlot, unit => DriveFile.WriteProtectNote(StorageManager, DiskSlot, unit));

            // The cassette port ($C020 TAPEOUT / $C060 TAPEIN). A .wav is played as sound; a .cas holds bytes, and
            // the standard tape sound is built around them. A new or empty .wav is a blank tape, which is recorded
            // on: the computer has no line that tells play from record, and a tape with something on it is never
            // recorded over.
            Storage.RegisterSlot(
                new RetroCore.Abstractions.Storage.StorageSlotDescriptor(
                    "tape", RetroCore.Abstractions.Machines.MachineMediaType.Tapes, 1,
                    "Cassette", new[] { ".wav", ".cas" }, allowsNewFile: true),
                mountHandler: (_, stream, name, _) => LoadTape(ReadAllBytes(stream), name),
                mountFileHandler: (_, path, readOnly) =>
                {
                    System.IO.FileInfo file = new System.IO.FileInfo(path);
                    if (file.Exists && file.Length != 0) return LoadTape(System.IO.File.ReadAllBytes(path), path);
                    if (IsWav(path)) return !readOnly && _cassette.RecordTo(path);
                    RetroCore.Common.Logger.Log("[Apple II] A new tape must be a .wav file.", RetroCore.Common.Logger.LogLevel.Warning);
                    return false;
                },
                unmountHandler: _ => _cassette.Eject(),
                isMountedHandler: _ => _cassette.IsMounted);
        }

        /// <summary>
        /// Gives no byte counter: the tape of this machine is recorded sound and counts in time only
        /// (<see cref="GetTapeTransport"/>).
        /// </summary>
        /// <param name="slotId">
        /// The slot id.
        /// </param>
        /// <param name="unit">
        /// The unit within the slot.
        /// </param>
        /// <returns>
        /// Always null.
        /// </returns>
        public ITapeDeck? GetTapeDeck(string slotId, int unit) => null;

        /// <summary>
        /// Gives the tape recorder to the tape row of the storage window and to the <c>tape.*</c> commands.
        /// </summary>
        /// <param name="slotId">
        /// The slot id.
        /// </param>
        /// <param name="unit">
        /// The unit within the slot.
        /// </param>
        /// <returns>
        /// The recorder for the tape slot, unit 0; otherwise null.
        /// </returns>
        public ITapeTransport? GetTapeTransport(string slotId, int unit)
        {
            return unit == 0 && string.Equals(slotId, "tape", StringComparison.OrdinalIgnoreCase) ? _cassette : null;
        }

        private static bool IsWav(string? name) => name != null && name.EndsWith(".wav", System.StringComparison.OrdinalIgnoreCase);

        private bool LoadTape(byte[] bytes, string? name) => bytes.Length != 0 && LoadCassette(bytes, IsWav(name));

        // The lamp on the drive is lit while its motor is on.
        private void OnDiskMotorChanged(int drive, bool on) => StorageManager.SetDriveActive(DiskSlot, drive, on);

        // Read a mount stream fully into a byte array (the Disk II card holds the whole image).
        private static byte[] ReadAllBytes(System.IO.Stream stream)
        {
            if (stream is System.IO.MemoryStream ms)
            {
                return ms.ToArray();
            }

            using System.IO.MemoryStream copy = new System.IO.MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        }

        // The ROMs of the cards, by the names their dumps go by. They are not slots of the machine: only the card
        // needs them.
        private static readonly string[] s_diskBootRom = { "3410027A.bin", "341-0027A.bin", "341-0027.bin", "3410027.bin", "DISK2.ROM", "disk2.rom", "diskii.rom" };
        private static readonly string[] s_diskSequencerRom = { "3410028A.bin", "341-0028A.bin", "341-0028.bin", "3410028.bin" };
        private static readonly string[] s_superSerialRom = { "3410065A.BIN", "3410065A.bin", "341-0065-A.bin", "341-0065A.bin" };

        private static readonly string[] s_mouseRom = { "342-0270-C.bin", "342-0270C.bin", "3420270C.bin" };
        private static readonly string[] s_clockRom = { "TimeMaster II H.O. rev 5.bin" };
        private static readonly string[] s_scsiRom = { "341-0437-A.bin", "341-0437A.bin", "3410437A.bin" };
        private static readonly string[] s_videotermRom = { "Videx Videoterm ROM 2.4.bin" };
        private static readonly string[] s_videotermCharacters = { "Videx Videoterm Character ROM Normal.bin" };
        private static readonly string[] s_videotermInverse = { "Videx Videoterm Character ROM Inverse.bin" };

        // Looks for the ROM of a card in the machine's ROMs folder. A file of another size is not it.
        private bool TryFindCardRom(string[] names, int size, out byte[] rom)
        {
            string folder = RetroCore.Abstractions.Paths.RetroCorePaths.GetMachineRomsRoot(GetType());
            for (int i = 0; i < names.Length; i++)
            {
                string path = System.IO.Path.Combine(folder, names[i]);
                if (!System.IO.File.Exists(path)) continue;
                rom = System.IO.File.ReadAllBytes(path);
                if (rom.Length == size) return true;
            }
            rom = Array.Empty<byte>();
            return false;
        }

        private byte[] FindCardRom(string card, string[] names, int size)
        {
            if (TryFindCardRom(names, size, out byte[] rom)) return rom;
            throw new ArgumentException(card + ": put its ROM, the file " + names[0] + " of " + size + " bytes, in the folder "
                + RetroCore.Abstractions.Paths.RetroCorePaths.GetMachineRomsRoot(GetType()) + ".");
        }

        /// <summary>
        /// Mount a cassette tape. A <c>.wav</c> recording is decoded as audio
        /// (TAPEIN follows the waveform); any other file is treated as a raw
        /// payload and the standard Apple II cassette waveform is synthesised
        /// around it. Playback starts immediately; the guest reads it with the
        /// Monitor <c>READ</c> command (or cassette BASIC <c>LOAD</c>).
        /// </summary>
        /// <param name="data">Tape file bytes.</param>
        /// <param name="isWav">True to decode as a PCM <c>.wav</c>; false to synthesise from the raw payload.</param>
        /// <returns><c>true</c> when a tape was mounted.</returns>
        public bool LoadCassette(byte[] data, bool isWav)
        {
            if (data == null) return false;
            if (isWav) return _cassette.MountWav(data);
            _cassette.MountPayload(data);
            return true;
        }

        /// <inheritdoc/>
        RetroCore.Abstractions.Chips.IDisplayChip IGraphicsMachine.Display => _videoSwitch;

        /// <inheritdoc/>
        ISoundMixer IAudioMachine.Mixer => _mixer;

        /// <summary>
        /// Host → Apple II key-mapping summary (applies to every PC keyboard
        /// driving the runner, regardless of layout):
        /// <list type="table">
        ///   <listheader><term>PC key</term><description>Apple II effect</description></listheader>
        ///   <item><term>A-Z / 0-9 / punctuation</term>
        ///         <description>ASCII character (layout-correct when <c>--input=text</c>).</description></item>
        ///   <item><term>CTRL + letter</term>
        ///         <description>ASCII $01-$1A — generates the control character the Apple II's CTRL key produces. <b>CTRL-C ($03)</b> breaks a running BASIC program. CTRL-G ($07) rings the bell. ETC.</description></item>
        ///   <item><term>Shift</term><description>Shift modifier (shifted-symbol row, uppercase).</description></item>
        ///   <item><term>Return / Enter</term><description>CR ($0D).</description></item>
        ///   <item><term>Escape</term><description>ESC ($1B). Applesoft editor enters cursor-movement mode; NOT a program-stop. Use CTRL-C to stop BASIC.</description></item>
        ///   <item><term>Backspace</term><description>$08 (← / Ctrl-H) — delete char left.</description></item>
        ///   <item><term>Delete</term><description>$7F (DEL) — IIe forward-delete; II+ ignores.</description></item>
        ///   <item><term>Tab / arrows</term><description>$09 / $08 $15 $0B $0A.</description></item>
        ///   <item><term>Left Alt</term>
        ///         <description>Open Apple (OA) — IIe paddle button 0 at <c>$C061</c> bit 7 while held. ProDOS / AppleWorks use this for menu shortcuts. On II+ this is Paddle(0) button.</description></item>
        ///   <item><term>Right Alt / AltGr</term>
        ///         <description>Solid Apple (SA) — IIe paddle button 1 at <c>$C062</c> bit 7 while held.</description></item>
        ///   <item><term>Shift+Escape</term><description>exits the SDL3 runner (not the emulated machine).</description></item>
        /// </list>
        /// </summary>
        void IInputMachine.KeyDown(RetroCore.Abstractions.Input.HostKey key)
        {
            RetroCore.Abstractions.Input.HostKey hk = key;

            // Track modifier state (affects subsequent character keys).
            if (hk == RetroCore.Abstractions.Input.HostKey.LeftShift
                || hk == RetroCore.Abstractions.Input.HostKey.RightShift)
            {
                _shiftDown = true;
                return;
            }
            // RESET is no key code but a line to the processor: "directly connected to the
            // microprocessor" (Apple II Reference Manual, page 6). The //e takes it with CONTROL only
            // (Apple IIe Technical Reference Manual, page 13). It is the Pause/Break key of the PC. The
            // keys held down stay down: the ROM of the //e looks at the Apple keys after a reset (page 93).
            if (hk == RetroCore.Abstractions.Input.HostKey.Pause)
            {
                if (_ctrlDown || !_config.FullKeyboard) PulseResetLine();
                return;
            }
            // Caps Lock is a latching toggle on the //e (uppercase-lock). Each
            // host Caps-Lock press flips it. Ignored on the ][ / ][+ (which are
            // uppercase-only regardless), but harmless to toggle there too.
            if (hk == RetroCore.Abstractions.Input.HostKey.CapsLock)
            {
                _keyboard.CapsLock = !_keyboard.CapsLock;
                return;
            }
            if (hk == RetroCore.Abstractions.Input.HostKey.LeftCtrl
                || hk == RetroCore.Abstractions.Input.HostKey.RightCtrl)
            {
                _ctrlDown = true;
                return;
            }
            if (hk == RetroCore.Abstractions.Input.HostKey.LeftAlt)
            {
                _softSwitches.OpenAppleDown = true;
                return;
            }
            if (hk == RetroCore.Abstractions.Input.HostKey.RightAlt)
            {
                _softSwitches.SolidAppleDown = true;
                return;
            }

            _keyboard.HostKeyDown(hk, _shiftDown, _ctrlDown);
        }

        /// <summary>
        /// Accept a layout-correct character from the host UI — invoked by
        /// the generic runner when it's in <c>--input=text</c> mode, or by
        /// paste operations. The character is whatever the user actually
        /// typed (on a Norwegian keyboard Shift+2 delivers '"'; AltGr+2
        /// delivers '@'), so the Apple II receives exactly what the physical
        /// key cap shows.
        /// <para>Apple II+ is uppercase-only; letters are folded to uppercase
        /// so II+ firmware behaves like the real machine. Non-ASCII characters
        /// (Nordic æ/ø/å, German umlauts, etc.) are dropped since the Apple
        /// II character set cannot represent them. This call overrides any
        /// value that <see cref="IInputMachine.KeyDown"/> just latched — SDL
        /// fires KEYDOWN then TEXTINPUT before the next CPU slice runs, so
        /// the machine ends up with the layout-correct character.</para>
        /// </summary>
        void IInputMachine.TextInput(char c)
        {
            // With CONTROL down a letter has come as a key already (KeyDown); the text some hosts send
            // after it would be a second one. The on-screen keyboard sends its other keys as text only.
            if (_ctrlDown)
            {
                if (c > ' ' && c < 0x7F && !char.IsAsciiLetter(c)) _keyboard.SetKeyboardInput(_keyboard.WithControl((byte)c));
                return;
            }

            byte ascii;
            if (c >= 0x20 && c < 0x7F)
            {
                ascii = (byte)c;
                // The ][ / ][+ keyboard is uppercase-only, so fold a-z → A-Z for
                // those models. The //e keeps lowercase UNLESS its Caps-Lock latch
                // is engaged (matching a real //e with Caps Lock down — the usual
                // setup for Applesoft, whose keywords are uppercase).
                bool foldUpper = !_config.AllowLowercase || _keyboard.CapsLock;
                if (foldUpper && ascii >= (byte)'a' && ascii <= (byte)'z') ascii -= 0x20;
            }
            else if (c == 0x08     // Backspace
                  || c == 0x09     // Tab
                  || c == 0x0D     // Return / Enter
                  || c == 0x1B)    // Escape
            {
                // Accept the four control chars the Apple II keyboard latches
                // natively. SDL may or may not fire SDL_TEXTINPUT for these
                // depending on platform; accepting them here matches the
                // KeyDown path so both converge on the same latch value when
                // both fire (no race-condition ambiguity).
                ascii = (byte)c;
            }
            else
            {
                // c >= 0x7F (DEL, Nordic / accented letters, MouseText) — not
                // representable on the Apple II+ keyboard; silently dropped.
                return;
            }
            _keyboard.SetKeyboardInput(ascii);
        }

        /// <inheritdoc/>
        void IInputMachine.KeyUp(RetroCore.Abstractions.Input.HostKey key)
        {
            if (key == RetroCore.Abstractions.Input.HostKey.LeftShift
                || key == RetroCore.Abstractions.Input.HostKey.RightShift)
            {
                _shiftDown = false;
                return;
            }
            if (key == RetroCore.Abstractions.Input.HostKey.LeftCtrl
                || key == RetroCore.Abstractions.Input.HostKey.RightCtrl)
            {
                _ctrlDown = false;
                return;
            }
            if (key == RetroCore.Abstractions.Input.HostKey.LeftAlt)
            {
                _softSwitches.OpenAppleDown = false;
                return;
            }
            if (key == RetroCore.Abstractions.Input.HostKey.RightAlt)
            {
                _softSwitches.SolidAppleDown = false;
                return;
            }
            _keyboard.HostKeyUp(key);
        }

        // ── Host joystick / gamepad → Apple II game I/O ──────────────────────
        //
        // The Apple II game port has four paddle inputs and three pushbuttons. The
        // shared controller code maps a host pad onto the port: its stick drives
        // PDL0 and PDL1 as resistances (AppleIISoftSwitches.SetGamePort); fire
        // buttons 1-3 drive PB0-2 (PB0/PB1 share the Open/Solid-Apple lines).

        private void OnGamePortChanged(ControllerPort port)
        {
            _softSwitches.SetGamePort(port.State);
        }

        /// <summary>
        /// Returns the authored Apple II on-screen keyboard layout (the Apple II latches a single
        /// ASCII byte and has no scanned matrix, so the layout is authored, not matrix-generated).
        /// </summary>
        /// <returns>
        /// The Apple II keyboard as a <see cref="RetroCore.Abstractions.Input.KeyboardLayout"/>.
        /// </returns>
        RetroCore.Abstractions.Input.KeyboardLayout RetroCore.Machines.Base.IVirtualKeyboardMachine.GetKeyboardLayout()
            // The //e-class models (lowercase + full keyboard) get the richer //e
            // layout — lowercase letters, Caps Lock, Tab, Delete, four arrows,
            // Open/Solid-Apple, and the Platinum numeric keypad. The ][ / ][+ /
            // J-Plus use the uppercase-only classic layout.
            => _config.FullKeyboard
                ? RetroCore.Keyboards.Apple.AppleKeyboards.AppleIIe()
                : RetroCore.Keyboards.Apple.AppleKeyboards.AppleII();

        /// <summary>Construct a specific Apple II family member. Drives CPU, video model, soft-switch behaviour, keyboard, and ROM slots.</summary>
        /// <param name="model">The Apple II model to emulate.</param>
        protected AppleIIMachine(AppleIIModel model)
            : this(AppleIIModelConfigs.For(model))
        {
        }

        private AppleIIMachine(AppleIIModelConfig config)
            : this(Build(out AppleIIKeyboard kb, out AppleIISoftSwitches sw, out AppleIIMemoryMap mem, out AppleIIDisplay disp, out AppleIISpeaker spk, config),
                   config, kb, sw, mem, disp, spk)
        {
        }

        private AppleIIMachine(
            RetroCore.SystemBus.SystemBus bus,
            AppleIIModelConfig config,
            AppleIIKeyboard keyboard,
            AppleIISoftSwitches softSwitches,
            AppleIIMemoryMap memory,
            AppleIIDisplay display,
            AppleIISpeaker speaker)
            : base(bus, new CpuMOS6502(bus, config.Cpu, new CpuOptions { Timing = CpuTiming.Accurate }))
        {
            _config = config;
            _bus = bus;
            _cpu = (CpuMOS6502)Cpu;
            _keyboard = keyboard;
            _softSwitches = softSwitches;
            _memory = memory;
            _display = display;
            _videoSwitch = new SoftVideoSwitch(display, _softSwitches);
            _speaker = speaker;

            _mixer = new SoundMixer(AudioSampleRate, bufferSize: 512);
            _speaker.SetSampleRate(AudioSampleRate);
            _mixer.AddChip(_speaker);
            _speaker.RegisterWithSoundMixer(_mixer);

            // Soft switches need a back-reference to the speaker so $C030
            // accesses toggle the cone. Wired here (not in Build) because
            // the speaker instance is owned by the machine.
            _softSwitches.Speaker = _speaker;

            RegisterScheduledDevices();

            // Cassette interface ($C020 TAPEOUT / $C060 TAPEIN), timed against
            // real CPU cycles like the paddles.
            _cassette = new AppleCassette(AppleIIClock.CpuHz);
            _cassette.SetCpuCycleSource(ReadClock);
            _softSwitches.Cassette = _cassette;

            // Peripheral-slot bus: device I/O ($C090-$C0FF) routes via the soft
            // switches; slot/expansion ROM ($C100-$CFFF) via the memory map.
            _slotLines = new AppleIISlot[7];
            SharedInterruptLine irq = new SharedInterruptLine(_cpu, IrqType.IRQ);
            for (int i = 0; i < _slotLines.Length; i++)
            {
                _slotLines[i] = new AppleIISlot(i + 1, this, _mixer, ReadClock, FindBusMaster);
                irq.Connect(_slotLines[i].IrqLine);
            }
            _slots = new AppleIISlotManager(_slotLines);
            _serialPorts = new AppleIISerialPorts(CharacterDevices, RefreshConsolePorts);
            _softSwitches.SlotManager = _slots;
            _memory.SlotManager = _slots;

            // Game I/O: time the paddle 558 one-shots against real CPU cycles, and
            // route host joystick/gamepad input to the paddles + pushbuttons.
            _softSwitches.SetCpuCycleSource(ReadClock);
            _keyboard.SetCpuCycleSource(ReadClock);
            _speaker.SetCpuCycleSource(ReadClock);

            // The scheduler's own time, not ReadClock: the pictures start again with it at power-on.
            _display.SetCycleSource(() => DeviceScheduler!.CurrentTick);
            _softSwitches.DisplayChanging = _display.CatchUp;
            _softSwitches.OpenBus = _display.ByteOnTheBus;
            _softSwitches.Keyboard = _keyboard;
            _softSwitches.VerticalBlanking = () => AppleIIClock.IsVerticalBlanking(DeviceScheduler!.CurrentTick);

            // One game port: a joystick on two paddle inputs (PDL0 across, PDL1 up/down), each 0 to
            // 150K ohms (Apple IIe Technical Reference Manual, page 41), and the three pushbuttons.
            AddControllerPort(AppleIISoftSwitches.GamePort, OnGamePortChanged);

            // For a host that does not hold the speed itself: the 6502 waits in Run.
            _cpu.ClockSpeed = (float)AppleIIClock.CpuHz;
            _speedLimiter = new SpeedLimiter(_cpu);

            TryAutoloadRoms();

            // Declare the Disk II floppy slot so the host UI (and drag-and-drop) can attach a disk
            // image the same way every other machine's media does — the handler routes to LoadDisk,
            // which lazily creates the Disk II card (resolving its boot ROM) and resets into it.
            RegisterStorageSlots();

            // Service the RESET pin now — Activator.CreateInstance callers
            // (the Cli session, the generic runners) expect a ready-to-run
            // machine without remembering Reset(). Matches Dragon32Machine.
            Reset();
        }

        // Gives every timed chip its clock. One scheduler tick is one CPU cycle.
        private void RegisterScheduledDevices()
        {
            EnableDeviceScheduler(AppleIIClock.CpuHz);
            // The disk controller, the paddles, the tape and the display are read and written in the last
            // clocks of an instruction, not in its first.
            _cpu.AttachAccessClock(new CpuAccessClock(DeviceScheduler!));

            // One call draws one line of the picture.
            RegisterDeviceByInterval(_display, AppleIIClock.CyclesPerLine, "Display");
            // One call makes one sound sample from the position of the cone.
            RegisterDeviceByFrequency(_speaker, AudioSampleRate, "Speaker");
        }

        // Build the SystemBus with the canonical fluent builder. Output parameters
        // return the chip instances so the ctor can store typed references.
        private static RetroCore.SystemBus.SystemBus Build(
            out AppleIIKeyboard keyboard,
            out AppleIISoftSwitches softSwitches,
            out AppleIIMemoryMap memory,
            out AppleIIDisplay display,
            out AppleIISpeaker speaker,
            AppleIIModelConfig config)
        {
            // Soft switches are self-contained state (no display ref needed).
            // Memory map is linked to switches so switch state drives routing.
            // Gate the IIe memory-management switches for the pre-IIe models.
            AppleIISoftSwitches sw = new AppleIISoftSwitches
            {
                IIeMemoryManagement = config.IIeMemoryManagement,
            };
            AppleIIMemoryMap mem = new AppleIIMemoryMap(sw);
            AppleIIKeyboard kb = new AppleIIKeyboard
            {
                AllowLowercase = config.AllowLowercase,
                FullKeyboard = config.FullKeyboard,
                SoftSwitches = sw,
            };
            AppleIISpeaker spk = new AppleIISpeaker();

            RetroCore.SystemBus.SystemBus bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MOS6502)
                .Memory()
                    // Keyboard first — first-installed wins $C000-$C01F via MemoryMapper's first-match policy.
                    .Chip(kb, "Keyboard")
                    // Soft switches claim the remainder of the I/O page ($C020-$C0FF);
                    // their IsMappedAddress covers $C000-$C0FF but keyboard wins the overlap.
                    .Chip(sw, "SoftSwitches")
                    // Memory map owns everything else: main/aux RAM $0000-$BFFF,
                    // CxROM $C100-$CFFF, LC + internal ROM $D000-$FFFF.
                    .Chip(mem, "Memory")
                .Build();

            // The display reads RAM itself, as the display logic does, and the soft switches for the
            // mode and the page. The model config gives the character set.
            AppleIIDisplay disp = new AppleIIDisplay(mem, sw)
            {
                VideoModel = config.Video,
            };

            keyboard = kb;
            softSwitches = sw;
            memory = mem;
            display = disp;
            speaker = spk;
            return bus;
        }

        // Per-slot CLI overrides (--rom:<slot>=<path>) captured by
        // ConfigureFromArgs. Re-applied by re-resolving after construction.
        private readonly System.Collections.Generic.Dictionary<string, string> _romOverrides =
            new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Resolve and install this machine's ROM slots through the generic
        /// <see cref="RomManager"/>:
        /// <list type="bullet">
        ///   <item><description><b>system</b> (required) — fed to <see cref="LoadRomAutoDetect"/>, which maps the image by length.</description></item>
        ///   <item><description><b>video</b> (optional) — injected into the display's character generator via <see cref="AppleIIDisplay.LoadCharacterRom"/>.</description></item>
        /// </list>
        /// The full per-slot outcome (including a MISSING required system ROM) is
        /// recorded in <see cref="MachineBase.RomReport"/> so the host can tell the
        /// user exactly which file to drop into the machine's <c>ROMs</c> folder.
        /// There is deliberately NO built-in fallback ROM — a missing system ROM
        /// is a critical condition, not something to paper over.
        /// </summary>
        private void TryAutoloadRoms()
        {
            System.Collections.Generic.IReadOnlyList<RomSlotResult> report = RomManager.Resolve(GetType(), _romOverrides);
            SetRomReport(report);
            ApplyRomSlots(report);
        }

        // Install the bytes from each satisfied slot. Unsatisfied slots are left
        // alone (already logged + recorded in the report by SetRomReport).
        private void ApplyRomSlots(System.Collections.Generic.IReadOnlyList<RomSlotResult> report)
        {
            for (int i = 0; i < report.Count; i++)
            {
                RomSlotResult r = report[i];
                if (!r.IsSatisfied) continue;

                if (string.Equals(r.Slot, "system", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        LoadRomAutoDetect(r.Data);
                    }
                    catch (ArgumentException ex)
                    {
                        // A user override of an unexpected size lands here. Surface
                        // it loudly rather than silently booting on a zeroed ROM.
                        RetroCore.Common.Logger.Log(
                            $"[Apple II] system ROM '{System.IO.Path.GetFileName(r.ResolvedPath)}' rejected: {ex.Message}",
                            RetroCore.Common.Logger.LogLevel.Error);
                    }
                }
                else if (string.Equals(r.Slot, "video", StringComparison.OrdinalIgnoreCase))
                {
                    _display.LoadCharacterRom(r.Data);
                }
            }
        }

        /// <summary>
        /// Forward <paramref name="args"/> to the machine. Supported flags:
        /// <list type="bullet">
        ///   <item><description><c>--rom:&lt;slot&gt;=PATH</c> — override a declared <c>[MachineRom]</c> slot (<c>system</c> or <c>video</c>) with a specific file, then re-resolve. This is the generic per-slot override that works for any machine.</description></item>
        ///   <item><description><c>--rom=PATH</c> — legacy: auto-detect and load the system ROM by size (2 KB Monitor, 10 KB Applesoft, 12 KB combined, 16 KB IIe, 32 KB IIe Enhanced).</description></item>
        ///   <item><description><c>--monitor-rom=PATH</c> — force-load a 2 KB Monitor ROM at <c>$F800..$FFFF</c>.</description></item>
        ///   <item><description><c>--system-rom=PATH</c> — force-load a 10 KB Applesoft / Integer BASIC ROM at <c>$D000..$F7FF</c>.</description></item>
        ///   <item><description><c>--tape=PATH</c> — mount a cassette: a <c>.wav</c> is decoded as audio, anything else is synthesised as a raw payload tape.</description></item>
        ///   <item><description><c>--monitor=color|white|green|amber</c> — the monitor.</description></item>
        ///   <item><description><c>--slot1=NAME</c> to <c>--slot7=NAME</c>, but not 6 — the card in the slot, or <c>empty</c>.</description></item>
        ///   <item><description><c>--serial1=</c>, <c>--serial2=</c> — what the Super Serial Card in that slot is connected to.</description></item>
        /// </list>
        /// </summary>
        public virtual void ConfigureFromArgs(string[] args)
        {
            bool slotOverrideChanged = false;
            bool cardsChanged = false;
            Base.Console.ModemPhoneBookOptions.Apply(CharacterDevices.ModemPhoneBook, args);
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];

                if (_serialPorts.TryConfigure(a)) continue;

                // --rom:<slot>=<path> — generic per-slot override. Checked before
                // "--rom=" so the colon form is not swallowed by the legacy flag.
                if (a.StartsWith("--rom:", StringComparison.OrdinalIgnoreCase))
                {
                    string rest = a.Substring("--rom:".Length);
                    int eq = rest.IndexOf('=');
                    if (eq > 0)
                    {
                        string slot = rest.Substring(0, eq).Trim();
                        string path = rest.Substring(eq + 1).Trim();
                        if (slot.Length > 0 && path.Length > 0)
                        {
                            _romOverrides[slot] = path;
                            slotOverrideChanged = true;
                        }
                    }
                }
                else if (a.StartsWith(MonitorArg, StringComparison.OrdinalIgnoreCase))
                {
                    string monitor = a.Substring(MonitorArg.Length).Trim();
                    _display.SetMonitor(monitor);
                    _litDot = AppleIIMonitor.LitDot(monitor);
                    if (_videoSwitch.Card != null) _videoSwitch.Card.LitDot = _litDot;
                }
                else if (a.StartsWith(SlotArg, StringComparison.OrdinalIgnoreCase) && a.IndexOf('=') == SlotArg.Length + 1)
                {
                    cardsChanged |= SetCard(a[SlotArg.Length] - '0', a.Substring(SlotArg.Length + 2).Trim());
                }
                else if (a.StartsWith("--rom=", StringComparison.OrdinalIgnoreCase))
                {
                    string path = a.Substring("--rom=".Length);
                    if (System.IO.File.Exists(path))
                    {
                        LoadRomAutoDetect(System.IO.File.ReadAllBytes(path));
                    }
                }
                else if (a.StartsWith("--monitor-rom=", StringComparison.OrdinalIgnoreCase))
                {
                    string path = a.Substring("--monitor-rom=".Length);
                    if (System.IO.File.Exists(path))
                    {
                        LoadMonitorRom(System.IO.File.ReadAllBytes(path));
                    }
                }
                else if (a.StartsWith("--system-rom=", StringComparison.OrdinalIgnoreCase))
                {
                    string path = a.Substring("--system-rom=".Length);
                    if (System.IO.File.Exists(path))
                    {
                        LoadSystemRom(System.IO.File.ReadAllBytes(path));
                    }
                }
                else if (a.StartsWith("--tape=", StringComparison.OrdinalIgnoreCase))
                {
                    // --tape=PATH — mount a cassette. .wav is decoded as audio;
                    // anything else is laid down as a synthesised payload tape.
                    string path = a.Substring("--tape=".Length);
                    if (System.IO.File.Exists(path))
                    {
                        bool isWav = path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase);
                        LoadCassette(System.IO.File.ReadAllBytes(path), isWav);
                    }
                }
                else if (a.StartsWith("--disk=", StringComparison.OrdinalIgnoreCase))
                {
                    // --disk=PATH — mount a 5.25" floppy on the slot-6 Disk II (sector image or WOZ).
                    string path = a.Substring("--disk=".Length);
                    if (System.IO.File.Exists(path))
                    {
                        Storage.MountFile(DiskSlot, 0, path, readOnly: false);
                    }
                }
            }

            // A new per-slot override means re-resolving every slot (the override
            // dictionary now wins) and re-installing — then power-cycle so the CPU
            // restarts from the freshly-loaded ROM's reset vector.
            if (slotOverrideChanged)
            {
                TryAutoloadRoms();
            }
            // A card goes in or out only with the power off.
            if (slotOverrideChanged || cardsChanged)
            {
                ColdReset();
            }
        }

        private IAppleIICard? CreateCard(int slot, string name)
        {
            switch (name.ToLowerInvariant())
            {
                case AppleIICards.Empty:
                    return null;
                case AppleIICards.Mockingboard:
                    return new MockingboardCard();
                case AppleIICards.Mouse:
                    return new MouseCard(FindCardRom("AppleMouse II", s_mouseRom, MouseCard.RomSize));
                case AppleIICards.Clock:
                    return new TimeMasterCard(FindCardRom("TimeMaster II H.O.", s_clockRom, TimeMasterCard.RomSize));
                case AppleIICards.SoftCard:
                    return new SoftCard();
                case AppleIICards.SuperSerial when slot <= 2:
                    return new SuperSerialCard(FindCardRom("Super Serial Card", s_superSerialRom, SuperSerialCard.RomSize), _serialPorts);
                case AppleIICards.Scsi when slot == 7:
                    return new AppleIIScsiCard(FindCardRom("Apple II SCSI Card", s_scsiRom, AppleIIScsiCard.RomSize), Storage, StorageManager);
                case AppleIICards.Videoterm when slot == 3 && Model != AppleIIModel.AppleIIe && Model != AppleIIModel.AppleIIeEnhanced:
                    TryFindCardRom(s_videotermInverse, VideotermCard.CharacterRomSize, out byte[] inverse);
                    return new VideotermCard(
                        FindCardRom("Videoterm", s_videotermRom, VideotermCard.RomSize),
                        FindCardRom("Videoterm", s_videotermCharacters, VideotermCard.CharacterRomSize),
                        inverse.Length == VideotermCard.CharacterRomSize ? inverse : null) { LitDot = _litDot };
                default:
                    throw new ArgumentException("--slot" + slot + "=" + name + ": there is no such card for this slot.");
            }
        }

        // Puts the card in the slot that the user chose. Returns false when it is there already.
        private bool SetCard(int slot, string name)
        {
            if (slot < 1 || slot > 7 || slot == DiskSlotNumber)
            {
                throw new ArgumentException("--slot" + slot + ": the slots for cards are 1 to 5 and 7. Slot 6 holds the floppy drives.");
            }
            IAppleIICard? card = CreateCard(slot, name);
            if (_slots.CardInSlot(slot)?.Name == card?.Name) return false;
            if (card == null) _slots.Remove(slot);
            else _slots.Install(slot, card);
            CardsChanged();
            return true;
        }

        /// <summary>
        /// Handle a dropped / loaded file. A <c>.wav</c> is mounted as a cassette
        /// tape (the only format unambiguously a tape); everything else falls
        /// through to the runner's default handling.
        /// </summary>
        /// <param name="path">Absolute path to the file.</param>
        /// <returns><c>true</c> when the file was consumed as a tape.</returns>
        public override bool TryLoadFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return false;

            if (path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
            {
                return LoadCassette(System.IO.File.ReadAllBytes(path), isWav: true);
            }
            if (path.EndsWith(".dsk", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".do", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".po", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".woz", StringComparison.OrdinalIgnoreCase))
            {
                return Storage.MountFile(DiskSlot, 0, path, readOnly: false);
            }
            return false;
        }

        /// <summary>
        /// Load an Apple II ROM image, auto-detecting the layout from its size.
        /// ROM images target the memory-map chip's <see cref="AppleIIMemoryMap.InternalRom"/>
        /// array (for <c>$C000..$FFFF</c> images) or <see cref="AppleIIMemoryMap.InternalRom"/>
        /// offset <c>$1000</c> (for Monitor/Applesoft images). Supported sizes:
        /// <list type="bullet">
        ///   <item><description><b>2048 bytes</b> (<c>0x0800</c>) — Monitor ROM, loaded at <c>$F800..$FFFF</c>.</description></item>
        ///   <item><description><b>10240 bytes</b> (<c>0x2800</c>) — Applesoft / Integer BASIC, loaded at <c>$D000..$F7FF</c>.</description></item>
        ///   <item><description><b>12288 bytes</b> (<c>0x3000</c>) — BASIC + Monitor combined, loaded at <c>$D000..$FFFF</c>.</description></item>
        ///   <item><description><b>16384 bytes</b> (<c>0x4000</c>) — Apple IIe 16 KB ROM. Byte 0..0xFF skipped (I/O chips own that range). Bytes 0x0100..0x3FFF loaded at <c>$C100..$FFFF</c>.</description></item>
        ///   <item><description><b>32768 bytes</b> (<c>0x8000</c>) — Apple IIe Enhanced dual-bank ROM. Upper 16 KB (<c>offset 0x4000..0x7FFF</c>) taken as the main internal ROM and loaded per the 16 KB rule.</description></item>
        /// </list>
        /// </summary>
        public void LoadRomAutoDetect(byte[] image)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            byte[] rom = _memory.InternalRom;

            switch (image.Length)
            {
                case 0x0800:
                    LoadMonitorRom(image);
                    break;

                case 0x2800:
                    LoadSystemRom(image);
                    break;

                case 0x3000:
                    // 12 KB BASIC + Monitor combined: $D000..$FFFF → offset $1000 of InternalRom (which starts at $C000).
                    Buffer.BlockCopy(image, 0, rom, 0x1000, 0x3000);
                    break;

                case 0x4000:
                    // 16 KB Apple IIe ROM layout — see XML docs above for structure.
                    Buffer.BlockCopy(image, 0x0100, rom, 0x0100, 0x0F00);   // $C100..$CFFF
                    Buffer.BlockCopy(image, 0x1000, rom, 0x1000, 0x3000);   // $D000..$FFFF
                    break;

                case 0x8000:
                    // 32 KB Apple IIe dual-image ROM — upper half is the "INTCXROM=1" view, which is what we want (real 80-col firmware at $C3xx, BASIC+Monitor at $D000-$FFFF).
                    Buffer.BlockCopy(image, 0x4000 + 0x0100, rom, 0x0100, 0x0F00);
                    Buffer.BlockCopy(image, 0x4000 + 0x1000, rom, 0x1000, 0x3000);
                    break;

                default:
                    throw new ArgumentException(
                        $"Unsupported ROM size {image.Length} bytes. Expected 2048 (Monitor), 10240 (Applesoft), 12288 (BASIC+Monitor), 16384 (IIe), or 32768 (IIe Enhanced).",
                        nameof(image));
            }
        }

        /// <summary>
        /// Load a Monitor ROM image into <c>$F800..$FFFF</c>. The image must be
        /// exactly 2048 bytes.
        /// </summary>
        /// <param name="image">2048-byte Monitor ROM image.</param>
        public void LoadMonitorRom(byte[] image)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            if (image.Length != 0x0800)
                throw new ArgumentException("Monitor ROM must be exactly 2048 bytes ($F800..$FFFF).", nameof(image));
            // InternalRom covers $C000..$FFFF; $F800 is offset $3800.
            Buffer.BlockCopy(image, 0, _memory.InternalRom, 0x3800, 0x0800);
        }

        /// <summary>
        /// Load a System ROM image into <c>$D000..$F7FF</c>. The image must be
        /// exactly 10240 bytes (Integer BASIC or Applesoft BASIC size).
        /// </summary>
        /// <param name="image">10240-byte System ROM image.</param>
        public void LoadSystemRom(byte[] image)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            if (image.Length != 0x2800)
                throw new ArgumentException("System ROM must be exactly 10240 bytes ($D000..$F7FF).", nameof(image));
            Buffer.BlockCopy(image, 0, _memory.InternalRom, 0x1000, 0x2800);
        }

        /// <summary>
        /// Reads the text on the screen (<see cref="AppleIIDisplay.ReadTextScreen"/>). A debug read.
        /// </summary>
        /// <returns>24 rows of 40 or 80 characters; an empty array when only graphics are shown.</returns>
        public string[] ReadScreenText() => _videoSwitch.ShowsCard ? _videoSwitch.Card!.ReadTextScreen() : _display.ReadTextScreen();

        /// <summary>
        /// Resets the machine as its RESET key does and leaves it <see cref="MachineRunState.Stopped"/>.
        /// Memory keeps what it holds; <see cref="ColdReset"/> empties it.
        /// </summary>
        public override void Reset()
        {
            PulseResetLine();
            RunState = MachineRunState.Stopped;
        }

        // The RESET line of the board: the processor, the soft switches and the cards. Memory is not on it.
        private void PulseResetLine()
        {
            _memory.Reset();
            _cpu.Reset();
            _keyboard.Reset();
            _display.Reset();
            _softSwitches.Reset();
            _slots?.Reset();

            // CpuMOS6502.Reset only clears base counters — it does NOT read the reset
            // vector. Service the RESET pin explicitly so PC jumps to [$FFFC].
            _cpu.Instructionset.ServiceReset();

            // The reset vector lives at $FFFC in ROM — read via the bus so the
            // soft-switch routing (LC RAM / internal ROM) is respected.
            byte resetLo = _bus.ReadMemory(0xFFFC);
            byte resetHi = _bus.ReadMemory(0xFFFD);
            RetroCore.Common.Logger.Log(
                $"[Apple II] Reset vector @ $FFFC/$FFFD = ${resetHi:X2}{resetLo:X2} → PC=${_cpu.Registers.State.PC:X4}",
                RetroCore.Common.Logger.LogLevel.Machine);
        }

        /// <inheritdoc/>
        public override void ColdReset()
        {
            _ticksBeforePowerOn += DeviceScheduler!.CurrentTick;
            ResetDeviceScheduler();   // power was off: the board's time starts again
            _memory.PowerOff();       // the memory map routes RAM itself, so the bus does not know it
            _softSwitches.PowerOn();
            _slots.PowerOn();
            base.ColdReset();
        }

        /// <summary>
        /// Run up to <paramref name="maxInstructions"/> instructions, of the 6502 or of the card that has the bus. Bails early
        /// when <see cref="MachineBase.Stop"/> is requested or when the CPU enters
        /// <see cref="StopMode.STOP"/> (JAM opcode) / <see cref="StopMode.HALT"/> /
        /// <see cref="StopMode.CRASHED"/> / <see cref="StopMode.PAUSED"/> (a breakpoint). A CPU that waits for an
        /// interrupt (<see cref="StopMode.WAIT"/>) goes on: a card can end the wait.
        /// </summary>
        /// <param name="maxInstructions">Upper bound on retired instructions this invocation.</param>
        /// <returns>Number of instructions actually retired.</returns>
        public override long Run(int maxInstructions)
        {
            if (maxInstructions <= 0)
            {
                RunState = MachineRunState.Stopped;
                return 0;
            }

            if (IsHeldByDebugger(_cpu) || IsACardHeld()) return 0;
            EnterRunning();
            long executed = 0;
            try
            {
                while (executed < maxInstructions && !StopRequested)
                {
                    int batch = Math.Min(1024, maxInstructions - (int)executed);
                    for (int i = 0; i < batch; i++)
                    {
                        int cycles;
                        IAppleIIProcessor? master = _busMaster;
                        if (master == null)
                        {
                            cycles = _cpu.ExecuteOne();     // it moves the scheduler itself, at each access
                        }
                        else
                        {
                            cycles = master.ExecuteOne();
                            DeviceScheduler!.ProcessTicks(cycles);
                        }

                        // The debugger stops the CPU; a JAM instruction sets the CPU's own state.
                        StopMode mode = _cpu.StopMode | (_cpu.Registers.State.stopMode & ~StopMode.WAIT);
                        CpuBase stopped = _cpu;
                        if (_cardProcessors.Length != 0 && StoppedCardCpu() is CpuBase cardCpu)
                        {
                            // Also one that waits for the bus: the debugger that stopped it wants the machine to stand still.
                            // The reason is that of the one that ran: the debugger holds the others because of it.
                            CpuBase ran = master?.Cpu ?? _cpu;
                            mode |= cardCpu.StopMode;
                            stopped = ran.StopMode != StopMode.NONE ? ran : cardCpu;
                        }
                        _speedLimiter.Add(cycles);
                        if ((mode & StopMode.PAUSED) != 0)
                        {
                            EnterStoppedByCpu(StopMode.PAUSED, stopped.LastStopReason);
                            return executed;
                        }

                        executed++;
                        if (mode != StopMode.NONE)
                        {
                            EnterStoppedByCpu(mode, stopped.LastStopReason);
                            return executed;
                        }
                    }
                }
            }
            finally
            {
                if (RunState == MachineRunState.Running)
                {
                    EnterStopped();
                }
                _cassette.SaveWhenSilent();
            }
            return executed;
        }
    }
}
