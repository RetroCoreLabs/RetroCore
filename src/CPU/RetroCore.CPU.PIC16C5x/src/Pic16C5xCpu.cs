//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/cpu/pic16c5x/pic16c5x.cpp
//   license:BSD-3-Clause, copyright-holders:Tony La Porta
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions;
using RetroCore.CPU.Base;

/*
    Microchip / General Instrument PIC16C5x-family CPU core.

    Faithful low-level port of the PIC16C5x core, modelled cycle-for-cycle:
        semantics, opcode tables, cycles, reset, timer/WDT, ports;
        device variants, register set, ÷8 divider for the 1654S;
        disassembler mnemonics/operands/encodings.

    Architecture: 12-bit Harvard core. Separate word-wide program ROM and an 8-bit
    data register file with memory-mapped special-function registers. W accumulator,
    ~33 instructions, a 2-level hardware return stack, TMR0 timer + shared prescaler,
    a watchdog timer, and TRIS/OPTION direction/option registers.

    Program memory is an internal word-addressed store (LoadProgram). The data
    register file (incl. the side-effecting SFRs) is internal to the CPU. The
    ISystemBus passed in satisfies CpuBase but is not used for instruction fetch —
    PIC program ROM is internal mask ROM, not on any shared byte bus.
*/

namespace RetroCore.CPU.PIC16C5x
{
    /// <summary>
    /// PIC16C5x-family CPU. One model-parameterized core (see <see cref="Pic16C5xVariant"/>)
    /// emulates the GI PIC1650 / PIC1654S / PIC1655 and the CMOS PIC16C54-58. The
    /// PIC1654S is the primary variant: the Apple 342S0440-B ADB transceiver.
    /// </summary>
    /// <remarks>
    /// Architecture (PIC16C5x datasheet):
    ///
    /// - 12-bit-core Harvard machine: a word-wide program ROM (512 / 1024 / 2048 words,
    ///   12 bits each) separate from an 8-bit data register file.
    /// - A single 8-bit working register (W) and one ALU; ~33 instructions, every one a
    ///   single 12-bit word.
    /// - One instruction cycle = 4 oscillator periods (the PIC1654S divides by 8 instead).
    ///   Most instructions take 1 cycle; CALL / GOTO / RETLW and a taken skip take 2.
    /// - A two-deep hardware return stack (no in-RAM stack; nesting deeper than two CALLs
    ///   silently overwrites the oldest return address).
    /// - Timer0 (TMR0) with an 8-bit prescaler shared with the watchdog timer (WDT), an
    ///   external T0CKI counter input, and the OPTION register controlling both.
    /// - Bidirectional I/O on ports A / B (and C / D on larger parts); direction is set by
    ///   TRIS on the CMOS parts, while the GI NMOS parts use a wired-AND port model.
    /// - The reset vector is the <b>top</b> of program memory (all-ones PC), not address 0.
    /// - The PIC16C5x core has <b>no interrupts</b> — control flow is entirely program-driven
    ///   (polling), which is why this core has no interrupt-vector machinery.
    ///
    /// Implementation: derives from <see cref="CpuBase"/> with typed <see cref="Registers"/>
    /// / <see cref="Instructionset"/> / <see cref="Disassembler"/> fields — no casts, no
    /// generics, no <c>CpuContext</c>. <c>ExecuteOne</c> is non-virtual.
    ///
    /// Endian is little (the program word is read as a 12-bit value; the data file is
    /// byte-wide so endianness is moot). The <c>[CpuDescription]</c> AddressBits is a
    /// nominal 12 — the real program width is per-variant via <c>AddressMask</c>.
    /// </remarks>
    [CpuDescription(
        endian: "LittleEndian",
        addressBits: 12,
        numericPresentation: "Hex",
        callStackConvention: "StackBased")]
    public partial class Pic16C5xCpu : CpuBase
    {
        // ── Fields ───────────────────────────────────────────────────────────

        /// <summary>
        /// The resolved per-variant profile (masks + behavioural switches).
        /// </summary>
        private readonly Pic16C5xVariantProfile _profile;

        /// <summary>
        /// Typed register file (dual surface — struct + [Register] properties).
        /// </summary>
        private readonly Pic16C5xRegisters _regs;

        /// <summary>
        /// Typed instruction set — owns the two dispatch tables and the 33 handlers.
        /// </summary>
        private readonly Pic16C5xInstructionset _inst;

        /// <summary>
        /// Typed disassembler (mirrors the reference PIC16C5x disassembler).
        /// </summary>
        private readonly Pic16C5xDisassembler _disasm;

        /// <summary>
        /// Internal word-addressed program ROM, sized to <c>ProgramMask + 1</c> 12-bit
        /// words. This is the internal program cache. Loaded via <see cref="LoadProgram(System.ReadOnlySpan{byte})"/>.
        /// </summary>
        private readonly ushort[] _program;

        /// <summary>
        /// General-purpose data file RAM (only the addresses at/above
        /// <c>profile.RamStart</c> are real RAM; lower addresses are SFRs dispatched in
        /// <see cref="GetRegfile"/>/<see cref="StoreRegfile"/>). Sized to <c>DataMask + 1</c>.
        /// </summary>
        private readonly byte[] _fileRam;

        /// <summary>
        /// Hard-wired CONFIG value applied to <see cref="CpuStatePic16C5x.CONFIG"/> at reset (set via <see cref="SetConfig"/>).
        /// </summary>
        private ConfigBits _tempConfig;

        // ── Events (I/O port hooks — ADB-agnostic) ───────────────────────────
        // The PortReadHandler / PortWriteHandler / TrisChangeHandler delegate types and the
        // Pic16C5xPort selector enum are declared in Pic16C5xPort.cs (helper file), keeping
        // this core class focused on CPU state + execution.

        /// <summary>
        /// External pin-level source for PORTA/PORTB reads. Assign a single handler; the
        /// core calls it whenever firmware reads a port and masks the result by the
        /// port's TRIS direction. When null, reads return the output latch (read-back).
        /// </summary>
        public PortReadHandler? OnPortRead;

        /// <summary>
        /// Raised whenever firmware drives a port. Subscribers (e.g. a later ADB adapter) translate the pin changes into external behaviour.
        /// </summary>
        public event PortWriteHandler? OnPortWrite;

        /// <summary>
        /// Raised whenever a TRIS direction register is loaded.
        /// </summary>
        public event TrisChangeHandler? OnTrisChange;

        // ── Properties ───────────────────────────────────────────────────────

        /// <summary>
        /// Strongly-typed register-file accessor (no cast of the base <c>CpuRegisters</c>).
        /// </summary>
        public Pic16C5xRegisters Registers => _regs;

        /// <summary>
        /// Strongly-typed instruction-set accessor.
        /// </summary>
        public Pic16C5xInstructionset Instructionset => _inst;

        /// <summary>
        /// Strongly-typed disassembler accessor.
        /// </summary>
        public Pic16C5xDisassembler Disassembler => _disasm;

        /// <inheritdoc/>
        public override DisassemblerBase DebuggerDisassembler => _disasm;

        /// <summary>
        /// The silicon variant this instance emulates.
        /// </summary>
        public Pic16C5xVariant Variant => _profile.Variant;

        /// <summary>
        /// The resolved variant profile (masks + behavioural switches).
        /// </summary>
        public Pic16C5xVariantProfile Profile => _profile;

        /// <summary>
        /// Oscillator-clocks-per-instruction-cycle divider for this variant: 8 for the
        /// PIC1654S, 4 for every other variant. <see cref="ExecuteOne"/>
        /// returns instruction cycles; multiply by this for oscillator clocks.
        /// </summary>
        public int ClockDivider => _profile.ClockDivider;

        /// <summary>
        /// Number of 12-bit words of program ROM for this variant.
        /// </summary>
        public int ProgramWordCount => _program.Length;

        // ── Constructor ──────────────────────────────────────────────────────

        /// <summary>
        /// Construct a PIC16C5x CPU of the given <paramref name="variant"/> wired to
        /// <paramref name="systemBus"/>. The bus satisfies <see cref="CpuBase"/> but is
        /// not used for instruction fetch (program ROM is internal — load it with
        /// <see cref="LoadProgram(System.ReadOnlySpan{byte})"/>).
        /// </summary>
        /// <param name="systemBus">
        /// System bus (required by <see cref="CpuBase"/>). Must not be null.
        /// </param>
        /// <param name="variant">
        /// Silicon variant. Defaults to the GI <see cref="Pic16C5xVariant.Pic1654S"/> (the ADB transceiver).
        /// </param>
        /// <param name="options">
        /// What is asked of the CPU, or null for <see cref="CpuOptions.Default"/>.
        /// </param>
        /// <exception cref="System.NotSupportedException">
        /// The options ask for a way of counting clocks the CPU does not have.
        /// </exception>
        public Pic16C5xCpu(ISystemBus systemBus, Pic16C5xVariant variant = Pic16C5xVariant.Pic1654S, CpuOptions? options = null)
            : base(systemBus, CpuTimings.Normal, options)
        {
            _profile = Pic16C5xVariantProfile.Resolve(variant);
            _regs = new Pic16C5xRegisters(_profile);
            CpuRegisters = _regs;                 // implicit upcast, not a runtime cast
            AddressMask = _profile.ProgramMask;   // program-counter width for this variant

            _program = new ushort[_profile.ProgramMask + 1];
            _fileRam = new byte[_profile.DataMask + 1];

            _inst = new Pic16C5xInstructionset(this, _regs);
            _disasm = new Pic16C5xDisassembler(this);

            // Apply the initial reset (sets PC to the top of ROM, OPTION=0x3F, TRIS=0xFF…).
            Reset();
        }

        // ── Public API ───────────────────────────────────────────────────────

        /// <summary>
        /// Configure the hard-wired CONFIG register (code-protect / watchdog-enable /
        /// oscillator-select). On real silicon this is fused at ROM-programming time;
        /// a machine sets it once before running. Applied to the CPU on the next
        /// <see cref="Reset"/>.
        /// </summary>
        /// <param name="config">
        /// CONFIG word (e.g. <see cref="ConfigBits.WDTE"/> to enable the watchdog).
        /// </param>
        public void SetConfig(ConfigBits config)
        {
            _tempConfig = config;
        }

        /// <summary>
        /// Load a program image from raw bytes. The PIC stores each 12-bit instruction
        /// as a little-endian 16-bit word, so <paramref name="image"/> is read two
        /// bytes per word (low byte first) and masked to 12 bits. Excess words past
        /// the ROM size are ignored; a short image leaves the tail as 0 (NOP).
        /// </summary>
        /// <param name="image">
        /// Raw little-endian byte image (e.g. the contents of 342s0440-b.bin).
        /// </param>
        public void LoadProgram(ReadOnlySpan<byte> image)
        {
            int words = image.Length / 2;
            if (words > _program.Length) words = _program.Length;
            for (int i = 0; i < words; i++)
            {
                // Little-endian: low byte first, then high byte; only 12 bits are valid.
                ushort word = (ushort)(image[i * 2] | (image[i * 2 + 1] << 8));
                _program[i] = (ushort)(word & 0x0FFF);
            }
            // Any trailing odd byte (image.Length odd) is ignored — words are 2 bytes.
        }

        /// <summary>
        /// Load a program image directly from 12-bit words (e.g. an assembler's output).
        /// </summary>
        /// <param name="words">
        /// Program words; only the low 12 bits of each are kept.
        /// </param>
        public void LoadProgram(ReadOnlySpan<ushort> words)
        {
            int count = words.Length;
            if (count > _program.Length) count = _program.Length;
            for (int i = 0; i < count; i++)
            {
                _program[i] = (ushort)(words[i] & 0x0FFF);
            }
        }

        /// <summary>
        /// Read one 12-bit program word (for the disassembler / debugger). Address is masked to the variant's program width.
        /// </summary>
        /// <param name="address">
        /// Word address.
        /// </param>
        /// <returns>
        /// The 12-bit instruction word at that address.
        /// </returns>
        public ushort ReadProgram(uint address)
        {
            return _program[address & _profile.ProgramMask];
        }

        /// <summary>
        /// Hardware-reset the CPU. Clears base counters, resets the register file, then re-applies the hard-wired CONFIG.
        /// </summary>
        public override void Reset()
        {
            base.Reset();
            _regs.ResetRegs();
            _regs.State.CONFIG = _tempConfig; // reset_regs: CONFIG = temp_config
        }

        // ── Execute ──────────────────────────────────────────────────────────

        /// <summary>
        /// Retire exactly one instruction. Returns the number of <b>instruction
        /// cycles</b> consumed (1, or 2 for CALL/GOTO/RETLW, +1 for a taken skip or a
        /// PCL write). Oscillator clocks = return value × <see cref="ClockDivider"/>.
        /// </summary>
        /// <remarks>
        /// Ports the single iteration of the core's execute loop:
        /// honour breakpoints, handle SLEEP mode, fetch the word and advance PC, select
        /// the dispatch table (GI parts and any non-<c>0x00x</c> opcode use the 256-entry
        /// main table; CMOS <c>0x00x</c> opcodes use the 16-entry system table), execute,
        /// then tick the timer and watchdog by the instruction's cycle count.
        /// </remarks>
        /// <returns>
        /// Instruction cycles consumed (≥ 1).
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int ExecuteOne()
        {
            // DAP / register-watch breakpoints fire before the next fetch.
            if (CheckBreakpointAndHaltIfHit()) return 0;

            ref CpuStatePic16C5x s = ref _regs.State;

            // SLEEP mode (PD == 0): the core idles, burning one cycle per call. The
            // watchdog keeps running so a WDT timeout can wake the part.
            if ((s.STATUS & StatusBits.PD) == 0)
            {
                s.CountCycles = 0;
                s.InstCycles = 1;
                if (WatchdogEnabled) UpdateWatchdog(1);
                AccountInstruction(1);
                s.TotalInstructionsExecuted = TotalInstructionsExecuted;
                return 1;
            }

            uint pc = s.PC;
            s.PREVPC = (ushort)pc;

            // Fetch the 12-bit program word and advance PC (set_pc masks to program width).
            ushort opcode = _program[pc & _profile.ProgramMask];
            s.Opcode = opcode;
            SetPc((ushort)(pc + 1));

            // Select the dispatch table. GI parts (1650/1654S/1655) ALWAYS use the main
            // table; on CMOS parts an opcode whose top 8 bits are zero (0x00x) uses the
            // 16-entry system table instead — that is where OPTION/SLEEP/CLRWDT/TRIS live.
            Pic16C5xInstruction inst;
            if (_profile.IsGI || (opcode & 0xFF0) != 0x000)
            {
                inst = _inst.MainTable[(opcode >> 4) & 0xFF];
            }
            else
            {
                // Guard guarantees bits 4-11 are zero, so opcode & 0x0F == opcode & 0x1F.
                inst = _inst.SpecialTable[opcode & 0x0F];
            }
            s.InstCycles = inst.Cycles;

            // Trace hook (one field read + AND when tracing is off).
            bool trace = TraceActive;
            CpuTraceEvent evt = default;
            if (trace)
            {
                evt = new CpuTraceEvent(pc, opcode, 1, inst.Flags, this);
                TraceInstruction(in evt, CpuTraceStage.BeforeExecution);
            }

            inst.Execute!.Invoke();

            if (trace)
            {
                TraceInstruction(in evt, CpuTraceStage.AfterExecution);
            }

            // Tick TMR0 (by T0CKI edge count in counter mode, else by instruction cycles)
            // and the watchdog. Handlers may have bumped InstCycles.
            int instCycles = s.InstCycles;
            UpdateTimer((s.OPTION & OptionBits.T0CS) != 0 ? s.CountCycles : instCycles);
            s.CountCycles = 0;
            if (WatchdogEnabled) UpdateWatchdog(instCycles);

            AccountInstruction(instCycles);
            s.TotalInstructionsExecuted = TotalInstructionsExecuted;
            return instCycles;
        }

        /// <summary>
        /// Run <paramref name="instructions"/> instructions, returning the total instruction cycles consumed.
        /// </summary>
        /// <param name="instructions">
        /// Number of instructions to retire.
        /// </param>
        /// <returns>
        /// Total instruction cycles consumed.
        /// </returns>
        public long ExecuteMany(int instructions)
        {
            long cycles = 0;
            for (int i = 0; i < instructions; i++)
            {
                cycles += ExecuteOne();
            }
            return cycles;
        }

        /// <summary>
        /// True when the watchdog timer is enabled by the CONFIG word (WDTE bit). When disabled the WDT never updates.
        /// </summary>
        private bool WatchdogEnabled => (_regs.State.CONFIG & ConfigBits.WDTE) != 0;
    }
}
