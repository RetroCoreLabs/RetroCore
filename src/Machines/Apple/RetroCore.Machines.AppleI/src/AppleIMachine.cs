//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;
using RetroCore.CPU.Base;
using RetroCore.CPU.MOS6502;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Cassette;
using RetroCore.Machines.Base.Help;
using RetroCore.SystemBus;

namespace RetroCore.Machines.AppleI
{
    /// <summary>
    /// Apple I (1976) machine — Steve Wozniak's original 6502 computer. Uses
    /// the same <see cref="CpuMOS6502"/> as the Apple II but with a completely
    /// different bus layout: PIA at <c>$D010..$D013</c> for the keyboard +
    /// terminal, 48 KB of RAM, and the Apple Integer BASIC + WozMon
    /// + Krusader ROM at <c>$E000..$FFFF</c>. The ROM is a file in the
    /// machine's ROMs folder (slot <c>system</c>); no ROM bytes are in the code.
    ///
    /// <para>Boot: reset vector points to WozMon at <c>$FF00</c>. Press RETURN
    /// to get the <c>\</c> prompt. Type <c>E000R</c> then RETURN to launch
    /// Integer BASIC; <c>F000R</c> launches Krusader.</para>
    ///
    /// <para><b>Bus shape</b>: canonical <see cref="SystemBus"/> composed via
    /// <see cref="MachineBuilder"/>. The custom <c>AppleIBus : ISystemBus</c>
    /// violator was retired in the 2026-05-18 migration — keyboard + display
    /// are now first-class memory-mapped chips behind <see cref="AppleIPia"/>,
    /// which claims the full <c>$D000-$DFFF</c> window and replicates the
    /// silicon's "decode only address bits 0..1" aliasing.</para>
    /// </summary>
    [Machine(
        CpuClockHz = AppleIClock.CpuHz,
        FolderName = "AppleI",
        WindowTitle = "Apple I Emulator",
        Description = "Apple I (1976) — Steve Wozniak's original 6502 computer with Apple BASIC, Krusader, and WozMon in ROM.",
        ScreenWidth = 280,
        ScreenHeight = 192,
        XFactor = 2,
        YFactor = 2,
        Id = "applei",
        DisplayName = "Apple I",
        Family = "6502",
        Vendor = "Apple Computer",
        Tags = new[] { "micro", "6502", "vintage", "1976" })]
    [MediaDirectory(MachineMediaType.Tapes, "Tapes", "Apple I cassette tapes, as recorded sound (.wav)")]
    [MediaDirectory(MachineMediaType.Programs, "Programs", "Apple I programs (.bas, .prg)")]
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "Apple I ROM (Integer BASIC + Krusader + WozMon, 8 KB)")]
    // REQUIRED system-ROM slot: the machine holds no ROM bytes of its own. The $E000-$FFFF ROM is
    // an 8 KB file in the ROMs folder (or one picked in the ROM Manager). With no good file the
    // machine is built with an empty ROM region, the slot is reported missing in the ROM report,
    // and the host tells the user which file to put where. Any 8 KB image is taken (no checksum),
    // so other Apple I ROM sets load too.
    [MachineRom("system", Required = true,
        Description = "Apple I $E000-$FFFF ROM (Integer BASIC + Krusader + WozMon, 8 KB).",
        Files = new[] { "apple1.rom", "appleI.rom", "applei.rom", "apple1.bin" },
        Sizes = new[] { 0x2000 },
        TestedMd5 = "e9f588cb81aa771b6fa3feb70653e392")]
    [MachineRom("cassette", Required = false,
        Description = "Program of the Apple-1 Cassette Interface at $C100 (256 bytes). Without it the machine cannot use tapes.",
        Files = new[] { "aci.rom", "apple1aci.rom" },
        Sizes = new[] { AppleICassetteInterface.ProgramBytes })]
    [MachineHelp("AppleI")]
    public sealed class AppleIMachine : MachineBase, IGraphicsMachine, IInputMachine, ITapeDeckMachine
    {
        // ROM region — the image covers $E000..$FFFF (8 KB) and
        // contains Integer BASIC ($E000), Krusader ($F000), and WozMon
        // ($FF00) all in one contiguous blob. The reset / IRQ vectors at
        // $FFFA..$FFFF live at the tail of the same array.
        private const ushort RomStart = 0xE000;
        private const ushort RomEnd = 0xFFFF;

        private readonly SystemBus.SystemBus _bus;
        private readonly CpuMOS6502 _cpu;
        private readonly AppleIKeyboard _keyboard;
        private readonly AppleIDisplay _display;
        private readonly AppleIPia _pia;

        private const string CassetteRomSlot = "cassette";
        private const string TapeSlot = "tape";

        private readonly AppleCassette _tape;
        private readonly AppleICassetteInterface _cassetteInterface;

        // The tape's clock: switching off sets the scheduler's time back to zero, and the tape goes on.
        private long _ticksBeforePowerOn;

        private bool _shiftDown;

        /// <summary>Strongly-typed accessor for the 6502 CPU.</summary>
        public CpuMOS6502 MOS6502 => _cpu;

        /// <summary>Strongly-typed accessor for the bus (the base class also exposes it as <see cref="MachineBase.Bus"/> typed as <c>ISystemBus</c>).</summary>
        public new SystemBus.SystemBus Bus => _bus;

        /// <summary>Keyboard PIA half.</summary>
        public AppleIKeyboard Keyboard => _keyboard;

        /// <summary>Display PIA half.</summary>
        public AppleIDisplay Video => _display;

        /// <summary>The tape recorder.</summary>
        public AppleCassette Cassette => _tape;

        /// <summary>The cassette interface card at <c>$C000-$C1FF</c>.</summary>
        public AppleICassetteInterface CassetteInterface => _cassetteInterface;

        /// <summary>Combined PIA router that owns the <c>$D000-$DFFF</c> memory window.</summary>
        public AppleIPia Pia => _pia;

        /// <inheritdoc/>
        RetroCore.Abstractions.Chips.IDisplayChip IGraphicsMachine.Display => _display;

        /// <inheritdoc/>
        void IInputMachine.KeyDown(HostKey key)
        {
            if (key == HostKey.LeftShift || key == HostKey.RightShift) { _shiftDown = true; return; }

            // ── Apple I front-panel buttons mapped to PC keys ────────────────
            // The real Apple I had two dedicated buttons (next to the keyboard
            // connector) that were NOT part of the ASCII keyboard:
            //
            //   • CLEAR SCREEN — wired to the video TTL. Wiped the framebuffer
            //     and homed the cursor. CPU kept running; no interrupt.
            //   • RESET        — wired to the 6502 /RES pin. Restarted the CPU
            //     from the reset vector at $FFFC ($FF00 = WozMon). The video
            //     framebuffer was UNCHANGED — the previous session's screen
            //     contents stayed visible until either CLEAR SCREEN was pressed
            //     or new output scrolled them off.
            //
            // We expose these as PC keys that aren't part of the Apple I's
            // 64-character alphabet, so guest software can't accidentally
            // generate them:
            //   Home → CLEAR SCREEN (mnemonic: cursor goes home)
            //   End  → RESET        (mnemonic: ends the current program)
            //
            // Press BOTH (Home + End) for the "cold boot" feel of a real Apple I
            // restart, or call the public Reset() method.
            if (key == HostKey.Home) { _display.Clear(); return; }
            if (key == HostKey.End)  { PressResetButton(); return; }

            _keyboard.HostKeyDown(key, _shiftDown);
        }

        /// <summary>
        /// Simulate the real Apple I RESET button — pulses the 6502 /RES pin
        /// (reloads PC from the reset vector at <c>$FFFC/$FFFD</c>) without
        /// clearing the video framebuffer. This is the silicon-accurate
        /// behaviour: on the real machine RESET restarted WozMon while the
        /// previous output stayed on the screen until either CLEAR SCREEN was
        /// pressed or new text scrolled it away.
        /// </summary>
        /// <remarks>
        /// Wired to the <see cref="HostKey.End"/> PC key. Also exposed as a
        /// public method so Cli / Avalonia host UIs can offer a "RESET button"
        /// toolbar action without the full machine-level <see cref="Reset"/>
        /// (which is a cold boot that ALSO clears the screen and the keyboard
        /// latch).
        /// </remarks>
        public void PressResetButton()
        {
            // Drop any pending keypress — RESET on real hardware cleared the
            // PIA's control register, which is observable as the ready flag
            // dropping. Display + RAM are untouched.
            _keyboard.Reset();
            _cpu.Instructionset.ServiceReset();
        }

        /// <summary>
        /// Simulate the real Apple I CLEAR SCREEN button — wipes the video
        /// framebuffer and homes the cursor. The CPU keeps running; the
        /// keyboard latch is untouched. Wired to the <see cref="HostKey.Home"/>
        /// PC key. Exposed publicly for host-UI toolbar actions.
        /// </summary>
        public void PressClearScreenButton() => _display.Clear();

        /// <inheritdoc/>
        void IInputMachine.KeyUp(HostKey key)
        {
            if (key == HostKey.LeftShift || key == HostKey.RightShift) { _shiftDown = false; return; }
            _keyboard.HostKeyUp(key);
        }

        /// <summary>
        /// ASCII-stream input — used by clipboard paste and by hosts that
        /// deliver layout-correct characters. The Apple I is uppercase-only,
        /// so lowercase letters fold to uppercase; LF folds to CR (the Apple I
        /// line terminator); chars outside the 64-char Apple I alphabet are
        /// dropped.
        /// </summary>
        /// <param name="c">Character to latch.</param>
        void IInputMachine.TextInput(char c)
        {
            byte ascii;
            if (c >= 'a' && c <= 'z') ascii = (byte)(c - 0x20);
            else if (c == '\n') ascii = 0x0D;
            else if (c >= 0x20 && c < 0x7F) ascii = (byte)c;
            else if (c == 0x0D || c == 0x08 || c == 0x1B) ascii = (byte)c;
            else return;
            _keyboard.PressAscii(ascii);
        }

        /// <summary>Parameterless constructor for the generic runner's <c>Activator.CreateInstance</c>.</summary>
        public AppleIMachine() : this(BuildComponents())
        {
        }

        private AppleIMachine((SystemBus.SystemBus bus, CpuMOS6502 cpu, AppleIKeyboard keyboard, AppleIDisplay display, AppleIPia pia, System.Collections.Generic.IReadOnlyList<RomSlotResult> romReport) components)
            : base(components.bus, components.cpu)
        {
            _bus = components.bus;
            _cpu = components.cpu;
            _keyboard = components.keyboard;
            _display = components.display;
            _pia = components.pia;

            // The ROM was looked up while the bus was built (the base constructor needs the bus).
            // Record the result so the host can tell the user about a missing or wrong ROM file.
            SetRomReport(components.romReport);

            ConnectBoard();

            _tape = new AppleCassette(AppleIClock.CpuHz);
            _tape.SetCpuCycleSource(() => _ticksBeforePowerOn + DeviceScheduler!.CurrentTick);
            _cassetteInterface = new AppleICassetteInterface(_tape);
            for (int i = 0; i < components.romReport.Count; i++)
            {
                RomSlotResult rom = components.romReport[i];
                if (rom.Slot == CassetteRomSlot && rom.IsSatisfied && rom.Data.Length == AppleICassetteInterface.ProgramBytes)
                {
                    _cassetteInterface.LoadProgram(rom.Data);
                }
            }
            _bus.AttachMemoryDevice(_cassetteInterface);
            RegisterTapeSlot();

            // Service the RESET pin now so Activator.CreateInstance callers
            // (the Cli machine session, generic runners) see a ready-to-run
            // machine without having to remember Reset(). Matches the pattern
            // used by Dragon32Machine.
            Reset();
        }

        /// <summary>
        /// Looks the $E000-$FFFF ROM up through the ROM lookup (the declared <c>system</c> slot: a
        /// ROM Manager override or a matching file in the ROMs folder). There is deliberately NO
        /// built-in ROM to fall back to: with no good file the region stays empty (all zero bytes)
        /// and the report says what is missing, so the host can tell the user.
        /// </summary>
        /// <param name="report">
        /// The ROM report to record with <see cref="MachineBase.SetRomReport"/>: the lookup's result
        /// per slot. An override file of the wrong size is reported as a size mismatch here, because
        /// the lookup takes an override as it is and the machine cannot map it.
        /// </param>
        /// <returns>The 8 KB to map at $E000-$FFFF: the ROM file's bytes, or zeros when there is none.</returns>
        private static byte[] ResolveSystemRom(out System.Collections.Generic.IReadOnlyList<RomSlotResult> report)
        {
            int regionBytes = RomEnd - RomStart + 1;
            System.Collections.Generic.IReadOnlyList<RomSlotResult> resolved = RomManager.Resolve(typeof(AppleIMachine));
            RomSlotResult[] checkedSlots = new RomSlotResult[resolved.Count];
            byte[] rom = new byte[regionBytes];
            for (int i = 0; i < resolved.Count; i++)
            {
                RomSlotResult slot = resolved[i];
                if (string.Equals(slot.Slot, "system", System.StringComparison.OrdinalIgnoreCase) && slot.IsSatisfied)
                {
                    if (slot.Data.Length == regionBytes)
                    {
                        rom = slot.Data;
                    }
                    else
                    {
                        // Only an override can get here: a file found by name was already checked
                        // against the slot's size. It cannot be mapped, so it does not count as found.
                        slot = new RomSlotResult(slot.Slot, RomSlotState.SizeMismatch, slot.Required, slot.Description,
                            slot.ResolvedPath, System.Array.Empty<byte>(), slot.Md5,
                            System.IO.Path.GetFileName(slot.ResolvedPath) + " is " + slot.Data.Length
                                + " bytes; the Apple I ROM at $E000-$FFFF is " + regionBytes + " bytes");
                    }
                }
                checkedSlots[i] = slot;
            }

            report = checkedSlots;
            return rom;
        }

        /// <summary>
        /// Bus + CPU composition. Produces a canonical <see cref="SystemBus"/>
        /// via <see cref="MachineBuilder"/> with:
        /// <list type="bullet">
        ///   <item><description><c>$0000-$BFFF</c> — 48 KB RAM (fast-path)</description></item>
        ///   <item><description><c>$C000-$C1FF</c> — <see cref="AppleICassetteInterface"/>, put in by the constructor</description></item>
        ///   <item><description><c>$D000-$DFFF</c> — <see cref="AppleIPia"/> (memory-mapped chip; aliases bits 0..1 across the 4 KB page)</description></item>
        ///   <item><description><c>$E000-$FFFF</c> — ROM from the <c>system</c> slot (Integer BASIC + Krusader + WozMon + vectors, fast-path read-only)</description></item>
        /// </list>
        /// The keyboard + display halves are not memory-mapped themselves —
        /// they live behind the PIA router but still register with the bus
        /// (via <c>.Chip(...)</c>) so they show up in the Cli chip browser
        /// with their existing <c>[Chip]</c> metadata.
        /// </summary>
        private static (SystemBus.SystemBus bus, CpuMOS6502 cpu, AppleIKeyboard keyboard, AppleIDisplay display, AppleIPia pia, System.Collections.Generic.IReadOnlyList<RomSlotResult> romReport) BuildComponents()
        {
            AppleIKeyboard keyboard = new AppleIKeyboard();
            AppleIDisplay display = new AppleIDisplay();
            AppleIPia pia = new AppleIPia(keyboard, display);
            byte[] systemRom = ResolveSystemRom(out System.Collections.Generic.IReadOnlyList<RomSlotResult> romReport);

            SystemBus.SystemBus bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MOS6502)
                .Memory()
                    .Ram(0x0000, 0xBFFF, "Main_RAM_48KB")
                    .Chip(pia, "Apple I PIA")
                    .Chip(keyboard, "Apple I Keyboard")
                    .Chip(display, "Apple I Display")
                    .Memory()
                        .ROM(RomStart, RomEnd, "AppleI_ROM").LoadArray(systemRom)
                .Clocks(AppleIClock.CpuHz)                                      // one tick is one CPU cycle
                    .Chip(display, "Apple I Display", AppleIClock.PictureHz)    // one call draws one picture
                .Build();

            CpuMOS6502 cpu = new CpuMOS6502(bus, CpuLevel6502.NMOS);
            return (bus, cpu, keyboard, display, pia, romReport);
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
            return unit == 0 && string.Equals(slotId, TapeSlot, StringComparison.OrdinalIgnoreCase) ? _tape : null;
        }

        // A file with sound in it is played from its start as soon as it goes in. A new or empty file is a
        // blank tape, and is recorded on. A tape with something on it is never recorded over: the interface
        // turns its output over while it reads too, so the output does not tell play from record.
        private void RegisterTapeSlot()
        {
            Storage.RegisterSlot(
                new StorageSlotDescriptor(TapeSlot, MachineMediaType.Tapes, 1, "Cassette", new[] { ".wav" }, allowsNewFile: true),
                mountHandler: (_, stream, _, _) =>
                {
                    using System.IO.MemoryStream copy = new System.IO.MemoryStream();
                    stream.CopyTo(copy);
                    return _tape.MountWav(copy.ToArray());
                },
                mountFileHandler: (_, path, readOnly) =>
                {
                    System.IO.FileInfo file = new System.IO.FileInfo(path);
                    if (!file.Exists || file.Length == 0) return !readOnly && _tape.RecordTo(path);
                    return _tape.MountWav(System.IO.File.ReadAllBytes(path));
                },
                unmountHandler: _ => _tape.Eject(),
                isMountedHandler: _ => _tape.IsMounted);
            Storage.SetMountNote(TapeSlot, _ => _cassetteInterface.HasProgram
                ? null
                : "The Apple I cannot use the tape yet: the cassette interface's program is missing. Put aci.rom (256 bytes) in the AppleI ROMs folder.");
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _bus.Reset();
            _cpu.Reset();
            _keyboard.Reset();
            _display.Reset();
            _shiftDown = false;

            // Service the RESET pin explicitly so PC loads from $FFFC/$FFFD
            // (the ROM sets the reset vector to $FF00 = WozMon).
            _cpu.Instructionset.ServiceReset();

            RunState = MachineRunState.Stopped;
        }

        /// <inheritdoc/>
        public override void ColdReset()
        {
            _ticksBeforePowerOn += DeviceScheduler!.CurrentTick;
            ResetDeviceScheduler();   // power was off: the board's time starts again
            base.ColdReset();
        }

        /// <inheritdoc/>
        public override long Run(int maxInstructions)
        {
            if (maxInstructions <= 0)
            {
                RunState = MachineRunState.Stopped;
                return 0;
            }

            if (IsHeldByDebugger(_cpu)) return 0;
            EnterRunning();
            long executed = 0;
            try
            {
                while (executed < maxInstructions && !StopRequested)
                {
                    int batch = Math.Min(1024, maxInstructions - (int)executed);
                    for (int i = 0; i < batch; i++)
                    {
                        int cycles = _cpu.ExecuteOne();
                        // The debugger stops the CPU; a JAM instruction sets the CPU's own state.
                        StopMode mode = _cpu.StopMode | _cpu.Registers.State.stopMode;
                        // The display now gets the clocks this instruction took.
                        // At a breakpoint nothing ran and there are none; a data breakpoint stops after
                        // an instruction, which has them.
                        DeviceScheduler!.ProcessTicks(cycles);
                        if ((mode & StopMode.PAUSED) != 0)
                        {
                            EnterStoppedByCpu(StopMode.PAUSED, _cpu.LastStopReason);
                            return executed;
                        }

                        executed++;
                        if (mode != StopMode.NONE)
                        {
                            EnterStoppedByCpu(mode, _cpu.LastStopReason);
                            return executed;
                        }
                    }
                }
            }
            finally
            {
                _tape.SaveWhenSilent();
                if (RunState == MachineRunState.Running)
                {
                    EnterStopped();
                }
            }
            return executed;
        }
    }
}
