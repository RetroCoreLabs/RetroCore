//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Numerics;
using System.Text;
using RetroCore.CPU.Base;
using RetroCore.CPU.RiscV;
using RetroCore.Machines.RiscV;
using NUnit.Framework;

namespace RetroCore.Machines.RiscV.Tests;

/// <summary>
/// How long the blocks a JIT could build from the real desktop boot would be: every instruction
/// the boot runs, cut into blocks under four rules, for the JIT plan.
/// </summary>
/// <remarks>
/// <para>
/// Generated code ran the boot's hottest loop about 20 times faster than the decoded runs, but
/// every entry into and exit from generated code costs a lookup and a call. Whether the whole
/// boot gains depends on how many instructions sit in long blocks. This test measures that.
/// </para>
/// <para>
/// A tracer of its own sees each instruction before and after it runs (the CPU turns decoded
/// runs off while a tracer is attached, so every instruction is seen). It writes no trace
/// line; it only works out where each rule would end a block, from the instruction word and
/// the PC after it:
/// </para>
/// <list type="bullet">
///   <item><description>A: ends at every branch and jump, taken or not (a basic block).</description></item>
///   <item><description>B: runs on past a conditional branch that is not taken; ends at a taken one and at every jump.</description></item>
///   <item><description>C: runs on past any direct branch or jump whose target is in the same 4 KiB page.</description></item>
///   <item><description>D: as C, but direct branches and jumps to another page also chain.</description></item>
///   <item><description>E: as C, but also ends before every instruction that is not integer
///   code (RV64I and M, without loads and stores): the blocks of JIT step J4, which runs each
///   such instruction on its own. That instruction is in no block.</description></item>
///   <item><description>F: as E, but loads and stores of integers stay in the block: the blocks
///   of step J5.</description></item>
/// </list>
/// <para>
/// All four end at an indirect jump (JALR, C.JR, C.JALR), a SYSTEM instruction (ECALL, EBREAK,
/// CSR access, xRET, WFI, SFENCE.VMA), FENCE.I, a trap and an interrupt. A, B and C also end
/// where straight-line code runs off its page. None of them models the step budget a real
/// block would also stop at.
/// </para>
/// <para>
/// The page is the virtual page of the PC. It prints the numbers; it asserts only that the
/// boot ran.
/// </para>
/// </remarks>
[TestFixture]
[Explicit("Measurement on the desktop image; the 2-billion case runs several minutes. Run by name: dotnet test --filter FullyQualifiedName~RiscVBlockCoverageTests")]
public class RiscVBlockCoverageTests
{
    [TestCase(20_000_000L)]
    [TestCase(2_000_000_000L)]
    public void DesktopBoot_BlockLengths(long instructions)
    {
        string[] files = { RiscV64LinuxMachine.FirmwarePath(), RiscV64DebianDesktopMachine.KernelPath(), RiscV64DebianDesktopMachine.InitrdPath(), RiscV64DebianDesktopMachine.DiskPath() };
        for (int i = 0; i < files.Length; i++)
        {
            Assert.That(File.Exists(files[i]), Is.True, "image missing: " + files[i] + " - run src/eng/scripts/riscv/build-guests.ps1 -Only debian-desktop (and -Only opensbi)");
        }
        RiscV64DebianDesktopMachine machine = new RiscV64DebianDesktopMachine(true);
        long initrdBytes = new FileInfo(RiscV64DebianDesktopMachine.InitrdPath()).Length;
        machine.SetBootArguments(RiscV64DebianDesktopMachine.BootArgs,
                                 RiscV64DebianMachine.InitrdAddress, RiscV64DebianMachine.InitrdAddress + (ulong)initrdBytes);

        CpuRiscV cpu = machine.RiscVCpu;
        BlockCoverageTracer tracer = new BlockCoverageTracer(cpu);
        cpu.Tracer = tracer;
        cpu.TracingEnabled = true;

        long executed = 0;
        while (executed < instructions && !machine.PoweredOff)
        {
            executed += machine.Run(1_000_000);
        }
        cpu.TracingEnabled = false;
        cpu.Tracer = null;
        tracer.Finish();

        TestContext.Out.WriteLine($"{executed} instructions run, {tracer.Seen} seen by the tracer");
        TestContext.Out.WriteLine(tracer.Report());
        Assert.That(executed, Is.GreaterThanOrEqualTo(instructions), "the boot stopped early");
    }

    /// <summary>
    /// Cuts the instruction stream into blocks under the four rules and counts them.
    /// </summary>
    private sealed class BlockCoverageTracer : ICpuTracer
    {
        private static readonly string[] s_ruleNames =
        {
            "A basic block (ends at every branch and jump)",
            "B runs past not-taken branches",
            "C runs past direct branches and jumps inside the page",
            "D also chains direct branches and jumps to other pages",
            "E as C, ends before any instruction that is not integer code (J4)",
            "F as E, with integer loads and stores in the block (J5)",
        };

        private static readonly string[] s_reasonNames =
        {
            "branch or jump", "indirect jump", "return (jalr x0, ra)", "system instruction", "trap", "interrupt", "off the page end", "other page", "end of run",
            "before an instruction run on its own",
        };

        private static readonly string[] s_leaveNames =
        {
            "integer load", "integer store", "float load or store", "atomic", "float", "bit manipulation", "fence",
        };

        private readonly CpuRiscV _cpu;
        private readonly long[] _length = new long[Rules];
        private readonly long[] _blocks = new long[Rules];
        private readonly long[] _instructionsByBucket = new long[Rules * Buckets];
        private readonly long[] _blocksByBucket = new long[Rules * Buckets];
        private readonly long[] _reasons = new long[Rules * Reasons];
        private readonly long[] _kinds = new long[KindCount];
        private readonly long[] _leaves = new long[LeaveCount];
        private ulong _pc;
        private ulong _expectedNext;
        private bool _haveExpected;

        private const int Rules = 6;
        private const int RuleE = 4;
        private const int RuleF = 5;
        private const int Buckets = 48;

        private const int ReasonBranch = 0;
        private const int ReasonIndirect = 1;
        private const int ReasonReturn = 2;
        private const int ReasonSystem = 3;
        private const int ReasonTrap = 4;
        private const int ReasonInterrupt = 5;
        private const int ReasonPageEnd = 6;
        private const int ReasonOtherPage = 7;
        private const int ReasonEnd = 8;
        private const int ReasonLeaves = 9;
        private const int Reasons = 10;

        // What an instruction that is not integer code is (Leaves); LeaveNone for integer code.
        private const int LeaveNone = -1;
        private const int LeaveLoad = 0;
        private const int LeaveStore = 1;
        private const int LeaveFloatMemory = 2;
        private const int LeaveAtomic = 3;
        private const int LeaveFloat = 4;
        private const int LeaveBits = 5;
        private const int LeaveFence = 6;
        private const int LeaveCount = 7;

        private const int KindPlain = 0;
        private const int KindConditional = 1;
        private const int KindDirectJump = 2;
        private const int KindIndirect = 3;
        private const int KindReturn = 4;
        private const int KindSystem = 5;
        private const int KindCount = 6;

        public BlockCoverageTracer(CpuRiscV cpu)
        {
            _cpu = cpu;
        }

        /// <summary>Instructions the tracer saw run.</summary>
        public long Seen { get; private set; }

        public void Trace(in CpuTraceEvent evt, CpuTraceStage stage, StringBuilder output)
        {
            if (stage == CpuTraceStage.BeforeExecution)
            {
                // The hook runs before the CPU moves PC on, so State.PC is the full 64-bit PC of
                // this instruction (the event carries only its low 32 bits). An interrupt is taken
                // without a trace call, so it shows here as a PC other than the one expected.
                _pc = _cpu.State.PC;
                if (_haveExpected && _pc != _expectedNext)
                {
                    EndAll(ReasonInterrupt);
                }
                return;
            }

            Seen++;
            ulong pc = _pc;
            ulong length = evt.InstructionSize;
            ulong next = _cpu.State.PC;
            ulong fallThrough = pc + length;
            _expectedNext = next;
            _haveExpected = true;
            for (int r = 0; r < Rules; r++) _length[r]++;

            int kind = Classify(evt.OpCode, (int)length);
            _kinds[kind]++;
            bool samePage = (next >> 12) == (pc >> 12);

            // E and F: an instruction they do not translate ends the block before it and runs on
            // its own, in no block.
            int leave = Leaves(evt.OpCode, (int)length);
            if (leave != LeaveNone)
            {
                _leaves[leave]++;
                _length[RuleE]--;
                End(RuleE, ReasonLeaves);
                if (leave != LeaveLoad && leave != LeaveStore)
                {
                    _length[RuleF]--;
                    End(RuleF, ReasonLeaves);
                }
            }

            switch (kind)
            {
                case KindPlain:
                    if (next != fallThrough)
                    {
                        EndAll(ReasonTrap);
                    }
                    else if (!samePage)
                    {
                        End(0, ReasonPageEnd);
                        End(1, ReasonPageEnd);
                        EndAsC(ReasonPageEnd);
                    }
                    break;

                case KindConditional:
                    End(0, ReasonBranch);
                    if (next != fallThrough) End(1, ReasonBranch);
                    else if (!samePage) End(1, ReasonPageEnd);
                    if (!samePage) EndAsC(next != fallThrough ? ReasonOtherPage : ReasonPageEnd);
                    break;

                case KindDirectJump:
                    End(0, ReasonBranch);
                    End(1, ReasonBranch);
                    if (!samePage) EndAsC(ReasonOtherPage);
                    break;

                case KindIndirect:
                    EndAll(ReasonIndirect);
                    break;

                case KindReturn:
                    EndAll(ReasonReturn);
                    break;

                default:
                    EndAll(ReasonSystem);
                    break;
            }
        }

        /// <summary>Closes the blocks still open at the end of the run.</summary>
        public void Finish()
        {
            EndAll(ReasonEnd);
        }

        /// <summary>The counts as text, one section per rule.</summary>
        public string Report()
        {
            StringBuilder b = new StringBuilder();
            b.AppendLine($"instruction kinds: plain {_kinds[KindPlain]}, conditional branch {_kinds[KindConditional]}, direct jump {_kinds[KindDirectJump]}, indirect jump {_kinds[KindIndirect]}, return {_kinds[KindReturn]}, system {_kinds[KindSystem]}");
            long seen = Seen;
            b.Append("not integer code (rules E and F run these on their own):");
            for (int i = 0; i < LeaveCount; i++)
            {
                b.Append($" {s_leaveNames[i]} {_leaves[i]} ({100.0 * _leaves[i] / seen:F1}%);");
            }
            b.AppendLine();
            long[] limits = { 4, 8, 16, 32, 64, 256, 1024 };
            for (int r = 0; r < Rules; r++)
            {
                long total = 0;
                for (int k = 0; k < Buckets; k++) total += _instructionsByBucket[r * Buckets + k];
                b.AppendLine();
                b.AppendLine($"rule {s_ruleNames[r]}:");
                b.AppendLine($"  blocks {_blocks[r]}, mean {(double)total / _blocks[r]:F2} instructions per block");
                b.Append("  share of instructions in blocks of at least:");
                for (int i = 0; i < limits.Length; i++)
                {
                    // Buckets are powers of two, and every limit is one, so the share is exact.
                    int first = BitOperations.Log2((ulong)limits[i]);
                    long inBlocks = 0;
                    for (int k = first; k < Buckets; k++) inBlocks += _instructionsByBucket[r * Buckets + k];
                    b.Append($" {limits[i]}: {100.0 * inBlocks / total:F1}%");
                }
                b.AppendLine();
                b.Append("  blocks by length (instructions / blocks):");
                for (int k = 0; k < Buckets; k++)
                {
                    long n = _blocksByBucket[r * Buckets + k];
                    if (n == 0) continue;
                    b.Append($" {1L << k}-{(2L << k) - 1}: {_instructionsByBucket[r * Buckets + k]}/{n}");
                }
                b.AppendLine();
                b.Append("  ended by:");
                for (int k = 0; k < Reasons; k++)
                {
                    long n = _reasons[r * Reasons + k];
                    if (n != 0) b.Append($" {s_reasonNames[k]} {n} ({100.0 * n / _blocks[r]:F1}%);");
                }
                b.AppendLine();
            }
            return b.ToString();
        }

        /// <summary>
        /// Sorts an instruction by how it can move PC, from its encoding (RV64GC; on RV64 the
        /// compressed slot quadrant 1 funct3 001 is C.ADDIW, not C.JAL).
        /// </summary>
        private static int Classify(uint ir, int length)
        {
            if (length == 2)
            {
                uint c = ir & 0xFFFFu;
                uint funct3 = c >> 13;
                if ((c & 3u) == 1u)
                {
                    if (funct3 == 5u) return KindDirectJump;                       // C.J
                    if (funct3 == 6u || funct3 == 7u) return KindConditional;      // C.BEQZ, C.BNEZ
                    return KindPlain;
                }
                if ((c & 3u) == 2u && funct3 == 4u && ((c >> 2) & 31u) == 0u)
                {
                    uint rs1 = (c >> 7) & 31u;
                    bool bit12 = ((c >> 12) & 1u) != 0;
                    if (rs1 == 0u) return bit12 ? KindSystem : KindPlain;          // C.EBREAK
                    if (!bit12) return rs1 == 1u ? KindReturn : KindIndirect;      // C.JR
                    return KindIndirect;                                            // C.JALR
                }
                return KindPlain;
            }

            uint opcode = ir & 0x7Fu;
            switch (opcode)
            {
                case 0x63u: return KindConditional;                                // BEQ .. BGEU
                case 0x6Fu: return KindDirectJump;                                 // JAL
                case 0x67u:                                                        // JALR
                    return ((ir >> 7) & 31u) == 0u && ((ir >> 15) & 31u) == 1u ? KindReturn : KindIndirect;
                case 0x73u: return KindSystem;                                     // ECALL, EBREAK, CSR*, xRET, WFI, SFENCE.VMA
                case 0x0Fu: return ((ir >> 12) & 7u) == 1u ? KindSystem : KindPlain;   // FENCE.I ends a block; FENCE does not
                default: return KindPlain;
            }
        }

        /// <summary>
        /// Sorts an instruction that rules E and F do not translate (anything but RV64I and M
        /// integer code, branches and jumps); <see cref="LeaveNone"/> for one they do. SYSTEM
        /// instructions and indirect jumps end every block anyway, so they count as integer here.
        /// </summary>
        private static int Leaves(uint ir, int length)
        {
            if (length == 2)
            {
                uint c = ir & 0xFFFFu;
                uint funct3 = c >> 13;
                uint quadrant = c & 3u;
                if (quadrant == 1u) return LeaveNone;                               // integer, C.J, C.BEQZ, C.BNEZ
                if (quadrant == 0u)
                {
                    if (funct3 == 0u) return LeaveNone;                             // C.ADDI4SPN
                    if (funct3 == 1u || funct3 == 5u) return LeaveFloatMemory;      // C.FLD, C.FSD
                    return funct3 < 4u ? LeaveLoad : LeaveStore;                    // C.LW, C.LD; C.SW, C.SD
                }
                if (funct3 == 0u || funct3 == 4u) return LeaveNone;                 // C.SLLI; C.JR, C.MV, C.EBREAK, C.JALR, C.ADD
                if (funct3 == 1u || funct3 == 5u) return LeaveFloatMemory;          // C.FLDSP, C.FSDSP
                return funct3 < 4u ? LeaveLoad : LeaveStore;                        // C.LWSP, C.LDSP; C.SWSP, C.SDSP
            }

            uint opcode = ir & 0x7Fu;
            uint funct7 = ir >> 25;
            uint f3 = (ir >> 12) & 7u;
            switch (opcode)
            {
                case 0x03u: return LeaveLoad;
                case 0x23u: return LeaveStore;
                case 0x07u:
                case 0x27u: return LeaveFloatMemory;
                case 0x2Fu: return LeaveAtomic;
                case 0x43u:
                case 0x47u:
                case 0x4Bu:
                case 0x4Fu:
                case 0x53u: return LeaveFloat;
                case 0x0Fu: return LeaveFence;
                case 0x13u:                                                         // OP-IMM: SLLI funct6 0; SRLI 0, SRAI 0x10
                    if (f3 == 1u) return (ir >> 26) == 0u ? LeaveNone : LeaveBits;
                    if (f3 == 5u) return (ir >> 26) == 0u || (ir >> 26) == 0x10u ? LeaveNone : LeaveBits;
                    return LeaveNone;
                case 0x1Bu:                                                         // OP-IMM-32: SLLIW 0; SRLIW 0, SRAIW 0x20
                    if (f3 == 0u) return LeaveNone;
                    if (f3 == 1u) return funct7 == 0u ? LeaveNone : LeaveBits;
                    if (f3 == 5u) return funct7 == 0u || funct7 == 0x20u ? LeaveNone : LeaveBits;
                    return LeaveBits;
                case 0x33u:                                                         // OP: base 0, SUB/SRA 0x20, M 1
                    if (funct7 == 0u || funct7 == 1u) return LeaveNone;
                    return funct7 == 0x20u && (f3 == 0u || f3 == 5u) ? LeaveNone : LeaveBits;
                case 0x3Bu:                                                         // OP-32: ADDW SLLW SRLW 0, SUBW SRAW 0x20, M 1
                    if (funct7 == 1u) return f3 == 0u || f3 >= 4u ? LeaveNone : LeaveBits;
                    if (funct7 == 0u) return f3 == 0u || f3 == 1u || f3 == 5u ? LeaveNone : LeaveBits;
                    return funct7 == 0x20u && (f3 == 0u || f3 == 5u) ? LeaveNone : LeaveBits;
                default: return LeaveNone;                                          // LUI, AUIPC, JAL, JALR, BRANCH, SYSTEM
            }
        }

        private void EndAll(int reason)
        {
            for (int r = 0; r < Rules; r++) End(r, reason);
        }

        // Rule C's ends apply to E and F as well.
        private void EndAsC(int reason)
        {
            End(2, reason);
            End(RuleE, reason);
            End(RuleF, reason);
        }

        private void End(int rule, int reason)
        {
            long length = _length[rule];
            if (length == 0) return;
            int bucket = BitOperations.Log2((ulong)length);
            _instructionsByBucket[rule * Buckets + bucket] += length;
            _blocksByBucket[rule * Buckets + bucket]++;
            _reasons[rule * Reasons + reason]++;
            _blocks[rule]++;
            _length[rule] = 0;
        }
    }
}
