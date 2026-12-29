//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Memory;
using RetroCore.Chips.Terminal;
using RetroCore.CPU.Base;
using RetroCore.CPU.MC68K;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Console;
using RetroCore.Machines.Base.Help;
using RetroCore.SystemBus;

namespace RetroCore.Machines.M68000
{
    /// <summary>
    /// Generic Motorola 68000 test-bench machine.
    /// </summary>
    /// <remarks>
    /// Minimal hardware:
    /// - 16 MB RAM at $000000-$FFFFFF (the entire 24-bit address space)
    /// - Polled UART at $20-$23 (<see cref="Generic68000Serial"/>) shadowing RAM
    /// - Tiny BASIC ROM image copied into RAM at $0 on reset. The image is not in the package:
    ///   it is the file <c>tinybasic68k.bin</c> in the machine's ROMs folder, found through the
    ///   required ROM slot <see cref="RomSlot"/>. With no good file nothing is copied, RAM stays
    ///   empty and the slot is reported missing in <see cref="MachineBase.RomReport"/>.
    ///
    /// The CPU's reset vector lives at the start of the ROM image:
    /// SP = $deadbeef (sentinel — Tiny BASIC initialises its own stack), PC = $00000090.
    ///
    /// Built on canonical <see cref="RetroCore.SystemBus.SystemBus"/>
    /// + <see cref="MachineBuilder"/>. Implements <see cref="IConsoleHost"/> so the
    /// generic console runner (<c>machinerun</c>) wires stdin/stdout to the UART
    /// without per-machine knowledge.
    ///
    /// Replaces the legacy <c>EmulatedMachines.Machine.Machine68000</c> which wrapped
    /// a legacy MachineMemory through SystemBusAdapter. Canonical pattern for porting
    /// larger 68K machines (Mac IIci, Atari ST, Sun-2/3) into Nuget.
    ///
    /// Reference: Gordon Brandly, "MC68000 Tiny BASIC v1.2" (Dr. Dobb's Journal).
    /// Source: https://github.com/jefftranter/68000/blob/master/drdobbs/tinybasic/TBI68K.asm
    /// </remarks>
    // NOTE ON THE ID: this used to be "generic68k", which the bare
    // RetroCore.Machines.Generic68K harness ALSO declares — same Id AND same
    // DisplayName. Two machines answering one id made `machine.start generic68k` ambiguous, and
    // the bare harness (1 MB RAM, no peripherals, no ROM) could win, which looks exactly like
    // this machine starting and doing nothing. "generic68k" now belongs to that harness; this
    // one — the interactive Tiny BASIC machine — is "tinybasic68k".
    [Machine(
        FolderName = "TinyBasic68k",
        WindowTitle = "MC68000 Tiny BASIC",
        Description = "MC68000 running Gordon Brandly's Tiny BASIC v1.2 — 16 MB RAM, polled UART at $20-$23, ROM copied to $0 on reset.",
        Id = "tinybasic68k",
        DisplayName = "MC68000 Tiny BASIC",
        Family = "MC68K",
        Vendor = "Motorola",
        ScreenWidth = 640,
        ScreenHeight = 350,
        XFactor = 1,
        YFactor = 1,
        Tags = new[] { "mc68000", "m68k", "tinybasic", "basic", "interactive" })]
    // Firmware home: the ROMs folder under this machine's folder in the user's data folder
    // (<data folder>/Machines/TinyBasic68k/ROMs).
    [MediaDirectory(MachineMediaType.Firmware, "ROMs", "MC68000 Tiny BASIC v1.2 machine-code image: tinybasic68k.bin (4095 bytes)")]
    // The Tiny BASIC image is REQUIRED and there are no bytes of it in the code. With no good file
    // nothing is copied into RAM (it stays all zero bytes), the slot is reported missing in the ROM
    // report, and the host tells the user which file to put where.
    [MachineRom(RomSlot, Required = true,
        Description = "Gordon Brandly's MC68000 Tiny BASIC v1.2 as a machine-code image (4095 bytes): copied into RAM at address 0 on reset; it starts with the reset vectors.",
        Files = new[] { "tinybasic68k.bin" },
        Sizes = new[] { RomSize },
        Md5 = new[] { "71e3738c056854a56343a14b3bb98ff8" })]
    [RetroCore.Abstractions.Machines.MachineOption(Tab = RetroCore.Abstractions.Machines.MachineOptionTab.Ports, Name = "console", Default = RetroCore.Machines.Base.Console.SerialConnectionSetting.Terminal, RequiresReset = false,
        Values = RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedValues, ValueLabels = RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedLabels,
        ValueDescriptions = RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedDescriptions,
        Description = "What the console serial port (the UART at $20) is connected to: " + RetroCore.Machines.Base.Console.SerialConnectionSetting.TerminalOrSharedHelp + ". In an .ini script: machine.start ID --args \"--console=shared\".")]
    [MachineHelp("TinyBasic68k")]
    public sealed class Machine68000 : MachineBase, IGraphicsMachine, IInputMachine, IConsoleHost, IConfigurableMachine
    {
        private const uint MemorySizeBytes = 16 * 1024 * 1024;
        private const uint SerialBaseAddress = 0x20;

        /// <summary>ROM slot of the Tiny BASIC image (<c>tinybasic68k.bin</c>); required.</summary>
        public const string RomSlot = "rom";

        /// <summary>Size of the Tiny BASIC image, in bytes.</summary>
        public const int RomSize = 4095;

        /// <summary>
        /// The Tiny BASIC image from the ROM lookup, copied into RAM at 0 on every reset; empty
        /// when the slot has no good file (then nothing is copied).
        /// </summary>
        private readonly byte[] _romImage;

        private readonly SystemBus.SystemBus _bus;
        private readonly MC68KCpu _cpu;
        private readonly Generic68000Serial _serial;
        private readonly TerminalDisplay _terminal;
        // TX-history retention for late `console.show` attach is NOT wired here —
        // MachineBase does it centrally for every IConsoleHost machine.
        private readonly MachineConsole _consolePort;
        private readonly IMachineConsole[] _consoles;

        // The console port's connection setting (--console=terminal|shared).
        private readonly RetroCore.Machines.Base.Console.TerminalPortConnections _portConnections;

        /// <summary>Strongly-typed CPU accessor for tests / debuggers.</summary>
        public MC68KCpu Cpu68000 => _cpu;

        /// <summary>The polled UART exposed at $20-$23.</summary>
        public Generic68000Serial Serial => _serial;

        /// <summary>The default terminal display fed from the UART transmit stream.</summary>
        public TerminalDisplay Terminal => _terminal;

        /// <inheritdoc/>
        public IDisplayChip Display => _terminal;

        /// <inheritdoc/>
        public IMachineConsole PrimaryConsole => _consolePort;

        /// <inheritdoc/>
        IReadOnlyList<IMachineConsole> IConsoleHost.Consoles => _consoles;

        /// <summary>
        /// Applies the machine's settings: <c>--console=terminal</c> or <c>--console=shared</c>,
        /// what the console serial port is connected to. Arguments for anything else are left
        /// alone.
        /// </summary>
        /// <param name="args">The arguments, one setting each.</param>
        /// <exception cref="ArgumentException">Thrown when the console value is not terminal or shared.</exception>
        public void ConfigureFromArgs(string[] args)
        {
            if (args == null) return;
            for (int i = 0; i < args.Length; i++)
            {
                _portConnections.TryConfigure(args[i]);
            }
        }

        /// <summary>
        /// Default constructor — 16 MB RAM, Tiny BASIC ROM pre-loaded from the ROMs folder, UART at $20.
        /// </summary>
        public Machine68000()
            : this(BuildComponents())
        {
        }

        private Machine68000((SystemBus.SystemBus bus, MC68KCpu cpu) components)
            : base(components.bus, components.cpu)
        {
            _bus = components.bus;
            _cpu = components.cpu;

            // The ROM lookup's result: the host reads it to tell the user which file is missing
            // or wrong, and does not start the machine while the required image is missing.
            RomSlotResult[] romReport = ResolveRomReport();
            SetRomReport(romReport);
            _romImage = romReport.Length > 0 && romReport[0].IsSatisfied ? romReport[0].Data : Array.Empty<byte>();

            _serial = new Generic68000Serial(SerialBaseAddress, "Generic68000-UART");
            _bus.AttachMemoryDevice(_serial);

            _terminal = new TerminalDisplay(80, 25);

            _consolePort = new MachineConsole("console", ConsoleKind.Serial);
            _consoles = new IMachineConsole[] { _consolePort };
            _portConnections = new RetroCore.Machines.Base.Console.TerminalPortConnections(CharacterDevices, "console");

            _serial.OnTransmit += b =>
            {
                _consolePort.EmitByteToHost(b);
                _terminal.WriteByte(b);
            };

            LoadRomIntoRam();
            Reset();
        }

        // Tracked across KeyDown / KeyUp so Ctrl+letter / Ctrl+C produce the
        // matching control byte (0x01..0x1A). IInputMachine.KeyDown doesn't
        // carry modifier state, so the host emits LeftCtrl / RightCtrl as
        // standalone KeyDown events and we latch them ourselves.
        private bool _ctrlHeld;

        /// <inheritdoc/>
        public void KeyDown(HostKey key)
        {
            if (key == HostKey.LeftCtrl || key == HostKey.RightCtrl)
            {
                _ctrlHeld = true;
                return;
            }

            if (_ctrlHeld)
            {
                byte? ctrlByte = MapCtrlKeyToAscii(key);
                if (ctrlByte.HasValue)
                {
                    _serial.PushKey(ctrlByte.Value);
                    return;
                }
            }

            byte? ascii = MapKeyToAscii(key);
            if (ascii.HasValue)
            {
                _serial.PushKey(ascii.Value);
            }
        }

        /// <inheritdoc/>
        public void KeyUp(HostKey key)
        {
            if (key == HostKey.LeftCtrl || key == HostKey.RightCtrl)
            {
                _ctrlHeld = false;
            }
        }

        /// <inheritdoc/>
        public void TextInput(char c)
        {
            // Layout-correct printable characters from SDL_TEXTINPUT — feed
            // the byte directly. Drop anything outside the 7-bit ASCII range
            // that Tiny BASIC understands. Skip when ctrl is held so the
            // KeyDown path can deliver the Ctrl-letter control byte without
            // a duplicate plain-letter byte arriving afterwards.
            if (_ctrlHeld) return;
            if (c <= 0x7F)
            {
                _serial.PushKey((byte)c);
            }
        }

        private static byte? MapKeyToAscii(HostKey key)
        {
            // Only the non-printable control keys land here — printable
            // letters / digits / punctuation arrive via TextInput so the
            // host's keyboard layout decides the actual codepoint.
            switch (key)
            {
                case HostKey.Return:
                case HostKey.NumPadEnter:
                    return 0x0D;
                case HostKey.Back:
                    return 0x08;
                case HostKey.Tab:
                    return 0x09;
                case HostKey.Escape:
                    return 0x1B;
                default:
                    return null;
            }
        }

        private static byte? MapCtrlKeyToAscii(HostKey key)
        {
            // Full 32 control-code coverage via the standard xterm / VT100
            // mapping. HostKey enum values are physical key positions on an
            // ANSI keyboard; layouts that re-purpose those positions (Nordic
            // [/]/\\) will deviate but the user can hold Ctrl + the physical
            // key in the ANSI position to get the byte they expect.
            //   Ctrl+@   → 0x00 NUL  (Shift+2 on ANSI — comes via D2 too)
            //   Ctrl+A-Z → 0x01-0x1A
            //   Ctrl+[   → 0x1B ESC
            //   Ctrl+\   → 0x1C FS
            //   Ctrl+]   → 0x1D GS
            //   Ctrl+^   → 0x1E RS  (Shift+6 → D6)
            //   Ctrl+_   → 0x1F US  (Shift+- → OemMinus)
            //   Ctrl+?   → 0x7F DEL (Shift+/ → Oem2)
            //   Ctrl+Space → 0x00 NUL
            if (key >= HostKey.A && key <= HostKey.Z)
            {
                return (byte)(key - HostKey.A + 1);
            }
            switch (key)
            {
                case HostKey.Space:
                case HostKey.D2:        // Ctrl+@ via Shift+2
                    return 0x00;
                case HostKey.Oem4:      // '['
                case HostKey.D3:        // xterm: Ctrl+3 → ESC
                    return 0x1B;
                case HostKey.Oem5:      // '\\'
                case HostKey.D4:        // xterm: Ctrl+4 → FS
                    return 0x1C;
                case HostKey.Oem6:      // ']'
                case HostKey.D5:        // xterm: Ctrl+5 → GS
                    return 0x1D;
                case HostKey.D6:        // Ctrl+^ via Shift+6
                    return 0x1E;
                case HostKey.OemMinus:  // Ctrl+_ via Shift+-
                case HostKey.D7:        // xterm: Ctrl+7 → US
                    return 0x1F;
                case HostKey.Oem2:      // '/' → DEL via Ctrl+?
                case HostKey.D8:        // xterm: Ctrl+8 → DEL
                    return 0x7F;
                default:
                    return null;
            }
        }

        private static (SystemBus.SystemBus bus, MC68KCpu cpu) BuildComponents()
        {
            // 16 MB RAM covering the entire 68000 24-bit address space.
            // useFastPath:false so the UART chip can shadow $20-$23 — per
            // feedback_vram_fastpath_shadow, fast-path RAM silently swallows
            // overlapping memory-device writes.
            // RAM split around the UART window so the chip "wins" reads/writes at
            // $20-$23 (the chip is attached separately via AttachMemoryDevice).
            // useFastPath kept ON for the bulk RAM since there's no remaining
            // overlap with any chip; the small low-RAM region stays fast too.
            SystemBus.SystemBus bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MC68000)
                .Memory()
                    .Ram(0x000000, SerialBaseAddress - 1, "Low_RAM_Vectors")
                    .Ram(SerialBaseAddress + 4, MemorySizeBytes - 1, "Main_RAM")
                .Build();
            // Endian flows automatically from CpuBase via [CpuDescription] on MC68KCpu.

            MC68KCpu cpu = new MC68KCpu(bus, CpuLevel.M68000);
            return (bus, cpu);
        }

        /// <summary>
        /// Runs the ROM lookup for the machine and gives the report the constructor records.
        /// </summary>
        /// <remarks>
        /// One thing is done on top of the plain lookup: an image picked by an override that is
        /// larger than the machine's RAM is reported as a size mismatch, because the lookup takes
        /// an override as it is and the image cannot be copied in. A file found by name was already
        /// checked against the slot's size and MD5.
        /// </remarks>
        /// <returns>
        /// One result: the <see cref="RomSlot"/> slot.
        /// </returns>
        private static RomSlotResult[] ResolveRomReport()
        {
            IReadOnlyList<RomSlotResult> resolved = RomManager.Resolve(typeof(Machine68000));
            RomSlotResult[] report = new RomSlotResult[resolved.Count];
            for (int i = 0; i < resolved.Count; i++)
            {
                RomSlotResult result = resolved[i];
                if (result.IsSatisfied && (uint)result.Data.Length > MemorySizeBytes)
                {
                    result = new RomSlotResult(result.Slot, RomSlotState.SizeMismatch, result.Required, result.Description,
                        result.ResolvedPath, Array.Empty<byte>(), result.Md5,
                        System.IO.Path.GetFileName(result.ResolvedPath) + " is " + result.Data.Length
                            + " bytes; the machine's memory is " + MemorySizeBytes + " bytes");
                }
                report[i] = result;
            }
            return report;
        }

        // Copies the Tiny BASIC image into RAM at 0. With no good file in the ROM slot the image
        // is empty and nothing is copied: there is deliberately NO built-in image to use instead.
        private void LoadRomIntoRam()
        {
            byte[] rom = _romImage;
            for (uint i = 0; i < (uint)rom.Length; i++)
            {
                _bus.WriteMemory(i, rom[i]);
            }
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _serial.Reset();
            LoadRomIntoRam();
            _cpu.Reset();
            RunState = MachineRunState.Stopped;
        }

        /// <inheritdoc/>
        public override long Run(int maxInstructions)
        {
            if (maxInstructions <= 0)
            {
                RunState = MachineRunState.Stopped;
                return 0;
            }

            return RunScheduled(new BoardStep(this), maxInstructions);
        }

        private const int InstructionsPerYield = 1024;
        private int _sinceYield;

        // One instruction. This machine has no timed chips.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Step()
        {
            // Drain any pending host input from the console port's RX ring into the UART's RX queue
            // before fetching the next instruction. Tiny BASIC polls $22 (RX status) then reads $23
            // (RX data); the queue is kept topped up here so polls see the byte right away.
            while (_consolePort.TryDequeueInput(out byte b))
            {
                _serial.PushKey(b);
            }

            _cpu.ExecuteOne();

            // Yield once per batch so interactive guests waiting on input don't peg the host CPU
            // between input arrivals.
            if (++_sinceYield < InstructionsPerYield) return;
            _sinceYield = 0;
            System.Threading.Thread.Sleep(0);
        }

        // One turn of the shared run loop (MachineBase.RunScheduled).
        private readonly struct BoardStep : IScheduledCpuStep
        {
            private readonly Machine68000 _machine;

            public BoardStep(Machine68000 machine) => _machine = machine;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public void Execute() => _machine.Step();
        }
    }
}
