//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions;
using RetroCore.Common;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.PIC16C5x
{
    /// <summary>
    /// The 12-bit PIC microcontrollers: the CMOS parts PIC16C54 to PIC16C58 and the NMOS parts PIC1650A,
    /// PIC1654S and PIC1655A. See <see cref="Pic16C5xVariant"/>.
    /// </summary>
    /// <remarks>
    /// Written from the makers' documents, which the comments cite by these short names:
    ///
    /// - DS30453D: Microchip, "PIC16C5X Data Sheet", 2002.
    /// - DS33013A: Microchip, "PIC1654S", in the "1990 Data Book", pages 4-35 to 4-50.
    /// - 1983 data manual: General Instrument, "PIC Series Microcomputer Data Manual", April 1983.
    /// - 1980 catalog: General Instrument, "Microelectronics Data Catalog", 1980 (PIC1650A, PIC1655A).
    ///
    /// Program and registers are inside the chip, in two memories of their own. Nothing of this CPU is on a
    /// bus: the outside sees only the pins, which are <see cref="OnPortRead"/>, <see cref="OnPortWrite"/>,
    /// <see cref="OnTrisChange"/> and <see cref="SetT0CKI"/>. The CPU has no interrupts.
    ///
    /// Time is counted in instruction cycles; <see cref="ClockDivider"/> gives the oscillator clocks in one.
    /// The start-up time of about 18 ms after a reset (DS30453D, 5.2, page 23) is not modelled.
    /// </remarks>
    [CpuDescription(
        endian: "LittleEndian",
        addressBits: 12,
        numericPresentation: "Hex",
        callStackConvention: "StackBased")]
    public partial class Pic16C5xCpu : CpuBase
    {
        private const ushort WordMask = 0x0FFF;

        private readonly Pic16C5xVariantProfile _profile;
        private readonly Pic16C5xRegisters _regs;
        private readonly Pic16C5xInstructionset _inst;
        private readonly Pic16C5xDisassembler _disasm;
        private readonly ushort[] _program;

        // Indexed by file address, bank bits included. The places of the registers below the RAM stay unused.
        private readonly byte[] _ram = new byte[128];

        private ConfigBits _configAtReset;

        /// <summary>
        /// Gives the levels of the pins when the program reads a port. Without it a read gives the output latch,
        /// as if nothing were connected.
        /// </summary>
        public PortReadHandler? OnPortRead;

        /// <summary>
        /// Raised each time the program writes to a port. A reset of an NMOS part sets its latches without
        /// raising it: who resets the CPU resets what is connected too.
        /// </summary>
        public event PortWriteHandler? OnPortWrite;

        /// <summary>
        /// Raised when TRIS loads a direction register, and for every port when a reset makes all pins inputs.
        /// </summary>
        public event TrisChangeHandler? OnTrisChange;

        /// <summary>
        /// The registers.
        /// </summary>
        public Pic16C5xRegisters Registers => _regs;

        /// <summary>
        /// The instructions.
        /// </summary>
        public Pic16C5xInstructionset Instructionset => _inst;

        /// <summary>
        /// The disassembler.
        /// </summary>
        public Pic16C5xDisassembler Disassembler => _disasm;

        /// <inheritdoc/>
        public override DisassemblerBase DebuggerDisassembler => _disasm;

        /// <summary>
        /// The device.
        /// </summary>
        public Pic16C5xVariant Variant => _profile.Variant;

        /// <summary>
        /// What the device has.
        /// </summary>
        public Pic16C5xVariantProfile Profile => _profile;

        /// <summary>
        /// Oscillator clocks in one instruction cycle: 8 on the PIC1654S, 4 on the others.
        /// </summary>
        public int ClockDivider => _profile.ClockDivider;

        /// <summary>
        /// Words of program memory.
        /// </summary>
        public int ProgramWordCount => _program.Length;

        /// <summary>
        /// Makes a CPU with an empty program, as after power-on.
        /// </summary>
        /// <param name="systemBus">
        /// A bus, which <see cref="CpuBase"/> wants. This CPU has no bus and does not use it.
        /// </param>
        /// <param name="variant">
        /// The device.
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
            CpuRegisters = _regs;
            AddressMask = _profile.ProgramMask;
            _program = new ushort[_profile.ProgramMask + 1];
            _inst = new Pic16C5xInstructionset(this, _regs);
            _disasm = new Pic16C5xDisassembler(this);
            Reset();
        }

        /// <summary>
        /// Sets the configuration word, which a real part gets together with its program. It counts from the
        /// next <see cref="Reset"/>. The NMOS parts have none and ignore it.
        /// </summary>
        /// <param name="config">
        /// The word; <see cref="ConfigBits.WDTE"/> switches the watchdog on.
        /// </param>
        public void SetConfig(ConfigBits config)
        {
            _configAtReset = config;
        }

        /// <summary>
        /// Loads a program from bytes: two for each word, the low one first. What does not fit is left out, and
        /// words the image does not reach keep what they had.
        /// </summary>
        /// <param name="image">
        /// The bytes. A single byte at the end is ignored.
        /// </param>
        public void LoadProgram(ReadOnlySpan<byte> image)
        {
            int count = Math.Min(image.Length / 2, _program.Length);
            for (int i = 0; i < count; i++)
            {
                _program[i] = (ushort)((image[2 * i] | (image[2 * i + 1] << 8)) & WordMask);
            }
        }

        /// <summary>
        /// Loads a program from words. What does not fit is left out, and words the program does not reach keep
        /// what they had.
        /// </summary>
        /// <param name="words">
        /// The words; the low 12 bits count.
        /// </param>
        public void LoadProgram(ReadOnlySpan<ushort> words)
        {
            int count = Math.Min(words.Length, _program.Length);
            for (int i = 0; i < count; i++)
            {
                _program[i] = (ushort)(words[i] & WordMask);
            }
        }

        /// <summary>
        /// Reads one word of the program.
        /// </summary>
        /// <param name="address">
        /// Its address. Above the program memory the addresses start again at 0 (DS30453D, 6.1, page 25).
        /// </param>
        /// <returns>
        /// The 12-bit word.
        /// </returns>
        public ushort ReadProgram(uint address)
        {
            return _program[address & _profile.ProgramMask];
        }

        /// <summary>
        /// Resets the CPU as power-on does, and sets the counters to 0. The RAM keeps what it had.
        /// </summary>
        public override void Reset()
        {
            base.Reset();
            _regs.SetPowerOnState();
            _regs.State.CONFIG = _profile.IsNmos ? ConfigBits.None : _configAtReset;
            TellAllPinsAreInputs();
        }

        /// <summary>
        /// Runs one instruction, or one cycle of sleep.
        /// </summary>
        /// <returns>
        /// The instruction cycles it took: 1, or 2 when it skipped or changed the program counter. 0 when a
        /// breakpoint or a register watch stopped the CPU before it.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int ExecuteOne()
        {
            ref CpuStatePic16C5x s = ref _regs.State;

            // Before the debugger is asked: a sleeping CPU does not reach the instruction its PC names.
            if (s.stopMode != StopMode.NONE) return SleepOneCycle(ref s);
            if (CheckBreakpointAndHaltIfHit()) return 0;

            uint address = s.PC;
            ushort opcode = _program[address];
            Pic16C5xInstruction instruction = _inst.Decode(opcode);
            s.Opcode = opcode;
            s.Cycles = instruction.Cycles;
            s.PC = (ushort)((address + 1) & _profile.ProgramMask);

            if (TraceActive) ExecuteTraced(instruction, address, opcode);
            else instruction.Execute!();

            int cycles = s.Cycles;
            RunTimers(ref s, cycles);
            AccountInstruction(cycles);
            s.TotalInstructionsExecuted = TotalInstructionsExecuted;
            return cycles;
        }

        /// <summary>
        /// Runs several instructions and stops early at a breakpoint.
        /// </summary>
        /// <param name="instructions">
        /// How many; a cycle of sleep counts as one.
        /// </param>
        /// <returns>
        /// The instruction cycles they took.
        /// </returns>
        public long ExecuteMany(int instructions)
        {
            long cycles = 0;
            for (int i = 0; i < instructions; i++)
            {
                int used = ExecuteOne();
                if (used == 0) break;
                cycles += used;
            }
            return cycles;
        }

        /// <summary>
        /// Notes that an instruction has changed the program counter or skips: it takes two cycles, because the
        /// instruction already fetched is thrown away (DS30453D, 3.2, page 13).
        /// </summary>
        internal void TakeSecondCycle()
        {
            _regs.State.Cycles = 2;
        }

        /// <summary>
        /// Writes to the log that the program runs a word that does nothing on this device.
        /// </summary>
        /// <param name="what">
        /// What the word is.
        /// </param>
        internal void LogNoEffect(string what)
        {
            if (!Logger.IsLogEnabled(Logger.LogLevel.Warning)) return;
            ref CpuStatePic16C5x s = ref _regs.State;
            uint address = (uint)(s.PC - 1) & _profile.ProgramMask;
            Logger.Log($"{Variant}: word 0x{s.Opcode:x3} at 0x{address:x3} has no effect: {what}", Logger.LogLevel.Warning, address);
        }

        // Out of the run loop, because hardly any run is traced.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void ExecuteTraced(Pic16C5xInstruction instruction, uint address, ushort opcode)
        {
            CpuTraceEvent traced = new CpuTraceEvent(address, opcode, 1, instruction.Flags, this);
            TraceInstruction(in traced, CpuTraceStage.BeforeExecution);
            instruction.Execute!();
            TraceInstruction(in traced, CpuTraceStage.AfterExecution);
        }
    }
}
