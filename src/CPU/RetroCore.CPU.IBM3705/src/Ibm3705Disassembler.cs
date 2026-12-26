//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.IBM3705
{
    /// <summary>Turns storage into the operand syntax of IBM's assembler (GC30-3003-2 pages 3-2 to 3-4).</summary>
    public sealed class Ibm3705Disassembler : DisassemblerBase
    {
        private readonly Ibm3705Cpu _cpu;

        private readonly Ibm3705Instructionset _inst;

        internal Ibm3705Disassembler(Ibm3705Cpu cpu, Ibm3705Instructionset inst)
        {
            _cpu = cpu;
            _inst = inst;
        }

        /// <inheritdoc/>
        public override int MaxInstructionLength => 4;

        /// <inheritdoc/>
        public override int InstructionAlignment => 2;

        /// <inheritdoc/>
        public override Dictionary<uint, string> Disassemble(uint startAddress, uint endAddress)
        {
            Dictionary<uint, string> result = new Dictionary<uint, string>();
            uint mask = _cpu.Profile.AddressMask;
            uint address = startAddress & mask & ~1u;
            uint end = endAddress & mask;
            while (address <= end)
            {
                result[address] = DisassembleSingleInstruction(address);
                address += _inst.Lookup(ReadHalf(address)).Length;
            }

            return result;
        }

        /// <inheritdoc/>
        public override string DisassembleSingleInstruction(uint address)
        {
            address &= ~1u;
            return Format(address, ReadHalf(address), ReadHalf(address + 2));
        }

        /// <inheritdoc/>
        public override string GetMnemonicOnly(uint address) => ExtractMnemonic(DisassembleSingleInstruction(address));

        /// <summary>Format an instruction. A halfword that is none is a DC.</summary>
        /// <param name="address">Where it is, for branch targets.</param>
        /// <param name="first">The first halfword.</param>
        /// <param name="second">The halfword after it.</param>
        /// <returns>For example <c>LRI 3(0),X'7F'</c>.</returns>
        public string Format(uint address, uint first, uint second)
        {
            Ibm3705Instruction inst = _inst.Lookup(first);
            uint wide = (first >> 8) & 7;               // R or R1, bits 5-7
            uint left = (first >> 12) & 7;              // B or R2, bits 1-3
            string odd = Dec((2 * ((first >> 9) & 3)) + 1);
            string n = Dec((first >> 8) & 1);
            string name = inst.OpCodeName + " ";
            switch (inst.Format)
            {
                case Ibm3705Format.RT: return name + Target(address, (first >> 1) & 0x3FF, first);
                case Ibm3705Format.RTBit:
                    return name + odd + "(" + n + "," + Dec(Ibm3705Handlers.BitOf(first)) + ")," + Target(address, (first >> 1) & 0x3F, first);
                case Ibm3705Format.RTCount: return name + odd + "(" + n + ")," + Target(address, (first >> 1) & 0x3F, first);
                case Ibm3705Format.RI: return name + odd + "(" + n + ")," + Hex(first & 0xFF, 2);
                case Ibm3705Format.RRByte:
                    return name + odd + "(" + n + ")," + Dec((2 * ((first >> 13) & 3)) + 1) + "(" + Dec((first >> 12) & 1) + ")";
                case Ibm3705Format.RR: return name + Dec(wide) + "," + Dec(left);
                case Ibm3705Format.RSByte: return name + odd + "(" + n + ")," + Dec(first & 0x7F) + "(" + Dec(left) + ")";
                case Ibm3705Format.RS:
                    // LH and STH have a halfword displacement, L and ST a fullword one.
                    return name + Dec(wide) + "," + Dec(first & ((first & 1) != 0 ? 0x7Eu : 0x7Cu)) + "(" + Dec(left) + ")";
                case Ibm3705Format.RSA: return name + odd + "(" + n + ")," + Dec(left);
                case Ibm3705Format.RA:
                    return name + Dec(wide) + "," + Address(((first & 0xF) << 16) | (second & 0xFFFF));
                case Ibm3705Format.RE: return name + Dec(wide) + "," + Hex((left << 4) | ((first >> 4) & 0xF), 2);
                case Ibm3705Format.Exit: return inst.OpCodeName;
                default: return "DC " + Hex(first & 0xFFFF, 4);
            }
        }

        private static string Dec(uint value) => value.ToString(CultureInfo.InvariantCulture);

        private static string Hex(uint value, int digits) =>
            "X'" + value.ToString("X" + digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture) + "'";

        private string Address(uint value) => Hex(value & _cpu.Profile.AddressMask, _cpu.Profile.ExtendedAddressing ? 5 : 4);

        private string Target(uint address, uint halfwords, uint first) => Address(Ibm3705Handlers.Displace(address + 2, halfwords, first));

        private uint ReadHalf(uint address) => ((uint)_cpu.ReadByteForDebugger(address) << 8) | _cpu.ReadByteForDebugger(address + 1);
    }
}
