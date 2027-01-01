//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions.Symbols;
using NumericPresentation = RetroCore.Common.Numeric.NumericPresentation;

namespace RetroCore.CPU.PIC16C5x
{
    /// <summary>
    /// Shows program words in the assembler syntax of the data sheet (DS30453D, pages 51 to 60): "ADDWF  0x1f, F",
    /// "BTFSC  STATUS, Z". It knows the instructions of the whole family on every device.
    /// </summary>
    public class Pic16C5xDisassembler : DisassemblerBase
    {
        private const int OperandColumn = 7;
        private const int OnePageOfProgram = 512;

        private static readonly string[] s_fileNames = { "INDF", "TMR0", "PCL", "STATUS", "FSR" };
        private static readonly string[] s_statusBits = { "C", "DC", "Z", "PD", "TO", "PA0", "PA1", "PA2" };

        private readonly Pic16C5xCpu _cpu;

        /// <summary>
        /// How numbers are written. The start value is the one in the description of the CPU.
        /// </summary>
        public NumericPresentation Numbers { get; set; } = NumericPresentation.Hex;

        /// <inheritdoc/>
        public override int MaxInstructionLength => 1;

        /// <summary>
        /// Makes a disassembler.
        /// </summary>
        /// <param name="cpu">
        /// The CPU whose program it shows.
        /// </param>
        public Pic16C5xDisassembler(Pic16C5xCpu cpu)
        {
            _cpu = cpu;
            if (Enum.TryParse(cpu.Description?.NumericPresentation, true, out NumericPresentation wanted)) Numbers = wanted;
        }

        /// <inheritdoc/>
        public override Dictionary<uint, string> Disassemble(uint startAddress, uint endAddress)
        {
            uint end = Math.Min(endAddress, (uint)_cpu.ProgramWordCount);
            Dictionary<uint, string> lines = new Dictionary<uint, string>();
            for (uint address = startAddress; address < end; address++)
            {
                lines[address] = DisassembleSingleInstruction(address);
            }
            return lines;
        }

        /// <inheritdoc/>
        public override string DisassembleSingleInstruction(uint address)
        {
            ushort word = _cpu.ReadProgram(address);
            Pic16C5xInstruction? instruction = _cpu.Instructionset.Lookup(word);
            if (instruction == null) return "DW " + Number(word, 3);

            string operands = Operands(instruction, word);
            return operands.Length == 0 ? instruction.OpCodeName : instruction.OpCodeName.PadRight(OperandColumn) + operands;
        }

        /// <inheritdoc/>
        public override string GetMnemonicOnly(uint address)
        {
            return _cpu.Instructionset.Lookup(_cpu.ReadProgram(address))?.OpCodeName ?? "DW";
        }

        // The letters of the pattern tell which operands there are.
        private string Operands(Pic16C5xInstruction instruction, ushort word)
        {
            string pattern = instruction.Pattern;
            int file = word & 0x1F;
            if (instruction.OpCodeName == "TRIS") return PortName((word & 7) - 5);
            if (pattern.Contains('b')) return FileName(file) + ", " + BitName(file, (word >> 5) & 7);
            if (pattern.Contains('d')) return FileName(file) + ((word & 0x20) != 0 ? ", F" : ", W");
            if (pattern.Contains('f')) return FileName(file);
            if (!pattern.Contains('k')) return string.Empty;
            if (instruction.OpCodeName == "GOTO") return Target(word & 0x1FFu);
            if (instruction.OpCodeName == "CALL") return Target(word & 0xFFu);
            return Number(word & 0xFFu, 2);
        }

        // On a device with more than one page the word holds only the address within the page; the page is in STATUS
        // when the program runs. A name would be a guess there, so only the number is shown.
        private string Target(uint address)
        {
            ISymbolProvider? symbols = _cpu.SymbolProvider;
            if (symbols != null && _cpu.ProgramWordCount == OnePageOfProgram && symbols.TryResolveExactAddress(address, out SymbolEntry symbol))
            {
                return symbol.Name;
            }
            return Number(address, 3);
        }

        private string FileName(int file)
        {
            if (file < s_fileNames.Length) return s_fileNames[file];
            return file < _cpu.Profile.RamStart ? PortName(file - s_fileNames.Length) : Number((uint)file, 2);
        }

        private string BitName(int file, int bit)
        {
            if (file == 3 && !(_cpu.Profile.IsNmos && bit > 2)) return s_statusBits[bit];
            int port = file - s_fileNames.Length;
            if (port >= 0 && file < _cpu.Profile.RamStart) return "R" + (char)('A' + port) + (char)('0' + bit);
            return ((char)('0' + bit)).ToString();
        }

        private static string PortName(int port) => "PORT" + (char)('A' + port);

        private string Number(uint value, int hexDigits)
        {
            string format = hexDigits == 2 ? "x2" : "x3";
            switch (Numbers)
            {
                case NumericPresentation.CmbHex: return "$" + value.ToString(format);
                case NumericPresentation.Decimal: return value.ToString();
                case NumericPresentation.Octal: return "0" + Convert.ToString(value, 8);
                default: return "0x" + value.ToString(format);
            }
        }
    }
}
