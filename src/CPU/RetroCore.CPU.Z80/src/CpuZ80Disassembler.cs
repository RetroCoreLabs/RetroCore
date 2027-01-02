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

namespace RetroCore.CPU.Z80
{
    /// <summary>
    /// Zilog Z80 disassembler: formats a <see cref="Z80FetchedInstruction"/> in standard Z80 assembly syntax.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It uses the CPU's own fetch pipeline as the source of truth, so disassembly and execution agree byte for byte.
    /// </para>
    /// The format follows classic Zilog assembler output:
    ///  - Mnemonic only for opcodes without an operand: <c>NOP</c>, <c>HALT</c>, <c>LD A,B</c>, <c>RET</c>.
    ///  - The placeholder <c>n</c>, <c>nn</c> or <c>e</c> of the mnemonic is replaced with a hex literal: <c>LD
    ///    A,$05</c>, <c>LD BC,$1234</c>, <c>JR $0050</c>.
    ///  - Indexed operands (IX+d, IY+d) show the signed displacement: <c>LD A,(IX+5)</c>, <c>LD (IY-3),B</c>.
    ///  - DDCB and FDCB instructions show both the displacement and the bit or register operand: <c>RLC (IX+5)</c>,
    ///    <c>BIT 7,(IY-3)</c>.
    /// <para>
    /// <see cref="Z80FetchedInstruction.OperandData"/> and <see cref="Z80FetchedInstruction.DisplacementOperand"/> of
    /// the fetch pipeline carry the operand values; the mnemonic template on the registered
    /// <see cref="Z80Instruction"/> contains the placeholder to substitute.
    /// </para>
    /// </remarks>
    public sealed class CpuZ80Disassembler : DisassemblerBase
    {
        private readonly CpuZ80 _cpu;
        private readonly Z80Registers _regs;
        private readonly ISystemBus _bus;
        private CpuZ80? _decoder;

        /// <summary>
        /// Constructs a disassembler bound to <paramref name="cpu"/>.
        /// </summary>
        /// <param name="cpu">
        /// The CPU whose memory is listed.
        /// </param>
        /// <param name="regs">
        /// The registers of that CPU.
        /// </param>
        /// <param name="bus">
        /// The bus of that CPU.
        /// </param>
        public CpuZ80Disassembler(CpuZ80 cpu, Z80Registers regs, ISystemBus bus)
        {
            _cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));
            _regs = regs ?? throw new ArgumentNullException(nameof(regs));
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
        }

        /// <summary>
        /// Lists the instructions from <paramref name="startAddress"/> up to <paramref name="endAddress"/>.
        /// </summary>
        /// <param name="startAddress">
        /// Address of the first instruction.
        /// </param>
        /// <param name="endAddress">
        /// Where the list ends; no instruction that begins here or later is listed.
        /// </param>
        /// <returns>
        /// The text of each instruction by its address.
        /// </returns>
        public override Dictionary<uint, string> Disassemble(uint startAddress, uint endAddress)
        {
            Dictionary<uint, string> list = new Dictionary<uint, string>();

            uint address = startAddress;
            while (address < endAddress)
            {
                Z80FetchedInstruction? di = Look(address);
                if (di == null) break;

                string decoded = FormatInstruction(di, address);
                list.Add(address, decoded);

                if (di.InstructionSize == 0) break;
                address += di.InstructionSize;
            }

            return list;
        }

        /// <summary>
        /// Disassemble exactly one instruction at <paramref name="address"/>.
        /// </summary>
        /// <param name="address">
        /// Address of the instruction.
        /// </param>
        /// <returns>
        /// The text of the instruction; empty when there is no bus to read from.
        /// </returns>
        public override string DisassembleSingleInstruction(uint address)
        {
            Z80FetchedInstruction? di = Look(address);
            if (di == null) return string.Empty;
            return FormatInstruction(di, address);
        }

        /// <inheritdoc/>
        public override string GetMnemonicOnly(uint address)
        {
            // Z80 OpCodeName carries operands/placeholders (e.g. "LD A,n", "JR nn"),
            // so the first whitespace-delimited token is the bare mnemonic.
            Z80FetchedInstruction? di = Look(address);
            if (di == null || di.Instruction == null) return string.Empty;
            return ExtractMnemonic(di.Instruction.OpCodeName);
        }

        /// <summary>
        /// Renders one fetched Z80 instruction as a Zilog-style mnemonic with the operand in the place of <c>nn</c>,
        /// <c>n</c>, <c>d</c> or <c>e</c>.
        /// </summary>
        /// <param name="di">
        /// The fetched instruction.
        /// </param>
        /// <param name="address">
        /// Address of the instruction.
        /// </param>
        /// <returns>
        /// The text of the instruction; a <c>DB</c> line when the opcode is unknown.
        /// </returns>
        private static string FormatInstruction(Z80FetchedInstruction di, uint address)
        {
            Z80Instruction? inst = di.Instruction;
            if (inst == null)
            {
                return $"DB ${di.OpCode:X2}";
            }

            string name = inst.OpCodeName;

            switch (inst.OperandKind)
            {
                case Z80OperandKind.None:
                    return name;
                case Z80OperandKind.Immediate8:
                    return Substitute(name, "n", $"${di.OperandData & 0xFF:X2}");
                case Z80OperandKind.Immediate16:
                    return Substitute(name, "nn", $"${di.OperandData:X4}");
                case Z80OperandKind.Address16:
                    return Substitute(name, "nn", $"${di.OperandData:X4}");
                case Z80OperandKind.Relative8:
                    // Show the absolute branch target for readability — matches
                    // every Z80 debugger I've used.
                    return Substitute(name, "e", $"${(ushort)di.EffectiveAddress:X4}");
                case Z80OperandKind.Displacement8:
                    return Substitute(name, "d", FormatDisplacement(di.DisplacementOperand));
                default:
                    return name;
            }
        }

        /// <summary>
        /// Replaces the first occurrence of <paramref name="placeholder"/> in <paramref name="template"/> with
        /// <paramref name="value"/>.
        /// </summary>
        /// <remarks>
        /// A helper of its own, so changes to the mnemonics land in one place.
        /// </remarks>
        /// <param name="template">
        /// The mnemonic with its placeholder.
        /// </param>
        /// <param name="placeholder">
        /// The letters that stand for the operand.
        /// </param>
        /// <param name="value">
        /// The text of the operand.
        /// </param>
        /// <returns>
        /// The finished text; when the placeholder is missing, the template with the value after it.
        /// </returns>
        private static string Substitute(string template, string placeholder, string value)
        {
            int idx = template.IndexOf(placeholder, StringComparison.Ordinal);
            if (idx < 0) return $"{template} {value}";
            return string.Concat(template.AsSpan(0, idx), value, template.AsSpan(idx + placeholder.Length));
        }

        /// <summary>
        /// Format a signed displacement as <c>+5</c> / <c>-3</c> so the result slots cleanly into <c>(IX+d)</c>
        /// mnemonic templates.
        /// </summary>
        /// <param name="d">
        /// The displacement of IX or IY.
        /// </param>
        /// <returns>
        /// The number, always with its sign.
        /// </returns>
        private static string FormatDisplacement(sbyte d)
        {
            if (d >= 0) return $"+{d}";
            return d.ToString();   // sbyte ToString already prints the minus.
        }

        // The instruction at address, from the CPU's own decoder but with no effect on the machine: a second CPU on a
        // bus that only looks does the fetch. It is made at the first listing; most machines never need it.
        private Z80FetchedInstruction? Look(uint address)
        {
            _decoder ??= new CpuZ80(new CodeLookBus(_cpu));
            return _decoder.FetchInstruction(address);
        }
    }
}
