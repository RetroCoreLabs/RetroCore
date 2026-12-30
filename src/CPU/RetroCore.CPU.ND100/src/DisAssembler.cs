//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using static RetroCore.Common.Numeric;

namespace RetroCore.CPU.ND100
{
    public partial class DisAssembler : DisassemblerBase
    {
        // Cached typed references (zero overhead!)
        private CpuND100 _cpu;
        private Registers regs;
        private Instructions instructions;

        public DisAssembler(CpuND100 cpu, Registers regs, Instructions ins)
        {
            _cpu = cpu;
            this.regs = regs;
            this.instructions = ins;
        }

        // =====================================================
        // IMPLEMENT ABSTRACT METHODS FROM DisassemblerBase
        // =====================================================

        protected FetchedInstructionBase? FetchInstruction(uint address)
        {
            return _cpu.FetchInstruction(address);
        }

        protected void FormatInstructionBytes(FetchedInstructionBase fetched, uint address, StringBuilder builder)
        {
            // ND-100: WORD-addressed architecture - show opcode in octal/hex/decimal based on NumericPresentation
            var nd100Fetched = (FetchedInstruction)fetched;
            builder.Append(Numeric.Num2Str(nd100Fetched.OpCode));
        }

        protected void FormatInstructionText(FetchedInstructionBase fetched, uint address, StringBuilder builder)
        {
            var nd100Fetched = (FetchedInstruction)fetched;
            string text = DissasmLine(nd100Fetched, address);

            // Extract just the instruction part (skip address and hex if present)
            int hexEnd = text.IndexOf("  ");
            if (hexEnd > 0 && hexEnd + 2 < text.Length)
            {
                text = text.Substring(hexEnd + 2).Trim();
            }

            builder.Append(text);
        }

        // =====================================================
        // LEGACY METHODS (IDisassembler interface)
        // =====================================================
        /// <summary>
        /// Dissasembles instructions
        /// </summary>
        /// <returns></returns>
        public override Dictionary<uint, string> Disassemble(uint address, uint endAddress)
        {
            Dictionary<uint, string> list = new Dictionary<uint, string>();

            while (address < endAddress)
            {
                var di = _cpu.FetchInstruction(address);

                string decoded = DissasmLine(di, address);
                list.Add(address, decoded);

                address++; // PC Address needs updating after Instruction has been decoded
            }

            return list;
        }

        /// <summary>
        /// Dissasemble ND100 Instruction into string
        /// </summary>
        /// <param name="di"></param>
        /// <param name="address"></param>
        /// <param name="extraInfo">What to add at the end of the line: 0 nothing, 1 the effective address, 2 the register values too.</param>
        /// <returns></returns>
        internal string DissasmLine(FetchedInstruction di, uint address, int extraInfo = 0)
        {

            if (di == null)
                return "Unexpected: DecodedOpcode == NULL";



            string line = String.Empty; // Clear line
            string strEA = String.Empty; // Effective Address	
            string strRegs = String.Empty; // Register values

            // Is there a BreakPoint on this address ?
            bool isbp = _cpu.Debugger != null && _cpu.Debugger.ShouldBreak(address);
            string bp = isbp ? " * " : "";

            // Add in prefix
            string preFix = $"{bp}".PadRight(4) + Numeric.Num2Str(address, len: 2).PadRight(10);

            // Start hex dump with opcode data. Optionally add more if opcode has extra 
            string hex = $"{Numeric.Num2Str(di.OpCode).PadRight(8)} ";
            string ins = "";


            if (di.instruction == null)
            {
                ins = $"INVALID OPCODE {Numeric.Num2Str(di.OpCode)}";
            }
            else
            {

                if (extraInfo > 0)
                {
                    if ((di.Adressingmode == AdressingMode.Undefined) && (di.Instruction?.instrType != InstrType.ConditionalJump))
                    {
                        strEA = new string(' ', 12); // No EA in use in this instruction
                    }
                    else
                    {
                        strEA = $"[EA:{Numeric.Num2Str(di.EffectiveAddress, len: 2)}]";
                    }
                }

                if (extraInfo > 1)
                    strRegs = $"[A:{Numeric.Num2Str(regs.currentRegisters.A)} D:{Numeric.Num2Str(regs.currentRegisters.D)} T:{Numeric.Num2Str(regs.currentRegisters.T)} L:{Numeric.Num2Str(regs.currentRegisters.L)} X:{Numeric.Num2Str(regs.currentRegisters.X)} B:{Numeric.Num2Str(regs.currentRegisters.B)}]";

                ins = $"{di.instruction.OpCodeName} ";

                // Disasm the opcode

                int displacement = di.mriDisplacement;
                bool isNegative = false;

                // Pre-make a string with the numeric offset
                if (displacement < 0)
                {
                    displacement = displacement * -1;
                    isNegative = true;
                }

                string displacementValue = Numeric.Num2Str((ushort)(displacement), len: 2, trim: true);
                if (isNegative)
                {
                    displacementValue = "-" + displacementValue;
                }

                switch (di.Instruction?.instrType)
                {
                    case InstrType.MemoryReferenceInstruction:
                        string tmp = Instruction.AdressingModeText[(byte)di.Adressingmode];
                        tmp = tmp.Replace("###", displacementValue);
                        ins += tmp;
                        break;
                    case InstrType.PhysicalMemoryReferenceInstruction:
                        ins += displacementValue;
                        break;
                    case InstrType.ConditionalJump:
                        ins += $"{displacementValue}";
                        break;

                    case InstrType.ByteInstruction:
                        // No extra
                        // ins += "";
                        break;
                    case InstrType.ExtendedByteInstruction:
                        // No extra
                        // ins += "";
                        break;
                    case InstrType.ExtendedByteInstruction6:
                        ins += displacementValue;
                        break;

                    case InstrType.FloatingPointConversion:
                        ins += Numeric.Num2Str((int)(di.riScaling), trim: true);
                        break;
                    case InstrType.ShiftInstruction:
                        string shift_direction = String.Empty; // Shift left could be shown as "SHL", but documentation says "if no shift direction specified, left shift is assumed"
                        if (di.siIsNegative)
                        {
                            shift_direction = "SHR "; // Shift right							
                        }
                        ins += $"{Instruction.ShiftTypeText[(byte)di.siType]}{shift_direction}{Numeric.Num2Str(di.siNumber, trim: true)} ";

                        break;
                    case InstrType.RegisterOperationInstruction:
                    case InstrType.RegisterOperationInstructionBinary:

                        if (di.roRAD == 1)
                        {



                            if ((di.roC == 1) && (di.roI == 0))
                                ins += "ADC ";

                            if ((di.roC == 0) && (di.roI == 1))
                                ins += "AD1 ";

                            if (di.roCM1 == 1)
                                ins += "CM1 ";

                            if (di.roCLD == 1)
                            {
                                ins = ins.Replace("RADD", "COPY"); // RADD CLD is equal to COPY
                            }

                        }
                        else
                        {
                            if (di.roCLD == 1)
                                ins += "CLD ";

                            if (di.roCM1 == 1)
                                ins += "CM1 ";

                        }




                        if (di.roSrc != ROPRegister.Invalid)
                            ins += $"{Instruction.SourceRegText[(byte)di.roSrc]} ";

                        ins += $"{Instruction.DestinationRegText[(byte)di.roDst]}";



                        // HANDLE RINC AND RDCR
                        if ((ins.Length == 0x0b) && ((di.roC == 0) && (di.roI == 1)))
                        {
                            ins = ins.Replace("RADD AD1 D", "RINC D");
                        }

                        if ((ins.Length == 0x0b) && (di.roCM1 == 1))
                        {
                            ins = ins.Replace("RADD CM1 D", "RDCR D");
                        }


                        // COPY Dn => RCLR
                        if (di.roSrc == ROPRegister.Invalid)
                            ins = ins.Replace("COPY D", "RCLR D");


                        // Handle special case for COPY and RSUB as both are really RADD with parameters

                        // RADD AD1 CM1 is equal to RSUB
                        ins = ins.Replace("RADD AD1 CM1", "RSUB");

                        // Make EXIT more readable
                        ins = ins.Replace("COPY SL DP", "EXIT");



                        break;
                    case InstrType.RegisterOperationInstructionExt:

                        // The extended doesnt care about the other fields

                        if (di.roSrc != ROPRegister.Invalid)
                        {
                            ins += Instruction.SourceRegText[(byte)di.roSrc];
                        }

                        if (di.roDst != ROPRegister.Invalid)
                        {
                            if (di.roSrc != ROPRegister.Invalid)
                                ins += " "; // Add space between

                            ins += Instruction.DestinationRegText[(byte)di.roDst];
                        }

                        break;

                    case InstrType.SkipInstruction:
                        ins += $"IF {Instruction.DestinationRegText[(byte)di.roDst]} {Instruction.SkipConditionText[(byte)di.skpCondition]} {Instruction.SourceRegText[(byte)di.roSrc]}";
                        break;

                    case InstrType.ArgumentInstruction:
                        ins += displacementValue;
                        break;
                    case InstrType.BitOperationInstruction:

                        if (di.roDst == ROPRegister.Invalid)
                        {
                            if (di.bopBN < 8) // Only 0-7 has valid values
                            {
                                ins += Instruction.BOPStatusRegText[(byte)di.bopBN];
                            }

                        }
                        else
                        {
                            ins += Numeric.Num2Str(di.bopBN << 3, trim: true) + " "; // Very odd, but the manual is clear, show the octal number as in the position in the opcode
                            ins += Instruction.DestinationRegText[(byte)di.roDst];
                        }

                        break;
                    case InstrType.SystemControlInstruction:
                        ins += Numeric.Num2Str(di.OpCode & 0xFF, trim: true);
                        break;
                    case InstrType.SystemControlInstruction16:
                        // no extra
                        break;
                    case InstrType.RegisterBlockInstruction:
                        ins += Numeric.Num2Str(di.rLevel * 8, trim: true);
                        break;

                    case InstrType.InterlevelRegisterInstruction:
                        ins += Numeric.Num2Str(di.rLevel * 8, trim: true) + " ";
                        if (di.roDst == ROPRegister.Invalid)
                        {
                            //ins += "STS"; // nope, dont write STS - not correct according to ND100 MAC.prg
                        }
                        else
                        {
                            ins += Instruction.DestinationRegText[(byte)di.roDst];
                        }
                        break;

                    case InstrType.IOInstruction:
                        ins += Numeric.Num2Str(di.IOAddress, trim: true);
                        break;
                    case InstrType.IOInstruction16:
                        //No extra
                        break;
                    case InstrType.AccumulatorTransferInstruction:

                        if (di.instruction.OpCodeName == "TRA")
                        {
                            ins += Instruction.AccumulatorTransferToA[di.atiRegister];
                        }
                        else
                        {
                            ins += Instruction.AccumulatorTransferFromA[di.atiRegister];
                        }

                        break;


                    case InstrType.DecimalInstructions:
                        // Do nothing special
                        break;

                    case InstrType.SintranIIIControlInstructionDisplacement:
                        ins += displacementValue;
                        break;

                    default:
                        Debug.Assert(false); // missing implementation it seems..
                        break;

                }

            }

            int padLen = 18;
            if ((Numeric.currentNumericPresentation == NumericPresentation.Octal) || (Numeric.currentNumericPresentation == NumericPresentation.Decimal))
                padLen += 9; // need more room for decimal and octal numbbers

            hex = hex.PadRight(padLen, ' ');
            line = $"{preFix} {hex} {ins}";

            if (extraInfo > 0)
            {
                line = $"{line.PadRight(73)} {strEA}";

                if (extraInfo > 1)
                    line += $"{strRegs}";
            }

            return line.TrimEnd();
        }

        /// <summary>
        /// LEGACY: Disassemble a single instruction at the specified address
        /// </summary>
        public override string DisassembleSingleInstruction(uint address)
        {
            var di = _cpu.FetchInstruction(address);
            return DissasmLine(di, address);
        }

        // DisassembleToResult() and DisassembleToPool() are now inherited from DisassemblerBase!
        // No need to implement them here - they use the abstract methods above
    }
}

