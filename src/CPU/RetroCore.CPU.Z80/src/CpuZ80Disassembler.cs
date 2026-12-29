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
    /// Zilog Z80 disassembler. Formats a <see cref="Z80FetchedInstruction"/>
    /// into standard Z80 assembly syntax. Uses the CPU's own fetch pipeline
    /// as the source of truth so disassembly and execution agree byte-for-byte.
    ///
    /// <para>Format convention follows classic Zilog assembler output:</para>
    /// <list type="bullet">
    ///   <item><description>Mnemonic only for no-operand opcodes — <c>NOP</c>, <c>HALT</c>, <c>LD A,B</c>, <c>RET</c>.</description></item>
    ///   <item><description>Mnemonic has placeholder <c>n</c> / <c>nn</c> / <c>e</c> replaced with hex literals — <c>LD A,$05</c>, <c>LD BC,$1234</c>, <c>JR $0050</c>.</description></item>
    ///   <item><description>Indexed operands (IX+d / IY+d) show the signed displacement — <c>LD A,(IX+5)</c>, <c>LD (IY-3),B</c>.</description></item>
    ///   <item><description>DDCB / FDCB instructions show both the displacement and the bit/register operand — <c>RLC (IX+5)</c>, <c>BIT 7,(IY-3)</c>.</description></item>
    /// </list>
    /// <para>The fetch pipeline's <see cref="Z80FetchedInstruction.OperandData"/> / <see cref="Z80FetchedInstruction.DisplacementOperand"/>
    /// carry the operand values; the mnemonic template on the registered
    /// <see cref="Z80Instruction"/> contains the placeholder to substitute.</para>
    /// </summary>
    public sealed class CpuZ80Disassembler : DisassemblerBase
    {
        private readonly CpuZ80 _cpu;
        private readonly Z80Registers _regs;
        private readonly ISystemBus _bus;
        private CpuZ80? _decoder;

        /// <summary>Construct a disassembler bound to <paramref name="cpu"/>. Strongly-typed parameters per §6.12.</summary>
        public CpuZ80Disassembler(CpuZ80 cpu, Z80Registers regs, ISystemBus bus)
        {
            _cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));
            _regs = regs ?? throw new ArgumentNullException(nameof(regs));
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
        }

        // The instruction at address, from the CPU's own decoder but with no effect on the machine: a second CPU on a
        // bus that only looks does the fetch. It is made at the first listing; most machines never need it.
        private Z80FetchedInstruction? Look(uint address)
        {
            _decoder ??= new CpuZ80(new CodeLookBus(_cpu));
            return _decoder.FetchInstruction(address);
        }

        /// <summary>Walk <paramref name="startAddress"/>..<paramref name="endAddress"/> and return an address→mnemonic map.</summary>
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

        /// <summary>Disassemble exactly one instruction at <paramref name="address"/>.</summary>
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
        /// Render one fetched Z80 instruction as a Zilog-style mnemonic with
        /// the operand substituted in. If the mnemonic contains <c>nn</c> /
        /// <c>n</c> / <c>d</c> / <c>e</c>, the corresponding operand is
        /// formatted in-place.
        /// </summary>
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

        /// <summary>Replace the first occurrence of <paramref name="placeholder"/> in <paramref name="template"/> with <paramref name="value"/>. Kept as a dedicated helper so future mnemonic tweaks land in one place.</summary>
        private static string Substitute(string template, string placeholder, string value)
        {
            int idx = template.IndexOf(placeholder, StringComparison.Ordinal);
            if (idx < 0) return $"{template} {value}";
            return string.Concat(template.AsSpan(0, idx), value, template.AsSpan(idx + placeholder.Length));
        }

        /// <summary>Format a signed displacement as <c>+5</c> / <c>-3</c> so the result slots cleanly into <c>(IX+d)</c> mnemonic templates.</summary>
        private static string FormatDisplacement(sbyte d)
        {
            if (d >= 0) return $"+{d}";
            return d.ToString();   // sbyte ToString already prints the minus.
        }
    }
}
