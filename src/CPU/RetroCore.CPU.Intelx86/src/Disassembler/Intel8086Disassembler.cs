//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Intel 8086 Family User's Manual, October 1979 — Appendix A
//   Felix Cloutier mirror — https://www.felixcloutier.com/x86/index.html
//   Legacy semantic reference: Emulated.HW/Intel/CPU/IX86/DisAssembler.cs
//   (mnemonic strings, ModR/M EA brackets, byte ptr / word ptr disambiguation,
//   and segment-override formatting are lifted from the legacy where they
//   apply; 80286+ paths are dropped.)
//

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RetroCore.Abstractions;
using RetroCore.CPU.Base;
using RetroCore.CPU.Intelx86.Decode;
using RetroCore.CPU.Intelx86.Translation;

namespace RetroCore.CPU.Intelx86.Disassembler
{
    /// <summary>
    /// Intel 8086 / 8088 disassembler. Consumes <see cref="Cpu8086Decoder.Decode(ISystemBus, uint, bool, bool)"/>
    /// and formats the resulting <see cref="DecodedInstruction8086"/> as
    /// Intel-syntax text (destination first, source second). Drops the
    /// legacy disassembler's 80286 / 80386 / 80486 paths — only opcodes
    /// the 8086 / 8088 silicon can actually decode are formatted here.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Formatting conventions</b> (matching the legacy
    /// <c>Emulated.HW/Intel/CPU/IX86/DisAssembler.cs</c> where applicable):
    /// </para>
    /// <list type="bullet">
    ///   <item><description>Mnemonics are lowercase (legacy uses lowercase throughout).</description></item>
    ///   <item><description>Memory operands are wrapped in <c>[...]</c>; size-prefix <c>byte ptr</c> / <c>word ptr</c> is emitted for ambiguous immediates (e.g., <c>mov byte ptr [bx], 5</c>).</description></item>
    ///   <item><description>Segment overrides render before the bracket: <c>mov al, ds:[bx]</c>.</description></item>
    ///   <item><description>Relative jumps render as absolute hexadecimal addresses (16-bit wrap honoured): <c>jmp 0x1234</c>.</description></item>
    ///   <item><description>Hexadecimal immediates use the legacy <c>NNh</c> suffix style.</description></item>
    ///   <item><description><c>REP</c> / <c>REPNE</c> prefixes are emitted before string mnemonics; <c>LOCK</c> prefixes precede everything.</description></item>
    /// </list>
    /// <para>
    /// <b>Why a fresh implementation instead of a textual port.</b> The
    /// legacy disassembler is built on the legacy <c>CpuContext</c> /
    /// <c>InstructionSet</c> framework which the new NuGet ecosystem
    /// deliberately deleted (per <c>nuget_cpu_construction_pattern.md</c>);
    /// porting it textually is structurally impossible. The shape used here
    /// mirrors the RV32I disassembler at
    /// <c>src/CPU/RetroCore.CPU.RiscV/src/CpuRiscVDisassembler.cs</c>
    /// — share the decoder with execute, render off the structured payload.
    /// Mnemonic strings and operand format choices come from the legacy.
    /// </para>
    /// </remarks>
    public sealed class Intel8086Disassembler : DisassemblerBase
    {
        // ── Register-name tables (lowercase, legacy convention) ─────────

        private static readonly string[] Reg8Names =
        {
            "al", "cl", "dl", "bl", "ah", "ch", "dh", "bh",
        };

        private static readonly string[] Reg16Names =
        {
            "ax", "cx", "dx", "bx", "sp", "bp", "si", "di",
        };

        /// <summary>80386+ GPR-32 names emitted when a <c>0x66</c> operand-size override widens a <see cref="OperandKind8086.Reg16"/> slot, or when a <see cref="OperandKind8086.Reg32"/> slot appears directly. Index order matches Intel SDM Vol 2 Table 2-1 (0=EAX, 1=ECX, 2=EDX, 3=EBX, 4=ESP, 5=EBP, 6=ESI, 7=EDI) and the Reg16 table above (i.e. AX → EAX, BX → EBX, etc.).</summary>
        private static readonly string[] Reg32Names =
        {
            "eax", "ecx", "edx", "ebx", "esp", "ebp", "esi", "edi",
        };

        /// <summary>Segment register names in encoding order (the ModR/M reg field of MOV Sreg and the prefix index): ES, CS, SS, DS, then the 80386's FS and GS.</summary>
        private static readonly string[] SegNames =
        {
            "es", "cs", "ss", "ds", "fs", "gs", "?", "?",
        };

        /// <summary>The four canonical ModR/M memory base+index strings (rm=0..7), used when emitting <c>[bx+si]</c> etc. Empty for rm=6 mod=0 (handled inline as <c>[disp16]</c>).</summary>
        private static readonly string[] EaBases =
        {
            "bx+si", "bx+di", "bp+si", "bp+di",
            "si",    "di",    "bp",    "bx",
        };

        private readonly Cpu8086 _cpu;
        private readonly Intel8086Registers _regs;
        private readonly ISystemBus _bus;

        /// <summary>Construct the disassembler bound to its CPU, register file, and bus. References are required — no null-tolerant initialisation.</summary>
        public Intel8086Disassembler(Cpu8086 cpu, Intel8086Registers regs, ISystemBus bus)
        {
            _cpu = cpu;
            _regs = regs;
            _bus = bus;
        }

        /// <summary>
        /// Disassemble every instruction in <c>[startAddress, endAddress)</c>
        /// linear-address range, advancing by each decode's reported length.
        /// </summary>
        public override Dictionary<uint, string> Disassemble(uint startAddress, uint endAddress)
        {
            var dict = new Dictionary<uint, string>();
            uint addr = startAddress;
            while (addr < endAddress)
            {
                uint here = addr;
                DecodedInstruction8086 d = DecodeAt(addr);
                dict[addr] = Format(addr, in d);
                if (d.Length == 0)
                {
                    // Defensive — should never happen (every decode advances at least one byte).
                    addr++;
                }
                else
                {
                    addr += d.Length;
                }

                // At the top of the address space the sum starts again at 0, which is below any end address.
                if (addr < here) break;
            }
            return dict;
        }

        /// <summary>Disassemble exactly one instruction at <paramref name="address"/>.</summary>
        public override string DisassembleSingleInstruction(uint address)
        {
            DecodedInstruction8086 d = DecodeAt(address);
            return Format(address, in d);
        }

        /// <summary>The longest x86 instruction the processor accepts is 15 bytes (i486 Programmer's Reference Manual 1990: a longer one raises #GP).</summary>
        public override int MaxInstructionLength => 15;

        /// <summary>
        /// True when the code the CPU runs now is 32-bit: protected mode on an 80386 or later
        /// with the D bit of the cached CS descriptor set. The same test the execution core
        /// makes at the start of every instruction (<c>Cpu8086.ExecuteOne</c>, CsAccess bit
        /// 10); the 0x66 / 0x67 prefixes then select the other size.
        /// </summary>
        public bool CodeIs32Bit
        {
            get
            {
                ref CpuState8086 s = ref _regs.State;
                return s.Pmode && _cpu.Level >= CpuLevel.Intel80386 && ((s.CsAccess >> 8) & 0x04) != 0;
            }
        }

        /// <summary>
        /// Decode the instruction at the LINEAR address <paramref name="address"/> the way
        /// the CPU would run it now: the current code segment's default size, this CPU's
        /// opcode map, and with paging on, the bytes the page tables map the address to
        /// (read without any effect on the machine; see <see cref="CodeBytes"/>).
        /// </summary>
        /// <param name="address">Linear address of the first byte.</param>
        /// <returns>The decoded instruction.</returns>
        private DecodedInstruction8086 DecodeAt(uint address)
        {
            ProtectedModeSegmenter? pager = _cpu.ProtectedSegmenter;
            return Cpu8086Decoder.Decode(new CodeBytes(_bus, pager), address, CodeIs32Bit, _cpu.Level >= CpuLevel.Intel80186);
        }

        /// <inheritdoc/>
        public override string GetMnemonicOnly(uint address)
        {
            // The formatted line may carry LOCK/REP prefixes ahead of the mnemonic, so
            // we go straight to the decoded mnemonic rather than tokenising the text.
            DecodedInstruction8086 d = DecodeAt(address);
            return d.Mnemonic == Mnemonic8086.Invalid ? "db" : MnemonicName(in d);
        }

        /// <summary>
        /// Format a pre-decoded instruction at linear address <paramref name="pc"/>.
        /// Exposed so tooling that has already invoked
        /// <see cref="Cpu8086Decoder.Decode(ISystemBus, uint, bool, bool)"/> directly (tests, listing
        /// pipelines) shares the same formatter without redundant decode.
        /// </summary>
        public string Format(uint pc, in DecodedInstruction8086 d)
        {
            var sb = new StringBuilder(48);

            // Prefixes — LOCK first, then REP/REPNE per Intel manual ordering.
            if (d.LockPrefix)
            {
                sb.Append("lock ");
            }
            if (d.RepPrefix == 0xF3)
            {
                sb.Append("rep ");
            }
            else if (d.RepPrefix == 0xF2)
            {
                sb.Append("repne ");
            }

            if (d.Mnemonic == Mnemonic8086.Invalid)
            {
                sb.Append("db 0x").Append(d.Opcode.ToString("X2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }

            // x87 (D8-DF): the FPU mnemonic and operands (BUGS.md, "x87 instructions show as esc").
            if (d.Mnemonic == Mnemonic8086.Esc && FormatX87(sb, in d))
            {
                return sb.ToString();
            }

            sb.Append(MnemonicName(in d));

            // Emit operands when present.
            if (d.Op1Kind != OperandKind8086.None)
            {
                sb.Append(' ');
                FormatOperand(sb, pc, in d, d.Op1Kind, isFirst: true);
                if (d.Op2Kind != OperandKind8086.None)
                {
                    sb.Append(", ");
                    FormatOperand(sb, pc, in d, d.Op2Kind, isFirst: false);
                }
            }

            // Phase B-3: SHLD/SHRD are three-operand. The decoder pins Op1=
            // r/m, Op2=r, and stores the third operand in d.Imm. Imm==0xFFFF
            // is the CL-variant sentinel (so we render "cl" instead of a hex
            // literal); any other value is a real imm8 count.
            if (d.Mnemonic == Mnemonic8086.Shld || d.Mnemonic == Mnemonic8086.Shrd)
            {
                sb.Append(", ");
                if (d.Imm == 0xFFFF)
                {
                    sb.Append("cl");
                }
                else
                {
                    AppendHexByte(sb, (byte)d.Imm);
                }
            }
            // Phase B-12: 80186+ three-operand IMUL imm forms (0x69 imm16, 0x6B imm8).
            // The two-operand 0x0F 0xAF and one-operand 0xF6/F7 /5 forms reuse the
            // Imul mnemonic but with different opcode bytes — only 0x69 / 0x6B emit
            // the imm operand.
            else if (d.Mnemonic == Mnemonic8086.Imul && (d.Opcode == 0x69 || d.Opcode == 0x6B))
            {
                sb.Append(", ");
                if (d.OperandSizeOverride)
                {
                    // 32-bit operand size: 0x69 carries an imm32; 0x6B's imm8 is
                    // sign-extended to 32 bits (the decoder stored it sign-extended to 16).
                    AppendHexDword(sb, d.Opcode == 0x69 ? d.Imm : (uint)(int)(short)(ushort)d.Imm);
                }
                else if (d.Opcode == 0x69)
                {
                    AppendHexWord(sb, (ushort)d.Imm);
                }
                else
                {
                    // 0x6B's imm8 is sign-extended; render as a 16-bit hex
                    // (the decoder already sign-extended into d.Imm).
                    AppendHexWord(sb, (ushort)d.Imm);
                }
            }
            // ENTER imm16, imm8: frame size in Imm, nesting level in FarSegment.
            else if (d.Mnemonic == Mnemonic8086.Enter)
            {
                sb.Append(' ');
                AppendHexWord(sb, (ushort)d.Imm);
                sb.Append(", ");
                AppendHexByte(sb, (byte)d.FarSegment);
            }

            return sb.ToString();
        }

        // ── Mnemonic lookup ──────────────────────────────────────────────

        /// <summary>
        /// The mnemonic text for <paramref name="d"/>, with the 32-bit spelling where the
        /// operand or address size changes the name (i486 Programmer's Reference Manual:
        /// MOVSD, CWDE, CDQ, PUSHAD, PUSHFD, IRETD, JECXZ, ...).
        /// </summary>
        /// <param name="d">The decoded instruction.</param>
        /// <returns>The lowercase mnemonic.</returns>
        private static string MnemonicName(in DecodedInstruction8086 d)
        {
            if (d.OperandSizeOverride)
            {
                switch (d.Mnemonic)
                {
                    case Mnemonic8086.Movsw: return "movsd";
                    case Mnemonic8086.Cmpsw: return "cmpsd";
                    case Mnemonic8086.Stosw: return "stosd";
                    case Mnemonic8086.Lodsw: return "lodsd";
                    case Mnemonic8086.Scasw: return "scasd";
                    case Mnemonic8086.Insw: return "insd";
                    case Mnemonic8086.Outsw: return "outsd";
                    case Mnemonic8086.Cbw: return "cwde";
                    case Mnemonic8086.Cwd: return "cdq";
                    case Mnemonic8086.Pusha: return "pushad";
                    case Mnemonic8086.Popa: return "popad";
                    case Mnemonic8086.Pushf: return "pushfd";
                    case Mnemonic8086.Popf: return "popfd";
                    case Mnemonic8086.Iret: return "iretd";
                }
            }
            // JCXZ tests CX or ECX by the ADDRESS size (i486 PRM "Jcc": "JECXZ ... when the
            // address-size attribute is 32").
            if (d.AddressSizeOverride && d.Mnemonic == Mnemonic8086.Jcxz)
            {
                return "jecxz";
            }
            return MnemonicName(d.Mnemonic);
        }

        /// <summary>Map a <see cref="Mnemonic8086"/> to its lowercase Intel-syntax text. The legacy file's mnemonic strings dictate the spelling.</summary>
        private static string MnemonicName(Mnemonic8086 m) => m switch
        {
            Mnemonic8086.Aaa => "aaa",
            Mnemonic8086.Aad => "aad",
            Mnemonic8086.Aam => "aam",
            Mnemonic8086.Aas => "aas",
            Mnemonic8086.Adc => "adc",
            Mnemonic8086.Add => "add",
            Mnemonic8086.And => "and",
            Mnemonic8086.Call => "call",
            Mnemonic8086.CallFar => "call far",
            Mnemonic8086.Cbw => "cbw",
            Mnemonic8086.Clc => "clc",
            Mnemonic8086.Cld => "cld",
            Mnemonic8086.Cli => "cli",
            Mnemonic8086.Cmc => "cmc",
            Mnemonic8086.Cmp => "cmp",
            Mnemonic8086.Cmpsb => "cmpsb",
            Mnemonic8086.Cmpsw => "cmpsw",
            Mnemonic8086.Cwd => "cwd",
            Mnemonic8086.Daa => "daa",
            Mnemonic8086.Das => "das",
            Mnemonic8086.Dec => "dec",
            Mnemonic8086.Div => "div",
            Mnemonic8086.Esc => "esc",
            Mnemonic8086.Hlt => "hlt",
            Mnemonic8086.Idiv => "idiv",
            Mnemonic8086.Imul => "imul",
            Mnemonic8086.In => "in",
            Mnemonic8086.Inc => "inc",
            Mnemonic8086.Int => "int",
            Mnemonic8086.Int3 => "int3",
            Mnemonic8086.Into => "into",
            Mnemonic8086.Iret => "iret",
            Mnemonic8086.Ja => "ja",
            Mnemonic8086.Jae => "jae",
            Mnemonic8086.Jb => "jb",
            Mnemonic8086.Jbe => "jbe",
            Mnemonic8086.Jcxz => "jcxz",
            Mnemonic8086.Je => "je",
            Mnemonic8086.Jg => "jg",
            Mnemonic8086.Jge => "jge",
            Mnemonic8086.Jl => "jl",
            Mnemonic8086.Jle => "jle",
            Mnemonic8086.Jmp => "jmp",
            Mnemonic8086.JmpFar => "jmp far",
            Mnemonic8086.Jne => "jne",
            Mnemonic8086.Jno => "jno",
            Mnemonic8086.Jnp => "jnp",
            Mnemonic8086.Jns => "jns",
            Mnemonic8086.Jo => "jo",
            Mnemonic8086.Jp => "jp",
            Mnemonic8086.Js => "js",
            Mnemonic8086.Lahf => "lahf",
            Mnemonic8086.Lds => "lds",
            Mnemonic8086.Lea => "lea",
            Mnemonic8086.Les => "les",
            Mnemonic8086.Lodsb => "lodsb",
            Mnemonic8086.Lodsw => "lodsw",
            Mnemonic8086.Loop => "loop",
            Mnemonic8086.Loope => "loope",
            Mnemonic8086.Loopne => "loopne",
            Mnemonic8086.Mov => "mov",
            Mnemonic8086.Movsb => "movsb",
            Mnemonic8086.Movsw => "movsw",
            Mnemonic8086.Mul => "mul",
            Mnemonic8086.Neg => "neg",
            Mnemonic8086.Nop => "nop",
            Mnemonic8086.Not => "not",
            Mnemonic8086.Or => "or",
            Mnemonic8086.Out => "out",
            Mnemonic8086.Pop => "pop",
            Mnemonic8086.Popf => "popf",
            Mnemonic8086.Push => "push",
            Mnemonic8086.Pushf => "pushf",
            Mnemonic8086.Rcl => "rcl",
            Mnemonic8086.Rcr => "rcr",
            Mnemonic8086.Rep => "rep",
            Mnemonic8086.Repne => "repne",
            Mnemonic8086.Ret => "ret",
            Mnemonic8086.RetFar => "retf",
            Mnemonic8086.Rol => "rol",
            Mnemonic8086.Ror => "ror",
            Mnemonic8086.Sahf => "sahf",
            Mnemonic8086.Sar => "sar",
            Mnemonic8086.Sbb => "sbb",
            Mnemonic8086.Scasb => "scasb",
            Mnemonic8086.Scasw => "scasw",
            Mnemonic8086.Shl => "shl",
            Mnemonic8086.Shr => "shr",
            Mnemonic8086.Stc => "stc",
            Mnemonic8086.Std => "std",
            Mnemonic8086.Sti => "sti",
            Mnemonic8086.Stosb => "stosb",
            Mnemonic8086.Stosw => "stosw",
            Mnemonic8086.Sub => "sub",
            Mnemonic8086.Test => "test",
            Mnemonic8086.Wait => "wait",
            Mnemonic8086.Xchg => "xchg",
            Mnemonic8086.Xlat => "xlat",
            Mnemonic8086.Xor => "xor",
            // ── 80386+ — Phase B-1 (2026-05-18) ──────────────────────
            Mnemonic8086.Movsx => "movsx",
            Mnemonic8086.Movzx => "movzx",
            // ── 80386+ — Phase B-3 (2026-05-18) ──────────────────────
            Mnemonic8086.Bt => "bt",
            Mnemonic8086.Bts => "bts",
            Mnemonic8086.Btr => "btr",
            Mnemonic8086.Btc => "btc",
            Mnemonic8086.Bsf => "bsf",
            Mnemonic8086.Bsr => "bsr",
            Mnemonic8086.Shld => "shld",
            Mnemonic8086.Shrd => "shrd",
            Mnemonic8086.Seta => "seta",
            Mnemonic8086.Setae => "setae",
            Mnemonic8086.Setb => "setb",
            Mnemonic8086.Setbe => "setbe",
            Mnemonic8086.Sete => "sete",
            Mnemonic8086.Setg => "setg",
            Mnemonic8086.Setge => "setge",
            Mnemonic8086.Setl => "setl",
            Mnemonic8086.Setle => "setle",
            Mnemonic8086.Setne => "setne",
            Mnemonic8086.Setno => "setno",
            Mnemonic8086.Setnp => "setnp",
            Mnemonic8086.Setns => "setns",
            Mnemonic8086.Seto => "seto",
            Mnemonic8086.Setp => "setp",
            Mnemonic8086.Sets => "sets",
            // ── 80286+ (descriptor-table ops) ─────────────────────────
            Mnemonic8086.Sldt => "sldt",
            Mnemonic8086.Str => "str",
            Mnemonic8086.Lldt => "lldt",
            Mnemonic8086.Ltr => "ltr",
            Mnemonic8086.Verr => "verr",
            Mnemonic8086.Verw => "verw",
            // ── 80286+ Group 7 — Phase B-5 (2026-05-18) ──────────────
            Mnemonic8086.Sgdt => "sgdt",
            Mnemonic8086.Sidt => "sidt",
            Mnemonic8086.Lgdt => "lgdt",
            Mnemonic8086.Lidt => "lidt",
            Mnemonic8086.Smsw => "smsw",
            Mnemonic8086.Lmsw => "lmsw",
            // ── 80286 cleanup — Phase B-10 (2026-05-18) ──────────────
            Mnemonic8086.Lar => "lar",
            Mnemonic8086.Lsl => "lsl",
            Mnemonic8086.Clts => "clts",
            Mnemonic8086.Arpl => "arpl",
            Mnemonic8086.Icebp => "icebp",
            Mnemonic8086.Loadall => "loadall",
            // ── 80186+ Primary disasm gap closeout — Phase B-12 ─────
            Mnemonic8086.Pusha => "pusha",
            Mnemonic8086.Popa => "popa",
            Mnemonic8086.Bound => "bound",
            Mnemonic8086.Insb => "insb",
            Mnemonic8086.Insw => "insw",
            Mnemonic8086.Outsb => "outsb",
            Mnemonic8086.Outsw => "outsw",
            // ── 80486+ ────────────────────────────────────────────────
            Mnemonic8086.Cpuid => "cpuid",
            Mnemonic8086.Bswap => "bswap",
            Mnemonic8086.Cmpxchg => "cmpxchg",
            Mnemonic8086.Xadd => "xadd",
            Mnemonic8086.Invd => "invd",
            Mnemonic8086.Wbinvd => "wbinvd",
            Mnemonic8086.Invlpg => "invlpg",
            // ── 80386+ segment loads — Phase B-8 (2026-05-18) ────────
            Mnemonic8086.Lfs => "lfs",
            Mnemonic8086.Lgs => "lgs",
            Mnemonic8086.Lss => "lss",
            // ── 80186+ procedure frame ───────────────────────────────
            Mnemonic8086.Enter => "enter",
            Mnemonic8086.Leave => "leave",
            _ => "?",
        };

        // ── Operand formatting ───────────────────────────────────────────

        private void FormatOperand(StringBuilder sb, uint pc, in DecodedInstruction8086 d, OperandKind8086 kind, bool isFirst)
        {
            switch (kind)
            {
                case OperandKind8086.Reg8:
                    sb.Append(Reg8Names[d.RegIndex & 0x7]);
                    break;
                case OperandKind8086.Reg32:
                    sb.Append(Reg32Names[d.RegIndex & 0x7]);
                    break;
                case OperandKind8086.ControlReg:
                    // Decoder packs the CRn/DRn/TRn selector into FarSegment
                    // because the standard RegIndex slot is needed for the
                    // paired GPR (rm field) in the same instruction. See the
                    // 0x0F 0x20..0x26 branch in Cpu8086Decoder.cs.
                    sb.Append("cr").Append((d.FarSegment & 0x7).ToString(CultureInfo.InvariantCulture));
                    break;
                case OperandKind8086.DebugReg:
                    sb.Append("dr").Append((d.FarSegment & 0x7).ToString(CultureInfo.InvariantCulture));
                    break;
                case OperandKind8086.TestReg:
                    sb.Append("tr").Append((d.FarSegment & 0x7).ToString(CultureInfo.InvariantCulture));
                    break;
                case OperandKind8086.Reg16:
                    // Under 0x66 operand-size override (80386+), the silicon executes the
                    // encoded register slot as a 32-bit GPR. Render that intent so debugger
                    // output matches what the chip actually accesses.
                    sb.Append(d.OperandSizeOverride ? Reg32Names[d.RegIndex & 0x7] : Reg16Names[d.RegIndex & 0x7]);
                    break;
                case OperandKind8086.Seg:
                    // reg field 0..5 = ES CS SS DS FS GS (80386 adds FS / GS at 4 and 5).
                    sb.Append(SegNames[d.RegIndex & 0x7]);
                    break;
                case OperandKind8086.Imm8:
                    AppendHexByte(sb, (byte)d.Imm);
                    break;
                case OperandKind8086.Imm16:
                    AppendHexWord(sb, (ushort)d.Imm);
                    break;
                case OperandKind8086.Imm32:
                    // 80386+ 32-bit immediate — emitted when 0x66 operand-size override
                    // widens an Imm16 slot. Decoder reads four bytes and stores them
                    // in the (now uint) Imm field.
                    AppendHexDword(sb, d.Imm);
                    break;
                case OperandKind8086.Imm8Sx:
                    // Sign-extended 8-bit immediate — render as the resulting word, or the
                    // resulting dword under a 32-bit operand size (83 /n ib, 6A ib).
                    if (d.OperandSizeOverride)
                    {
                        AppendHexDword(sb, (uint)(int)(short)(ushort)d.Imm);
                    }
                    else
                    {
                        AppendHexWord(sb, (ushort)d.Imm);
                    }
                    break;
                case OperandKind8086.Imm8Sx32:
                    // Sign-extended 8-bit immediate widened to 32 bits (80186+ three-operand
                    // IMUL with 0x66 override). The decoder sign-extends to a 32-bit value
                    // before storing in Imm.
                    AppendHexDword(sb, d.Imm);
                    break;
                case OperandKind8086.ModRm8:
                    FormatModRm(sb, in d, isByte: true, ambiguousImmediate: NeedsSizePrefix(in d, isFirst));
                    break;
                case OperandKind8086.ModRm16 when (d.Mnemonic == Mnemonic8086.Movzx || d.Mnemonic == Mnemonic8086.Movsx) && !isFirst:
                    // MOVZX / MOVSX r32, r/m16: the source is 16 bits whatever the operand size.
                    FormatModRm(sb, in d, isByte: false, ambiguousImmediate: false, force16: true);
                    break;
                case OperandKind8086.ModRm16:
                case OperandKind8086.ModRm32:
                    // ModRm32 is an explicit signal for "32-bit operand at this slot";
                    // ModRm16 + OperandSizeOverride conveys the same intent. FormatModRm
                    // branches internally on d.OperandSizeOverride for register-direct
                    // operands (and on d.AddressSizeOverride for memory operands once
                    // 32-bit addressing-mode formatting lands in Step 6).
                    FormatModRm(sb, in d, isByte: false, ambiguousImmediate: NeedsSizePrefix(in d, isFirst));
                    break;
                case OperandKind8086.Moffs8:
                    FormatMoffs(sb, in d, isByte: true);
                    break;
                case OperandKind8086.Moffs16:
                case OperandKind8086.Moffs32:
                    FormatMoffs(sb, in d, isByte: false);
                    break;
                case OperandKind8086.Rel8:
                case OperandKind8086.Rel16:
                    {
                        // The decoder stored target as instruction-relative
                        // offset from the START of the instruction. Combine
                        // with the absolute linear PC and mask to 16 bits so
                        // segment-relative wrap is honoured.
                        if (d.OperandSizeOverride)
                        {
                            // 32-bit operand size: EIP is 32 bits, so the target is not
                            // wrapped. The decoder stored (end + rel) in 16 bits; sign-extend.
                            uint abs32 = pc + (uint)(int)(short)(ushort)d.Imm;
                            sb.Append("0x").Append(abs32.ToString("X8", CultureInfo.InvariantCulture));
                            break;
                        }
                        ushort abs = (ushort)((pc + d.Imm) & 0xFFFF);
                        sb.Append("0x").Append(abs.ToString("X4", CultureInfo.InvariantCulture));
                        break;
                    }
                case OperandKind8086.Rel32:
                    {
                        // 80386+ near JMP/CALL under 0x66 override — 32-bit relative target.
                        uint abs32 = pc + d.Imm;
                        sb.Append("0x").Append(abs32.ToString("X8", CultureInfo.InvariantCulture));
                        break;
                    }
                case OperandKind8086.FarPtr:
                    // ptr16:16, or ptr16:32 under a 32-bit operand size.
                    sb.Append("0x").Append(d.FarSegment.ToString("X4", CultureInfo.InvariantCulture)).Append(':');
                    if (d.OperandSizeOverride)
                    {
                        AppendHexDword(sb, d.Imm);
                    }
                    else
                    {
                        sb.Append("0x").Append(((ushort)d.Imm).ToString("X4", CultureInfo.InvariantCulture));
                    }
                    break;
                case OperandKind8086.AL: sb.Append("al"); break;
                // Implicit AX widens to EAX under 0x66 operand-size override
                // (e.g., ADD EAX, imm32 / MOV EAX, moffs32 / IN/OUT use AX
                // unconditionally — 0x66 doesn't affect port I/O width, but
                // the accumulator-immediate forms ADD/SUB/etc. and the moffs
                // MOV forms DO widen).
                case OperandKind8086.AX: sb.Append(d.OperandSizeOverride ? "eax" : "ax"); break;
                // DX is the port register for variable-port IN/OUT — always 16-bit even on 80386+.
                case OperandKind8086.DX: sb.Append("dx"); break;
                case OperandKind8086.CL: sb.Append("cl"); break;
                case OperandKind8086.One: sb.Append('1'); break;
                case OperandKind8086.ES: sb.Append("es"); break;
                case OperandKind8086.CS: sb.Append("cs"); break;
                case OperandKind8086.SS: sb.Append("ss"); break;
                case OperandKind8086.DS: sb.Append("ds"); break;
                case OperandKind8086.FS: sb.Append("fs"); break;  // 80386+
                case OperandKind8086.GS: sb.Append("gs"); break;  // 80386+
                default:
                    sb.Append('?');
                    break;
            }
        }

        // x87 opcode map, from the i486 Programmer's Reference Manual (1990), the floating-point
        // instruction pages and the opcode map appendix (the 80387 set; the i486 has the same).
        // Memory forms, indexed [opcode - 0xD8][ModR/M reg]; null = not an instruction.
        private static readonly string?[][] X87Mem =
        {
            new string?[] { "fadd", "fmul", "fcom", "fcomp", "fsub", "fsubr", "fdiv", "fdivr" },
            new string?[] { "fld", null, "fst", "fstp", "fldenv", "fldcw", "fnstenv", "fnstcw" },
            new string?[] { "fiadd", "fimul", "ficom", "ficomp", "fisub", "fisubr", "fidiv", "fidivr" },
            new string?[] { "fild", null, "fist", "fistp", null, "fld", null, "fstp" },
            new string?[] { "fadd", "fmul", "fcom", "fcomp", "fsub", "fsubr", "fdiv", "fdivr" },
            new string?[] { "fld", null, "fst", "fstp", "frstor", null, "fnsave", "fnstsw" },
            new string?[] { "fiadd", "fimul", "ficom", "ficomp", "fisub", "fisubr", "fidiv", "fidivr" },
            new string?[] { "fild", null, "fist", "fistp", "fbld", "fild", "fbstp", "fistp" },
        };

        // Operand size word for the memory forms, same index; empty = no size word (environment / state areas).
        private static readonly string[][] X87MemSize =
        {
            new[] { "dword", "dword", "dword", "dword", "dword", "dword", "dword", "dword" },
            new[] { "dword", "", "dword", "dword", "", "word", "", "word" },
            new[] { "dword", "dword", "dword", "dword", "dword", "dword", "dword", "dword" },
            new[] { "dword", "", "dword", "dword", "", "tbyte", "", "tbyte" },
            new[] { "qword", "qword", "qword", "qword", "qword", "qword", "qword", "qword" },
            new[] { "qword", "", "qword", "qword", "", "", "", "word" },
            new[] { "word", "word", "word", "word", "word", "word", "word", "word" },
            new[] { "word", "", "word", "word", "tbyte", "qword", "tbyte", "qword" },
        };

        // D9 with mod = 11, reg 4..7: one instruction per rm (indexed [reg - 4][rm]).
        private static readonly string?[][] X87D9Ops =
        {
            new string?[] { "fchs", "fabs", null, null, "ftst", "fxam", null, null },
            new string?[] { "fld1", "fldl2t", "fldl2e", "fldpi", "fldlg2", "fldln2", "fldz", null },
            new string?[] { "f2xm1", "fyl2x", "fptan", "fpatan", "fxtract", "fprem1", "fdecstp", "fincstp" },
            new string?[] { "fprem", "fyl2xp1", "fsqrt", "fsincos", "frndint", "fscale", "fsin", "fcos" },
        };

        /// <summary>
        /// Write an x87 instruction (opcodes D8-DF). Returns false for an encoding that is not an
        /// instruction, which is then shown as <c>esc</c> with its operands.
        /// </summary>
        private bool FormatX87(StringBuilder sb, in DecodedInstruction8086 d)
        {
            int row = d.Opcode - 0xD8;
            ref readonly DecodedModRm m = ref d.ModRm;
            int reg = m.Reg & 7;
            int rm = m.Rm & 7;
            if (!m.IsRegister)
            {
                string? name = X87Mem[row][reg];
                if (name == null) return false;
                sb.Append(name).Append(' ');
                string size = X87MemSize[row][reg];
                if (size.Length != 0) sb.Append(size).Append(" ptr ");
                if (d.AddressSizeOverride) Format32BitMemoryOperand(sb, in d, in m);
                else FormatModRm(sb, in d, isByte: false, ambiguousImmediate: false, force16: true);
                return true;
            }

            string sti = "st(" + rm.ToString(CultureInfo.InvariantCulture) + ")";
            switch (d.Opcode)
            {
                case 0xD8:
                    if (reg == 2 || reg == 3) { sb.Append(reg == 2 ? "fcom " : "fcomp ").Append(sti); return true; }
                    sb.Append(X87Mem[0][reg]).Append(" st, ").Append(sti);
                    return true;
                case 0xD9:
                    if (reg == 0) { sb.Append("fld ").Append(sti); return true; }
                    if (reg == 1) { sb.Append("fxch ").Append(sti); return true; }
                    if (reg == 2 && rm == 0) { sb.Append("fnop"); return true; }
                    if (reg >= 4)
                    {
                        string? op = X87D9Ops[reg - 4][rm];
                        if (op == null) return false;
                        sb.Append(op);
                        return true;
                    }
                    return false;
                case 0xDA:
                    if (reg == 5 && rm == 1) { sb.Append("fucompp"); return true; }
                    return false;
                case 0xDB:
                    if (reg != 4) return false;
                    switch (rm)
                    {
                        case 0: sb.Append("feni"); return true;     // 8087 only; a no-op from the 80287 on
                        case 1: sb.Append("fdisi"); return true;    // 8087 only; a no-op from the 80287 on
                        case 2: sb.Append("fnclex"); return true;
                        case 3: sb.Append("fninit"); return true;
                        case 4: sb.Append("fsetpm"); return true;   // 80287; a no-op on the 80387
                        default: return false;
                    }
                case 0xDC:
                    // Destination st(i). DC E0+i is FSUBR st(i),st and DC E8+i is FSUB st(i),st
                    // (the reg field and the name swap here, as in the manual's table).
                    switch (reg)
                    {
                        case 0: sb.Append("fadd ").Append(sti).Append(", st"); return true;
                        case 1: sb.Append("fmul ").Append(sti).Append(", st"); return true;
                        case 4: sb.Append("fsubr ").Append(sti).Append(", st"); return true;
                        case 5: sb.Append("fsub ").Append(sti).Append(", st"); return true;
                        case 6: sb.Append("fdivr ").Append(sti).Append(", st"); return true;
                        case 7: sb.Append("fdiv ").Append(sti).Append(", st"); return true;
                        default: return false;
                    }
                case 0xDD:
                    switch (reg)
                    {
                        case 0: sb.Append("ffree ").Append(sti); return true;
                        case 2: sb.Append("fst ").Append(sti); return true;
                        case 3: sb.Append("fstp ").Append(sti); return true;
                        case 4: sb.Append("fucom ").Append(sti); return true;
                        case 5: sb.Append("fucomp ").Append(sti); return true;
                        default: return false;
                    }
                case 0xDE:
                    switch (reg)
                    {
                        case 0: sb.Append("faddp ").Append(sti).Append(", st"); return true;
                        case 1: sb.Append("fmulp ").Append(sti).Append(", st"); return true;
                        case 3: if (rm == 1) { sb.Append("fcompp"); return true; } return false;
                        case 4: sb.Append("fsubrp ").Append(sti).Append(", st"); return true;
                        case 5: sb.Append("fsubp ").Append(sti).Append(", st"); return true;
                        case 6: sb.Append("fdivrp ").Append(sti).Append(", st"); return true;
                        case 7: sb.Append("fdivp ").Append(sti).Append(", st"); return true;
                        default: return false;
                    }
                case 0xDF:
                    if (reg == 4 && rm == 0) { sb.Append("fnstsw ax"); return true; }
                    return false;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Decide whether to prefix a memory operand with <c>byte ptr</c> /
        /// <c>word ptr</c>. Required when the other operand is an immediate
        /// (the assembler cannot otherwise infer the size — legacy convention).
        /// </summary>
        private static bool NeedsSizePrefix(in DecodedInstruction8086 d, bool isFirstSlot)
        {
            // Only emit the size hint when the ModR/M side is memory (not register-direct).
            if (d.ModRm.IsRegister) return false;
            OperandKind8086 other = isFirstSlot ? d.Op2Kind : d.Op1Kind;
            // Immediate-on-the-other-side, or zero-operand unary forms (NOT/NEG/MUL/...)
            // need explicit sizing on real-mode 8086 disassembly per legacy.
            switch (other)
            {
                case OperandKind8086.Imm8:
                case OperandKind8086.Imm16:
                case OperandKind8086.Imm8Sx:
                case OperandKind8086.Imm32:
                case OperandKind8086.Imm8Sx32:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Format a ModR/M-resolved operand — register-direct, <c>[disp16]</c>, or <c>[base+index+disp]</c> with optional segment-override prefix and optional size hint.</summary>
        private void FormatModRm(StringBuilder sb, in DecodedInstruction8086 d, bool isByte, bool ambiguousImmediate, bool force16 = false)
        {
            ref readonly DecodedModRm m = ref d.ModRm;
            bool wide = d.OperandSizeOverride && !force16;

            if (m.IsRegister)
            {
                // Register-direct — same name tables as the standalone operand path.
                // With a 32-bit operand size (80386+) a non-byte ModR/M.rm slot
                // becomes a 32-bit GPR (EAX..EDI).
                if (isByte)
                    sb.Append(Reg8Names[m.Rm & 0x7]);
                else if (wide)
                    sb.Append(Reg32Names[m.Rm & 0x7]);
                else
                    sb.Append(Reg16Names[m.Rm & 0x7]);
                return;
            }

            if (ambiguousImmediate)
            {
                sb.Append(isByte ? "byte ptr " : (wide ? "dword ptr " : "word ptr "));
            }

            // Wave 4.5b item 5b (2026-05-18) — 32-bit addressing form when
            // the encoding had a 0x67 address-size override. The decoder
            // populated DecodedModRm.Sib + EffectiveAddress32 (which holds
            // the displacement value, not a resolved address — the
            // disassembler doesn't have register values).
            if (d.AddressSizeOverride)
            {
                Format32BitMemoryOperand(sb, in d, in m);
                return;
            }

            // Segment override: explicit prefix wins over the rm default.
            sb.Append(SegmentName(in d, in m)).Append(':').Append('[');

            // Special case: mod=0 + rm=6 → bare [disp16] (no base/index).
            if (m.Mod == 0 && m.Rm == 6)
            {
                AppendHexWord(sb, m.EffectiveAddress);
                sb.Append(']');
                return;
            }

            // Base + index combination.
            sb.Append(EaBases[m.Rm]);

            // Displacement, if any. mod=00 has no disp (except the special-case
            // handled above); mod=01 has signed 8-bit; mod=10 has signed 16-bit.
            if (m.Mod == 0b01)
            {
                sbyte d8 = (sbyte)m.EffectiveAddress;
                if (d8 >= 0)
                {
                    sb.Append('+').Append("0x").Append(((byte)d8).ToString("X2", CultureInfo.InvariantCulture));
                }
                else
                {
                    sb.Append('-').Append("0x").Append(((byte)(-d8)).ToString("X2", CultureInfo.InvariantCulture));
                }
            }
            else if (m.Mod == 0b10)
            {
                ushort d16 = m.EffectiveAddress;
                sb.Append('+');
                AppendHexWord(sb, d16);
            }

            sb.Append(']');
        }

        /// <summary>80386 32-bit memory-addressing-mode renderer. Emits forms like <c>ds:[ebx+esi*4+0x12345678]</c> from the decoded SIB byte + disp32 the decoder produced.</summary>
        private void Format32BitMemoryOperand(StringBuilder sb, in DecodedInstruction8086 d, in DecodedModRm m)
        {
            sb.Append(SegmentName32(in d, in m)).Append(':').Append('[');

            // [disp32] direct addressing — RM=5 + MOD=0 OR SIB.base=5 + MOD=0
            // both produce a "no base" encoding. EffectiveAddress32 holds the disp32.
            bool noBase = (m.Mod == 0 && m.Rm == 5)
                       || (m.Mod == 0 && m.Rm == 4 && m.Sib.HasSib && m.Sib.Base == 5);

            // No SIB form: base is just the RM-encoded GPR.
            if (!m.Sib.HasSib)
            {
                if (noBase)
                {
                    AppendHexDword(sb, m.EffectiveAddress32);
                }
                else
                {
                    sb.Append(Reg32Names[m.Rm & 0x7]);
                    AppendSignedDisp(sb, m);
                }
                sb.Append(']');
                return;
            }

            // SIB form. The "base" part may be absent (noBase above) or a 32-bit GPR.
            bool baseEmitted = false;
            if (!noBase)
            {
                sb.Append(Reg32Names[m.Sib.Base & 0x7]);
                baseEmitted = true;
            }

            // The "index*scale" part is suppressed when index == 4 (ESP).
            if (m.Sib.Index != 4)
            {
                if (baseEmitted) sb.Append('+');
                sb.Append(Reg32Names[m.Sib.Index & 0x7]);
                int scale = 1 << m.Sib.Scale;
                if (scale != 1)
                {
                    sb.Append('*').Append(scale.ToString(CultureInfo.InvariantCulture));
                }
                baseEmitted = true;
            }

            // Disp32 (no-base case) or disp8/disp32 per MOD.
            if (noBase)
            {
                // disp32 is the displacement field; emit as +disp if anything before, else bare.
                if (baseEmitted) { sb.Append('+'); AppendHexDword(sb, m.EffectiveAddress32); }
                else AppendHexDword(sb, m.EffectiveAddress32);
            }
            else
            {
                AppendSignedDisp(sb, m);
            }

            sb.Append(']');
        }

        /// <summary>Emit the displacement suffix for a 32-bit memory operand based on MOD: nothing for mod=0, signed +/- byte for mod=1, +disp32 for mod=2.</summary>
        private static void AppendSignedDisp(StringBuilder sb, in DecodedModRm m)
        {
            if (m.Mod == 0b01)
            {
                sbyte d8 = (sbyte)m.EffectiveAddress32;
                if (d8 >= 0)
                {
                    sb.Append('+').Append("0x").Append(((byte)d8).ToString("X2", CultureInfo.InvariantCulture));
                }
                else
                {
                    sb.Append('-').Append("0x").Append(((byte)(-d8)).ToString("X2", CultureInfo.InvariantCulture));
                }
            }
            else if (m.Mod == 0b10)
            {
                sb.Append('+');
                sb.Append("0x").Append(m.EffectiveAddress32.ToString("X8", CultureInfo.InvariantCulture));
            }
        }

        /// <summary>Format a direct-offset memory access (MOV moffs forms) — always renders as <c>seg:[offset]</c> with the size hint on ambiguous forms.</summary>
        private void FormatMoffs(StringBuilder sb, in DecodedInstruction8086 d, bool isByte)
        {
            // Default segment is DS for the moffs MOV variants per the 8086 spec;
            // a segment-override prefix replaces that.
            string segName = d.SegmentOverride < 0 ? "ds" : SegNames[d.SegmentOverride & 0x7];
            sb.Append(segName).Append(':').Append('[');
            // Width-aware: 0x66 / 0x67 prefixes (Moffs32) widen the literal to 8 hex digits.
            if (d.Op1Kind == OperandKind8086.Moffs32 || d.Op2Kind == OperandKind8086.Moffs32)
                AppendHexDword(sb, d.Imm);
            else
                AppendHexWord(sb, (ushort)d.Imm);
            sb.Append(']');
            // Note: moffs operands always pair with an accumulator on the other
            // side, so no size-prefix ambiguity here — `isByte` is informational.
            _ = isByte;
        }

        /// <summary>Resolve the textual segment selector for a memory-mode ModR/M — explicit override beats the rm default per Intel manual §2.7.1.</summary>
        private static string SegmentName(in DecodedInstruction8086 d, in DecodedModRm m)
        {
            if (d.SegmentOverride >= 0)
            {
                return SegNames[d.SegmentOverride & 0x7];
            }
            // Default per rm: SS for the BP-containing modes (rm=2,3, plus rm=6 when mod≠0).
            bool defaultsToSs = m.Rm == 2 || m.Rm == 3 || (m.Rm == 6 && m.Mod != 0);
            return defaultsToSs ? "ss" : "ds";
        }

        /// <summary>
        /// The segment of a 32-bit memory operand: an explicit override, else SS when the base
        /// register is EBP or ESP and DS for every other form (80386 Programmer's Reference
        /// Manual 1986, section 2.5.3.2 "Effective-Address Computation": "When ESP or EBP is
        /// used as the base register, the default segment is SS").
        /// </summary>
        private static string SegmentName32(in DecodedInstruction8086 d, in DecodedModRm m)
        {
            if (d.SegmentOverride >= 0)
            {
                return SegNames[d.SegmentOverride & 0x7];
            }
            int baseReg;
            if (m.Sib.HasSib)
            {
                // SIB base 5 with mod 0 is "no base, disp32".
                baseReg = (m.Sib.Base == 5 && m.Mod == 0) ? -1 : m.Sib.Base;
            }
            else
            {
                // rm 5 with mod 0 is "[disp32]", no base.
                baseReg = (m.Rm == 5 && m.Mod == 0) ? -1 : m.Rm;
            }
            return baseReg == 4 || baseReg == 5 ? "ss" : "ds";
        }

        // ── Small numeric helpers ───────────────────────────────────────

        private static void AppendHexByte(StringBuilder sb, byte v)
        {
            sb.Append("0x").Append(v.ToString("X2", CultureInfo.InvariantCulture));
        }

        private static void AppendHexWord(StringBuilder sb, ushort v)
        {
            sb.Append("0x").Append(v.ToString("X4", CultureInfo.InvariantCulture));
        }

        /// <summary>Render a 32-bit value as <c>0xNNNNNNNN</c>. Used for Imm32 / Moffs32 / Rel32 operands emitted under <c>0x66</c> operand-size override on 80386+.</summary>
        private static void AppendHexDword(StringBuilder sb, uint v)
        {
            sb.Append("0x").Append(v.ToString("X8", CultureInfo.InvariantCulture));
        }
    }
}
