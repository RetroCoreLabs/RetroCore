// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.PowerPC;

/// <summary>
/// PowerPC instruction disassembler. Decodes 32-bit PPC instructions into
/// human-readable assembly text.
/// </summary>
/// <remarks>
/// Inherits the CPU-agnostic <see cref="DisassemblerBase"/> contract so cross-CPU
/// tooling — debugger UI, listing generator, and the unified execution-trace ring
/// (<see cref="GenericDisassemblyTracer"/>) — renders PowerPC disassembly through the
/// common surface, exactly like every other CPU's <c>&lt;Cpu&gt;Disassembler</c>.
/// PowerPC instructions are a fixed 4 bytes, big-endian.
/// </remarks>
public class PowerPCDisassembler : DisassemblerBase
{
    private readonly CpuBase _cpu;

    /// <summary>
    /// Construct a disassembler that reads instruction words with
    /// <see cref="CpuBase.ReadCode32ForDebugger"/>, so a chip at the address is not changed.
    /// </summary>
    /// <param name="cpu">
    /// The CPU whose memory is listed.
    /// </param>
    public PowerPCDisassembler(CpuBase cpu)
    {
        _cpu = cpu;
    }

    /// <summary>
    /// Disassemble a single instruction at the given address.
    /// Returns the mnemonic and operands as a string.
    /// </summary>
    public string Disassemble(uint address)
    {
        uint instr = _cpu.ReadCode32ForDebugger(address);
        return DisassembleInstruction(instr, address);
    }

    /// <inheritdoc/>
    public override string DisassembleSingleInstruction(uint address)
    {
        return DisassembleInstruction(_cpu.ReadCode32ForDebugger(address), address);
    }

    /// <inheritdoc/>
    public override string GetMnemonicOnly(uint address)
    {
        return ExtractMnemonic(DisassembleSingleInstruction(address));
    }

    /// <inheritdoc/>
    public override Dictionary<uint, string> Disassemble(uint startAddress, uint endAddress)
    {
        Dictionary<uint, string> result = new Dictionary<uint, string>();
        for (uint address = startAddress; address < endAddress; address += 4)
        {
            result[address] = DisassembleSingleInstruction(address);

            // At the top of the address space the sum starts again at 0, which is below any end address.
            if (address > uint.MaxValue - 4) break;
        }
        return result;
    }

    /// <summary>
    /// Disassemble a raw 32-bit instruction word.
    /// </summary>
    public static string DisassembleInstruction(uint instr, uint address)
    {
        int opcd = FieldExtract.OPCD(instr);

        return opcd switch
        {
            3 => DisasmTWI(instr),
            7 => DisasmD_RT_RA_SIMM(instr, "mulli"),
            8 => DisasmD_RT_RA_SIMM(instr, "subfic"),
            10 => DisasmCMPLI(instr),
            11 => DisasmCMPI(instr),
            12 => DisasmD_RT_RA_SIMM(instr, "addic"),
            13 => DisasmD_RT_RA_SIMM(instr, "addic."),
            14 => DisasmADDI(instr),
            15 => DisasmADDIS(instr),
            16 => DisasmBC(instr, address),
            17 => "sc",
            18 => DisasmB(instr, address),
            19 => DisasmOpcode19(instr),
            20 => DisasmRLWIMI(instr),
            21 => DisasmRLWINM(instr),
            23 => DisasmRLWNM(instr),
            24 => DisasmD_RA_RS_UIMM(instr, "ori"),
            25 => DisasmD_RA_RS_UIMM(instr, "oris"),
            26 => DisasmD_RA_RS_UIMM(instr, "xori"),
            27 => DisasmD_RA_RS_UIMM(instr, "xoris"),
            28 => DisasmD_RA_RS_UIMM(instr, "andi."),
            29 => DisasmD_RA_RS_UIMM(instr, "andis."),
            31 => DisasmOpcode31(instr),
            32 => DisasmLoadStore(instr, "lwz"),
            33 => DisasmLoadStore(instr, "lwzu"),
            34 => DisasmLoadStore(instr, "lbz"),
            35 => DisasmLoadStore(instr, "lbzu"),
            36 => DisasmLoadStore(instr, "stw"),
            37 => DisasmLoadStore(instr, "stwu"),
            38 => DisasmLoadStore(instr, "stb"),
            39 => DisasmLoadStore(instr, "stbu"),
            40 => DisasmLoadStore(instr, "lhz"),
            41 => DisasmLoadStore(instr, "lhzu"),
            42 => DisasmLoadStore(instr, "lha"),
            43 => DisasmLoadStore(instr, "lhau"),
            44 => DisasmLoadStore(instr, "sth"),
            45 => DisasmLoadStore(instr, "sthu"),
            46 => DisasmLoadStore(instr, "lmw"),
            47 => DisasmLoadStore(instr, "stmw"),
            48 => DisasmFPLoadStore(instr, "lfs"),
            49 => DisasmFPLoadStore(instr, "lfsu"),
            50 => DisasmFPLoadStore(instr, "lfd"),
            51 => DisasmFPLoadStore(instr, "lfdu"),
            52 => DisasmFPLoadStore(instr, "stfs"),
            53 => DisasmFPLoadStore(instr, "stfsu"),
            54 => DisasmFPLoadStore(instr, "stfd"),
            55 => DisasmFPLoadStore(instr, "stfdu"),
            59 => DisasmOpcode59(instr),
            63 => DisasmOpcode63(instr),
            _ => $".long 0x{instr:X8}",
        };
    }

    // ── Helpers ────────────────────────────────────────────────────────────

    private static string R(int n) => $"r{n}";
    private static string F(int n) => $"f{n}";
    private static string CR(int n) => n == 0 ? "" : $"cr{n},";
    private static string Dot(uint instr) => (instr & 1) != 0 ? "." : "";
    private static string OE(uint instr) => ((instr >> 10) & 1) != 0 ? "o" : "";

    // ── D-form ─────────────────────────────────────────────────────────────

    private static string DisasmD_RT_RA_SIMM(uint instr, string mne) =>
        $"{mne} {R(FieldExtract.RT(instr))},{R(FieldExtract.RA(instr))},{FieldExtract.SIMM(instr)}";

    private static string DisasmD_RA_RS_UIMM(uint instr, string mne) =>
        $"{mne} {R(FieldExtract.RA(instr))},{R(FieldExtract.RT(instr))},0x{FieldExtract.UIMM(instr):X}";

    private static string DisasmADDI(uint instr)
    {
        int ra = FieldExtract.RA(instr);
        if (ra == 0)
            return $"li {R(FieldExtract.RT(instr))},{FieldExtract.SIMM(instr)}";
        return $"addi {R(FieldExtract.RT(instr))},{R(ra)},{FieldExtract.SIMM(instr)}";
    }

    private static string DisasmADDIS(uint instr)
    {
        int ra = FieldExtract.RA(instr);
        if (ra == 0)
            return $"lis {R(FieldExtract.RT(instr))},0x{FieldExtract.UIMM(instr):X}";
        return $"addis {R(FieldExtract.RT(instr))},{R(ra)},0x{FieldExtract.UIMM(instr):X}";
    }

    private static string DisasmLoadStore(uint instr, string mne) =>
        $"{mne} {R(FieldExtract.RT(instr))},{FieldExtract.SIMM(instr)}({R(FieldExtract.RA(instr))})";

    private static string DisasmFPLoadStore(uint instr, string mne) =>
        $"{mne} {F(FieldExtract.RT(instr))},{FieldExtract.SIMM(instr)}({R(FieldExtract.RA(instr))})";

    private static string DisasmCMPI(uint instr) =>
        $"cmpwi {CR(FieldExtract.BF(instr))}{R(FieldExtract.RA(instr))},{FieldExtract.SIMM(instr)}";

    private static string DisasmCMPLI(uint instr) =>
        $"cmplwi {CR(FieldExtract.BF(instr))}{R(FieldExtract.RA(instr))},{FieldExtract.UIMM(instr)}";

    private static string DisasmTWI(uint instr) =>
        $"twi {FieldExtract.RT(instr)},{R(FieldExtract.RA(instr))},{FieldExtract.SIMM(instr)}";

    // ── I/B-form branches ──────────────────────────────────────────────────

    private static string DisasmB(uint instr, uint addr)
    {
        string mne = FieldExtract.LK(instr) != 0 ? "bl" : "b";
        int li = FieldExtract.LI(instr);
        uint target = FieldExtract.AA(instr) != 0 ? (uint)li : (uint)((int)addr + li);
        return $"{mne} 0x{target:X}";
    }

    private static string DisasmBC(uint instr, uint addr)
    {
        int bo = FieldExtract.BO(instr);
        int bi = FieldExtract.BI(instr);
        int bd = FieldExtract.BD(instr);
        string lk = FieldExtract.LK(instr) != 0 ? "l" : "";
        uint target = FieldExtract.AA(instr) != 0 ? (uint)bd : (uint)((int)addr + bd);

        // Simplified mnemonics
        if (bo == 12 && (bi & 3) == 2) return $"beq{lk} 0x{target:X}";
        if (bo == 4 && (bi & 3) == 2) return $"bne{lk} 0x{target:X}";
        if (bo == 12 && (bi & 3) == 0) return $"blt{lk} 0x{target:X}";
        if (bo == 4 && (bi & 3) == 0) return $"bge{lk} 0x{target:X}";
        if (bo == 12 && (bi & 3) == 1) return $"bgt{lk} 0x{target:X}";
        if (bo == 4 && (bi & 3) == 1) return $"ble{lk} 0x{target:X}";
        if (bo == 16 && bi == 0) return $"bdnz{lk} 0x{target:X}";
        if (bo == 20) return $"b{lk} 0x{target:X}"; // unconditional via BC

        return $"bc{lk} {bo},{bi},0x{target:X}";
    }

    // ── M-form rotate ──────────────────────────────────────────────────────

    private static string DisasmRLWINM(uint instr)
    {
        int rs = FieldExtract.RT(instr); int ra = FieldExtract.RA(instr);
        int sh = FieldExtract.SH(instr); int mb = FieldExtract.MB(instr); int me = FieldExtract.ME(instr);
        return $"rlwinm{Dot(instr)} {R(ra)},{R(rs)},{sh},{mb},{me}";
    }

    private static string DisasmRLWIMI(uint instr)
    {
        int rs = FieldExtract.RT(instr); int ra = FieldExtract.RA(instr);
        int sh = FieldExtract.SH(instr); int mb = FieldExtract.MB(instr); int me = FieldExtract.ME(instr);
        return $"rlwimi{Dot(instr)} {R(ra)},{R(rs)},{sh},{mb},{me}";
    }

    private static string DisasmRLWNM(uint instr)
    {
        int rs = FieldExtract.RT(instr); int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr); int mb = FieldExtract.MB(instr); int me = FieldExtract.ME(instr);
        return $"rlwnm{Dot(instr)} {R(ra)},{R(rs)},{R(rb)},{mb},{me}";
    }

    // ── Opcode 19 (XL-form) ───────────────────────────────────────────────

    private static string DisasmOpcode19(uint instr)
    {
        int xo = FieldExtract.XO_10(instr);
        return xo switch
        {
            0 => $"mcrf cr{FieldExtract.BF(instr)},cr{FieldExtract.RA(instr) >> 2}",
            16 => DisasmBCLR(instr),
            50 => "rfi",
            150 => "isync",
            257 => $"crand {FieldExtract.RT(instr)},{FieldExtract.RA(instr)},{FieldExtract.RB(instr)}",
            449 => $"cror {FieldExtract.RT(instr)},{FieldExtract.RA(instr)},{FieldExtract.RB(instr)}",
            193 => $"crxor {FieldExtract.RT(instr)},{FieldExtract.RA(instr)},{FieldExtract.RB(instr)}",
            33 => $"crnor {FieldExtract.RT(instr)},{FieldExtract.RA(instr)},{FieldExtract.RB(instr)}",
            289 => $"creqv {FieldExtract.RT(instr)},{FieldExtract.RA(instr)},{FieldExtract.RB(instr)}",
            129 => $"crandc {FieldExtract.RT(instr)},{FieldExtract.RA(instr)},{FieldExtract.RB(instr)}",
            417 => $"crorc {FieldExtract.RT(instr)},{FieldExtract.RA(instr)},{FieldExtract.RB(instr)}",
            225 => $"crnand {FieldExtract.RT(instr)},{FieldExtract.RA(instr)},{FieldExtract.RB(instr)}",
            528 => DisasmBCCTR(instr),
            _ => $".long 0x{instr:X8}",
        };
    }

    private static string DisasmBCLR(uint instr)
    {
        int bo = FieldExtract.BO(instr);
        string lk = FieldExtract.LK(instr) != 0 ? "l" : "";
        if (bo == 20) return $"blr{lk}";
        return $"bclr{lk} {bo},{FieldExtract.BI(instr)}";
    }

    private static string DisasmBCCTR(uint instr)
    {
        int bo = FieldExtract.BO(instr);
        string lk = FieldExtract.LK(instr) != 0 ? "l" : "";
        if (bo == 20) return $"bctr{lk}";
        return $"bcctr{lk} {bo},{FieldExtract.BI(instr)}";
    }

    // ── Opcode 31 (X/XO-form) ─────────────────────────────────────────────

    private static string DisasmOpcode31(uint instr)
    {
        int xo10 = FieldExtract.XO_10(instr);
        int xo9 = FieldExtract.XO_9(instr);
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);

        // X-form (10-bit XO)
        switch (xo10)
        {
            case 0: return $"cmp {CR(FieldExtract.BF(instr))}{R(ra)},{R(rb)}";
            case 4: return $"tw {rt},{R(ra)},{R(rb)}";
            case 19: return $"mfcr {R(rt)}";
            case 20: return $"lwarx {R(rt)},{R(ra)},{R(rb)}";
            case 23: return $"lwzx {R(rt)},{R(ra)},{R(rb)}";
            case 24: return $"slw{Dot(instr)} {R(ra)},{R(rt)},{R(rb)}";
            case 26: return $"cntlzw{Dot(instr)} {R(ra)},{R(rt)}";
            case 28: return $"and{Dot(instr)} {R(ra)},{R(rt)},{R(rb)}";
            case 32: return $"cmpl {CR(FieldExtract.BF(instr))}{R(ra)},{R(rb)}";
            case 54: return "dcbst";
            case 55: return $"lwzux {R(rt)},{R(ra)},{R(rb)}";
            case 60: return $"andc{Dot(instr)} {R(ra)},{R(rt)},{R(rb)}";
            case 83: return $"mfmsr {R(rt)}";
            case 86: return "dcbf";
            case 87: return $"lbzx {R(rt)},{R(ra)},{R(rb)}";
            case 119: return $"lbzux {R(rt)},{R(ra)},{R(rb)}";
            case 124: return $"nor{Dot(instr)} {R(ra)},{R(rt)},{R(rb)}";
            case 144: return $"mtcrf 0x{FieldExtract.FXM(instr):X},{R(rt)}";
            case 146: return $"mtmsr {R(rt)}";
            case 150: return $"stwcx. {R(rt)},{R(ra)},{R(rb)}";
            case 151: return $"stwx {R(rt)},{R(ra)},{R(rb)}";
            case 183: return $"stwux {R(rt)},{R(ra)},{R(rb)}";
            case 215: return $"stbx {R(rt)},{R(ra)},{R(rb)}";
            case 247: return $"stbux {R(rt)},{R(ra)},{R(rb)}";
            case 278: return "dcbt";
            case 279: return $"lhzx {R(rt)},{R(ra)},{R(rb)}";
            case 284: return $"eqv{Dot(instr)} {R(ra)},{R(rt)},{R(rb)}";
            case 311: return $"lhzux {R(rt)},{R(ra)},{R(rb)}";
            case 316: return $"xor{Dot(instr)} {R(ra)},{R(rt)},{R(rb)}";
            case 339: return DisasmMFSPR(instr);
            case 343: return $"lhax {R(rt)},{R(ra)},{R(rb)}";
            case 371: return DisasmMFTB(instr);
            case 375: return $"lhaux {R(rt)},{R(ra)},{R(rb)}";
            case 407: return $"sthx {R(rt)},{R(ra)},{R(rb)}";
            case 412: return $"orc{Dot(instr)} {R(ra)},{R(rt)},{R(rb)}";
            case 439: return $"sthux {R(rt)},{R(ra)},{R(rb)}";
            case 444: return DisasmOR(instr);
            case 467: return DisasmMTSPR(instr);
            case 476: return $"nand{Dot(instr)} {R(ra)},{R(rt)},{R(rb)}";
            case 512: return $"mcrxr cr{FieldExtract.BF(instr)}";
            case 534: return $"lwbrx {R(rt)},{R(ra)},{R(rb)}";
            case 535: return $"lfsx {F(rt)},{R(ra)},{R(rb)}";
            case 536: return $"srw{Dot(instr)} {R(ra)},{R(rt)},{R(rb)}";
            case 567: return $"lfsux {F(rt)},{R(ra)},{R(rb)}";
            case 597: return $"lswi {R(rt)},{R(ra)},{rb}";
            case 598: return "sync";
            case 599: return $"lfdx {F(rt)},{R(ra)},{R(rb)}";
            case 631: return $"lfdux {F(rt)},{R(ra)},{R(rb)}";
            case 662: return $"stwbrx {R(rt)},{R(ra)},{R(rb)}";
            case 663: return $"stfsx {F(rt)},{R(ra)},{R(rb)}";
            case 695: return $"stfsux {F(rt)},{R(ra)},{R(rb)}";
            case 725: return $"stswi {R(rt)},{R(ra)},{rb}";
            case 727: return $"stfdx {F(rt)},{R(ra)},{R(rb)}";
            case 759: return $"stfdux {F(rt)},{R(ra)},{R(rb)}";
            case 790: return $"lhbrx {R(rt)},{R(ra)},{R(rb)}";
            case 792: return $"sraw{Dot(instr)} {R(ra)},{R(rt)},{R(rb)}";
            case 824: return $"srawi{Dot(instr)} {R(ra)},{R(rt)},{rb}";
            case 854: return "eieio";
            case 918: return $"sthbrx {R(rt)},{R(ra)},{R(rb)}";
            case 922: return $"extsh{Dot(instr)} {R(ra)},{R(rt)}";
            case 954: return $"extsb{Dot(instr)} {R(ra)},{R(rt)}";
            case 982: return "icbi";
            case 983: return $"stfiwx {F(rt)},{R(ra)},{R(rb)}";
            case 1014: return $"dcbz {R(ra)},{R(rb)}";
        }

        // XO-form (9-bit XO, OE bit at position 10)
        switch (xo9)
        {
            case 8: return $"subfc{OE(instr)}{Dot(instr)} {R(rt)},{R(ra)},{R(rb)}";
            case 10: return $"addc{OE(instr)}{Dot(instr)} {R(rt)},{R(ra)},{R(rb)}";
            case 11: return $"mulhwu{Dot(instr)} {R(rt)},{R(ra)},{R(rb)}";
            case 40: return $"subf{OE(instr)}{Dot(instr)} {R(rt)},{R(ra)},{R(rb)}";
            case 75: return $"mulhw{Dot(instr)} {R(rt)},{R(ra)},{R(rb)}";
            case 104: return $"neg{OE(instr)}{Dot(instr)} {R(rt)},{R(ra)}";
            case 136: return $"subfe{OE(instr)}{Dot(instr)} {R(rt)},{R(ra)},{R(rb)}";
            case 138: return $"adde{OE(instr)}{Dot(instr)} {R(rt)},{R(ra)},{R(rb)}";
            case 200: return $"subfze{OE(instr)}{Dot(instr)} {R(rt)},{R(ra)}";
            case 202: return $"addze{OE(instr)}{Dot(instr)} {R(rt)},{R(ra)}";
            case 232: return $"subfme{OE(instr)}{Dot(instr)} {R(rt)},{R(ra)}";
            case 234: return $"addme{OE(instr)}{Dot(instr)} {R(rt)},{R(ra)}";
            case 235: return $"mullw{OE(instr)}{Dot(instr)} {R(rt)},{R(ra)},{R(rb)}";
            case 266: return DisasmADD(instr);
            case 459: return $"divwu{OE(instr)}{Dot(instr)} {R(rt)},{R(ra)},{R(rb)}";
            case 491: return $"divw{OE(instr)}{Dot(instr)} {R(rt)},{R(ra)},{R(rb)}";
        }

        return $".long 0x{instr:X8}";
    }

    private static string DisasmADD(uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        return $"add{OE(instr)}{Dot(instr)} {R(rt)},{R(ra)},{R(rb)}";
    }

    private static string DisasmOR(uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        if (rs == rb) return $"mr{Dot(instr)} {R(ra)},{R(rs)}"; // Simplified: or rA,rS,rS = mr
        return $"or{Dot(instr)} {R(ra)},{R(rs)},{R(rb)}";
    }

    private static string DisasmMFSPR(uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int spr = FieldExtract.SPR(instr);
        return spr switch
        {
            1 => $"mfxer {R(rt)}",
            8 => $"mflr {R(rt)}",
            9 => $"mfctr {R(rt)}",
            _ => $"mfspr {R(rt)},{spr}",
        };
    }

    private static string DisasmMTSPR(uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int spr = FieldExtract.SPR(instr);
        return spr switch
        {
            1 => $"mtxer {R(rs)}",
            8 => $"mtlr {R(rs)}",
            9 => $"mtctr {R(rs)}",
            _ => $"mtspr {spr},{R(rs)}",
        };
    }

    private static string DisasmMFTB(uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int tbr = FieldExtract.SPR(instr);
        return tbr switch
        {
            268 => $"mftb {R(rt)}",
            269 => $"mftbu {R(rt)}",
            _ => $"mftb {R(rt)},{tbr}",
        };
    }

    // ── Opcode 59 (FP single A-form) ──────────────────────────────────────

    private static string DisasmOpcode59(uint instr)
    {
        int xo5 = FieldExtract.XO_5(instr);
        int frt = FieldExtract.RT(instr);
        int fra = FieldExtract.RA(instr);
        int frb = FieldExtract.RB(instr);
        int frc = FieldExtract.RC(instr);

        return xo5 switch
        {
            18 => $"fdivs{Dot(instr)} {F(frt)},{F(fra)},{F(frb)}",
            20 => $"fsubs{Dot(instr)} {F(frt)},{F(fra)},{F(frb)}",
            21 => $"fadds{Dot(instr)} {F(frt)},{F(fra)},{F(frb)}",
            24 => $"fres{Dot(instr)} {F(frt)},{F(frb)}",
            25 => $"fmuls{Dot(instr)} {F(frt)},{F(fra)},{F(frc)}",
            28 => $"fmsubs{Dot(instr)} {F(frt)},{F(fra)},{F(frc)},{F(frb)}",
            29 => $"fmadds{Dot(instr)} {F(frt)},{F(fra)},{F(frc)},{F(frb)}",
            30 => $"fnmsubs{Dot(instr)} {F(frt)},{F(fra)},{F(frc)},{F(frb)}",
            31 => $"fnmadds{Dot(instr)} {F(frt)},{F(fra)},{F(frc)},{F(frb)}",
            _ => $".long 0x{instr:X8}",
        };
    }

    // ── Opcode 63 (FP double X/A-form) ────────────────────────────────────

    private static string DisasmOpcode63(uint instr)
    {
        int xo10 = FieldExtract.XO_10(instr);
        int frt = FieldExtract.RT(instr);
        int fra = FieldExtract.RA(instr);
        int frb = FieldExtract.RB(instr);
        int frc = FieldExtract.RC(instr);

        // X-form (10-bit XO)
        switch (xo10)
        {
            case 0: return $"fcmpu {CR(FieldExtract.BF(instr))}{F(fra)},{F(frb)}";
            case 12: return $"frsp{Dot(instr)} {F(frt)},{F(frb)}";
            case 14: return $"fctiw{Dot(instr)} {F(frt)},{F(frb)}";
            case 15: return $"fctiwz{Dot(instr)} {F(frt)},{F(frb)}";
            case 32: return $"fcmpo {CR(FieldExtract.BF(instr))}{F(fra)},{F(frb)}";
            case 38: return $"mtfsb1{Dot(instr)} {frt}";
            case 40: return $"fneg{Dot(instr)} {F(frt)},{F(frb)}";
            case 64: return $"mcrfs cr{FieldExtract.BF(instr)},cr{FieldExtract.RA(instr) >> 2}";
            case 70: return $"mtfsb0{Dot(instr)} {frt}";
            case 72: return $"fmr{Dot(instr)} {F(frt)},{F(frb)}";
            case 134: return $"mtfsfi{Dot(instr)} cr{FieldExtract.BF(instr)},{(instr >> 12) & 0xF}";
            case 136: return $"fnabs{Dot(instr)} {F(frt)},{F(frb)}";
            case 264: return $"fabs{Dot(instr)} {F(frt)},{F(frb)}";
            case 583: return $"mffs{Dot(instr)} {F(frt)}";
            case 711: return $"mtfsf{Dot(instr)} 0x{FieldExtract.FM(instr):X},{F(frb)}";
        }

        // A-form (5-bit XO)
        int xo5 = FieldExtract.XO_5(instr);
        return xo5 switch
        {
            18 => $"fdiv{Dot(instr)} {F(frt)},{F(fra)},{F(frb)}",
            20 => $"fsub{Dot(instr)} {F(frt)},{F(fra)},{F(frb)}",
            21 => $"fadd{Dot(instr)} {F(frt)},{F(fra)},{F(frb)}",
            23 => $"fsel{Dot(instr)} {F(frt)},{F(fra)},{F(frc)},{F(frb)}",
            25 => $"fmul{Dot(instr)} {F(frt)},{F(fra)},{F(frc)}",
            26 => $"frsqrte{Dot(instr)} {F(frt)},{F(frb)}",
            28 => $"fmsub{Dot(instr)} {F(frt)},{F(fra)},{F(frc)},{F(frb)}",
            29 => $"fmadd{Dot(instr)} {F(frt)},{F(fra)},{F(frc)},{F(frb)}",
            30 => $"fnmsub{Dot(instr)} {F(frt)},{F(fra)},{F(frc)},{F(frb)}",
            31 => $"fnmadd{Dot(instr)} {F(frt)},{F(fra)},{F(frc)},{F(frb)}",
            _ => $".long 0x{instr:X8}",
        };
    }
}
