//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;

namespace RetroCore.CPU.SPARC;

/// <summary>
/// SPARC instruction disassembler / formatter.
/// Formats a 32-bit instruction word into a human-readable mnemonic string.
/// Supports CPU-level-aware naming: v8 names for MB86900/CY7C601, v9 names for STP1030+.
/// </summary>
public static class InstructionFormatter
{
    private static readonly string[] _regNames =
    {
        "%g0", "%g1", "%g2", "%g3", "%g4", "%g5", "%g6", "%g7",
        "%o0", "%o1", "%o2", "%o3", "%o4", "%o5", "%sp", "%o7",
        "%l0", "%l1", "%l2", "%l3", "%l4", "%l5", "%l6", "%l7",
        "%i0", "%i1", "%i2", "%i3", "%i4", "%i5", "%fp", "%i7"
    };

    private static readonly string[] _fregNames =
    {
        "%f0",  "%f1",  "%f2",  "%f3",  "%f4",  "%f5",  "%f6",  "%f7",
        "%f8",  "%f9",  "%f10", "%f11", "%f12", "%f13", "%f14", "%f15",
        "%f16", "%f17", "%f18", "%f19", "%f20", "%f21", "%f22", "%f23",
        "%f24", "%f25", "%f26", "%f27", "%f28", "%f29", "%f30", "%f31"
    };

    private static readonly string[] _biccMnemonics =
    {
        "bn", "be", "ble", "bl", "bleu", "bcs", "bneg", "bvs",
        "ba", "bne", "bg", "bge", "bgu", "bcc", "bpos", "bvc"
    };

    private static readonly string[] _fbfccMnemonics =
    {
        "fbn", "fbne", "fblg", "fbul", "fbl", "fbug", "fbg", "fbu",
        "fba", "fbe", "fbue", "fbge", "fbuge", "fble", "fbule", "fbo"
    };

    // ── v8 ALU mnemonics (indexed by op3, 64 entries) ──
    private static readonly string?[] _aluMnemonics =
    {
        "add",    "and",    "or",     "xor",    "sub",    "andn",   "orn",    "xnor",     // 0x00-0x07
        "addx",   null,     "umul",   "smul",   "subx",   null,     "udiv",   "sdiv",     // 0x08-0x0F
        "addcc",  "andcc",  "orcc",   "xorcc",  "subcc",  "andncc", "orncc",  "xnorcc",   // 0x10-0x17
        "addxcc", null,     "umulcc", "smulcc", "subxcc", null,     "udivcc", "sdivcc",   // 0x18-0x1F
        "taddcc", "tsubcc", "taddcctv","tsubcctv","mulscc","sll",   "srl",    "sra",      // 0x20-0x27
        "rdy",    "rdpsr",  "rdwim",  "rdtbr",  null,     null,     null,     null,       // 0x28-0x2F
        "wry",    "wrpsr",  "wrwim",  "wrtbr",  "fpop1",  "fpop2",  "cpop1",  "cpop2",   // 0x30-0x37
        "jmpl",   "rett",   "ticc",   "flush",  "save",   "restore",null,     null        // 0x38-0x3F
    };

    // ── v9 ALU mnemonics — renames addx→addc, subx→subc, fills v9-only slots ──
    private static readonly string?[] _aluMnemonicsV9 =
    {
        "add",    "and",    "or",     "xor",    "sub",    "andn",   "orn",    "xnor",     // 0x00-0x07
        "addc",   "mulx",   "umul",   "smul",   "subc",   "udivx",  "udiv",   "sdiv",    // 0x08-0x0F
        "addcc",  "andcc",  "orcc",   "xorcc",  "subcc",  "andncc", "orncc",  "xnorcc",   // 0x10-0x17
        "addccc", null,     "umulcc", "smulcc", "subccc", null,     "udivcc", "sdivcc",   // 0x18-0x1F
        "taddcc", "tsubcc", "taddcctv","tsubcctv","mulscc","sll",   "srl",    "sra",      // 0x20-0x27
        "rd",     "rdpr",   "rdpr",   "rdpr",   "movcc",  "sdivx",  "popc",   "movr",    // 0x28-0x2F
        "wr",     "wrpr",   "wrpr",   "wrpr",   "fpop1",  "fpop2",  "cpop1",  "cpop2",   // 0x30-0x37
        "jmpl",   "return", "ticc",   "flush",  "save",   "restore",null,     null        // 0x38-0x3F
    };

    // ── v8 Memory mnemonics (indexed by op3, 64 entries) ──
    private static readonly string?[] _memMnemonics =
    {
        "ld",     "ldub",   "lduh",   "ldd",    "st",     "stb",    "sth",    "std",      // 0x00-0x07
        null,     "ldsb",   "ldsh",   "ldx",    null,     "ldstub", null,     "swap",     // 0x08-0x0F
        "lda",    "lduba",  "lduha",  "ldda",   "sta",    "stba",   "stha",   "stda",     // 0x10-0x17
        null,     "ldsba",  "ldsha",  null,     null,     "ldstuba",null,     "swapa",    // 0x18-0x1F
        "ldf",    "ldfsr",  null,     "lddf",   "stf",    "stfsr",  "stdfq",  "stdf",     // 0x20-0x27
        null,     null,     null,     null,     null,     "prefetch",null,     null,       // 0x28-0x2F
        "ldc",    "ldcsr",  null,     "lddc",   "stc",    "stcsr",  "stdcq",  "stdc",     // 0x30-0x37
        null,     null,     null,     null,     "casa",   null,     "stx",    null         // 0x38-0x3F
    };

    // ── v9 Memory mnemonics — renames ld→lduw, st→stw, fills v9-only slots ──
    private static readonly string?[] _memMnemonicsV9 =
    {
        "lduw",   "ldub",   "lduh",   "ldd",    "stw",    "stb",    "sth",    "std",      // 0x00-0x07
        "ldsw",   "ldsb",   "ldsh",   "ldx",    null,     "ldstub", "stx",    "swap",     // 0x08-0x0F
        "lduwa",  "lduba",  "lduha",  "ldda",   "stwa",   "stba",   "stha",   "stda",     // 0x10-0x17
        "ldswa",  "ldsba",  "ldsha",  "ldxa",   null,     "ldstuba","stxa",   "swapa",    // 0x18-0x1F
        "ldf",    "ldfsr",  null,     "lddf",   "stf",    "stfsr",  "stdfq",  "stdf",     // 0x20-0x27
        null,     null,     null,     null,     null,     "prefetch",null,     null,       // 0x28-0x2F
        "ldc",    "ldcsr",  null,     "lddc",   "stc",    "stcsr",  "stdcq",  "stdc",     // 0x30-0x37
        null,     null,     null,     null,     "casa",   null,     "casxa",  null         // 0x38-0x3F
    };

    // ── FPop1 OPF → mnemonic ──
    private static string? GetFPop1Name(int opf)
    {
        return opf switch
        {
            0x01 => "fmovs",   0x02 => "fmovd",   0x03 => "fmovq",
            0x05 => "fnegs",   0x06 => "fnegd",   0x07 => "fnegq",
            0x09 => "fabss",   0x0A => "fabsd",   0x0B => "fabsq",
            0x29 => "fsqrts",  0x2A => "fsqrtd",  0x2B => "fsqrtq",
            0x41 => "fadds",   0x42 => "faddd",   0x43 => "faddq",
            0x45 => "fsubs",   0x46 => "fsubd",   0x47 => "fsubq",
            0x49 => "fmuls",   0x4A => "fmuld",   0x4B => "fmulq",
            0x4D => "fdivs",   0x4E => "fdivd",   0x4F => "fdivq",
            0x69 => "fsmuld",  0x6E => "fdmulq",
            0xC4 => "fitos",   0xC6 => "fdtos",   0xC7 => "fqtos",
            0xC8 => "fitod",   0xC9 => "fstod",   0xCB => "fqtod",
            0xCC => "fitoq",   0xCD => "fstoq",   0xCE => "fdtoq",
            0xD1 => "fstoi",   0xD2 => "fdtoi",   0xD3 => "fqtoi",
            _ => null
        };
    }

    // ── FPop2 OPF → mnemonic ──
    private static string? GetFPop2Name(int opf)
    {
        return opf switch
        {
            0x51 => "fcmps",   0x52 => "fcmpd",   0x53 => "fcmpq",
            0x55 => "fcmpes",  0x56 => "fcmped",  0x57 => "fcmpeq",
            _ => null
        };
    }

    // ── v9 privileged register names (indexed by rs1 for RDPR, rd for WRPR) ──
    private static readonly string[] _privRegNames =
    {
        "%tpc", "%tnpc", "%tstate", "%tt", "%tick", "%tba", "%pstate", "%tl",
        "%pil", "%cwp", "%cansave", "%canrestore", "%cleanwin", "%otherwin", "%wstate",
        "%fq" // 15 — implementation-dependent
    };

    // ── v9 state register names for RD/WR (indexed by rs1/rd) ──
    private static string GetV9StateRegName(int reg)
    {
        return reg switch
        {
            0 => "%y",
            2 => "%ccr",
            3 => "%asi",
            4 => "%tick",
            5 => "%pc",
            6 => "%fprs",
            _ => $"%asr{reg}"
        };
    }

    private static string GetV9WriteStateRegName(int reg)
    {
        return reg switch
        {
            0 => "%y",
            2 => "%ccr",
            3 => "%asi",
            6 => "%fprs",
            _ => $"%asr{reg}"
        };
    }

    /// <summary>
    /// Disassemble a single SPARC instruction at the given PC (backward-compatible, defaults to v8 naming).
    /// </summary>
    public static string Disassemble(uint pc, uint instr)
    {
        return Disassemble(pc, instr, CpuLevel.CY7C601);
    }

    /// <summary>
    /// Disassemble a single SPARC instruction at the given PC with CPU-level-aware naming.
    /// v7/v8 CPUs produce v8 mnemonics (addx, ld, st).
    /// v9 CPUs produce v9 mnemonics (addc, lduw, stw).
    /// </summary>
    public static string Disassemble(uint pc, uint instr, CpuLevel level)
    {
        bool isV9 = level >= CpuLevel.STP1030;
        int op = (int)(instr >> 30);

        switch (op)
        {
            case 0: return DisassembleFormat2(pc, instr, isV9);
            case 1: return DisassembleCall(pc, instr);
            case 2: return DisassembleALU(instr, isV9);
            case 3: return DisassembleMemory(instr, isV9);
            default: return $".word 0x{instr:X8}";
        }
    }

    private static string DisassembleCall(uint pc, uint instr)
    {
        int disp30 = (int)(instr & 0x3FFFFFFF) << 2;
        uint target = pc + (uint)disp30;
        return $"call 0x{target:X8}";
    }

    private static string DisassembleFormat2(uint pc, uint instr, bool isV9)
    {
        int op2 = FieldExtract.Op2(instr);
        int rd = FieldExtract.RD(instr);

        switch (op2)
        {
            case 0x4: // SETHI / NOP
            {
                uint imm22 = FieldExtract.Imm22(instr);
                if (rd == 0 && imm22 == 0) return "nop";
                return $"sethi %hi(0x{imm22 << 10:X8}), {_regNames[rd]}";
            }

            case 0x2: // Bicc
            {
                int cond = FieldExtract.Cond(instr);
                int annul = FieldExtract.Annul(instr);
                int disp = FieldExtract.Disp22(instr);
                uint target = pc + (uint)disp;
                string a = annul != 0 ? ",a" : "";
                return $"{_biccMnemonics[cond]}{a} 0x{target:X8}";
            }

            case 0x6: // FBfcc
            {
                int cond = FieldExtract.Cond(instr);
                int annul = FieldExtract.Annul(instr);
                int disp = FieldExtract.Disp22(instr);
                uint target = pc + (uint)disp;
                string a = annul != 0 ? ",a" : "";
                return $"{_fbfccMnemonics[cond]}{a} 0x{target:X8}";
            }

            case 0x1: // BPcc (v9)
            {
                int cond = FieldExtract.Cond(instr);
                int annul = FieldExtract.Annul(instr);
                int cc = FieldExtract.CC(instr);
                int disp = FieldExtract.Disp19(instr);
                uint target = pc + (uint)disp;
                string a = annul != 0 ? ",a" : "";
                string ccName = cc == 2 ? "%xcc" : "%icc";
                return $"bp{_biccMnemonics[cond]}{a} {ccName}, 0x{target:X8}";
            }

            case 0x3: // BPr (v9)
            {
                int annul = FieldExtract.Annul(instr);
                int rs1 = FieldExtract.RS1(instr);
                int rcond = (int)((instr >> 25) & 0x7);
                string a = annul != 0 ? ",a" : "";
                string rcondName = rcond switch
                {
                    1 => "brz",
                    2 => "brlez",
                    3 => "brlz",
                    5 => "brnz",
                    6 => "brgz",
                    7 => "brgez",
                    _ => "br?"
                };
                return $"{rcondName}{a} {_regNames[rs1]}, <target>";
            }

            case 0x5: // FBPfcc (v9)
            {
                int cond = FieldExtract.Cond(instr);
                int annul = FieldExtract.Annul(instr);
                int disp = FieldExtract.Disp19(instr);
                uint target = pc + (uint)disp;
                string a = annul != 0 ? ",a" : "";
                return $"fbp{_fbfccMnemonics[cond]}{a} 0x{target:X8}";
            }

            default:
                return $".word 0x{instr:X8}";
        }
    }

    private static string DisassembleALU(uint instr, bool isV9)
    {
        int op3 = FieldExtract.Op3(instr);
        int rd = FieldExtract.RD(instr);
        int rs1 = FieldExtract.RS1(instr);
        string?[] table = isV9 ? _aluMnemonicsV9 : _aluMnemonics;
        string? mnemonic = table[op3];

        if (mnemonic == null) return $".word 0x{instr:X8}";

        // ── Synthetic instruction detection (SPARC v8 spec Table A-1) ──
        string? synthetic = TryFormatSynthetic(instr, op3, rd, rs1, isV9);
        if (synthetic != null) return synthetic;

        // ── FPop1/FPop2: use proper mnemonic names ──
        if (op3 == 0x34)
        {
            return FormatFPop1(instr, rd, rs1);
        }

        if (op3 == 0x35)
        {
            return FormatFPop2(instr, rd, rs1);
        }

        // ── Ticc ──
        if (op3 == 0x3A)
        {
            int cond = rd & 0xF;
            string src2 = FormatSrc2(instr);
            return $"t{_biccMnemonics[cond]} {_regNames[rs1]}, {src2}";
        }

        // ── RDASR / RDY / RDPR ──
        if (op3 == 0x28)
        {
            if (isV9)
            {
                // v9: rd %y/%ccr/%asi/%tick/%fprs/%asr{n}, rd
                string sreg = GetV9StateRegName(rs1);
                return $"rd {sreg}, {_regNames[rd]}";
            }
            if (rs1 == 0) return $"rd %y, {_regNames[rd]}";
            return $"rd %asr{rs1}, {_regNames[rd]}";
        }

        if (op3 == 0x29 && isV9)
        {
            // v9: rdpr %preg, rd
            string preg = rs1 < _privRegNames.Length ? _privRegNames[rs1] : $"%preg{rs1}";
            return $"rdpr {preg}, {_regNames[rd]}";
        }

        // ── WRASR / WRY / WRPR ──
        if (op3 == 0x30)
        {
            string src2 = FormatSrc2(instr);
            if (isV9)
            {
                string sreg = GetV9WriteStateRegName(rd);
                return $"wr {_regNames[rs1]}, {src2}, {sreg}";
            }
            if (rd == 0) return $"wr {_regNames[rs1]}, {src2}, %y";
            return $"wr {_regNames[rs1]}, {src2}, %asr{rd}";
        }

        if (op3 == 0x31 && isV9)
        {
            // v9: wrpr src, %preg
            string src2 = FormatSrc2(instr);
            string preg = rd < _privRegNames.Length ? _privRegNames[rd] : $"%preg{rd}";
            return $"wrpr {_regNames[rs1]}, {src2}, {preg}";
        }

        // ── v8 RDPSR/WRPSR/RDWIM/WRWIM/RDTBR/WRTBR ──
        if (!isV9)
        {
            if (op3 == 0x29) return $"rdpsr {_regNames[rd]}";
            if (op3 == 0x2A) return $"rdwim {_regNames[rd]}";
            if (op3 == 0x2B) return $"rdtbr {_regNames[rd]}";
            if (op3 == 0x31)
            {
                string src2 = FormatSrc2(instr);
                return $"wrpsr {_regNames[rs1]}, {src2}";
            }
            if (op3 == 0x32)
            {
                string src2 = FormatSrc2(instr);
                return $"wrwim {_regNames[rs1]}, {src2}";
            }
            if (op3 == 0x33)
            {
                string src2 = FormatSrc2(instr);
                return $"wrtbr {_regNames[rs1]}, {src2}";
            }
        }

        // ── v9 MOVcc ──
        if (op3 == 0x2C && isV9)
        {
            string src2 = FormatSrc2(instr);
            int cond = (int)((instr >> 14) & 0xF);
            int cc = (int)((instr >> 11) & 0x3);
            string ccName = cc switch { 0 => "%icc", 2 => "%xcc", _ => $"%cc{cc}" };
            return $"mov{_biccMnemonics[cond]} {ccName}, {src2}, {_regNames[rd]}";
        }

        // ── v9 MOVr ──
        if (op3 == 0x2F && isV9)
        {
            string src2 = FormatSrc2(instr);
            int rcond = (int)((instr >> 10) & 0x7);
            string rcondName = rcond switch
            {
                1 => "movrz", 2 => "movrlez", 3 => "movrlz",
                5 => "movrnz", 6 => "movrgz", 7 => "movrgez",
                _ => "movr?"
            };
            return $"{rcondName} {_regNames[rs1]}, {src2}, {_regNames[rd]}";
        }

        // ── v9 POPC ──
        if (op3 == 0x2E && isV9)
        {
            string src2 = FormatSrc2(instr);
            return $"popc {src2}, {_regNames[rd]}";
        }

        // Standard format 3
        string operand2 = FormatSrc2(instr);
        return $"{mnemonic} {_regNames[rs1]}, {operand2}, {_regNames[rd]}";
    }

    private static string FormatFPop1(uint instr, int rd, int rs1)
    {
        int opf = FieldExtract.OPF(instr);
        int rs2 = FieldExtract.RS2(instr);
        string? name = GetFPop1Name(opf);

        if (name == null)
            return $"fpop1 {_fregNames[rs1 & 31]}, {_fregNames[rs2 & 31]}, {_fregNames[rd & 31]} (opf=0x{opf:X3})";

        // Unary operations: fmovs, fnegs, fabss, fsqrts, fsqrtd, etc. — only rs2 and rd
        bool isUnary = opf <= 0x0B || (opf >= 0x29 && opf <= 0x2B);

        // Conversion operations: fitos, fstoi, fstod, etc. — only rs2 and rd
        bool isConvert = opf >= 0xC4;

        if (isUnary || isConvert)
            return $"{name} {_fregNames[rs2 & 31]}, {_fregNames[rd & 31]}";

        // Binary operations: fadds, fsubs, fmuls, fdivs, etc. — rs1, rs2, rd
        return $"{name} {_fregNames[rs1 & 31]}, {_fregNames[rs2 & 31]}, {_fregNames[rd & 31]}";
    }

    private static string FormatFPop2(uint instr, int rd, int rs1)
    {
        int opf = FieldExtract.OPF(instr);
        int rs2 = FieldExtract.RS2(instr);
        string? name = GetFPop2Name(opf);

        if (name == null)
            return $"fpop2 {_fregNames[rs1 & 31]}, {_fregNames[rs2 & 31]}, {_fregNames[rd & 31]} (opf=0x{opf:X3})";

        // FCMPs/FCMPd/FCMPEs/FCMPEd: compare rs1 and rs2
        return $"{name} {_fregNames[rs1 & 31]}, {_fregNames[rs2 & 31]}";
    }

    private static string DisassembleMemory(uint instr, bool isV9)
    {
        int op3 = FieldExtract.Op3(instr);
        int rd = FieldExtract.RD(instr);
        int rs1 = FieldExtract.RS1(instr);
        string?[] table = isV9 ? _memMnemonicsV9 : _memMnemonics;
        string? mnemonic = table[op3];

        if (mnemonic == null) return $".word 0x{instr:X8}";

        // Load or store — determine by op3 field
        // Stores: op3 = 0x04-0x07 (st/stb/sth/std), 0x14-0x17 (sta/stba/stha/stda), 0x0E (stx)
        // NOT stores: 0x0D (ldstub), 0x0F (swap), 0x1D (ldstuba), 0x1F (swapa)
        bool isStore = (op3 & 0x04) != 0 && op3 < 0x20
                       && op3 != 0x0D && op3 != 0x0F && op3 != 0x1D && op3 != 0x1F;
        string addr = FormatAddress(instr, rs1);

        if (op3 >= 0x20 && op3 <= 0x27)
        {
            // FP load/store
            isStore = (op3 & 0x04) != 0;
            string freg = _fregNames[rd & 31];
            if (isStore)
                return $"{mnemonic} {freg}, [{addr}]";
            return $"{mnemonic} [{addr}], {freg}";
        }

        if (isStore || mnemonic.StartsWith("st", System.StringComparison.Ordinal))
            return $"{mnemonic} {_regNames[rd]}, [{addr}]";

        return $"{mnemonic} [{addr}], {_regNames[rd]}";
    }

    private static string FormatSrc2(uint instr)
    {
        if (FieldExtract.I(instr) != 0)
        {
            int simm13 = FieldExtract.Simm13(instr);
            if (simm13 < 0)
                return $"-0x{-simm13:X}";
            return $"0x{simm13:X}";
        }

        return _regNames[FieldExtract.RS2(instr)];
    }

    /// <summary>
    /// Detect synthetic (pseudo) instructions per SPARC v8 spec Table A-1.
    /// Returns formatted string if synthetic detected, null otherwise.
    /// </summary>
    private static string? TryFormatSynthetic(uint instr, int op3, int rd, int rs1, bool isV9)
    {
        int i = FieldExtract.I(instr);
        int rs2 = FieldExtract.RS2(instr);

        // ret = jmpl %i7+8, %g0
        if (op3 == 0x38 && rd == 0 && rs1 == 31 && i != 0 && FieldExtract.Simm13(instr) == 8)
            return "ret";

        // retl = jmpl %o7+8, %g0
        if (op3 == 0x38 && rd == 0 && rs1 == 15 && i != 0 && FieldExtract.Simm13(instr) == 8)
            return "retl";

        // cmp = subcc rs1, rs2_or_imm, %g0
        if (op3 == 0x14 && rd == 0)
        {
            string src2 = FormatSrc2(instr);
            return $"cmp {_regNames[rs1]}, {src2}";
        }

        // tst = orcc %g0, rs2, %g0
        if (op3 == 0x12 && rd == 0 && rs1 == 0 && i == 0)
            return $"tst {_regNames[rs2]}";

        // clr = or %g0, %g0, rd (must check before mov)
        if (op3 == 0x02 && rs1 == 0 && i == 0 && rs2 == 0 && rd != 0)
            return $"clr {_regNames[rd]}";

        // mov = or %g0, rs2_or_imm, rd  OR  add %g0, rs2_or_imm, rd
        if ((op3 == 0x02 || op3 == 0x00) && rs1 == 0 && rd != 0)
        {
            string src2 = FormatSrc2(instr);
            return $"mov {src2}, {_regNames[rd]}";
        }

        // not = xnor rs1, %g0, rd
        if (op3 == 0x07 && i == 0 && rs2 == 0)
        {
            if (rs1 == rd)
                return $"not {_regNames[rd]}";
            return $"not {_regNames[rs1]}, {_regNames[rd]}";
        }

        // neg = sub %g0, rs2, rd
        if (op3 == 0x04 && rs1 == 0 && i == 0)
        {
            if (rs2 == rd)
                return $"neg {_regNames[rd]}";
            return $"neg {_regNames[rs2]}, {_regNames[rd]}";
        }

        // inc = add rd, 1, rd
        if (op3 == 0x00 && rs1 == rd && i != 0 && FieldExtract.Simm13(instr) == 1)
            return $"inc {_regNames[rd]}";

        // dec = sub rd, 1, rd
        if (op3 == 0x04 && rs1 == rd && i != 0 && FieldExtract.Simm13(instr) == 1)
            return $"dec {_regNames[rd]}";

        // btst = andcc rs1, rs2_or_imm, %g0
        if (op3 == 0x11 && rd == 0)
        {
            string src2 = FormatSrc2(instr);
            return $"btst {src2}, {_regNames[rs1]}";
        }

        return null;
    }

    private static string FormatAddress(uint instr, int rs1)
    {
        if (FieldExtract.I(instr) != 0)
        {
            int simm13 = FieldExtract.Simm13(instr);
            if (simm13 == 0)
                return _regNames[rs1];
            if (simm13 > 0)
                return $"{_regNames[rs1]} + 0x{simm13:X}";
            return $"{_regNames[rs1]} - 0x{-simm13:X}";
        }

        int rs2 = FieldExtract.RS2(instr);
        if (rs2 == 0)
            return _regNames[rs1];
        return $"{_regNames[rs1]} + {_regNames[rs2]}";
    }
}
