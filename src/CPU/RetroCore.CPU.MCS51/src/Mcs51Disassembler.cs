//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.MCS51
{
    /// <summary>
    /// MCS-51 disassembler, in the assembler syntax of the manual (pages 2-28 onwards):
    /// "MOV A,#12h", "SETB TR0", "SJMP 0123h".
    /// </summary>
    /// <remarks>
    /// Numbers are hexadecimal with an "h" suffix, with a leading 0 when the first digit is a
    /// letter (0FFh), as in the manual. SFR addresses print as their names (page 2-10) and bits of
    /// the bit-addressable SFRs as their names or as SFR.n; bits in the RAM bit area print as
    /// byte.n (byte 20h to 2Fh, page 1-9). Jump targets print as absolute addresses. Program
    /// memory is read with no side effect.
    /// </remarks>
    public sealed class Mcs51Disassembler : DisassemblerBase
    {
        /// <summary>
        /// The core whose program memory is read.
        /// </summary>
        private readonly Mcs51Cpu _cpu;

        /// <summary>
        /// The opcode table.
        /// </summary>
        private readonly Mcs51Instruction[] _table;

        /// <summary>
        /// Build a disassembler for a core.
        /// </summary>
        /// <param name="cpu">
        /// The core.
        /// </param>
        /// <param name="table">
        /// The opcode table.
        /// </param>
        internal Mcs51Disassembler(Mcs51Cpu cpu, Mcs51Instruction[] table)
        {
            _cpu = cpu;
            _table = table;
        }

        /// <inheritdoc/>
        public override Dictionary<uint, string> Disassemble(uint startAddress, uint endAddress)
        {
            Dictionary<uint, string> result = new Dictionary<uint, string>();
            uint address = startAddress & 0xFFFF;
            uint end = endAddress & 0xFFFF;
            while (address <= end)
            {
                result[address] = DisassembleSingleInstruction(address);
                uint next = address + InstructionLength(address);
                if (next > 0xFFFF) break;
                address = next;
            }
            return result;
        }

        /// <inheritdoc/>
        public override string DisassembleSingleInstruction(uint address)
        {
            uint pc = address & 0xFFFF;
            byte opcode = _cpu.PeekCode(pc);
            Mcs51Instruction inst = _table[opcode];
            string format = inst.Format;
            if (format.IndexOf('{') < 0) return format;

            byte b1 = _cpu.PeekCode((pc + 1) & 0xFFFF);
            byte b2 = _cpu.PeekCode((pc + 2) & 0xFFFF);
            uint pcAfter = (pc + inst.Length) & 0xFFFF;

            StringBuilder sb = new StringBuilder(24);
            int i = 0;
            while (i < format.Length)
            {
                char c = format[i];
                if (c != '{')
                {
                    sb.Append(c);
                    i++;
                    continue;
                }
                int close = format.IndexOf('}', i);
                string token = format.Substring(i + 1, close - i - 1);
                i = close + 1;
                switch (token)
                {
                    case "d1": sb.Append(DirectName(b1)); break;
                    case "d2": sb.Append(DirectName(b2)); break;
                    case "i1": sb.Append(Hex(b1, 2)); break;
                    case "i2": sb.Append(Hex(b2, 2)); break;
                    case "i16": sb.Append(Hex((b1 << 8) | b2, 4)); break;
                    case "b1": sb.Append(BitName(b1)); break;
                    case "r1": sb.Append(Hex((int)((pcAfter + (uint)(sbyte)b1) & 0xFFFF), 4)); break;
                    case "r2": sb.Append(Hex((int)((pcAfter + (uint)(sbyte)b2) & 0xFFFF), 4)); break;
                    case "a11": sb.Append(Hex((int)((pcAfter & 0xF800) | ((uint)(opcode & 0xE0) << 3) | b1), 4)); break;
                    case "a16": sb.Append(Hex((b1 << 8) | b2, 4)); break;
                    default: sb.Append('{').Append(token).Append('}'); break;
                }
            }
            return sb.ToString();
        }

        /// <inheritdoc/>
        public override string GetMnemonicOnly(uint address)
        {
            return ExtractMnemonic(DisassembleSingleInstruction(address));
        }

        /// <summary>
        /// The length of the instruction at an address.
        /// </summary>
        /// <param name="address">
        /// Program memory address.
        /// </param>
        /// <returns>
        /// Bytes, 1 to 3.
        /// </returns>
        public uint InstructionLength(uint address)
        {
            return _table[_cpu.PeekCode(address & 0xFFFF)].Length;
        }

        /// <summary>
        /// The name of a direct address: an SFR name at 80h and above when one is there, the
        /// number otherwise.
        /// </summary>
        /// <param name="address">
        /// The direct address.
        /// </param>
        /// <returns>
        /// The text.
        /// </returns>
        public static string DirectName(byte address)
        {
            string? name = SfrName(address);
            return name ?? Hex(address, 2);
        }

        /// <summary>
        /// The name of a bit address (page 1-9): 00h to 7Fh are the bits of RAM bytes 20h to 2Fh,
        /// 80h to FFh the bits of the SFRs whose address ends in 0h or 8h.
        /// </summary>
        /// <param name="bit">
        /// The bit address.
        /// </param>
        /// <returns>
        /// The text, for example "CY", "TR0", "P1.3", "21h.0".
        /// </returns>
        public static string BitName(byte bit)
        {
            int n = bit & 7;
            if (bit < 0x80) return Hex(0x20 + (bit >> 3), 2) + "." + n.ToString(CultureInfo.InvariantCulture);
            byte sfr = (byte)(bit & 0xF8);
            string? named = NamedBit(sfr, n);
            if (named != null) return named;
            string? sfrName = SfrName(sfr);
            return (sfrName ?? Hex(sfr, 2)) + "." + n.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// The SFR at an address (page 2-10), the 8052 timer 2 registers included.
        /// </summary>
        /// <param name="address">
        /// The direct address.
        /// </param>
        /// <returns>
        /// The name, or null.
        /// </returns>
        private static string? SfrName(byte address)
        {
            switch (address)
            {
                case Mcs51Sfr.P0: return "P0";
                case Mcs51Sfr.SP: return "SP";
                case Mcs51Sfr.DPL: return "DPL";
                case Mcs51Sfr.DPH: return "DPH";
                case Mcs51Sfr.PCON: return "PCON";
                case Mcs51Sfr.TCON: return "TCON";
                case Mcs51Sfr.TMOD: return "TMOD";
                case Mcs51Sfr.TL0: return "TL0";
                case Mcs51Sfr.TL1: return "TL1";
                case Mcs51Sfr.TH0: return "TH0";
                case Mcs51Sfr.TH1: return "TH1";
                case Mcs51Sfr.P1: return "P1";
                case Mcs51Sfr.SCON: return "SCON";
                case Mcs51Sfr.SBUF: return "SBUF";
                case Mcs51Sfr.P2: return "P2";
                case Mcs51Sfr.IE: return "IE";
                case Mcs51Sfr.P3: return "P3";
                case Mcs51Sfr.IP: return "IP";
                case Mcs51Sfr.T2CON: return "T2CON";
                case Mcs51Sfr.RCAP2L: return "RCAP2L";
                case Mcs51Sfr.RCAP2H: return "RCAP2H";
                case Mcs51Sfr.TL2: return "TL2";
                case Mcs51Sfr.TH2: return "TH2";
                case Mcs51Sfr.PSW: return "PSW";
                case Mcs51Sfr.ACC: return "ACC";
                case Mcs51Sfr.B: return "B";
                default: return null;
            }
        }

        /// <summary>
        /// The manual's names for the bits of PSW, TCON, SCON, IE and IP (pages 2-11 to 2-19).
        /// </summary>
        /// <param name="sfr">
        /// The SFR address.
        /// </param>
        /// <param name="n">
        /// The bit number.
        /// </param>
        /// <returns>
        /// The name, or null when the bit has none here.
        /// </returns>
        private static string? NamedBit(byte sfr, int n)
        {
            switch (sfr)
            {
                case Mcs51Sfr.PSW:
                    switch (n)
                    {
                        case 7: return "CY";
                        case 6: return "AC";
                        case 5: return "F0";
                        case 4: return "RS1";
                        case 3: return "RS0";
                        case 2: return "OV";
                        case 0: return "P";
                        default: return null;
                    }
                case Mcs51Sfr.TCON:
                    switch (n)
                    {
                        case 7: return "TF1";
                        case 6: return "TR1";
                        case 5: return "TF0";
                        case 4: return "TR0";
                        case 3: return "IE1";
                        case 2: return "IT1";
                        case 1: return "IE0";
                        default: return "IT0";
                    }
                case Mcs51Sfr.SCON:
                    switch (n)
                    {
                        case 7: return "SM0";
                        case 6: return "SM1";
                        case 5: return "SM2";
                        case 4: return "REN";
                        case 3: return "TB8";
                        case 2: return "RB8";
                        case 1: return "TI";
                        default: return "RI";
                    }
                case Mcs51Sfr.IE:
                    switch (n)
                    {
                        case 7: return "EA";
                        case 5: return "ET2";
                        case 4: return "ES";
                        case 3: return "ET1";
                        case 2: return "EX1";
                        case 1: return "ET0";
                        case 0: return "EX0";
                        default: return null;
                    }
                case Mcs51Sfr.IP:
                    switch (n)
                    {
                        case 5: return "PT2";
                        case 4: return "PS";
                        case 3: return "PT1";
                        case 2: return "PX1";
                        case 1: return "PT0";
                        case 0: return "PX0";
                        default: return null;
                    }
                default:
                    return null;
            }
        }

        /// <summary>
        /// A number in the manual's style: hexadecimal, "h" suffix, a leading 0 before a letter.
        /// </summary>
        /// <param name="value">
        /// The value.
        /// </param>
        /// <param name="digits">
        /// Digits to print.
        /// </param>
        /// <returns>
        /// The text.
        /// </returns>
        private static string Hex(int value, int digits)
        {
            string text = value.ToString(digits == 2 ? "X2" : "X4", CultureInfo.InvariantCulture);
            return text[0] > '9' ? "0" + text + "h" : text + "h";
        }
    }
}
