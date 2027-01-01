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
using static RetroCore.CPU.RiscV.FieldExtract;

namespace RetroCore.CPU.RiscV
{
    /// <summary>
    /// RISC-V disassembler. Finds the instruction in the shared <see cref="RiscVInstructionset"/>
    /// and prints it with the formatter for its <see cref="OpcodeFormat"/>.
    /// </summary>
    /// <remarks>
    /// The disassembler uses the table with every extension enabled, so it can name any
    /// encoding it meets, however the live CPU is gated. It has no per-instruction code: a new
    /// instruction prints as soon as its handler carries an <see cref="OpcodeAttribute"/>.
    /// <para>
    /// A 16-bit C instruction prints with its own name and the operands of the 32-bit
    /// instruction it expands to, so <c>c.addi</c> shows as <c>c.addi a0, a0, 1</c>.
    /// </para>
    /// </remarks>
    public sealed class CpuRiscVDisassembler : DisassemblerBase
    {
        // Shared with RiscVTracer, which names changed registers the same way.
        internal static readonly string[] AbiNames =
        {
            "zero", "ra",   "sp",  "gp",  "tp",  "t0", "t1", "t2",
            "s0",   "s1",   "a0",  "a1",  "a2",  "a3", "a4", "a5",
            "a6",   "a7",   "s2",  "s3",  "s4",  "s5", "s6", "s7",
            "s8",   "s9",   "s10", "s11", "t3",  "t4", "t5", "t6",
        };

        // The floating-point ABI names (psABI "Floating-point Register Convention").
        internal static readonly string[] FAbiNames =
        {
            "ft0", "ft1", "ft2",  "ft3",  "ft4", "ft5", "ft6",  "ft7",
            "fs0", "fs1", "fa0",  "fa1",  "fa2", "fa3", "fa4",  "fa5",
            "fa6", "fa7", "fs2",  "fs3",  "fs4", "fs5", "fs6",  "fs7",
            "fs8", "fs9", "fs10", "fs11", "ft8", "ft9", "ft10", "ft11",
        };

        private static readonly string[] FNames =
        {
            "f0",  "f1",  "f2",  "f3",  "f4",  "f5",  "f6",  "f7",
            "f8",  "f9",  "f10", "f11", "f12", "f13", "f14", "f15",
            "f16", "f17", "f18", "f19", "f20", "f21", "f22", "f23",
            "f24", "f25", "f26", "f27", "f28", "f29", "f30", "f31",
        };

        // Static rounding modes 0-4 by their assembler names; 5 and 6 are reserved, 7 is dyn.
        private static readonly string[] RmNames = { "rne", "rtz", "rdn", "rup", "rmm", "0x5", "0x6", "dyn" };

        private static readonly string[] XNames =
        {
            "x0",  "x1",  "x2",  "x3",  "x4",  "x5",  "x6",  "x7",
            "x8",  "x9",  "x10", "x11", "x12", "x13", "x14", "x15",
            "x16", "x17", "x18", "x19", "x20", "x21", "x22", "x23",
            "x24", "x25", "x26", "x27", "x28", "x29", "x30", "x31",
        };

        private readonly CpuRiscV _cpu;
        private readonly bool _useAbiNames;
        private readonly RiscVInstructionset _table;

        /// <summary>
        /// Constructs a disassembler for <paramref name="cpu"/>.
        /// </summary>
        /// <param name="cpu">
        /// CPU whose bus supplies the instruction words.
        /// </param>
        /// <param name="useAbiNames">
        /// True for ABI register names (<c>t0</c>), false for <c>x5</c>.
        /// </param>
        public CpuRiscVDisassembler(CpuRiscV cpu, bool useAbiNames = true)
        {
            _cpu = cpu;
            _useAbiNames = useAbiNames;
            _table = RiscVInstructionset.For(cpu.Xlen, IsaExtensions.All);
        }

        /// <summary>
        /// Formats <paramref name="ir"/> as fetched at <paramref name="pc"/>.
        /// </summary>
        /// <param name="pc">
        /// Address of the instruction, used for branch and jump targets.
        /// </param>
        /// <param name="ir">
        /// The instruction word; a 16-bit C instruction is in the low half (bits 1:0 not 11).
        /// </param>
        /// <returns>
        /// The instruction text, or <c>? 0x</c> plus the word for an unknown encoding.
        /// </returns>
        public string DisassembleSingleInstruction(uint pc, uint ir)
        {
            if ((ir & 0x3u) != 0x3u)
            {
                ushort c = (ushort)ir;
                string? name = _table.DecodeCompressed(c, out uint expanded);
                OpcodeInfo? target = name == null ? null : _table.Decode(expanded);
                return target == null
                    ? "? 0x" + c.ToString("X4", CultureInfo.InvariantCulture)
                    : FormatAs(name!, pc, expanded, target);
            }
            OpcodeInfo? info = _table.Decode(ir);
            return info == null
                ? "? 0x" + ir.ToString("X8", CultureInfo.InvariantCulture)
                : Format(pc, ir, info);
        }

        /// <summary>
        /// Disassembles exactly one instruction at <paramref name="address"/>, reading it with
        /// <see cref="CpuBase.ReadCodeByteForDebugger"/>.
        /// </summary>
        /// <param name="address">
        /// Address of the instruction.
        /// </param>
        /// <returns>
        /// The instruction text.
        /// </returns>
        public override string DisassembleSingleInstruction(uint address)
        {
            return DisassembleSingleInstruction(address, ReadInstruction(address));
        }

        /// <inheritdoc/>
        public override string GetMnemonicOnly(uint address)
        {
            // RISC-V formatting emits "mnemonic operands" with no leading prefix token, so the
            // first whitespace-delimited token is the bare mnemonic (e.g. "add", "jal").
            return ExtractMnemonic(DisassembleSingleInstruction(address));
        }

        /// <summary>
        /// Formats an instruction already found in the table.
        /// </summary>
        /// <param name="pc">
        /// Address of the instruction.
        /// </param>
        /// <param name="ir">
        /// The instruction word.
        /// </param>
        /// <param name="info">
        /// The instruction <paramref name="ir"/> decodes to.
        /// </param>
        /// <returns>
        /// The instruction text.
        /// </returns>
        public string Format(uint pc, uint ir, OpcodeInfo info) => FormatAs(info.Mnemonic, pc, ir, info);

        /// <summary>
        /// Disassembles the memory range from <paramref name="startAddress"/> up to, not including,
        /// <paramref name="endAddress"/>, reading through the CPU's bus.
        /// </summary>
        /// <param name="startAddress">
        /// First address.
        /// </param>
        /// <param name="endAddress">
        /// End address, exclusive.
        /// </param>
        /// <returns>
        /// One line per instruction, keyed by address.
        /// </returns>
        public override Dictionary<uint, string> Disassemble(uint startAddress, uint endAddress)
        {
            Dictionary<uint, string> result = new Dictionary<uint, string>();
            uint pc = startAddress;
            while (pc < endAddress)
            {
                uint ir = ReadInstruction(pc);
                result[pc] = DisassembleSingleInstruction(pc, ir);
                uint here = pc;
                pc += (ir & 0x3u) == 0x3u ? 4u : 2u;

                // At the top of the address space the sum starts again at 0, which is below any end address.
                if (pc < here) break;
            }
            return result;
        }

        // The operands of info, printed under the given name (the c.* name for a C instruction).
        private string FormatAs(string mnemonic, uint pc, uint ir, OpcodeInfo info)
        {
            StringBuilder sb = new StringBuilder(40);
            sb.Append(mnemonic);
            switch (info.Format)
            {
                case OpcodeFormat.R:
                    sb.Append(' ').Append(RegName(Rd(ir))).Append(", ")
                      .Append(RegName(Rs1(ir))).Append(", ").Append(RegName(Rs2(ir)));
                    break;
                case OpcodeFormat.I:
                    sb.Append(' ').Append(RegName(Rd(ir))).Append(", ")
                      .Append(RegName(Rs1(ir))).Append(", ").Append(ImmI(ir).ToString(CultureInfo.InvariantCulture));
                    break;
                case OpcodeFormat.Shift:
                    sb.Append(' ').Append(RegName(Rd(ir))).Append(", ")
                      .Append(RegName(Rs1(ir))).Append(", ").Append(Shamt(ir).ToString(CultureInfo.InvariantCulture));
                    break;
                case OpcodeFormat.Load:
                    sb.Append(' ').Append(RegName(Rd(ir))).Append(", ")
                      .Append(ImmI(ir).ToString(CultureInfo.InvariantCulture)).Append('(').Append(RegName(Rs1(ir))).Append(')');
                    break;
                case OpcodeFormat.Store:
                    sb.Append(' ').Append(RegName(Rs2(ir))).Append(", ")
                      .Append(ImmS(ir).ToString(CultureInfo.InvariantCulture)).Append('(').Append(RegName(Rs1(ir))).Append(')');
                    break;
                case OpcodeFormat.Branch:
                    sb.Append(' ').Append(RegName(Rs1(ir))).Append(", ").Append(RegName(Rs2(ir)))
                      .Append(", 0x").Append(((uint)((int)pc + ImmB(ir))).ToString("X8", CultureInfo.InvariantCulture));
                    break;
                case OpcodeFormat.Jal:
                    sb.Append(' ').Append(RegName(Rd(ir))).Append(", 0x")
                      .Append(((uint)((int)pc + ImmJ(ir))).ToString("X8", CultureInfo.InvariantCulture));
                    break;
                case OpcodeFormat.Jalr:
                    sb.Append(' ').Append(RegName(Rd(ir))).Append(", ")
                      .Append(ImmI(ir).ToString(CultureInfo.InvariantCulture)).Append('(').Append(RegName(Rs1(ir))).Append(')');
                    break;
                case OpcodeFormat.U:
                    sb.Append(' ').Append(RegName(Rd(ir))).Append(", 0x")
                      .Append((ir >> 12).ToString("X", CultureInfo.InvariantCulture));
                    break;
                case OpcodeFormat.Csr:
                    sb.Append(' ').Append(RegName(Rd(ir))).Append(", ")
                      .Append(CsrName(CsrAddr(ir))).Append(", ").Append(RegName(Rs1(ir)));
                    break;
                case OpcodeFormat.CsrI:
                    sb.Append(' ').Append(RegName(Rd(ir))).Append(", ")
                      .Append(CsrName(CsrAddr(ir))).Append(", ").Append(Rs1(ir).ToString(CultureInfo.InvariantCulture));
                    break;
                case OpcodeFormat.Unary:
                    sb.Append(' ').Append(RegName(Rd(ir))).Append(", ").Append(RegName(Rs1(ir)));
                    break;
                case OpcodeFormat.LoadReserved:
                    sb.Append(AqRl(ir)).Append(' ').Append(RegName(Rd(ir))).Append(", (").Append(RegName(Rs1(ir))).Append(')');
                    break;
                case OpcodeFormat.Rs1Rs2:
                    sb.Append(' ').Append(RegName(Rs1(ir))).Append(", ").Append(RegName(Rs2(ir)));
                    break;
                case OpcodeFormat.Atomic:
                    sb.Append(AqRl(ir)).Append(' ').Append(RegName(Rd(ir))).Append(", ")
                      .Append(RegName(Rs2(ir))).Append(", (").Append(RegName(Rs1(ir))).Append(')');
                    break;
                case OpcodeFormat.FLoad:
                    sb.Append(' ').Append(FRegName(Rd(ir))).Append(", ")
                      .Append(ImmI(ir).ToString(CultureInfo.InvariantCulture)).Append('(').Append(RegName(Rs1(ir))).Append(')');
                    break;
                case OpcodeFormat.FStore:
                    sb.Append(' ').Append(FRegName(Rs2(ir))).Append(", ")
                      .Append(ImmS(ir).ToString(CultureInfo.InvariantCulture)).Append('(').Append(RegName(Rs1(ir))).Append(')');
                    break;
                case OpcodeFormat.FR:
                    sb.Append(' ').Append(FRegName(Rd(ir))).Append(", ")
                      .Append(FRegName(Rs1(ir))).Append(", ").Append(FRegName(Rs2(ir)));
                    AppendRm(sb, ir, info);
                    break;
                case OpcodeFormat.FR4:
                    sb.Append(' ').Append(FRegName(Rd(ir))).Append(", ").Append(FRegName(Rs1(ir))).Append(", ")
                      .Append(FRegName(Rs2(ir))).Append(", ").Append(FRegName(Rs3(ir)));
                    AppendRm(sb, ir, info);
                    break;
                case OpcodeFormat.F2:
                    sb.Append(' ').Append(FRegName(Rd(ir))).Append(", ").Append(FRegName(Rs1(ir)));
                    AppendRm(sb, ir, info);
                    break;
                case OpcodeFormat.FCmp:
                    sb.Append(' ').Append(RegName(Rd(ir))).Append(", ")
                      .Append(FRegName(Rs1(ir))).Append(", ").Append(FRegName(Rs2(ir)));
                    break;
                case OpcodeFormat.FToX:
                    sb.Append(' ').Append(RegName(Rd(ir))).Append(", ").Append(FRegName(Rs1(ir)));
                    AppendRm(sb, ir, info);
                    break;
                case OpcodeFormat.XToF:
                    sb.Append(' ').Append(FRegName(Rd(ir))).Append(", ").Append(RegName(Rs1(ir)));
                    AppendRm(sb, ir, info);
                    break;
                default:
                    // OpcodeFormat.None: mnemonic only.
                    break;
            }
            return sb.ToString();
        }

        // One instruction as a fetch would see it now, read without any effect: the first 16-bit parcel, and the second only when the
        // first says the instruction is 32 bits long.
        private uint ReadInstruction(uint address)
        {
            uint low = _cpu.ReadCode16ForDebugger(address);
            return (low & 0x3u) == 0x3u ? low | ((uint)_cpu.ReadCode16ForDebugger(address + 2) << 16) : low;
        }

        private static string CsrName(int addr) => addr switch
        {
            CSRFile.SSTATUS => "sstatus",
            CSRFile.SIE => "sie",
            CSRFile.STVEC => "stvec",
            CSRFile.SCOUNTEREN => "scounteren",
            CSRFile.SSCRATCH => "sscratch",
            CSRFile.SEPC => "sepc",
            CSRFile.SCAUSE => "scause",
            CSRFile.STVAL => "stval",
            CSRFile.SIP => "sip",
            CSRFile.SATP => "satp",
            CSRFile.MEDELEG => "medeleg",
            CSRFile.MIDELEG => "mideleg",
            CSRFile.FFLAGS => "fflags",
            CSRFile.FRM => "frm",
            CSRFile.FCSR => "fcsr",
            CSRFile.MSTATUS => "mstatus",
            CSRFile.MISA => "misa",
            CSRFile.MIE => "mie",
            CSRFile.MTVEC => "mtvec",
            CSRFile.MSCRATCH => "mscratch",
            CSRFile.MEPC => "mepc",
            CSRFile.MCAUSE => "mcause",
            CSRFile.MTVAL => "mtval",
            CSRFile.MIP => "mip",
            CSRFile.MHARTID => "mhartid",
            CSRFile.MVENDORID => "mvendorid",
            CSRFile.MARCHID => "marchid",
            CSRFile.MIMPID => "mimpid",
            CSRFile.CYCLE => "cycle",
            CSRFile.TIME => "time",
            CSRFile.INSTRET => "instret",
            _ => "0x" + addr.ToString("X3", CultureInfo.InvariantCulture),
        };

        // The ordering suffix of an atomic: aq is bit 26, rl is bit 25.
        private static string AqRl(uint ir) => ((ir >> 25) & 0x3u) switch
        {
            0x2u => ".aq",
            0x1u => ".rl",
            0x3u => ".aqrl",
            _ => "",
        };

        // The rounding mode, when the encoding has an rm field (funct3 not fixed by the
        // pattern) and it is not dyn: dyn is the assembler's default and is not printed.
        private static void AppendRm(StringBuilder sb, uint ir, OpcodeInfo info)
        {
            if ((info.Mask & 0x7000u) != 0)
            {
                return;
            }
            int rm = Rm(ir);
            if (rm != 7)
            {
                sb.Append(", ").Append(RmNames[rm]);
            }
        }

        private string RegName(int idx) => _useAbiNames ? AbiNames[idx & 0x1F] : XNames[idx & 0x1F];

        private string FRegName(int idx) => _useAbiNames ? FAbiNames[idx & 0x1F] : FNames[idx & 0x1F];
    }
}
