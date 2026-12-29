//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.Intel8080
{
    /// <summary>
    /// Intel 8080 / 8085 disassembler. Formats a <see cref="Intel8080FetchedInstruction"/>
    /// into a standard 8080 assembly mnemonic with an optional operand. Strongly-typed
    /// constructor parameters — no <c>CpuContext</c>, no generic type parameters, no
    /// runtime casts per PACKAGE-STANDARD.md §6.12.
    ///
    /// <para>Format convention matches classic 8080 assemblers (Intel's own <c>ASM80</c>,
    /// Microsoft's <c>MACRO-80</c>, Digital Research's <c>ASM</c>):</para>
    /// <list type="bullet">
    ///   <item><description>Mnemonic only for opcodes without operand bytes — e.g., <c>NOP</c>, <c>HLT</c>, <c>MOV A,B</c>.</description></item>
    ///   <item><description><c>MNEMONIC,#$nn</c> for byte-immediate — e.g., <c>MVI A,#$05</c>.</description></item>
    ///   <item><description><c>MNEMONIC,#$nnnn</c> for word-immediate — e.g., <c>LXI B,#$1234</c>.</description></item>
    ///   <item><description><c>MNEMONIC,$nnnn</c> for word-address — e.g., <c>JMP,$0100</c>, <c>CALL,$0005</c>.</description></item>
    /// </list>
    /// <para>The operand placement matches the mnemonic suffix embedded in
    /// <c>InstructionBase.OpCodeName</c> at table-build time — opcodes that take
    /// an operand have their mnemonic registered with a trailing <c>,b</c> /
    /// <c>,d</c> / <c>,a</c> which the instruction factory strips, leaving a
    /// clean mnemonic+comma ready for operand concatenation.</para>
    /// </summary>
    public sealed class Cpu8080Disassembler : DisassemblerBase
    {
        private readonly Cpu8080 _cpu;
        private readonly Intel8080Registers _regs;
        private readonly ISystemBus _bus;
        private Cpu8080? _decoder;

        /// <summary>
        /// Construct a disassembler bound to <paramref name="cpu"/>. Uses the CPU's
        /// decoder on a <see cref="CodeLookBus"/> — same source of truth as the
        /// execute loop, so the disassembly always matches what the CPU will actually
        /// run, and no chip at the address is read.
        /// </summary>
        /// <param name="cpu">CPU whose decoder + instruction table drives decoding. Must not be null.</param>
        /// <param name="regs">Register file — unused today, held for symmetry with the construction pattern (§6.12) so future relative-addressing extensions can consult current state without refactoring.</param>
        /// <param name="bus">System bus the disassembler reads memory through.</param>
        public Cpu8080Disassembler(Cpu8080 cpu, Intel8080Registers regs, ISystemBus bus)
        {
            _cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));
            _regs = regs ?? throw new ArgumentNullException(nameof(regs));
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
        }

        // The instruction at address, from the CPU's own decoder but with no effect on the machine: a second CPU on a
        // bus that only looks does the fetch. It is made at the first listing; most machines never need it.
        private Intel8080FetchedInstruction? Look(uint address)
        {
            _decoder ??= new Cpu8080(new CodeLookBus(_cpu), _cpu.Variant);
            return _decoder.FetchInstruction(address);
        }

        /// <summary>
        /// Disassemble instructions starting at <paramref name="startAddress"/> up to
        /// (but not including) <paramref name="endAddress"/>. Returns a mapping of
        /// address → mnemonic-with-operand string, keyed so a listing generator can
        /// walk the result in address order.
        /// </summary>
        public override Dictionary<uint, string> Disassemble(uint startAddress, uint endAddress)
        {
            Dictionary<uint, string> list = new Dictionary<uint, string>();

            uint address = startAddress;
            while (address < endAddress)
            {
                Intel8080FetchedInstruction? di = Look(address);
                if (di == null) break;

                string decoded = FormatInstruction(di);
                list.Add(address, decoded);

                // PC Address needs updating after Instruction has been decoded.
                address += di.InstructionSize;
                if (di.InstructionSize == 0) break; // defensive — never happens but bails cleanly if the decoder returns an empty record
            }

            return list;
        }

        /// <summary>
        /// Disassemble exactly one instruction at <paramref name="address"/>. Returns
        /// the formatted mnemonic-with-operand string, or an empty string when the
        /// decoder returns null (should only happen if the bus is unavailable).
        /// </summary>
        public override string DisassembleSingleInstruction(uint address)
        {
            Intel8080FetchedInstruction? di = Look(address);
            if (di == null) return string.Empty;
            return FormatInstruction(di);
        }

        /// <inheritdoc/>
        public override string GetMnemonicOnly(uint address)
        {
            // The 8080 instruction table bakes register operands into OpCodeName
            // (e.g. "MOV A,B", "MVI A,"), so the first token is the bare mnemonic.
            Intel8080FetchedInstruction? di = Look(address);
            if (di == null || di.instruction == null) return string.Empty;
            return ExtractMnemonic(di.instruction.OpCodeName);
        }

        /// <summary>
        /// Render one fetched 8080 instruction as a classic-assembler mnemonic. Reads
        /// <see cref="Intel8080Instruction.OpcodeData"/> to decide whether an operand
        /// string follows the mnemonic and in what format (byte-immediate / word-immediate / word-address).
        /// </summary>
        private static string FormatInstruction(Intel8080FetchedInstruction di)
        {
            string opCodeName = di.instruction != null ? di.instruction.OpCodeName : "UNKNOWN";
            Intel8080Instruction? inst = di.Instruction;
            if (inst == null)
            {
                return opCodeName;
            }

            // Calculate opcode params
            switch (inst.OpcodeData)
            {
                case OpcodeDataType.None:
                    return opCodeName;
                case OpcodeDataType.ByteData:        // #$nn
                    return $"{opCodeName}#${di.OpcodeArgument:X2}";
                case OpcodeDataType.WordData:        // #$nnnn
                    return $"{opCodeName}#${di.OpcodeArgument:X4}";
                case OpcodeDataType.WordAddress:     // $nnnn
                    return $"{opCodeName}${di.OpcodeArgument:X4}";
                default:
                    return opCodeName;
            }
        }
    }
}
