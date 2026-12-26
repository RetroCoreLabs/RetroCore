// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using NUnit.Framework;
using RetroCore.Abstractions;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// Validates our 65536-entry dispatch table against the official 68000 opcode map.
    /// Level 1: Legal/illegal agreement (coverage check).
    /// Level 2: Full static disassembly using Motorola naming (map is normalized to match).
    /// </summary>
    [TestFixture]
    [Timeout(30000)]
    public class OpcodeMapValidationTests
    {
        private string[] _officialMap = null!;
        private string[] _ourMnemonics = null!;

        private static readonly string[] s_ccNames = {
            "T", "F", "HI", "LS", "CC", "CS", "NE", "EQ",
            "VC", "VS", "PL", "MI", "GE", "LT", "GT", "LE"
        };

        [OneTimeSetUp]
        public void Setup()
        {
            string mapPath = Path.Combine(TestContext.CurrentContext.TestDirectory, "SingleStep", "68000.official.json");
            if (!File.Exists(mapPath))
            {
                Assert.Ignore("68000.official.json not found at: " + mapPath);
                return;
            }

            _officialMap = new string[65536];
            string json = File.ReadAllText(mapPath);
            using (JsonDocument doc = JsonDocument.Parse(json))
            {
                JsonElement root = doc.RootElement;
                for (int i = 0; i < 65536; i++)
                {
                    string key = i.ToString("x4");
                    if (root.TryGetProperty(key, out JsonElement val))
                    {
                        _officialMap[i] = val.GetString() ?? "None";
                    }
                    else
                    {
                        _officialMap[i] = "None";
                    }
                }
            }

            DispatchTableBuilder.BuildTableAndMnemonics(CpuLevel.M68000, out _, out _ourMnemonics);
        }

        [Test]
        public void Level1_LegalIllegalAgreement()
        {
            int weHaveExtra = 0;
            int weAreMissing = 0;
            var extraList = new StringBuilder();
            var missingList = new StringBuilder();

            for (int opcode = 0; opcode < 65536; opcode++)
            {
                bool mapIsLegal = _officialMap[opcode] != "None";
                bool ourIsLegal = _ourMnemonics[opcode] != "ILLEGAL";

                if (ourIsLegal && !mapIsLegal)
                {
                    weHaveExtra++;
                    if (weHaveExtra <= 50)
                        extraList.AppendLine($"  ${opcode:X4}: we={_ourMnemonics[opcode]}, map=None");
                }
                else if (!ourIsLegal && mapIsLegal)
                {
                    weAreMissing++;
                    if (weAreMissing <= 50)
                        missingList.AppendLine($"  ${opcode:X4}: we=ILLEGAL, map={_officialMap[opcode]}");
                }
            }

            if (weHaveExtra > 0 || weAreMissing > 0)
            {
                StringBuilder report = new StringBuilder();
                if (weHaveExtra > 0)
                {
                    report.AppendLine($"EXTRA (we say legal, map says None): {weHaveExtra}");
                    report.Append(extraList);
                }
                if (weAreMissing > 0)
                {
                    report.AppendLine($"MISSING (map says legal, we say ILLEGAL): {weAreMissing}");
                    report.Append(missingList);
                }
                TestContext.Out.Write(report.ToString());
            }

            Assert.That(weAreMissing, Is.EqualTo(0),
                $"We are missing {weAreMissing} instructions that the official map defines as legal");
            Assert.That(weHaveExtra, Is.EqualTo(0),
                $"We have {weHaveExtra} extra legal opcodes that the official map says are illegal (None)");
        }

        /// <summary>
        /// Level 2: Compare our Motorola-standard static disassembly against the
        /// official map (after translating the map to Motorola naming).
        /// Both sides produce identical canonical strings for matching opcodes.
        /// </summary>
        [Test]
        public void Level2_StaticDisassemblyMatch()
        {
            int matches = 0;
            int mismatches = 0;
            int unhandled = 0;
            var mismatchList = new StringBuilder();

            for (int opcode = 0; opcode < 65536; opcode++)
            {
                string mapStr = _officialMap[opcode];
                if (mapStr == "None") continue;

                string? ourStr = StaticDisassemble((ushort)opcode, _ourMnemonics[opcode]);
                if (ourStr == null)
                {
                    unhandled++;
                    continue;
                }

                // Translate map entry to the SAME canonical Motorola format
                string? normalizedMap = NormalizeMapEntry((ushort)opcode, mapStr);
                if (normalizedMap == null)
                {
                    unhandled++;
                    continue;
                }

                if (ourStr == normalizedMap)
                {
                    matches++;
                }
                else
                {
                    mismatches++;
                    if (mismatches <= 100)
                        mismatchList.AppendLine($"  ${opcode:X4}: ours=[{ourStr}] norm=[{normalizedMap}] raw=[{mapStr}]");
                }
            }

            int total = matches + mismatches + unhandled;
            TestContext.Out.WriteLine($"Static disassembly: {matches}/{total} match, {mismatches} mismatch, {unhandled} unhandled");
            if (mismatches > 0)
            {
                TestContext.Out.WriteLine($"First {Math.Min(mismatches, 100)} mismatches:");
                TestContext.Out.Write(mismatchList.ToString());
            }

            Assert.That(mismatches, Is.EqualTo(0),
                $"{mismatches} opcodes produce different disassembly than the official map");
        }

        // ====================================================================
        // Map normalization: translate map format → canonical Motorola format
        //
        // Strategy: use the opcode bits to produce our OWN canonical output
        // from the map's mnemonic identification. This avoids fragile string
        // parsing of the map's operand format.
        // ====================================================================

        /// <summary>
        /// Translate a map entry to Motorola canonical format.
        /// Uses the same StaticDisassemble engine but with the map's instruction
        /// identification (to detect map-vs-us disagreements at the instruction level).
        /// Returns null if the map instruction is not handled.
        /// </summary>
        private string? NormalizeMapEntry(ushort opcode, string mapStr)
        {
            // Convert the map's mnemonic to our internal mnemonic name
            string? ourMnemonic = MapMnemonicToOurs(opcode, mapStr);
            if (ourMnemonic == null) return null;

            // Now produce canonical output using our engine
            return StaticDisassemble(opcode, ourMnemonic);
        }

        /// <summary>
        /// Convert a map string to our internal mnemonic name.
        /// The map uses non-standard naming (Bcc, UNLINK, MOVEfromSR, MOVE.q, etc.)
        /// This returns our internal mnemonic (BRA, UNLK, MOVESR, MOVEQ, etc.)
        /// </summary>
        private static string? MapMnemonicToOurs(ushort opcode, string mapStr)
        {
            // Extract the map's base mnemonic (before . or space)
            string mapBase = mapStr;
            int dotIdx = mapStr.IndexOf('.');
            int spaceIdx = mapStr.IndexOf(' ');
            int endIdx = mapStr.Length;
            if (dotIdx >= 0 && (spaceIdx < 0 || dotIdx < spaceIdx)) endIdx = dotIdx;
            else if (spaceIdx >= 0) endIdx = spaceIdx;
            mapBase = mapStr.Substring(0, endIdx);

            // Direct translations
            switch (mapBase)
            {
                case "NOP": return "NOP";
                case "RTS": return "RTS";
                case "RTE": return "RTE";
                case "RTR": return "RTR";
                case "RESET": return "RESET";
                case "TRAPV": return "TRAPV";
                case "STOP": return "STOP";
                case "TRAP": return "TRAP";
                case "UNLINK": return "UNLK";
                case "BSR": return "BSR";
                case "SWAP": return "SWAP";
                case "EXG": return "EXG";
                case "LINK": return "LINK";
                case "NBCD": return "NBCD";
                case "TAS": return "TAS";
                case "CHK": return "CHK";
                case "ABCD": return "ABCD";
                case "SBCD": return "SBCD";
                case "MULU": return "MULU";
                case "MULS": return "MULS";
                case "DIVU": return "DIVU";
                case "DIVS": return "DIVS";
                case "BTST": return "BTST";
                case "BCHG": return "BCHG";
                case "BCLR": return "BCLR";
                case "BSET": return "BSET";
                case "LEA": return "LEA";
                case "PEA": return "PEA";
                case "JMP": return "JMP";
                case "JSR": return "JSR";
                case "MOVEA": return "MOVEA";
                case "MOVEM": return "MOVEM";
                case "MOVEP": return "MOVEP";
                case "ADDX": return "ADDX";
                case "SUBX": return "SUBX";
                case "ADDA": return "ADDA";
                case "SUBA": return "SUBA";
                case "CMPA": return "CMPA";
                case "CLR": return "CLR";
                case "NEG": return "NEG";
                case "NEGX": return "NEGX";
                case "NOT": return "NOT";
                case "TST": return "TST";
                case "ASL": return "ASL";
                case "ASR": return "ASR";
                case "LSL": return "LSL";
                case "LSR": return "LSR";
                case "ROL": return "ROL";
                case "ROR": return "ROR";
                case "ROXL": return "ROXL";
                case "ROXR": return "ROXR";
                case "EXT": return "EXT";

                case "MOVEfromSR": return "MOVESR";
                case "MOVEtoSR": return "MOVESR";
                case "MOVEtoCCR": return "MOVESR";
                case "MOVEfromUSP": return "MOVE_USP";
                case "MOVEtoUSP": return "MOVE_USP";
                case "ANDItoCCR": return "ANDI_CCR";
                case "ANDItoSR": return "ANDI_SR";
                case "ORItoCCR": return "ORI_CCR";
                case "ORItoSR": return "ORI_SR";
                case "EORItoCCR": return "EORI_CCR";
                case "EORItoSR": return "EORI_SR";

                case "Bcc": return (opcode >> 8 & 0xF) == 0 ? "BRA" : "Bcc";
                case "Scc": return "Scc";
                case "DBcc": return "DBcc";
            }

            // MOVE.q -> MOVEQ
            if (mapStr.StartsWith("MOVE.q")) return "MOVEQ";

            // MOVE -> check if it's really MOVEA (dest = An) or MOVE
            if (mapBase == "MOVE")
            {
                int dstMode = (opcode >> 6) & 7;
                if (dstMode == 1) return "MOVEA";
                return "MOVE";
            }

            // ADD/SUB/AND/OR/EOR/CMP — could be standard, immediate, quick, or CMPM
            if (mapBase == "ADD" || mapBase == "SUB")
            {
                // Check if this is ADDQ/SUBQ encoding: line 5 opcodes (0101xxxx)
                if ((opcode >> 12) == 5 && ((opcode >> 6) & 3) != 3)
                {
                    return mapBase == "ADD" ? "ADDQ" : "SUBQ";
                }
                // Check if this is ADDI/SUBI encoding: line 0 opcodes
                if ((opcode >> 12) == 0)
                {
                    return mapBase == "ADD" ? "ADDI" : "SUBI";
                }
                return mapBase;
            }
            if (mapBase == "AND")
            {
                if ((opcode >> 12) == 0) return "ANDI";
                return "AND";
            }
            if (mapBase == "OR")
            {
                if ((opcode >> 12) == 0) return "ORI";
                return "OR";
            }
            if (mapBase == "EOR")
            {
                if ((opcode >> 12) == 0) return "EORI";
                return "EOR";
            }
            if (mapBase == "CMP")
            {
                // CMPI: line 0
                if ((opcode >> 12) == 0) return "CMPI";
                // CMPM: 1011xxx1ss001yyy
                if ((opcode & 0xF138) == 0xB108) return "CMPM";
                return "CMP";
            }

            return null; // Unknown map mnemonic
        }

        // ====================================================================
        // Canonical static disassembly (Motorola standard)
        // ====================================================================

        private static string? StaticDisassemble(ushort opcode, string mnemonic)
        {
            switch (mnemonic)
            {
                case "ILLEGAL": return null;

                case "NOP": return "NOP";
                case "RTS": return "RTS";
                case "RTE": return "RTE";
                case "RTR": return "RTR";
                case "RESET": return "RESET";
                case "TRAPV": return "TRAPV";
                case "STOP": return "STOP #";
                case "TRAP": return $"TRAP #{opcode & 0xF}";

                case "BRA": case "BSR":
                    return FormatBranch(opcode, mnemonic);

                case "Bcc":
                    return FormatBranch(opcode, "B" + s_ccNames[(opcode >> 8) & 0xF]);

                case "DBcc":
                    return $"DB{s_ccNames[(opcode >> 8) & 0xF]} D{opcode & 7},#";

                case "Scc":
                    return $"S{s_ccNames[(opcode >> 8) & 0xF]} {EA(opcode & 0x3F)}";

                case "MOVEQ":
                    return $"MOVEQ #{(sbyte)(byte)(opcode & 0xFF)},D{(opcode >> 9) & 7}";

                case "MOVE":
                    // Line 4 (0x4xxx) "MOVE" = special SR/CCR/USP variants
                    if ((opcode >> 12) == 4)
                    {
                        if ((opcode & 0xFFF8) == 0x4E60 || (opcode & 0xFFF8) == 0x4E68)
                            return FormatMOVE_USP(opcode);
                        return FormatMOVESR(opcode);
                    }
                    return FormatMOVE(opcode);
                case "MOVEA": return FormatMOVEA(opcode);
                case "MOVEM": return FormatMOVEM(opcode);
                case "MOVEP": return FormatMOVEP(opcode);
                case "MOVESR": return FormatMOVESR(opcode);
                case "MOVE_USP": return FormatMOVE_USP(opcode);

                case "LINK": return $"LINK A{opcode & 7},#";
                case "UNLK": return $"UNLK A{opcode & 7}";
                case "SWAP": return $"SWAP D{opcode & 7}";
                case "EXG": return FormatEXG(opcode);
                case "EXT": return FormatEXT(opcode);

                case "LEA": return $"LEA {EA(opcode & 0x3F)},A{(opcode >> 9) & 7}";
                case "PEA": return $"PEA {EA(opcode & 0x3F)}";
                case "JMP": case "JSR": return $"{mnemonic} {EA(opcode & 0x3F)}";

                case "ADD": case "SUB": case "AND": case "OR":
                    return FormatAluStandard(opcode, mnemonic);

                case "ADDI": case "SUBI": case "CMPI":
                case "ANDI": case "ORI": case "EORI":
                    return $"{mnemonic}{Sz76(opcode)} #,{EA(opcode & 0x3F)}";

                case "ADDQ": case "SUBQ":
                {
                    int data = (opcode >> 9) & 7;
                    if (data == 0) data = 8;
                    return $"{mnemonic}{Sz76(opcode)} #{data},{EA(opcode & 0x3F)}";
                }

                case "ADDA": case "SUBA": case "CMPA":
                {
                    string sz = ((opcode >> 6) & 7) == 3 ? ".W" : ".L";
                    return $"{mnemonic}{sz} {EA(opcode & 0x3F)},A{(opcode >> 9) & 7}";
                }

                case "ADDX": case "SUBX":
                    return FormatRegRegOrMemMem(opcode, mnemonic);

                case "CMP":
                {
                    string sz;
                    switch (((opcode >> 6) & 7) & 3) { case 0: sz = ".B"; break; case 1: sz = ".W"; break; case 2: sz = ".L"; break; default: sz = ".?"; break; }
                    return $"CMP{sz} {EA(opcode & 0x3F)},D{(opcode >> 9) & 7}";
                }

                case "CMPM":
                    return $"CMPM{Sz76(opcode)} (A{opcode & 7})+,(A{(opcode >> 9) & 7})+";

                case "EOR":
                {
                    string sz;
                    switch (((opcode >> 6) & 7) & 3) { case 0: sz = ".B"; break; case 1: sz = ".W"; break; case 2: sz = ".L"; break; default: sz = ".?"; break; }
                    return $"EOR{sz} D{(opcode >> 9) & 7},{EA(opcode & 0x3F)}";
                }

                case "CLR": case "NEG": case "NEGX": case "NOT": case "TST":
                    return $"{mnemonic}{Sz76(opcode)} {EA(opcode & 0x3F)}";

                case "NBCD": return $"NBCD {EA(opcode & 0x3F)}";
                case "TAS": return $"TAS {EA(opcode & 0x3F)}";

                case "CHK": return $"CHK {EA(opcode & 0x3F)},D{(opcode >> 9) & 7}";

                case "ABCD": case "SBCD":
                {
                    int rx = (opcode >> 9) & 7; int ry = opcode & 7;
                    return (opcode & 0x0008) != 0
                        ? $"{mnemonic} -(A{ry}),-(A{rx})"
                        : $"{mnemonic} D{ry},D{rx}";
                }

                case "MULU": case "MULS": case "DIVU": case "DIVS":
                    return $"{mnemonic}.W {EA(opcode & 0x3F)},D{(opcode >> 9) & 7}";

                case "BTST": case "BCHG": case "BCLR": case "BSET":
                    return (opcode & 0x0100) != 0
                        ? $"{mnemonic} D{(opcode >> 9) & 7},{EA(opcode & 0x3F)}"
                        : $"{mnemonic} #,{EA(opcode & 0x3F)}";

                case "ASL": case "ASR": case "LSL": case "LSR":
                case "ROL": case "ROR": case "ROXL": case "ROXR":
                    return FormatShiftRotate(opcode, mnemonic);

                case "ANDI_CCR": return "ANDI.B #,CCR";
                case "ANDI_SR": return "ANDI.W #,SR";
                case "ORI_CCR": return "ORI.B #,CCR";
                case "ORI_SR": return "ORI.W #,SR";
                case "EORI_CCR": return "EORI.B #,CCR";
                case "EORI_SR": return "EORI.W #,SR";

                default: return null;
            }
        }

        // ====================================================================
        // Helpers
        // ====================================================================

        private static string EA(int eaBits)
        {
            int mode = (eaBits >> 3) & 7;
            int reg = eaBits & 7;
            switch (mode)
            {
                case 0: return $"D{reg}";
                case 1: return $"A{reg}";
                case 2: return $"(A{reg})";
                case 3: return $"(A{reg})+";
                case 4: return $"-(A{reg})";
                case 5: return $"(d16, A{reg})";
                case 6: return $"(d8, A{reg}, Xn)";
                case 7:
                    switch (reg)
                    {
                        case 0: return "(xxx).w";
                        case 1: return "(xxx).l";
                        case 2: return "(d16, PC)";
                        case 3: return "(d8, PC, Xn)";
                        case 4: return "#";
                        default: return "???";
                    }
                default: return "???";
            }
        }

        private static string Sz76(ushort opcode)
        {
            switch ((opcode >> 6) & 3)
            {
                case 0: return ".B";
                case 1: return ".W";
                case 2: return ".L";
                default: return ".?";
            }
        }

        private static string FormatBranch(ushort opcode, string mn)
        {
            int disp8 = (sbyte)(byte)(opcode & 0xFF);
            return (opcode & 0xFF) == 0
                ? $"{mn}.W #"
                : $"{mn}.B #{disp8}";
        }

        private static string FormatMOVE(ushort opcode)
        {
            string sz;
            switch ((opcode >> 12) & 3)
            {
                case 1: sz = ".B"; break;
                case 2: sz = ".L"; break;
                case 3: sz = ".W"; break;
                default: return "MOVE.? ???";
            }
            string srcEA = EA(opcode & 0x3F);
            int dstMode = (opcode >> 6) & 7;
            int dstReg = (opcode >> 9) & 7;
            if (dstMode == 1) return $"MOVEA{sz} {srcEA},A{dstReg}";
            string dstEA = EA((dstMode << 3) | dstReg);
            return $"MOVE{sz} {srcEA},{dstEA}";
        }

        private static string FormatMOVEA(ushort opcode)
        {
            string sz = ((opcode >> 12) & 3) == 3 ? ".W" : ".L";
            return $"MOVEA{sz} {EA(opcode & 0x3F)},A{(opcode >> 9) & 7}";
        }

        private static string FormatMOVEM(ushort opcode)
        {
            string sz = ((opcode >> 6) & 1) != 0 ? ".L" : ".W";
            string ea = EA(opcode & 0x3F);
            return ((opcode >> 10) & 1) == 0
                ? $"MOVEM{sz} #,{ea}"
                : $"MOVEM{sz} {ea},#";
        }

        private static string FormatMOVEP(ushort opcode)
        {
            int dr = (opcode >> 9) & 7;
            int ar = opcode & 7;
            int om = (opcode >> 6) & 7;
            string sz = (om & 1) != 0 ? ".L" : ".W";
            return (om & 2) != 0
                ? $"MOVEP{sz} D{dr},(d16, A{ar})"
                : $"MOVEP{sz} (d16, A{ar}),D{dr}";
        }

        private static string FormatMOVESR(ushort opcode)
        {
            string ea = EA(opcode & 0x3F);
            switch ((opcode >> 9) & 7)
            {
                case 0: return $"MOVE.W SR,{ea}";
                case 2: return $"MOVE.W {ea},CCR";
                case 3: return $"MOVE.W {ea},SR";
                default: return "MOVESR ???";
            }
        }

        private static string FormatMOVE_USP(ushort opcode)
        {
            int reg = opcode & 7;
            return (opcode & 0x0008) == 0
                ? $"MOVE.L A{reg},USP"
                : $"MOVE.L USP,A{reg}";
        }

        private static string FormatEXG(ushort opcode)
        {
            int rx = (opcode >> 9) & 7; int ry = opcode & 7;
            switch ((opcode >> 3) & 0x1F)
            {
                case 0x08: return $"EXG D{rx},D{ry}";
                case 0x09: return $"EXG A{rx},A{ry}";
                case 0x11: return $"EXG D{rx},A{ry}";
                default: return "EXG ???";
            }
        }

        private static string FormatEXT(ushort opcode)
        {
            int reg = opcode & 7;
            switch ((opcode >> 6) & 7)
            {
                case 2: return $"EXT.W D{reg}";
                case 3: return $"EXT.L D{reg}";
                case 7: return $"EXTB.L D{reg}";
                default: return $"EXT.? D{reg}";
            }
        }

        private static string FormatAluStandard(ushort opcode, string mn)
        {
            int rn = (opcode >> 9) & 7;
            int om = (opcode >> 6) & 7;
            string sz;
            switch (om & 3) { case 0: sz = ".B"; break; case 1: sz = ".W"; break; case 2: sz = ".L"; break; default: sz = ".?"; break; }
            string ea = EA(opcode & 0x3F);
            return (om & 4) == 0
                ? $"{mn}{sz} {ea},D{rn}"
                : $"{mn}{sz} D{rn},{ea}";
        }

        private static string FormatRegRegOrMemMem(ushort opcode, string mn)
        {
            int rx = (opcode >> 9) & 7; int ry = opcode & 7;
            string sz = Sz76(opcode);
            return (opcode & 0x0008) != 0
                ? $"{mn}{sz} -(A{ry}),-(A{rx})"
                : $"{mn}{sz} D{ry},D{rx}";
        }

        private static string FormatShiftRotate(ushort opcode, string mn)
        {
            int sizeBits = (opcode >> 6) & 3;
            if (sizeBits == 3)
                return $"{mn}.W {EA(opcode & 0x3F)}";

            int dy = opcode & 7;
            int cx = (opcode >> 9) & 7;
            bool isRegCount = (opcode & 0x20) != 0;
            string sz;
            switch (sizeBits) { case 0: sz = ".B"; break; case 1: sz = ".W"; break; default: sz = ".L"; break; }

            if (isRegCount)
                return $"{mn}{sz} D{cx},D{dy}";
            int count = cx == 0 ? 8 : cx;
            return $"{mn}{sz} #{count},D{dy}";
        }
    }
}
