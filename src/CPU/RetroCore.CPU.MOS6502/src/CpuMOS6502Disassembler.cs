//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.MOS6502
{
    /// <summary>
    /// MOS 6502 / WDC 65C02 disassembler. Format mirrors the classic 6502 ASM
    /// conventions — <c>#$nn</c> for immediate, <c>$nn</c> for zero-page,
    /// <c>$nn,X</c> / <c>$nn,Y</c> for indexed, <c>($nn,X)</c> for indirect-indexed,
    /// <c>($nn),Y</c> for indexed-indirect, <c>$nnnn</c> for absolute, etc. — so
    /// disassembly output matches what a human reading the legacy Kowalski / Commodore
    /// assembler files would expect.
    ///
    /// <para>It reads through <see cref="CpuBase.ReadByteForDebugger"/>, as the memory window does: a listing of
    /// addresses where chips are must not work their registers.</para>
    /// </summary>
    public sealed class CpuMOS6502Disassembler : DisassemblerBase
    {
        private readonly CpuMOS6502 _cpu;
        private readonly MOS6502Instructionset _inst;

        /// <summary>Construct the disassembler bound to <paramref name="cpu"/>'s instruction set.</summary>
        public CpuMOS6502Disassembler(CpuMOS6502 cpu, MOS6502Instructionset inst)
        {
            _cpu = cpu;
            _inst = inst;
        }

        /// <summary>
        /// Disassemble the inclusive range <c>[startAddress, endAddress)</c>. Returns a
        /// sorted-by-address map of instruction starts to formatted lines. Each line is
        /// shaped as <c>"MNEMONIC operand"</c> without the address prefix — callers that
        /// want the address format it themselves.
        /// </summary>
        public override Dictionary<uint, string> Disassemble(uint startAddress, uint endAddress)
        {
            Dictionary<uint, string> results = new Dictionary<uint, string>();

            uint address = startAddress;
            while (address < endAddress)
            {
                string line = DisassembleSingleInstruction(address);
                results[address] = line;

                byte opcode = _cpu.ReadByteForDebugger(address);
                MOS6502Instruction? instr = _inst.Lookup(opcode);
                int size = (instr != null) ? InstructionSize(instr.AddressingMode) : 1;
                address += (uint)size;

                // The address space ends here. Going on at address 0 would never reach an end address above
                // $FFFF, which a window of some lines after $FFE4 asks for.
                if (address > 0xFFFF) break;

                // Defensive: break if we wrap past the end (16-bit address space).
                if (size == 0) break;
            }

            return results;
        }

        /// <summary>
        /// Disassemble exactly one instruction at <paramref name="address"/>. For an
        /// unknown opcode the output is <c>"??? $XX"</c> — matches the legacy convention
        /// so the debugger's trace output always has one line per instruction.
        /// </summary>
        public override string DisassembleSingleInstruction(uint address)
        {
            byte opcode = _cpu.ReadByteForDebugger(address);
            MOS6502Instruction? instr = _inst.Lookup(opcode);
            if (instr == null)
            {
                return $"??? ${opcode:X2}";
            }

            return $"{instr.OpCodeName} {FormatOperand(address, instr.AddressingMode)}".TrimEnd();
        }

        /// <inheritdoc/>
        public override string GetMnemonicOnly(uint address)
        {
            // 6502 OpCodeName is the bare mnemonic (e.g. "LDA"); operands are formatted
            // separately, so return it directly.
            byte opcode = _cpu.ReadByteForDebugger(address);
            MOS6502Instruction? instr = _inst.Lookup(opcode);
            return instr != null ? instr.OpCodeName : string.Empty;
        }

        /// <summary>Return the instruction length (1..3 bytes) implied by <paramref name="mode"/>.</summary>
        internal static int InstructionSize(AddressingMode mode)
        {
            switch (mode)
            {
                case AddressingMode.Implicit:
                case AddressingMode.Accumulator:
                    return 1;

                case AddressingMode.Immediate:
                case AddressingMode.ZeroPage:
                case AddressingMode.ZeroPageX:
                case AddressingMode.ZeroPageY:
                case AddressingMode.IndirectX:
                case AddressingMode.IndirectY:
                case AddressingMode.ZeroPageIndirect:
                case AddressingMode.Relative:
                    return 2;

                case AddressingMode.Absolute:
                case AddressingMode.AbsoluteX:
                case AddressingMode.AbsoluteY:
                case AddressingMode.Indirect:
                case AddressingMode.AbsoluteIndirectX:
                    return 3;
            }
            return 1;
        }

        private string FormatOperand(uint address, AddressingMode mode)
        {
            switch (mode)
            {
                case AddressingMode.Implicit:
                    return string.Empty;

                case AddressingMode.Accumulator:
                    return "A";

                case AddressingMode.Immediate:
                    return $"#${_cpu.ReadByteForDebugger(address + 1):X2}";

                case AddressingMode.ZeroPage:
                    return $"${_cpu.ReadByteForDebugger(address + 1):X2}";

                case AddressingMode.ZeroPageX:
                    return $"${_cpu.ReadByteForDebugger(address + 1):X2},X";

                case AddressingMode.ZeroPageY:
                    return $"${_cpu.ReadByteForDebugger(address + 1):X2},Y";

                case AddressingMode.Absolute:
                    return $"${ReadOperand16(address):X4}";

                case AddressingMode.AbsoluteX:
                    return $"${ReadOperand16(address):X4},X";

                case AddressingMode.AbsoluteY:
                    return $"${ReadOperand16(address):X4},Y";

                case AddressingMode.Relative:
                {
                    sbyte offset = (sbyte)_cpu.ReadByteForDebugger(address + 1);
                    // Target = address + 2 (opcode + operand) + signed offset.
                    uint target = (uint)((address + 2 + offset) & 0xFFFF);
                    return $"${target.ToString("X4", CultureInfo.InvariantCulture)}";
                }

                case AddressingMode.Indirect:
                    return $"(${ReadOperand16(address):X4})";

                case AddressingMode.IndirectX:
                    return $"(${_cpu.ReadByteForDebugger(address + 1):X2},X)";

                case AddressingMode.IndirectY:
                    return $"(${_cpu.ReadByteForDebugger(address + 1):X2}),Y";

                case AddressingMode.ZeroPageIndirect:
                    return $"(${_cpu.ReadByteForDebugger(address + 1):X2})";

                case AddressingMode.AbsoluteIndirectX:
                    return $"(${ReadOperand16(address):X4},X)";
            }
            return string.Empty;
        }

        private ushort ReadOperand16(uint address)
        {
            byte lo = _cpu.ReadByteForDebugger(address + 1);
            byte hi = _cpu.ReadByteForDebugger(address + 2);
            return (ushort)(lo | (hi << 8));
        }
    }
}
