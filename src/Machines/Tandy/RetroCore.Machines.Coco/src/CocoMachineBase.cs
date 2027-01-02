//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;
using RetroCore.Chips.Motorola.PIA.MC6821;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;
using RetroCore.CPU.Base;
using RetroCore.CPU.MC6809;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Cassette;
using RetroCore.Machines.Base.Storage;
using RetroCore.Machines.Coco.Floppy;

namespace RetroCore.Machines.Coco
{
    /// <summary>
    /// Shared base for every Tandy Color Computer machine in this package. Holds
    /// the resolved <see cref="CocoModelConfig"/> and the strongly-typed MC6809
    /// CPU; the concrete CoCo 1/2/3 subclasses compose their bus and wire the
    /// model-specific chips (VDG vs GIME) on top.
    /// </summary>
    /// <remarks>
    /// CoCo 1/2 and the Dragon are near-identical hardware, so the shared wiring
    /// here deliberately mirrors <c>Dragon32Machine</c> (SAM + 2× PIA + VDG +
    /// keyboard + cassette + sound). The CoCo 3 swaps SAM+VDG for the GIME but
    /// keeps the PIAs, cassette, sound and cartridge slot. The common pieces are
    /// pulled up here as the family grows (Phase 1+).
    /// </remarks>
    // Quick load for .cas tapes. OFF by default: the tape then loads at real speed through the ROM's own routines.
    // [MachineOption] is inherited, so the three models carry it.
    [MachineOption(Tab = MachineOptionTab.Media, Name = CasRomQuickLoader.OptionName, Kind = MachineOptionKind.Bool, Default = "false",
        Description = CasRomQuickLoader.OptionDescription)]
    public abstract class CocoMachineBase : MachineBase, ITapeDeckMachine
    {
        private const string TapeSlot = "tape";
        private const string DiskSlot = "disk";

        // The wait of Color BASIC after it has switched the tape motor on, in CPU cycles: X counts from 0 round
        // to 0 again, 65536 turns of LEAX -1,X (5 cycles) and BNE (3 cycles) ("Color BASIC Unravelled II", page
        // B13, LA7D1 and LA7D3; the cycle counts from the MC6809 data sheet). 0.586 seconds at 0.894886 MHz. The
        // ROM waits it before it writes a leader (WRLDR) and before it listens for one (CASON), so on a tape this
        // ROM wrote the leader starts that long after the motor start.
        private const long ColorBasicMotorWaitCycles = 65536L * 8;

        /// <summary>
        /// Makes sure a disk interface is in the cartridge port before a disk goes in.
        /// </summary>
        /// <returns>False when there is none and none can be made.</returns>
        protected delegate bool DiskInterfaceCheck();

        private readonly CasTape _tape;
        private readonly CasTapeRecorder _tapeRecorder;

        // Quick load (the "quick-load" machine option).
        private readonly CasRomQuickLoader _quickLoader;
        private bool _quickLoad;

        /// <summary>The cassette recorder.</summary>
        public CasTape Cassette => _tape;

        /// <summary>
        /// Quick load for <c>.cas</c> tapes (the <c>quick-load</c> machine option). Off by default.
        /// </summary>
        /// <remarks>
        /// When on, each time the CPU reaches one of Color BASIC's tape read routines, <see cref="CasRomQuickLoader"/>
        /// does the routine in one step, without spending its cycles. When off, the ROM runs the routine itself.
        /// </remarks>
        public bool QuickLoad
        {
            get => _quickLoad;
            set => _quickLoad = value;
        }

        /// <summary>
        /// The quick loader: which of the ROM's tape routines it does in one step.
        /// </summary>
        public CasRomQuickLoader QuickLoader => _quickLoader;

        /// <summary>The disk interface at $FF40-$FF4B. On the CoCo 1 and 2 it is there once a disk was put in.</summary>
        public CocoDiskController Fdc { get; }

        /// <summary>The immutable per-model hardware facts this machine was built from.</summary>
        protected CocoModelConfig ModelConfig { get; }

        /// <summary>Strongly-typed MC6809 CPU accessor (the base <see cref="MachineBase.Cpu"/> is the <c>CpuBase</c> upcast).</summary>
        public CpuMC6809 Cpu6809 { get; }

        /// <summary>
        /// Construct the shared base from an already-built bus + CPU and the
        /// resolved model configuration.
        /// </summary>
        /// <param name="bus">The composed system bus (built by the concrete machine via <c>MachineBuilder</c>).</param>
        /// <param name="cpu">The MC6809 CPU wired to <paramref name="bus"/>.</param>
        /// <param name="modelConfig">The per-model facts for this machine.</param>
        protected CocoMachineBase(ISystemBus bus, CpuMC6809 cpu, CocoModelConfig modelConfig)
            : base(bus, cpu)
        {
            Cpu6809 = cpu;
            ModelConfig = modelConfig;
            _tape = new CasTape(modelConfig.CpuClockHz, ColorBasicMotorWaitCycles);
            _tapeRecorder = new CasTapeRecorder(_tape, modelConfig.CpuClockHz);
            _quickLoader = new CasRomQuickLoader(_tape, bus, cpu);
            Fdc = new CocoDiskController();
        }

        // The scheduler counts CPU cycles.
        private long CpuTick => DeviceScheduler?.CurrentTick ?? 0;

        // ─── Cassette ───────────────────────────────────────────────────────

        /// <summary>
        /// Connects the cassette recorder to PIA1 and adds its storage slot.
        /// </summary>
        /// <remarks>
        /// PIA1 port A: bit 0 is the data from the tape, bits 2-7 are the 6-bit D/A converter that makes the
        /// signal to the tape; CA2 is the motor relay, on when high. Source: Radio Shack, TRS-80 Color Computer
        /// Technical Reference Manual, 26-3193, the memory map for $FF20 and $FF21, and page 32.
        /// </remarks>
        /// <param name="pia1">The PIA at $FF20.</param>
        protected void WireCassette(MC6821PIA pia1)
        {
            ArgumentNullException.ThrowIfNull(pia1);
            pia1.OnPortWrite += (PortType port, byte value) =>
            {
                if (port == PortType.PORT_A) _tapeRecorder.DacWrite(value, CpuTick);
            };
            pia1.OnPortRead += (PortType port, ref byte value) =>
            {
                if (port != PortType.PORT_A) return;
                bool high = pia1.IsPeeking ? _tape.InputLevel : _tape.ReadBit(CpuTick);
                value = (byte)((value & 0xFE) | (high ? 1 : 0));
            };
            pia1.OnControlLine2Update += (PortType port, bool high) =>
            {
                if (port == PortType.PORT_A) SwitchTapeMotor(high);
            };

            Storage.RegisterSlot(
                new StorageSlotDescriptor(TapeSlot, MachineMediaType.Tapes, 1, "Cassette tape", new[] { ".cas" }, allowsNewFile: true),
                mountHandler: (_, stream, _, _) =>
                {
                    byte[] bytes = ReadAll(stream);
                    if (bytes.Length == 0) return false;
                    _tape.LoadFromBytes(bytes);
                    return true;
                },
                // A tape attached by its path can be recorded on, and may be a new file: CSAVE makes it.
                mountFileHandler: (_, path, readOnly) => _tape.AttachFile(path, readOnly),
                unmountHandler: _ =>
                {
                    _tape.UnloadCasette();
                    return true;
                },
                isMountedHandler: _ => _tape.IsMounted);
        }

        /// <summary>
        /// Stops the tape, as a reset does: it takes the PIA's output that holds the relay away. The tape
        /// stays in the recorder.
        /// </summary>
        protected void StopTape() => SwitchTapeMotor(false);

        private void SwitchTapeMotor(bool on)
        {
            // Off: the recorder packs its last bits before the tape writes its file.
            if (on) _tape.StartCasetteMotor(CpuTick);
            _tapeRecorder.MotorChanged(on);
            if (!on) _tape.StopCasetteMotor(CpuTick);
        }

        /// <inheritdoc/>
        public ITapeDeck? GetTapeDeck(string slotId, int unit)
            => unit == 0 && string.Equals(slotId, TapeSlot, StringComparison.OrdinalIgnoreCase) ? _tape : null;

        // ─── Quick load ─────────────────────────────────────────────────────

        /// <summary>
        /// Reads the <c>--quick-load=true|false</c> switch.
        /// </summary>
        /// <param name="args">
        /// The option switches.
        /// </param>
        /// <exception cref="ArgumentException">
        /// The value is neither true nor false.
        /// </exception>
        protected void ApplyQuickLoadOption(string[] args) => _quickLoad = CasRomQuickLoader.ParseQuickLoad(args, _quickLoad);

        /// <summary>
        /// Tells the quick loader which ROM holds Color BASIC. A ROM whose tape routines are not the known ones gets
        /// no quick load and a line in the log.
        /// </summary>
        /// <param name="rom">
        /// The ROM that holds Color BASIC at $A000.
        /// </param>
        /// <param name="romBase">
        /// The CPU address of the first byte of <paramref name="rom"/>.
        /// </param>
        /// <param name="mayRunFromRam">
        /// True when the machine can put RAM where the ROM is: the bytes of a routine are then compared with memory
        /// each time before it is stepped over.
        /// </param>
        protected void SetQuickLoadRom(byte[] rom, int romBase, bool mayRunFromRam)
        {
            CasRomRoutines? routines = CasRomRoutines.ForColorBasic(rom, romBase);
            if (routines == null)
            {
                CasRomQuickLoader.LogUnknownRom(ModelConfig.DisplayName + ", Color BASIC ROM");
            }

            _quickLoader.Routines = routines;
            _quickLoader.CheckMemory = mayRunFromRam;
        }

        /// <summary>
        /// The test for the run loop: does the ROM tape routine the CPU stands at, in place of one instruction, when
        /// quick load is on.
        /// </summary>
        /// <returns>
        /// True when a routine was done; false when the CPU must run its instruction.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected bool TryQuickLoad()
            => _quickLoad && _quickLoader.IsNearEntry(Cpu6809.Registers.State.PC) && QuickLoadStep();

        // Hands the MC6809 registers to the quick loader and takes them back. Not while a device holds the CPU's
        // HALT line: the CPU runs nothing then.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool QuickLoadStep()
        {
            if (Cpu6809.HaltLine)
            {
                return false;
            }

            MC6809Registers regs = Cpu6809.Registers;
            CasRomCpu state;
            state.PC = (ushort)regs.PC;
            state.S = regs.S;
            state.X = regs.X;
            state.A = regs.A;
            state.B = regs.B;
            state.DP = regs.DP;
            state.CC = regs.CalculateFlagsToByte();
            if (!_quickLoader.TryRun(ref state))
            {
                return false;
            }

            regs.PC = state.PC;
            regs.S = state.S;
            regs.X = state.X;
            regs.A = state.A;
            regs.B = state.B;
            regs.SetFlagsFromByte(state.CC);
            return true;
        }

        // ─── Disk interface ─────────────────────────────────────────────────

        /// <summary>
        /// Connects the disk interface to the CPU and the storage manager and adds its storage slot. The
        /// machine puts it on the bus and on the scheduler.
        /// </summary>
        /// <remarks>
        /// Its interrupt request, let through by the double density bit, is the CPU's NMI; its data request,
        /// let through by bit 7, holds the CPU in HALT. Source: Radio Shack, Color Computer Disk Interface
        /// Service Manual, 26-3022, pages 4 and 5. The gated outputs drive the CPU exactly as MAME
        /// <c>coco_fdc.cpp</c> <c>update_lines()</c> resolves them.
        /// </remarks>
        /// <param name="hasInterface">Asked before each mount.</param>
        protected void WireDiskInterface(DiskInterfaceCheck hasInterface)
        {
            Fdc.OnNmi += asserted =>
            {
                if (asserted) Cpu6809.RaiseInterrupt(IrqType.NMI);
                else Cpu6809.ClearInterrupt(IrqType.NMI);
            };
            Fdc.OnHalt += asserted => Cpu6809.HaltLine = asserted;

            // Each drive is a controller of its own with one device, so each can hold its own image.
            for (byte d = 0; d < CocoDiskController.MaxDrives; d++) AddController(DriveControllerId(d), Fdc.GetDrive(d)!);

            Storage.RegisterSlot(
                new StorageSlotDescriptor(DiskSlot, MachineMediaType.Disks, CocoDiskController.MaxDrives,
                    "CoCo Disk BASIC floppy drive (WD179x)", new[] { ".dsk", ".vdk", ".jvc" }),
                mountHandler: (unit, stream, name, readOnly) =>
                {
                    byte[] bytes = ReadAll(stream);
                    return bytes.Length > 0 && hasInterface() && MountDisk((byte)unit, name ?? "disk", bytes, readOnly);
                },
                mountFileHandler: (unit, path, readOnly) =>
                {
                    if (Fdc.GetDrive((byte)unit) is not WD17XXFDC drive || !hasInterface()) return false;
                    return DriveFile.Mount(StorageManager, DriveControllerId((byte)unit), 0, path, readOnly, drive.InsertMountedFloppy, drive.RemoveFloppy);
                },
                unmountHandler: unit =>
                {
                    if (Fdc.GetDrive((byte)unit) is not WD17XXFDC drive) return false;
                    DriveFile.Eject(StorageManager, DriveControllerId((byte)unit), 0, drive.RemoveFloppy);
                    return true;
                },
                isMountedHandler: unit => StorageManager.IsMounted(DriveControllerId((byte)unit), 0));
            Storage.SetMountNote(DiskSlot, DiskNote);
        }

        /// <summary>
        /// What the user has to know about the disk in a drive, or <c>null</c>.
        /// </summary>
        /// <param name="unit">The drive.</param>
        /// <returns>The note.</returns>
        protected virtual string? DiskNote(int unit) => DriveFile.WriteProtectNote(StorageManager, DriveControllerId((byte)unit), 0);

        /// <summary>
        /// Puts a floppy image that is in memory into a drive. What the guest writes stays in memory; a file
        /// mounted through the storage slot is written to.
        /// </summary>
        /// <param name="drive">Drive 0..3.</param>
        /// <param name="imageName">The name, whose extension tells the format.</param>
        /// <param name="imageBytes">The image (.dsk, .jvc or .vdk).</param>
        /// <param name="writeProtected">Whether the disk is write-protected.</param>
        /// <returns>True when the disk is in.</returns>
        public bool MountDisk(byte drive, string imageName, byte[] imageBytes, bool writeProtected = false)
        {
            if (Fdc.GetDrive(drive) is not WD17XXFDC fdc) return false;
            return StorageManager.MountFromData(DriveControllerId(drive), 0, imageName, imageBytes, writeProtected)
                && DriveFile.Insert(StorageManager, DriveControllerId(drive), 0, writeProtected, fdc.InsertMountedFloppy, fdc.RemoveFloppy);
        }

        private static string DriveControllerId(byte drive) => "coco-floppy" + drive.ToString(CultureInfo.InvariantCulture);

        /// <summary>
        /// Reads a stream to its end.
        /// </summary>
        /// <param name="stream">The stream.</param>
        /// <returns>The bytes.</returns>
        protected static byte[] ReadAll(Stream stream)
        {
            ArgumentNullException.ThrowIfNull(stream);
            using MemoryStream copy = new MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        }
    }
}
