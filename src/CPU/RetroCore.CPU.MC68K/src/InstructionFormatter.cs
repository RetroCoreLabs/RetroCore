// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Text;
using RetroCore.Abstractions;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// Formats a single MC68K instruction as disassembly text.
    /// Uses the generated mnemonic table + EAFormat for operand formatting.
    /// Standalone static class — can be used from both the disassembler and tests.
    /// </summary>
    public static class InstructionFormatter
    {
        // Cached mnemonic tables per CPU level (built on demand)
        private static string[]? _mnemonics68000;
        private static string[]? _mnemonics68010;
        private static string[]? _mnemonics68020;
        private static string[]? _mnemonics68030;

        /// <summary>
        /// Format a single instruction, reading extension words through the flat
        /// <paramref name="bus"/> with no address translation. Convenience overload for
        /// standalone callers and the unit tests; delegates to the
        /// <see cref="Mc68kCodeReader"/> overload.
        /// </summary>
        public static string Format(ushort opcode, ISystemBus bus, uint address, CpuLevel level, out int totalSize)
            => Format(opcode, new Mc68kCodeReader(bus), address, level, out totalSize);

        /// <summary>
        /// Format a single instruction at the given address.
        /// Returns the disassembly text and outputs the total instruction size in bytes.
        /// </summary>
        public static string Format(ushort opcode, Mc68kCodeReader bus, uint address, CpuLevel level, out int totalSize)
        {
            string[] mnemonics = GetMnemonics(level);
            string mnemonic = mnemonics[opcode];
            totalSize = 2; // minimum: opcode word

            // Extension word address (for EA formatting)
            uint extAddr = address + 2;

            StringBuilder sb = new StringBuilder(40);

            switch (mnemonic)
            {
                case "ILLEGAL":
                    sb.Append("ILLEGAL");
                    break;

                case "NOP":
                case "RTS":
                case "RTE":
                case "RTR":
                case "RESET":
                case "TRAPV":
                    sb.Append(mnemonic);
                    break;

                case "TRAP":
                    sb.Append("TRAP #");
                    sb.Append(opcode & 0xF);
                    break;

                case "MOVEC":
                    FormatMOVEC(sb, opcode, bus, extAddr, ref totalSize);
                    break;

                case "RTD":
                {
                    short disp = (short)bus.ReadMemory16(extAddr);
                    totalSize = 4;
                    sb.Append("RTD #");
                    sb.Append(disp);
                    break;
                }

                case "BKPT":
                    sb.Append("BKPT #");
                    sb.Append(opcode & 7);
                    break;

                case "MOVES":
                    FormatMOVES(sb, opcode, bus, extAddr, ref totalSize);
                    break;

                case "STOP":
                {
                    ushort imm = bus.ReadMemory16(extAddr); extAddr += 2; totalSize += 2;
                    sb.Append("STOP #$");
                    sb.Append(imm.ToString("X4"));
                    break;
                }

                case "BRA":
                    FormatBranch(sb, opcode, bus, address, "BRA", level, ref totalSize);
                    break;

                case "BSR":
                    FormatBranch(sb, opcode, bus, address, "BSR", level, ref totalSize);
                    break;

                case "Bcc":
                {
                    int cc = (opcode >> 8) & 0xF;
                    string ccName = "B" + ConditionCodes.GetMnemonic(cc);
                    FormatBranch(sb, opcode, bus, address, ccName, level, ref totalSize);
                }
                break;

                case "JMP":
                case "JSR":
                    FormatControlEA(sb, opcode, bus, extAddr, mnemonic, ref totalSize);
                    break;

                case "LEA":
                    FormatLEA(sb, opcode, bus, extAddr, ref totalSize);
                    break;

                case "PEA":
                    FormatControlEA(sb, opcode, bus, extAddr, "PEA", ref totalSize);
                    break;

                case "MOVE":
                    FormatMOVE(sb, opcode, bus, address, ref totalSize);
                    break;

                case "MOVEA":
                    FormatMOVEA(sb, opcode, bus, extAddr, ref totalSize);
                    break;

                case "MOVEQ":
                    FormatMOVEQ(sb, opcode);
                    break;

                case "SWAP":
                    sb.Append("SWAP D");
                    sb.Append(opcode & 7);
                    break;

                case "EXG":
                    FormatEXG(sb, opcode);
                    break;

                case "EXT":
                case "EXTB":
                    FormatEXT(sb, opcode);
                    break;

                case "LINK":
                {
                    int reg = opcode & 7;
                    if ((opcode & 0xFFF8) == 0x4808)
                    {
                        // LINK.L — 32-bit displacement (68020+)
                        int disp32 = (int)bus.ReadMemory32(extAddr);
                        totalSize = 6;
                        sb.Append("LINK.L A");
                        sb.Append(reg);
                        sb.Append(",#$");
                        sb.Append(disp32.ToString("X8"));
                    }
                    else
                    {
                        // LINK.W — 16-bit displacement
                        short disp = (short)bus.ReadMemory16(extAddr);
                        totalSize = 4;
                        sb.Append("LINK A");
                        sb.Append(reg);
                        sb.Append(",#$");
                        sb.Append(disp.ToString("X4"));
                    }
                }
                break;

                case "UNLK":
                    sb.Append("UNLK A");
                    sb.Append(opcode & 7);
                    break;

                case "ADD":
                case "SUB":
                case "AND":
                case "OR":
                    FormatAddSub(sb, opcode, bus, extAddr, mnemonic, ref totalSize);
                    break;

                case "EOR":
                    FormatEOR(sb, opcode, bus, extAddr, ref totalSize);
                    break;

                case "ADDA":
                case "SUBA":
                case "CMPA":
                    FormatAddrOp(sb, opcode, bus, extAddr, mnemonic, ref totalSize);
                    break;

                case "ADDI":
                case "SUBI":
                case "CMPI":
                case "ANDI":
                case "ORI":
                case "EORI":
                    FormatImmediate(sb, opcode, bus, extAddr, mnemonic, ref totalSize);
                    break;

                case "ANDI_CCR":
                case "ORI_CCR":
                case "EORI_CCR":
                    FormatImmToCCR(sb, opcode, bus, extAddr, mnemonic, ref totalSize);
                    break;

                case "ANDI_SR":
                case "ORI_SR":
                case "EORI_SR":
                    FormatImmToSR(sb, opcode, bus, extAddr, mnemonic, ref totalSize);
                    break;

                case "ADDQ":
                case "SUBQ":
                    FormatQuick(sb, opcode, bus, extAddr, mnemonic, ref totalSize);
                    break;

                case "ADDX":
                case "SUBX":
                    FormatRegRegOrMemMem(sb, opcode, mnemonic);
                    break;

                case "ABCD":
                case "SBCD":
                    FormatBCDRegOrMem(sb, opcode, mnemonic);
                    break;

                case "CMP":
                    FormatStandardEA(sb, opcode, bus, extAddr, "CMP", ref totalSize);
                    break;

                case "CMPM":
                    FormatCMPM(sb, opcode);
                    break;

                case "CLR":
                case "NEG":
                case "NEGX":
                case "TST":
                case "NOT":
                    FormatUnaryEA(sb, opcode, bus, extAddr, mnemonic, ref totalSize);
                    break;

                case "NBCD":
                    FormatUnaryByteEA(sb, opcode, bus, extAddr, "NBCD", ref totalSize);
                    break;

                case "TAS":
                    FormatUnaryByteEA(sb, opcode, bus, extAddr, "TAS", ref totalSize);
                    break;

                case "CHK":
                    FormatCHK(sb, opcode, bus, extAddr, ref totalSize);
                    break;

                case "Scc":
                    FormatScc(sb, opcode, bus, extAddr, ref totalSize);
                    break;

                case "DBcc":
                    FormatDBcc(sb, opcode, bus, extAddr, address, ref totalSize);
                    break;

                case "MULU":
                case "MULS":
                case "DIVU":
                case "DIVS":
                    FormatMulDiv(sb, opcode, bus, extAddr, mnemonic, ref totalSize);
                    break;

                case "MULL":
                    FormatMULL(sb, opcode, bus, extAddr, ref totalSize);
                    break;

                case "DIVL":
                    FormatDIVL(sb, opcode, bus, extAddr, ref totalSize);
                    break;

                case "BFTST":
                case "BFEXTU":
                case "BFEXTS":
                case "BFCHG":
                case "BFCLR":
                case "BFSET":
                case "BFFFO":
                case "BFINS":
                    FormatBitfield(sb, opcode, bus, extAddr, mnemonic, ref totalSize);
                    break;

                case "TRAPcc":
                    FormatTRAPcc(sb, opcode, bus, extAddr, ref totalSize);
                    break;

                case "CAS":
                    FormatCAS(sb, opcode, bus, extAddr, ref totalSize);
                    break;

                case "CHK2":
                    FormatCHK2(sb, opcode, bus, extAddr, ref totalSize);
                    break;

                case "PACK":
                case "UNPK":
                    FormatPACKUNPK(sb, opcode, bus, extAddr, mnemonic, ref totalSize);
                    break;

                case "CAS2":
                    FormatCAS2(sb, opcode, bus, extAddr, ref totalSize);
                    break;

                case "CALLM":
                    FormatCALLM(sb, opcode, bus, extAddr, ref totalSize);
                    break;

                case "RTM":
                    sb.Append("RTM ");
                    sb.Append((opcode & 8) != 0 ? 'A' : 'D');
                    sb.Append(opcode & 7);
                    totalSize = 2;
                    break;

                case "MOVE16":
                {
                    int axReg = opcode & 7;
                    ushort m16ext = bus.ReadMemory16(extAddr);
                    int ayReg = (m16ext >> 12) & 7;
                    totalSize = 4;
                    sb.Append("MOVE16 (A"); sb.Append(axReg); sb.Append(")+,(A"); sb.Append(ayReg); sb.Append(")+");
                }
                break;

                case "CINV":
                {
                    int scope = (opcode >> 3) & 3;
                    string[] scopes = { "L", "P", "A", "A" };
                    sb.Append("CINV"); sb.Append(scopes[scope]);
                    if (scope < 2) { sb.Append(" (A"); sb.Append(opcode & 7); sb.Append(')'); }
                    totalSize = 2;
                }
                break;

                case "CPUSH":
                {
                    int scope = (opcode >> 3) & 3;
                    string[] scopes = { "L", "P", "A", "A" };
                    sb.Append("CPUSH"); sb.Append(scopes[scope]);
                    if (scope < 2) { sb.Append(" (A"); sb.Append(opcode & 7); sb.Append(')'); }
                    totalSize = 2;
                }
                break;

                case "FPU":
                    sb.Append("FPU $");
                    sb.Append(opcode.ToString("X4"));
                    totalSize = 4; // Minimum: opcode + extension word
                    break;

                case "MMU":
                    sb.Append("MMU $");
                    sb.Append(opcode.ToString("X4"));
                    totalSize = 4;
                    break;

                case "MOVESR":
                    FormatMOVESR(sb, opcode, bus, extAddr, ref totalSize);
                    break;

                case "MOVE_USP":
                    FormatMOVE_USP(sb, opcode);
                    break;

                case "MOVEM":
                    FormatMOVEM(sb, opcode, bus, extAddr, ref totalSize);
                    break;

                case "MOVEP":
                    FormatMOVEP(sb, opcode, bus, extAddr, ref totalSize);
                    break;

                case "BTST":
                case "BCHG":
                case "BCLR":
                case "BSET":
                    FormatBitOp(sb, opcode, bus, extAddr, mnemonic, ref totalSize);
                    break;

                case "ASL":
                case "ASR":
                case "LSL":
                case "LSR":
                case "ROL":
                case "ROR":
                case "ROXL":
                case "ROXR":
                    FormatShiftRotate(sb, opcode, bus, extAddr, mnemonic, ref totalSize);
                    break;

                default:
                    // Fallback: show mnemonic + raw opcode
                    sb.Append(mnemonic);
                    sb.Append(" ; $");
                    sb.Append(opcode.ToString("X4"));
                    break;
            }

            return sb.ToString();
        }

        /// <summary>
        /// Get mnemonic table for the specified CPU level (cached).
        /// </summary>
        private static string[] GetMnemonics(CpuLevel level)
        {
            switch (level)
            {
                case CpuLevel.M68000:
                    if (_mnemonics68000 == null)
                    {
                        DispatchTableBuilder.BuildTableAndMnemonics(level, out _, out _mnemonics68000);
                    }
                    return _mnemonics68000;

                case CpuLevel.M68010:
                    if (_mnemonics68010 == null)
                    {
                        DispatchTableBuilder.BuildTableAndMnemonics(level, out _, out _mnemonics68010);
                    }
                    return _mnemonics68010;

                case CpuLevel.M68020:
                    if (_mnemonics68020 == null)
                    {
                        DispatchTableBuilder.BuildTableAndMnemonics(level, out _, out _mnemonics68020);
                    }
                    return _mnemonics68020;

                case CpuLevel.M68030:
                    if (_mnemonics68030 == null)
                    {
                        DispatchTableBuilder.BuildTableAndMnemonics(level, out _, out _mnemonics68030);
                    }
                    return _mnemonics68030;

                default:
                    return _mnemonics68000 ?? throw new System.ArgumentException($"Unknown CPU level: {level}");
            }
        }

        private static void FormatBranch(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint address, string mnemonic, CpuLevel level, ref int totalSize)
        {
            int disp8 = opcode & 0xFF;
            uint target;

            if (disp8 == 0)
            {
                // 16-bit displacement
                short disp16 = (short)bus.ReadMemory16(address + 2);
                target = (uint)((int)(address + 2) + disp16);
                totalSize = 4;
                sb.Append(mnemonic);
                sb.Append(".W $");
            }
            else if (disp8 == 0xFF && level >= CpuLevel.M68020)
            {
                // $FF announces a 32-bit displacement from the 68020 on. The 68000 and 68010 take it as -1.
                uint disp32 = bus.ReadMemory32(address + 2);
                target = (uint)((int)(address + 2) + (int)disp32);
                totalSize = 6;
                sb.Append(mnemonic);
                sb.Append(".L $");
            }
            else
            {
                // 8-bit displacement
                int signed8 = (sbyte)(byte)disp8;
                target = (uint)((int)(address + 2) + signed8);
                totalSize = 2;
                sb.Append(mnemonic);
                sb.Append(".B $");
            }

            sb.Append(target.ToString("X8"));
        }

        private static void FormatControlEA(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, string mnemonic, ref int totalSize)
        {
            AddressingMode mode = EADecoder.GetMode(opcode);
            int reg = EADecoder.GetRegister(opcode);

            string ea = EAFormat.Format(mode, reg, OperationSize.Long, bus, extAddr, out int extBytes);
            totalSize = 2 + extBytes;

            sb.Append(mnemonic);
            sb.Append(' ');
            sb.Append(ea);
        }

        private static void FormatLEA(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, ref int totalSize)
        {
            AddressingMode mode = EADecoder.GetMode(opcode);
            int reg = EADecoder.GetRegister(opcode);
            int dstReg = (opcode >> 9) & 7;

            string ea = EAFormat.Format(mode, reg, OperationSize.Long, bus, extAddr, out int extBytes);
            totalSize = 2 + extBytes;

            sb.Append("LEA ");
            sb.Append(ea);
            sb.Append(",A");
            sb.Append(dstReg);
        }

        private static void FormatMOVE(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint address, ref int totalSize)
        {
            int sizeField = (opcode >> 12) & 3;
            OperationSize size;
            switch (sizeField)
            {
                case 1: size = OperationSize.Byte; break;
                case 2: size = OperationSize.Long; break;
                case 3: size = OperationSize.Word; break;
                default: sb.Append("MOVE.? ???"); totalSize = 2; return;
            }

            AddressingMode srcMode = EADecoder.GetMode(opcode);
            int srcReg = EADecoder.GetRegister(opcode);
            AddressingMode dstMode = EADecoder.GetDestMode(opcode);
            int dstReg = EADecoder.GetDestRegister(opcode);

            uint extAddr = address + 2;
            string srcEA = EAFormat.Format(srcMode, srcReg, size, bus, extAddr, out int srcExt);
            extAddr += (uint)srcExt;
            string dstEA = EAFormat.Format(dstMode, dstReg, size, bus, extAddr, out int dstExt);

            totalSize = 2 + srcExt + dstExt;

            sb.Append("MOVE");
            sb.Append(EAFormat.SizeSuffix(size));
            sb.Append(' ');
            sb.Append(srcEA);
            sb.Append(',');
            sb.Append(dstEA);
        }

        private static void FormatMOVEA(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, ref int totalSize)
        {
            int sizeField = (opcode >> 12) & 3;
            OperationSize size = sizeField == 3 ? OperationSize.Word : OperationSize.Long;

            AddressingMode srcMode = EADecoder.GetMode(opcode);
            int srcReg = EADecoder.GetRegister(opcode);
            int dstReg = (opcode >> 9) & 7;

            string srcEA = EAFormat.Format(srcMode, srcReg, size, bus, extAddr, out int extBytes);
            totalSize = 2 + extBytes;

            sb.Append("MOVEA");
            sb.Append(EAFormat.SizeSuffix(size));
            sb.Append(' ');
            sb.Append(srcEA);
            sb.Append(",A");
            sb.Append(dstReg);
        }

        private static void FormatMOVEQ(StringBuilder sb, ushort opcode)
        {
            int reg = (opcode >> 9) & 7;
            int imm = (sbyte)(byte)(opcode & 0xFF);
            sb.Append("MOVEQ #");
            sb.Append(imm);
            sb.Append(",D");
            sb.Append(reg);
        }

        private static void FormatEXG(StringBuilder sb, ushort opcode)
        {
            int rx = (opcode >> 9) & 7;
            int ry = opcode & 7;
            int mode = (opcode >> 3) & 0x1F;

            sb.Append("EXG ");
            switch (mode)
            {
                case 0x08: // Data-Data
                    sb.Append('D'); sb.Append(rx); sb.Append(",D"); sb.Append(ry);
                    break;
                case 0x09: // Address-Address
                    sb.Append('A'); sb.Append(rx); sb.Append(",A"); sb.Append(ry);
                    break;
                case 0x11: // Data-Address
                    sb.Append('D'); sb.Append(rx); sb.Append(",A"); sb.Append(ry);
                    break;
                default:
                    sb.Append("???");
                    break;
            }
        }

        private static void FormatEXT(StringBuilder sb, ushort opcode)
        {
            int reg = opcode & 7;
            int subOp = (opcode >> 6) & 7;

            sb.Append("EXT");
            switch (subOp)
            {
                case 2: sb.Append(".W D"); break; // byte->word
                case 3: sb.Append(".L D"); break; // word->long
                case 7: sb.Append("B.L D"); break; // byte->long (020+)
                default: sb.Append(".? D"); break;
            }
            sb.Append(reg);
        }

        private static void FormatAddSub(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, string mnemonic, ref int totalSize)
        {
            int regNum = (opcode >> 9) & 7;
            int opmode = (opcode >> 6) & 7;
            OperationSize size = (OperationSize)(opmode & 3);
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            string ea = EAFormat.Format(eaMode, eaReg, size, bus, extAddr, out int extBytes);
            totalSize = 2 + extBytes;

            sb.Append(mnemonic);
            sb.Append(EAFormat.SizeSuffix(size));
            sb.Append(' ');

            if ((opmode & 4) == 0)
            {
                // EA to register
                sb.Append(ea);
                sb.Append(",D");
                sb.Append(regNum);
            }
            else
            {
                // Register to EA
                sb.Append('D');
                sb.Append(regNum);
                sb.Append(',');
                sb.Append(ea);
            }
        }

        private static void FormatAddrOp(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, string mnemonic, ref int totalSize)
        {
            int regNum = (opcode >> 9) & 7;
            int opmode = (opcode >> 6) & 7;
            // Opmode 011 is the word form and 111 the long form (Programmer's Reference Manual, ADDA).
            OperationSize size = opmode == 3 ? OperationSize.Word : OperationSize.Long;
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            string ea = EAFormat.Format(eaMode, eaReg, size, bus, extAddr, out int extBytes);
            totalSize = 2 + extBytes;

            sb.Append(mnemonic);
            sb.Append(EAFormat.SizeSuffix(size));
            sb.Append(' ');
            sb.Append(ea);
            sb.Append(",A");
            sb.Append(regNum);
        }

        private static void FormatImmediate(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, string mnemonic, ref int totalSize)
        {
            OperationSize size = EADecoder.GetSize76(opcode);
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            // Read immediate value first
            string immStr = FormatImmValue(bus, extAddr, size, out int immBytes);
            uint eaExtAddr = extAddr + (uint)immBytes;

            // Format destination EA
            string ea = EAFormat.Format(eaMode, eaReg, size, bus, eaExtAddr, out int eaBytes);
            totalSize = 2 + immBytes + eaBytes;

            sb.Append(mnemonic);
            sb.Append(EAFormat.SizeSuffix(size));
            sb.Append(" #");
            sb.Append(immStr);
            sb.Append(',');
            sb.Append(ea);
        }

        private static void FormatQuick(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, string mnemonic, ref int totalSize)
        {
            int data = (opcode >> 9) & 7;
            if (data == 0) data = 8; // Quick immediate: 0 encodes 8
            OperationSize size = EADecoder.GetSize76(opcode);
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            string ea = EAFormat.Format(eaMode, eaReg, size, bus, extAddr, out int extBytes);
            totalSize = 2 + extBytes;

            sb.Append(mnemonic);
            sb.Append(EAFormat.SizeSuffix(size));
            sb.Append(" #");
            sb.Append(data);
            sb.Append(',');
            sb.Append(ea);
        }

        private static void FormatRegRegOrMemMem(StringBuilder sb, ushort opcode, string mnemonic)
        {
            int rx = (opcode >> 9) & 7;
            int ry = opcode & 7;
            OperationSize size = EADecoder.GetSize76(opcode);
            bool isMemory = (opcode & 0x0008) != 0;

            sb.Append(mnemonic);
            sb.Append(EAFormat.SizeSuffix(size));
            sb.Append(' ');

            if (isMemory)
            {
                sb.Append("-(A"); sb.Append(ry); sb.Append("),-(A"); sb.Append(rx); sb.Append(')');
            }
            else
            {
                sb.Append('D'); sb.Append(ry); sb.Append(",D"); sb.Append(rx);
            }
        }

        private static void FormatCMPM(StringBuilder sb, ushort opcode)
        {
            int ax = (opcode >> 9) & 7;
            int ay = opcode & 7;
            OperationSize size = EADecoder.GetSize76(opcode);

            sb.Append("CMPM");
            sb.Append(EAFormat.SizeSuffix(size));
            sb.Append(" (A");
            sb.Append(ay);
            sb.Append(")+,(A");
            sb.Append(ax);
            sb.Append(")+");
        }

        private static void FormatStandardEA(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, string mnemonic, ref int totalSize)
        {
            int regNum = (opcode >> 9) & 7;
            int opmode = (opcode >> 6) & 7;
            OperationSize size = (OperationSize)(opmode & 3);
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            string ea = EAFormat.Format(eaMode, eaReg, size, bus, extAddr, out int extBytes);
            totalSize = 2 + extBytes;

            sb.Append(mnemonic);
            sb.Append(EAFormat.SizeSuffix(size));
            sb.Append(' ');
            sb.Append(ea);
            sb.Append(",D");
            sb.Append(regNum);
        }

        private static void FormatUnaryEA(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, string mnemonic, ref int totalSize)
        {
            OperationSize size = EADecoder.GetSize76(opcode);
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            string ea = EAFormat.Format(eaMode, eaReg, size, bus, extAddr, out int extBytes);
            totalSize = 2 + extBytes;

            sb.Append(mnemonic);
            sb.Append(EAFormat.SizeSuffix(size));
            sb.Append(' ');
            sb.Append(ea);
        }

        private static void FormatMulDiv(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, string mnemonic, ref int totalSize)
        {
            int regNum = (opcode >> 9) & 7;
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            string ea = EAFormat.Format(eaMode, eaReg, OperationSize.Word, bus, extAddr, out int extBytes);
            totalSize = 2 + extBytes;

            sb.Append(mnemonic);
            sb.Append(".W ");
            sb.Append(ea);
            sb.Append(",D");
            sb.Append(regNum);
        }

        private static void FormatMULL(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, ref int totalSize)
        {
            // Extension word follows opcode
            ushort ext = bus.ReadMemory16(extAddr);
            int dd = (ext >> 12) & 7;
            bool isSigned = (ext & 0x0800) != 0;
            bool is64bit = (ext & 0x0400) != 0;
            int dr = ext & 7;

            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            string ea = EAFormat.Format(eaMode, eaReg, OperationSize.Long, bus, extAddr + 2, out int extBytes);
            totalSize = 4 + extBytes; // opcode (2) + extension word (2) + EA extension words

            sb.Append(isSigned ? "MULS.L " : "MULU.L ");
            sb.Append(ea);
            sb.Append(',');
            if (is64bit)
            {
                sb.Append('D');
                sb.Append(dr);
                sb.Append(':');
            }
            sb.Append('D');
            sb.Append(dd);
        }

        private static void FormatCAS2(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, ref int totalSize)
        {
            uint ext32 = bus.ReadMemory32(extAddr);
            int rn1 = (int)((ext32 >> 28) & 0xF);
            int du1 = (int)((ext32 >> 22) & 7);
            int dc1 = (int)((ext32 >> 16) & 7);
            int rn2 = (int)((ext32 >> 12) & 0xF);
            int du2 = (int)((ext32 >> 6) & 7);
            int dc2 = (int)(ext32 & 7);
            bool isLong = (opcode & 0x0200) != 0;
            totalSize = 6;

            sb.Append(isLong ? "CAS2.L D" : "CAS2.W D");
            sb.Append(dc1); sb.Append(":D"); sb.Append(dc2);
            sb.Append(",D"); sb.Append(du1); sb.Append(":D"); sb.Append(du2);
            sb.Append(",("); sb.Append(rn1 < 8 ? 'D' : 'A'); sb.Append(rn1 & 7);
            sb.Append("):("); sb.Append(rn2 < 8 ? 'D' : 'A'); sb.Append(rn2 & 7); sb.Append(')');
        }

        private static void FormatCALLM(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, ref int totalSize)
        {
            ushort ext = bus.ReadMemory16(extAddr);
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            string ea = EAFormat.Format(eaMode, eaReg, OperationSize.Long, bus, extAddr + 2, out int extBytes);
            totalSize = 4 + extBytes;
            sb.Append("CALLM #"); sb.Append(ext & 0xFF); sb.Append(','); sb.Append(ea);
        }

        private static void FormatTRAPcc(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, ref int totalSize)
        {
            int condition = (opcode >> 8) & 0xF;
            int form = opcode & 7;
            string[] ccNames = { "T", "F", "HI", "LS", "CC", "CS", "NE", "EQ",
                                  "VC", "VS", "PL", "MI", "GE", "LT", "GT", "LE" };
            sb.Append("TRAP");
            sb.Append(ccNames[condition]);
            switch (form)
            {
                case 4: // No operand
                    totalSize = 2;
                    break;
                case 2: // Word operand
                    totalSize = 4;
                    sb.Append(".W #$");
                    sb.Append(bus.ReadMemory16(extAddr).ToString("X4"));
                    break;
                case 3: // Long operand
                    totalSize = 6;
                    sb.Append(".L #$");
                    sb.Append(bus.ReadMemory32(extAddr).ToString("X8"));
                    break;
            }
        }

        private static void FormatCAS(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, ref int totalSize)
        {
            ushort ext = bus.ReadMemory16(extAddr);
            int dc = ext & 7;
            int du = (ext >> 6) & 7;
            int sizeCode = (opcode >> 8) & 3;
            string sizeSuffix = sizeCode == 2 ? ".B" : sizeCode == 3 ? ".W" : ".L";

            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            OperationSize opSize = sizeCode == 2 ? OperationSize.Byte : sizeCode == 3 ? OperationSize.Word : OperationSize.Long;
            string ea = EAFormat.Format(eaMode, eaReg, opSize, bus, extAddr + 2, out int extBytes);
            totalSize = 4 + extBytes;

            sb.Append("CAS");
            sb.Append(sizeSuffix);
            sb.Append(" D");
            sb.Append(dc);
            sb.Append(",D");
            sb.Append(du);
            sb.Append(',');
            sb.Append(ea);
        }

        private static void FormatCHK2(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, ref int totalSize)
        {
            ushort ext = bus.ReadMemory16(extAddr);
            int regIdx = (ext >> 12) & 0xF;
            bool isChk2 = (ext & 0x0800) != 0;
            int sizeCode = (opcode >> 9) & 3;
            string sizeSuffix = sizeCode == 0 ? ".B" : sizeCode == 1 ? ".W" : ".L";

            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            OperationSize opSize = sizeCode == 0 ? OperationSize.Byte : sizeCode == 1 ? OperationSize.Word : OperationSize.Long;
            string ea = EAFormat.Format(eaMode, eaReg, opSize, bus, extAddr + 2, out int extBytes);
            totalSize = 4 + extBytes;

            sb.Append(isChk2 ? "CHK2" : "CMP2");
            sb.Append(sizeSuffix);
            sb.Append(' ');
            sb.Append(ea);
            sb.Append(',');
            sb.Append(regIdx < 8 ? 'D' : 'A');
            sb.Append(regIdx & 7);
        }

        private static void FormatPACKUNPK(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, string mnemonic, ref int totalSize)
        {
            int ry = opcode & 7;
            int rx = (opcode >> 9) & 7;
            bool isMem = (opcode & 8) != 0;
            ushort adj = bus.ReadMemory16(extAddr);
            totalSize = 4;

            sb.Append(mnemonic);
            sb.Append(' ');
            if (isMem)
            {
                sb.Append("-(A"); sb.Append(ry); sb.Append("),-(A"); sb.Append(rx); sb.Append(')');
            }
            else
            {
                sb.Append('D'); sb.Append(ry); sb.Append(",D"); sb.Append(rx);
            }
            sb.Append(",#$");
            sb.Append(adj.ToString("X4"));
        }

        private static void FormatBitfield(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, string mnemonic, ref int totalSize)
        {
            ushort ext = bus.ReadMemory16(extAddr);
            int dn = (ext >> 12) & 7;
            bool doReg = (ext & 0x0800) != 0;
            int offset = (ext >> 6) & 31;
            bool dwReg = (ext & 0x0020) != 0;
            int width = ext & 31;

            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            // BFINS: Dn,<ea>{offset:width}; others: <ea>{offset:width}[,Dn]
            bool isInsert = mnemonic == "BFINS";
            bool hasDestReg = mnemonic == "BFEXTU" || mnemonic == "BFEXTS" || mnemonic == "BFFFO" || mnemonic == "BFINS";

            sb.Append(mnemonic);
            sb.Append(' ');

            if (isInsert)
            {
                sb.Append('D');
                sb.Append(dn);
                sb.Append(',');
            }

            if (eaMode == AddressingMode.DataRegDirect)
            {
                sb.Append('D');
                sb.Append(eaReg);
                totalSize = 4;
            }
            else
            {
                string ea = EAFormat.Format(eaMode, eaReg, OperationSize.Byte, bus, extAddr + 2, out int extBytes);
                totalSize = 4 + extBytes;
                sb.Append(ea);
            }

            // Append {offset:width}
            sb.Append('{');
            if (doReg) { sb.Append('D'); sb.Append(offset & 7); }
            else sb.Append(offset);
            sb.Append(':');
            if (dwReg) { sb.Append('D'); sb.Append(width & 7); }
            else sb.Append(width == 0 ? 32 : width);
            sb.Append('}');

            if (hasDestReg && !isInsert)
            {
                sb.Append(",D");
                sb.Append(dn);
            }
        }

        private static void FormatDIVL(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, ref int totalSize)
        {
            ushort ext = bus.ReadMemory16(extAddr);
            int dq = (ext >> 12) & 7;
            bool isSigned = (ext & 0x0800) != 0;
            bool is64bit = (ext & 0x0400) != 0;
            int dr = ext & 7;

            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            string ea = EAFormat.Format(eaMode, eaReg, OperationSize.Long, bus, extAddr + 2, out int extBytes);
            totalSize = 4 + extBytes;

            sb.Append(isSigned ? "DIVS.L " : "DIVU.L ");
            sb.Append(ea);
            sb.Append(',');
            if (is64bit || dr != dq)
            {
                sb.Append('D');
                sb.Append(dr);
                sb.Append(':');
            }
            sb.Append('D');
            sb.Append(dq);
        }

        private static void FormatMOVESR(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, ref int totalSize)
        {
            int subGroup = (opcode >> 9) & 7;
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            switch (subGroup)
            {
                case 0: // MOVE from SR (0x40C0)
                {
                    string ea = EAFormat.Format(eaMode, eaReg, OperationSize.Word, bus, extAddr, out int ext);
                    totalSize = 2 + ext;
                    sb.Append("MOVE.W SR,");
                    sb.Append(ea);
                }
                break;
                case 2: // MOVE to CCR (0x44C0)
                {
                    string ea = EAFormat.Format(eaMode, eaReg, OperationSize.Word, bus, extAddr, out int ext);
                    totalSize = 2 + ext;
                    sb.Append("MOVE.W ");
                    sb.Append(ea);
                    sb.Append(",CCR");
                }
                break;
                case 3: // MOVE to SR (0x46C0)
                {
                    string ea = EAFormat.Format(eaMode, eaReg, OperationSize.Word, bus, extAddr, out int ext);
                    totalSize = 2 + ext;
                    sb.Append("MOVE.W ");
                    sb.Append(ea);
                    sb.Append(",SR");
                }
                break;
                default:
                    sb.Append("MOVESR ???");
                    break;
            }
        }

        private static void FormatMOVEM(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, ref int totalSize)
        {
            int direction = (opcode >> 10) & 1; // 0=reg-to-mem, 1=mem-to-reg
            OperationSize size = ((opcode >> 6) & 1) != 0 ? OperationSize.Long : OperationSize.Word;
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            // Register list is in the extension word
            ushort regList = bus.ReadMemory16(extAddr);
            uint eaExtAddr = extAddr + 2;

            string ea = EAFormat.Format(eaMode, eaReg, size, bus, eaExtAddr, out int eaBytes);
            totalSize = 4 + eaBytes; // opcode + register list word + EA extension

            sb.Append("MOVEM");
            sb.Append(EAFormat.SizeSuffix(size));
            sb.Append(' ');

            if (direction == 0)
            {
                // Register to memory
                FormatRegisterList(sb, regList, eaMode == AddressingMode.PreDecrement);
                sb.Append(',');
                sb.Append(ea);
            }
            else
            {
                // Memory to register
                sb.Append(ea);
                sb.Append(',');
                FormatRegisterList(sb, regList, false);
            }
        }

        private static void FormatRegisterList(StringBuilder sb, ushort regList, bool reversed)
        {
            bool first = true;
            for (int i = 0; i < 16; i++)
            {
                int bit = reversed ? (15 - i) : i;
                if ((regList & (1 << bit)) != 0)
                {
                    if (!first) sb.Append('/');
                    first = false;
                    sb.Append(i < 8 ? 'D' : 'A');
                    sb.Append(i & 7);
                }
            }
        }

        private static void FormatMOVEP(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, ref int totalSize)
        {
            int dataReg = (opcode >> 9) & 7;
            int addrReg = opcode & 7;
            short disp = (short)bus.ReadMemory16(extAddr);
            totalSize = 4;

            int opMode = (opcode >> 6) & 7;
            OperationSize size = (opMode & 1) != 0 ? OperationSize.Long : OperationSize.Word;

            sb.Append("MOVEP");
            sb.Append(EAFormat.SizeSuffix(size));
            sb.Append(' ');

            if ((opMode & 2) != 0)
            {
                // Register to memory
                sb.Append('D');
                sb.Append(dataReg);
                sb.Append(",(");
                sb.Append(disp >= 0 ? "$" + disp.ToString("X4") : "-$" + (-disp).ToString("X4"));
                sb.Append(",A");
                sb.Append(addrReg);
                sb.Append(')');
            }
            else
            {
                // Memory to register
                sb.Append('(');
                sb.Append(disp >= 0 ? "$" + disp.ToString("X4") : "-$" + (-disp).ToString("X4"));
                sb.Append(",A");
                sb.Append(addrReg);
                sb.Append("),D");
                sb.Append(dataReg);
            }
        }

        private static void FormatEOR(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, ref int totalSize)
        {
            int regNum = (opcode >> 9) & 7;
            OperationSize size = (OperationSize)((opcode >> 6) & 3);
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            string ea = EAFormat.Format(eaMode, eaReg, size, bus, extAddr, out int extBytes);
            totalSize = 2 + extBytes;

            sb.Append("EOR");
            sb.Append(EAFormat.SizeSuffix(size));
            sb.Append(" D");
            sb.Append(regNum);
            sb.Append(',');
            sb.Append(ea);
        }

        private static void FormatImmToCCR(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, string mnemonic, ref int totalSize)
        {
            // ANDI_CCR -> "ANDI", ORI_CCR -> "ORI", EORI_CCR -> "EORI"
            string baseMnemonic = mnemonic.Substring(0, mnemonic.Length - 4);
            ushort imm = bus.ReadMemory16(extAddr);
            totalSize = 4;

            sb.Append(baseMnemonic);
            sb.Append(" #$");
            sb.Append((imm & 0xFF).ToString("X2"));
            sb.Append(",CCR");
        }

        private static void FormatImmToSR(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, string mnemonic, ref int totalSize)
        {
            // ANDI_SR -> "ANDI", ORI_SR -> "ORI", EORI_SR -> "EORI"
            string baseMnemonic = mnemonic.Substring(0, mnemonic.Length - 3);
            ushort imm = bus.ReadMemory16(extAddr);
            totalSize = 4;

            sb.Append(baseMnemonic);
            sb.Append(" #$");
            sb.Append(imm.ToString("X4"));
            sb.Append(",SR");
        }

        private static void FormatScc(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, ref int totalSize)
        {
            int cc = (opcode >> 8) & 0xF;
            string ccName = ConditionCodes.GetMnemonic(cc);
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            string ea = EAFormat.Format(eaMode, eaReg, OperationSize.Byte, bus, extAddr, out int extBytes);
            totalSize = 2 + extBytes;

            sb.Append('S');
            sb.Append(ccName);
            sb.Append(' ');
            sb.Append(ea);
        }

        private static void FormatDBcc(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, uint address, ref int totalSize)
        {
            int cc = (opcode >> 8) & 0xF;
            string ccName = ConditionCodes.GetMnemonic(cc);
            int reg = opcode & 7;

            short disp16 = (short)bus.ReadMemory16(extAddr);
            uint target = (uint)((int)(address + 2) + disp16);
            totalSize = 4;

            sb.Append("DB");
            sb.Append(ccName);
            sb.Append(" D");
            sb.Append(reg);
            sb.Append(",$");
            sb.Append(target.ToString("X8"));
        }

        private static void FormatBitOp(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, string mnemonic, ref int totalSize)
        {
            bool isDynamic = (opcode & 0x0100) != 0;
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            sb.Append(mnemonic);
            sb.Append(' ');

            if (isDynamic)
            {
                // Dynamic: bit number from Dn
                int srcReg = (opcode >> 9) & 7;
                sb.Append('D');
                sb.Append(srcReg);
                sb.Append(',');

                // EA formatting — use Long for Dn target, Byte for memory
                OperationSize size = eaMode == AddressingMode.DataRegDirect ? OperationSize.Long : OperationSize.Byte;
                string ea = EAFormat.Format(eaMode, eaReg, size, bus, extAddr, out int extBytes);
                totalSize = 2 + extBytes;
                sb.Append(ea);
            }
            else
            {
                // Static: bit number from immediate extension word
                int bitNum = bus.ReadMemory16(extAddr);
                sb.Append('#');
                sb.Append(bitNum);
                sb.Append(',');

                uint eaExtAddr = extAddr + 2;
                OperationSize size = eaMode == AddressingMode.DataRegDirect ? OperationSize.Long : OperationSize.Byte;
                string ea = EAFormat.Format(eaMode, eaReg, size, bus, eaExtAddr, out int extBytes);
                totalSize = 4 + extBytes; // opcode + immediate word + EA extensions
                sb.Append(ea);
            }
        }

        private static void FormatShiftRotate(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, string mnemonic, ref int totalSize)
        {
            // Shift/Rotate encoding:
            // Register: 1110 ccc d ss i tt rrr (bits 7:6 != 11)
            // Memory:   1110 ttt d 11 mmmmmm (bits 7:6 == 11)

            int sizeBits = (opcode >> 6) & 3;

            if (sizeBits == 3)
            {
                // Memory mode (bits 7:6 = 11): always word size, shift by 1
                sb.Append(mnemonic);
                sb.Append(".W ");

                AddressingMode eaAddrMode = EADecoder.GetMode(opcode);
                int eaReg = EADecoder.GetRegister(opcode);
                string ea = EAFormat.Format(eaAddrMode, eaReg, OperationSize.Word, bus, extAddr, out int extBytes);
                sb.Append(ea);
                totalSize = 2 + extBytes;
            }
            else
            {
                // Register mode: mnemonic.size #count,Dy or Dx,Dy
                int dy = opcode & 7;
                int countOrDx = (opcode >> 9) & 7;
                bool isRegCount = (opcode & 0x20) != 0;

                char sizeChar = sizeBits == 0 ? 'B' : (sizeBits == 1 ? 'W' : 'L');

                sb.Append(mnemonic);
                sb.Append('.');
                sb.Append(sizeChar);
                sb.Append(' ');

                if (isRegCount)
                {
                    // Register count
                    sb.Append('D');
                    sb.Append(countOrDx);
                }
                else
                {
                    // Immediate count (0 means 8)
                    int count = countOrDx == 0 ? 8 : countOrDx;
                    sb.Append('#');
                    sb.Append(count);
                }

                sb.Append(",D");
                sb.Append(dy);
                totalSize = 2;
            }
        }

        private static void FormatBCDRegOrMem(StringBuilder sb, ushort opcode, string mnemonic)
        {
            int rx = (opcode >> 9) & 7;
            int ry = opcode & 7;
            bool isMemory = (opcode & 0x0008) != 0;

            sb.Append(mnemonic);
            sb.Append(' ');

            if (isMemory)
            {
                sb.Append("-(A"); sb.Append(ry); sb.Append("),-(A"); sb.Append(rx); sb.Append(')');
            }
            else
            {
                sb.Append('D'); sb.Append(ry); sb.Append(",D"); sb.Append(rx);
            }
        }

        private static void FormatUnaryByteEA(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, string mnemonic, ref int totalSize)
        {
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            string ea = EAFormat.Format(eaMode, eaReg, OperationSize.Byte, bus, extAddr, out int extBytes);
            totalSize = 2 + extBytes;

            sb.Append(mnemonic);
            sb.Append(' ');
            sb.Append(ea);
        }

        private static void FormatCHK(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, ref int totalSize)
        {
            int regNum = (opcode >> 9) & 7;
            int opmode = (opcode >> 6) & 7;
            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);

            // opmode 6 = CHK.W (68000+), opmode 4 = CHK.L (68020+)
            OperationSize size = opmode == 4 ? OperationSize.Long : OperationSize.Word;
            string ea = EAFormat.Format(eaMode, eaReg, size, bus, extAddr, out int extBytes);
            totalSize = 2 + extBytes;

            sb.Append(size == OperationSize.Long ? "CHK.L " : "CHK.W ");
            sb.Append(ea);
            sb.Append(",D");
            sb.Append(regNum);
        }

        private static void FormatMOVES(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, ref int totalSize)
        {
            ushort extWord = bus.ReadMemory16(extAddr);
            uint eaExtAddr = extAddr + 2;

            int sizeField = (opcode >> 6) & 3;
            OperationSize size;
            switch (sizeField)
            {
                case 0: size = OperationSize.Byte; break;
                case 1: size = OperationSize.Word; break;
                case 2: size = OperationSize.Long; break;
                default: size = OperationSize.Word; break;
            }

            bool isAddrReg = (extWord & 0x8000) != 0;
            int regNum = (extWord >> 12) & 7;
            bool toEA = (extWord & 0x0800) != 0;

            string regName = isAddrReg ? "A" + regNum : "D" + regNum;

            AddressingMode eaMode = EADecoder.GetMode(opcode);
            int eaReg = EADecoder.GetRegister(opcode);
            string ea = EAFormat.Format(eaMode, eaReg, size, bus, eaExtAddr, out int eaBytes);
            totalSize = 4 + eaBytes; // opcode + ext word + EA extension

            sb.Append("MOVES");
            sb.Append(EAFormat.SizeSuffix(size));
            sb.Append(' ');

            if (toEA)
            {
                sb.Append(regName);
                sb.Append(',');
                sb.Append(ea);
            }
            else
            {
                sb.Append(ea);
                sb.Append(',');
                sb.Append(regName);
            }
        }

        private static void FormatMOVE_USP(StringBuilder sb, ushort opcode)
        {
            int reg = opcode & 7;
            if ((opcode & 0x0008) == 0)
            {
                // MOVE An,USP (0x4E60)
                sb.Append("MOVE.L A");
                sb.Append(reg);
                sb.Append(",USP");
            }
            else
            {
                // MOVE USP,An (0x4E68)
                sb.Append("MOVE.L USP,A");
                sb.Append(reg);
            }
        }

        private static void FormatMOVEC(StringBuilder sb, ushort opcode, Mc68kCodeReader bus, uint extAddr, ref int totalSize)
        {
            ushort extWord = bus.ReadMemory16(extAddr);
            totalSize = 4;

            int regNum = (extWord >> 12) & 0xF;
            int crCode = extWord & 0xFFF;

            // Format register name
            string regName = regNum < 8 ? "D" + regNum : "A" + (regNum - 8);

            // Format control register name
            string crName = crCode switch
            {
                0x000 => "SFC",
                0x001 => "DFC",
                0x002 => "CACR",
                0x800 => "USP",
                0x801 => "VBR",
                0x802 => "CAAR",
                0x803 => "MSP",
                0x804 => "ISP",
                _ => "$" + crCode.ToString("X3")
            };

            sb.Append("MOVEC ");

            // Direction: bit 0 of opcode
            // 0x4E7A = cr → reg, 0x4E7B = reg → cr
            if ((opcode & 1) == 0)
            {
                sb.Append(crName);
                sb.Append(',');
                sb.Append(regName);
            }
            else
            {
                sb.Append(regName);
                sb.Append(',');
                sb.Append(crName);
            }
        }

        private static string FormatImmValue(Mc68kCodeReader bus, uint addr, OperationSize size, out int bytes)
        {
            switch (size)
            {
                case OperationSize.Byte:
                    bytes = 2;
                    return "$" + (bus.ReadMemory16(addr) & 0xFF).ToString("X2");
                case OperationSize.Word:
                    bytes = 2;
                    return "$" + bus.ReadMemory16(addr).ToString("X4");
                case OperationSize.Long:
                    bytes = 4;
                    return "$" + bus.ReadMemory32(addr).ToString("X8");
                default:
                    bytes = 0;
                    return "???";
            }
        }
    }
}
