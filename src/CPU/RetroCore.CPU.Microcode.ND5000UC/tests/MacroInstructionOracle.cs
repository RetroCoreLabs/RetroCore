//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus;
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// The macro-instruction oracle DRIVER (axis B, phase O3). Runs the SAME instruction bytes,
    /// from the SAME seeded architectural state, through BOTH engines - one macro instruction
    /// each - and compares the resulting <see cref="MacroOracleState"/> register+flag set:
    ///   - GROUND TRUTH (under test): the microword <see cref="CpuND5000UC"/> ticking real B30
    ///     microcode, advanced exactly one instruction by StepOneMacroInstruction.
    ///   - ANSWER KEY: the functional <see cref="CpuND500"/> interpreter, run one instruction
    ///     (ExecuteOneClockCycle until the instruction's cycle count drains).
    ///
    /// The ND-5000 is macro-compatible with the ND-500, so the identical opcode bytes decode on
    /// both - that compatibility is exactly the property this oracle exercises. A divergence is
    /// a FINDING to adjudicate per-divergence (ORACLE-VALIDATION-PLAN axis B), NOT an automatic
    /// "microword is wrong" - the functional CPU is itself still under development.
    /// </summary>
    internal static class MacroInstructionOracle
    {
        // Both engines start the instruction at this byte address; small enough for the
        // microword ArrayMicroMemory and the functional GenericMachineMemory alike, matching
        // the Program address the existing MacroStepTests/InstructionFamilyTests already use.
        public const uint Program = 0x5000;

        private const int NoopEntry = 130;   // octal 000202 - the lone G,OOPS prologue microword

        // Number of NOOP (0x03) terminator bytes written after the instruction. A frame-op stand-in
        // (RET/RETD/...) is consumed at the PRIME fetch, so the RETIRE step executes a following NOOP
        // and then boundary-fetches the byte after it; both must be a decodable opcode. A run covers
        // that. (For a redirected return/call the target has its own seeded NOOP run.)
        private const int NoopTerminatorRun = 8;

        /// <summary>The outcome of running one instruction through both engines.</summary>
        public sealed class Result
        {
            /// <summary>State after one instruction on the microword CpuND5000UC (under test).</summary>
            public MacroOracleState Micro = null!;

            /// <summary>State after one instruction on the functional CpuND500 (answer key).</summary>
            public MacroOracleState Functional = null!;

            /// <summary>
            /// SEMANTIC differences - every architectural register and flag EXCEPT P - formatted
            /// "name=functional!=micro" (answer-key value first, under-test second). Empty when
            /// the two engines agree. P is excluded because the microword step boundary leaves P
            /// one instruction-fetch ahead of the functional PC (see MacroOracleState.DiffSemantic).
            /// </summary>
            public string Diff = "";

            /// <summary>
            /// The FULL diff INCLUDING P, for diagnostics. Will normally show only the expected
            /// P prefetch offset even when <see cref="Match"/> is true.
            /// </summary>
            public string DiffWithP = "";

            /// <summary>True when every compared register and flag (excluding P) matches.</summary>
            public bool Match => Diff.Length == 0;

            /// <summary>
            /// Values read back from the microword engine for each requested memCheck cell, in the
            /// order they were supplied.
            /// </summary>
            /// <remarks>
            /// Exposed so a caller can assert memory against a MANUAL-DERIVED expected value rather
            /// than only engine-against-engine. Without this a bug both engines share - or a wrong
            /// expectation - looks identical to a pass. Empty when no memCheck was supplied.
            /// </remarks>
            public uint[] MicroMem = Array.Empty<uint>();

            /// <summary>
            /// Values read back from the functional engine for each requested memCheck cell, in the
            /// order they were supplied.
            /// </summary>
            /// <remarks>
            /// See <see cref="MicroMem"/> for why both sides are exposed.
            /// </remarks>
            public uint[] FunctionalMem = Array.Empty<uint>();
        }

        /// <summary>
        /// A memory cell: an address, a width in bytes (1/2/4), and a value. Used both to SEED
        /// matched memory into both engines before a run and to CHECK a memory location after a
        /// run (the value field is ignored for a check - the actual bytes are read back). This is
        /// what lets the oracle cover memory-operand instructions (store/move/increment-in-place),
        /// whose result lives in memory, not a register.
        /// </summary>
        public readonly struct MemCell
        {
            public readonly uint Addr;
            public readonly byte Width;
            public readonly uint Value;
            public MemCell(uint addr, byte width, uint value)
            {
                Addr = addr;
                Width = width;
                Value = value;
            }
        }

        /// <summary>
        /// Execute one instruction (the bytes at <paramref name="code"/>) on both engines from
        /// the same seed and return the compared result. P/PC is forced to <see cref="Program"/>
        /// on both sides; the seed's own P is ignored so the caller only has to supply the
        /// register/flag inputs. A NOOP terminator byte (0x03) is appended so the microword
        /// fetch of the NEXT instruction (which is what closes the one-instruction boundary)
        /// lands on a defined byte.
        /// </summary>
        /// <summary>
        /// The microword engine from the most recent run, for diagnostics that need registers
        /// <see cref="MacroOracleState"/> does not carry.
        /// </summary>
        /// <remarks>
        /// Read-only in spirit: assertions belong on the compared state, not on this. It exists so
        /// a scratch register can be INSPECTED when a divergence turns on one.
        /// </remarks>
        public static CpuND5000UC? LastMicroCpu { get; private set; }

        public static Result RunBoth(byte[] code, MacroOracleState seed)
        {
            return RunBoth(code, seed, 0, null, null);
        }

        /// <summary>
        /// Memory-aware overload: also sets the base register B (<paramref name="bReg"/>, ignored
        /// when 0 unless a memSeed uses it), seeds identical memory (<paramref name="memSeed"/>)
        /// into both engines before the run, and after the run reads back each
        /// <paramref name="memCheck"/> cell on both engines and folds any mismatch into the diff.
        /// This lets the oracle cover memory-operand instructions whose result is in memory. The
        /// register/flag compare (P excluded) is unchanged.
        /// </summary>
        public static Result RunBoth(byte[] code, MacroOracleState seed, uint bReg,
            MemCell[]? memSeed, MemCell[]? memCheck)
        {
            return RunBoth(code, seed, bReg, memSeed, memCheck, 0, 0, 0);
        }

        /// <summary>
        /// Pending-call-aware overload: seeds the pending-call state (<paramref name="pendingCallReturn"/>
        /// = the return address a preceding CALL/CALLG would have armed, <paramref name="pendingArgCount"/>
        /// = its argument count) into BOTH engines before running the instruction. This is what lets the
        /// oracle drive the ENTER family (ENTD/ENTM/ENTSN), which ESTABLISH a frame from exactly that
        /// state - without it those instructions ISE (no preceding CALL). A zero return address means "no
        /// pending call" on both engines (the ISE sentinel), so the default overload above is unchanged.
        /// </summary>
        /// <summary>
        /// The in-trap-handler context ENTT and RETT need, expressed once for BOTH engines.
        /// </summary>
        /// <remarks>
        /// <para><b>Why this is a type and not more scalar parameters</b></para>
        /// The two engines keep this state in completely different places, so the caller must not be
        /// asked to describe it twice. MEASURED 2026-08-31 by driving both routines from their
        /// <c>.LABE</c> entries with a recording memory (<c>EnttReadTraceDiagTests</c>, standoff 140):
        ///  - the MICROWORD engine reads it out of the PCB IN MEMORY - <c>pcb_ith</c> at 0xBB,
        ///    <c>pcb_md</c> at 0xBA, <c>pcb_ote2</c> at 0x9A, <c>pcb_tha</c> at 0xB6 - and RETT
        ///    writes those same fields back on the way out.
        ///  - the FUNCTIONAL engine keeps it in <c>ProcessControlBlock</c> fields plus <c>regs.THA</c>.
        ///
        /// <para><b>pcb_md is here because the MICROCODE asked for it</b></para>
        /// The old hard-fail messages listed the context as InsideTrapHandler + PendingTrapNumber +
        /// TrappingPC/ResumePC + THA. That is the FUNCTIONAL engine's model. ENTT also reads
        /// <c>pcb_md</c> (0xBA), which appears nowhere in that list, so a fixture built from the
        /// functional side would have left it zero and never known.
        /// </remarks>
        public sealed class TrapSeed
        {
            /// <summary>
            /// PCB base. Zero is what the microword engine addresses with default state.
            /// </summary>
            public uint PcbBase;

            /// <summary>
            /// Trap handler address - <c>pcb_tha</c> (0xB6) and <c>regs.THA</c>.
            /// </summary>
            public uint Tha;

            /// <summary>
            /// Trap number being handled - <c>pcb.PendingTrapNumber</c>.
            /// </summary>
            public int TrapNumber;

            /// <summary>
            /// PC of the instruction that trapped - trap frame arg1.
            /// </summary>
            public uint TrappingPc;

            /// <summary>
            /// PC to resume at after RETT - trap frame arg2.
            /// </summary>
            public uint ResumePc;

            /// <summary>
            /// <c>pcb_md</c> (0xBA). Read by ENTT; absent from the functional model.
            /// </summary>
            public byte Md;

            /// <summary>
            /// <c>pcb_ote2</c> (0x9A). Read by ENTT.
            /// </summary>
            public uint Ote2;
        }

        // PCB field offsets, from struct pcb and CONFIRMED by RETT's own stores: it writes 0xBB,
        // 0xBC, 0xC0, 0xC4, 0xB6, 0xA6 and 0xAA on the way out, and every one is a field start in
        // this layout. That is an independent confirmation from the microcode itself. [standoff 140]
        private const uint PcbOte2 = 0x9A;
        private const uint PcbMte1 = 0xA6;
        private const uint PcbTha = 0xB6;
        private const uint PcbMd = 0xBA;
        private const uint PcbIth = 0xBB;

        /// <summary>
        /// Trap-aware overload: seeds in-trap-handler context on both engines before the step.
        /// </summary>
        /// <param name="code">
        /// Instruction bytes to execute.
        /// </param>
        /// <param name="seed">
        /// Architectural register and flag seed.
        /// </param>
        /// <param name="bReg">
        /// Base register B.
        /// </param>
        /// <param name="memSeed">
        /// Memory written to both engines before the run.
        /// </param>
        /// <param name="memCheck">
        /// Memory read back from both engines after the run.
        /// </param>
        /// <param name="trapSeed">
        /// In-trap-handler context, or null for no trap context.
        /// </param>
        /// <returns>
        /// The comparison of the two engines.
        /// </returns>
        /// <remarks>
        /// The context is laid into memory as PCB bytes, which is exactly how the microword engine
        /// reads it - so the SAME cells reach both engines through the memory seed, and the
        /// functional engine additionally gets its object fields set inside RunFunctional.
        /// </remarks>
        public static Result RunBoth(byte[] code, MacroOracleState seed, uint bReg,
            MemCell[]? memSeed, MemCell[]? memCheck, TrapSeed? trapSeed)
        {
            MemCell[]? combined = memSeed;
            if (trapSeed != null)
            {
                MemCell[] pcbCells =
                {
                    new MemCell(trapSeed.PcbBase + PcbIth, 1, 1),   // 1 = inside a trap handler
                    new MemCell(trapSeed.PcbBase + PcbMd, 1, trapSeed.Md),
                    new MemCell(trapSeed.PcbBase + PcbOte2, 4, trapSeed.Ote2),
                    new MemCell(trapSeed.PcbBase + PcbTha, 4, trapSeed.Tha),
                    new MemCell(trapSeed.PcbBase + PcbMte1, 4, 0),
                };
                MemCell[] existing = memSeed ?? System.Array.Empty<MemCell>();
                int n = existing.Length;
                combined = new MemCell[n + pcbCells.Length];
                for (int i = 0; i < n; i++)
                {
                    combined[i] = existing[i];
                }
                for (int i = 0; i < pcbCells.Length; i++)
                {
                    combined[n + i] = pcbCells[i];
                }
            }

            return RunBoth(code, seed, bReg, combined, memCheck, 0, 0, 0, trapSeed);
        }

        public static Result RunBoth(byte[] code, MacroOracleState seed, uint bReg,
            MemCell[]? memSeed, MemCell[]? memCheck, uint pendingCallReturn, uint pendingArgCount,
            uint tosSeed)
        {
            return RunBoth(code, seed, bReg, memSeed, memCheck, pendingCallReturn, pendingArgCount, tosSeed, null);
        }

        /// <summary>
        /// The single implementation every overload funnels into.
        /// </summary>
        /// <param name="code">
        /// Instruction bytes to execute.
        /// </param>
        /// <param name="seed">
        /// Architectural register and flag seed.
        /// </param>
        /// <param name="bReg">
        /// Base register B.
        /// </param>
        /// <param name="memSeed">
        /// Memory written to both engines before the run.
        /// </param>
        /// <param name="memCheck">
        /// Memory read back from both engines after the run.
        /// </param>
        /// <param name="pendingCallReturn">
        /// Return address a preceding CALL would have armed.
        /// </param>
        /// <param name="pendingArgCount">
        /// Argument count that CALL would have armed.
        /// </param>
        /// <param name="tosSeed">
        /// Top-of-stack seed for the ENTER-family overflow gate.
        /// </param>
        /// <param name="trapSeed">
        /// In-trap-handler context, or null.
        /// </param>
        /// <returns>
        /// The comparison of the two engines.
        /// </returns>
        private static Result RunBoth(byte[] code, MacroOracleState seed, uint bReg,
            MemCell[]? memSeed, MemCell[]? memCheck, uint pendingCallReturn, uint pendingArgCount,
            uint tosSeed, TrapSeed? trapSeed)
        {
            if (code == null || code.Length == 0)
            {
                throw new ArgumentException("instruction code must be non-empty", nameof(code));
            }

            MacroOracleState micro = RunMicro(code, seed, bReg, memSeed, memCheck, pendingCallReturn, pendingArgCount, tosSeed, out uint[] microMem);
            MacroOracleState functional = RunFunctional(code, seed, bReg, memSeed, memCheck, pendingCallReturn, pendingArgCount, tosSeed, trapSeed, out uint[] funcMem);

            // functional is the answer key -> it is "this" so the diff reads answer!=undertest.
            string regFlagDiff = functional.DiffSemantic(micro);
            string memDiff = MemDiff(memCheck, funcMem, microMem);
            string combined = regFlagDiff;
            if (memDiff.Length != 0)
            {
                combined = combined.Length == 0 ? memDiff : combined + "; " + memDiff;
            }

            return new Result
            {
                Micro = micro,
                Functional = functional,
                Diff = combined,                          // registers + flags (P excluded) + memory
                DiffWithP = functional.Diff(micro),       // full register/flag diff, for diagnostics
                MicroMem = microMem,
                FunctionalMem = funcMem,
            };
        }

        /// <summary>Formats "mem[addr]=functional!=micro" for every checked cell that differs.</summary>
        private static string MemDiff(MemCell[]? memCheck, uint[] func, uint[] micro)
        {
            if (memCheck == null || memCheck.Length == 0)
            {
                return "";
            }
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < memCheck.Length; i++)
            {
                if (func[i] == micro[i])
                {
                    continue;
                }
                if (sb.Length != 0)
                {
                    sb.Append("; ");
                }
                sb.Append($"mem[{memCheck[i].Addr:X}]={func[i]:X8}!={micro[i]:X8}");
            }
            return sb.ToString();
        }

        /// <summary>
        /// Run one instruction on the microword CpuND5000UC and snapshot the macro state.
        /// Mirrors MacroStepTests.CreateRunner: load the real B30 image, seed registers, then
        /// prime (the NoopEntry G,OOPS fetches instruction 1) and step once to RETIRE it.
        /// </summary>
        private static MacroOracleState RunMicro(byte[] code, MacroOracleState seed, uint bReg,
            MemCell[]? memSeed, MemCell[]? memCheck, uint pendingCallReturn, uint pendingArgCount,
            uint tosSeed, out uint[] memVals)
        {
            // tosSeed is a FUNCTIONAL-only seed: the microword CpuND5000UC has no TOS register and its
            // ENTER stand-ins do not gate on stack-overflow, so there is nothing to seed here. It is
            // accepted for signature symmetry with RunFunctional. [ENTSN/ENTM TOS seed 2026-08-04]
            _ = tosSeed;
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            cpu.State.Mpc = NoopEntry;
            // Single-instruction semantics: a trap-raising op (e.g. BP -> BPT) that drops into the
            // DUMMY idle loop instead of retiring should END the step (the trap-shaped stop), not spin
            // to a false "parked" throw. Opt-in here; the golden-vector Sweep leaves it off. [2026-08-04]
            cpu.StopOnTrapIdle = true;

            // Seed the architectural registers/flags, then force P to the program address (the
            // seed's P is not part of the register inputs we vary).
            // Seed the SRF constant table cold-boot INIT_REG (@014621) loads; this bare harness starts
            // at NoopEntry and never runs reset. Needed for float TEST/COMP (SRF4 magnitude mask) and
            // any op reading an INIT_REG constant. See MicroSrfConstants. [float SRF seeding 2026-07-26]
            MicroSrfConstants.Seed(cpu);

            seed.ToMicro(cpu);
            cpu.Regs.P = Program;
            cpu.Regs.B = bReg;
            // Seed the pending-call state a preceding CALL/CALLG would have armed, so the ENTER family
            // (ENTD/ENTM/ENTSN) can establish its frame instead of ISE-ing. Zero = no pending call.
            cpu.Regs.PendingCallReturn = pendingCallReturn;
            cpu.Regs.PendingCallArgCount = pendingArgCount;

            WriteCode(cpu.Memory, code);
            if (memSeed != null)
            {
                foreach (MemCell cell in memSeed)
                {
                    mem.Write(cell.Addr, cell.Width, cell.Value);
                }
            }

            cpu.StepOneMacroInstruction();   // prime: fetch instruction 1 (executes nothing)
            if (Environment.GetEnvironmentVariable("ND5000_ORACLE_TRACE") == "1")
            {
                // Per-tick trace of the RETIRE step, for digging into a single oracle case
                // (e.g. the LREGBL worker walk @011366). Mirrors StepOneMacroInstruction's
                // boundary convention; bounded so a runaway prints instead of hanging.
                for (int t = 0; t < 3000; t++)
                {
                    ushort mpc = cpu.State.Mpc;
                    cpu.Tick();
                    TestContext.Out.WriteLine(
                        $"t={t,4} Mpc=0o{Convert.ToString(mpc, 8),-6} -> 0o{Convert.ToString(cpu.State.Mpc, 8),-6} "
                        + $"P={cpu.Regs.P:X8} DPA={cpu.Regs.Dpa:X8} SC3={cpu.Regs.Wrf[10]:X8} "
                        + $"SC4={cpu.Regs.Wrf[11]:X8} EA3={cpu.Regs.Ea[3]:X8} SC13={cpu.Regs.Wrf[20]:X8} X1={cpu.Regs.Wrf[0]:X8} "
                        // Divide-loop lane (QUOT_UP/QUOT_DOWN @024243-024262): the quotient
                        // fraction lives in Q, the exponent in SC2, the remainder in SC10/SC11.
                        + $"SC1={cpu.Regs.Wrf[8]:X8} SC2={cpu.Regs.Wrf[9]:X8} SC10={cpu.Regs.Wrf[19]:X8} "
                        + $"SC11={cpu.Regs.Wrf[20]:X8} Q={cpu.Regs.Q:X8} MZ={cpu.Regs.MZro} MS={cpu.Regs.MSgn} MC={cpu.Regs.MCry}");
                    if (cpu.Regs.GoopsFlag != 0 || cpu.State.Stopped != 0)
                    {
                        TestContext.Out.WriteLine($"boundary/stop at t={t} (stopped={cpu.State.Stopped})");
                        break;
                    }
                }
            }
            else
            {
                cpu.StepOneMacroInstruction();   // retire exactly instruction 1
            }

            memVals = ReadBack(memCheck, (a, w) => (uint)mem.Read(a, w));
            // Keep the engine reachable for DIAGNOSTIC tests. MacroOracleState carries the
            // macro-visible registers only, and some divergences are decided by SCRATCH registers
            // it does not model - the single-float -0.0 TEST is one: the microcode's final status
            // latch at 0o3211 is `ALU,OR A,SC3 B,SC4 -> ST,SAVA`, so the answer is whatever SC3 and
            // SC4 hold, and neither is written anywhere in the instruction's own 20 microwords.
            // Exposing the CPU is much cheaper than duplicating this whole setup in a diagnostic.
            // [#75 / standoff TESTFD carve]
            LastMicroCpu = cpu;
            return MacroOracleState.FromMicro(cpu);
        }

        /// <summary>
        /// Run one instruction on the functional CpuND500 and snapshot the macro state. One
        /// instruction = ExecuteOneClockCycle until the instruction's remaining cycle count
        /// drains (same convention as ND500InstructionTestBase.ExecuteInstruction).
        /// </summary>
        /// <summary>
        /// Runs ONLY the functional CpuND500 - the answer key - with no microword run beside it.
        /// </summary>
        /// <remarks>
        /// For a test whose whole point is the functional (manual-anchored) answer on an instruction
        /// the microword engine cannot execute yet. PADD is the case that needed it: the B30 packed-BCD
        /// body selects its operand with B,BCD, which the engine does not implement, so RunBoth threw
        /// before the functional assertion was ever reached. A test that pins the MICROWORD gap keeps
        /// using RunBoth and catches that exception itself. [PADD functional-only 2026-09-21]
        /// </remarks>
        public static MacroOracleState RunFunctionalOnly(byte[] code, MacroOracleState seed, uint bReg,
            MemCell[]? memSeed, MemCell[]? memCheck)
        {
            return RunFunctional(code, seed, bReg, memSeed, memCheck, 0, 0, 0, null, out _);
        }


        private static MacroOracleState RunFunctional(byte[] code, MacroOracleState seed, uint bReg,
            MemCell[]? memSeed, MemCell[]? memCheck, uint pendingCallReturn, uint pendingArgCount,
            uint tosSeed, TrapSeed? trapSeed, out uint[] memVals)
        {
            GenericMachineMemory mem = new GenericMachineMemory(1 * 1024 * 1024);
#pragma warning disable CS0618 // SystemBusAdapter deprecated - still the minimal bare-CPU bus
            SystemBusAdapter bus = new SystemBusAdapter(mem);
#pragma warning restore CS0618
            CpuND500 cpu = new CpuND500(new RetroCore.CPU.ND500.Registers(), bus);
            cpu.Generation = RetroCore.CPU.ND500.Servicer.Nd500Generation.ND5000;   // compared with the ND-5000 microcode
            IND500Cpu icpu = cpu;

            // Write the instruction bytes to the functional CPU's memory at the same address.
            for (uint i = 0; i < code.Length; i++)
            {
                mem.WriteMemory(Program + i, code[i]);
            }
            // Run of NOOP terminators (0x03). A frame-op stand-in (RET/ENTS) is handled by the
            // microword engine at the PRIME fetch, so the RETIRE step then executes the following
            // NOOP and boundary-fetches the byte AFTER it - both must decode. One terminator is not
            // enough for that two-step; write a short run. Harmless for ordinary single-instruction
            // tests (their retire stops at the first boundary NOOP and never executes it).
            for (uint i = 0; i < NoopTerminatorRun; i++)
            {
                mem.WriteMemory(Program + (uint)code.Length + i, 0x03);
            }

            // Seed matched data memory (same big-endian bytes both engines see). GenericMachineMemory
            // is byte-addressed; write MSB-first to match the ND-500/microword big-endian view.
            if (memSeed != null)
            {
                foreach (MemCell cell in memSeed)
                {
                    WriteFuncMem(mem, cell.Addr, cell.Width, cell.Value);
                }
            }

            // Seed the architectural registers/flags, then force PC to the program address and B.
            MacroOracleNd500Bridge.ToNd500(icpu, seed);
            icpu.WriteRegister(IND500Cpu.ND500Register.P, Program);
            icpu.WriteRegister(IND500Cpu.ND500Register.B, bReg);
            // Mirror the microword pending-call seed on the functional answer key (see RunMicro).
            // CpuND500.PendingCallReturnAddress/PendingCallArgCount are INTERNAL to Emulated.HW (the
            // test assembly sees the public `regs` but not these), so set them via reflection rather
            // than force an InternalsVisibleTo into the shared Emulated.HW project. Only exercised by
            // the ENTER-family tests (pending seed != 0). [pending-call oracle seed 2026-08-04]
            if (pendingCallReturn != 0 || pendingArgCount != 0)
            {
                SeedFunctionalPendingCall(cpu, pendingCallReturn, pendingArgCount);
            }
            // TOS (top-of-stack) seed for the ENTSN/ENTM stack-overflow gate: those instructions STO
            // and build NO frame when newB + demand >= TOS, so a zero TOS would make the functional
            // answer key diverge from the micro stand-in (which has no TOS). Seed it high enough that
            // the test's frame fits. TOS is a public ND-500 register. [ENTSN/ENTM TOS seed 2026-08-04]
            if (tosSeed != 0)
            {
                icpu.WriteRegister(IND500Cpu.ND500Register.TOS, tosSeed);
            }

            // IN-TRAP-HANDLER CONTEXT, the functional engine's half of the same machine state.
            //
            // The microword engine already has this: the PCB bytes went in through memSeed, which
            // is literally where it reads them. The functional engine keeps the same facts in
            // ProcessControlBlock fields and regs.THA, so they are set here. Both engines end up in
            // the SAME state, reached through the door each one actually uses.
            //
            // Domain 0 is the one the harness runs in (CED defaults to 0), matching the PCB the
            // memory seed laid at PcbBase. [ENTT/RETT trap fixture, standoff 140]
            if (trapSeed != null)
            {
                RetroCore.CPU.ND500.CpuND500.ProcessControlBlock fpcb = cpu.GetPCB(0);
                fpcb.InsideTrapHandler = true;
                fpcb.PendingTrapNumber = trapSeed.TrapNumber;
                fpcb.TrappingPC = trapSeed.TrappingPc;
                fpcb.ResumePC = trapSeed.ResumePc;
                cpu.regs.THA = trapSeed.Tha;
            }

            // Execute exactly one instruction: drive clock cycles until the instruction retires.
            cpu.regs.PC = Program;
            int guard = 0;
            do
            {
                cpu.ExecuteOneClockCycle(false);
                if (++guard > 10000)
                {
                    throw new InvalidOperationException(
                        $"functional instruction did not retire within 10000 cycles at PC=0x{cpu.regs.PC:X8}");
                }
            }
            while (cpu.regs.Cycles > 0);

            memVals = ReadBack(memCheck, (a, w) => ReadFuncMem(mem, a, w));
            return MacroOracleNd500Bridge.FromNd500(icpu);
        }

        // Cached reflection handles for the two INTERNAL CpuND500 pending-call properties (see
        // RunFunctional). Resolved once; the ENTER-family tests are the only callers.
        private static readonly System.Reflection.PropertyInfo? _funcPendingReturn =
            typeof(CpuND500).GetProperty("PendingCallReturnAddress",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        private static readonly System.Reflection.PropertyInfo? _funcPendingArgCount =
            typeof(CpuND500).GetProperty("PendingCallArgCount",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        /// <summary>
        /// Seeds the functional CpuND500's INTERNAL pending-call state via reflection (the properties
        /// are internal to Emulated.HW; this keeps the seed test-side without an InternalsVisibleTo).
        /// </summary>
        private static void SeedFunctionalPendingCall(CpuND500 cpu, uint pendingCallReturn, uint pendingArgCount)
        {
            if (_funcPendingReturn == null || _funcPendingArgCount == null)
            {
                throw new InvalidOperationException(
                    "CpuND500.PendingCallReturnAddress/PendingCallArgCount not found - the ENTER-family " +
                    "oracle seed relies on these internal properties (renamed?)");
            }
            _funcPendingReturn.SetValue(cpu, pendingCallReturn);
            _funcPendingArgCount.SetValue(cpu, pendingArgCount);
        }

        /// <summary>Read back each checked cell via the engine-specific reader (big-endian).</summary>
        private static uint[] ReadBack(MemCell[]? memCheck, Func<uint, byte, uint> read)
        {
            if (memCheck == null || memCheck.Length == 0)
            {
                return Array.Empty<uint>();
            }
            uint[] vals = new uint[memCheck.Length];
            for (int i = 0; i < memCheck.Length; i++)
            {
                vals[i] = read(memCheck[i].Addr, memCheck[i].Width);
            }
            return vals;
        }

        // GenericMachineMemory is byte-addressed; the microword ArrayMicroMemory.Read/Write take a
        // width and are big-endian. Mirror that here so both engines' memory is byte-identical.
        private static void WriteFuncMem(GenericMachineMemory mem, uint addr, byte width, uint value)
        {
            for (int i = 0; i < width; i++)
            {
                int shift = (width - 1 - i) * 8;   // MSB first (big-endian)
                mem.WriteMemory(addr + (uint)i, (byte)((value >> shift) & 0xFF));
            }
        }

        private static uint ReadFuncMem(GenericMachineMemory mem, uint addr, byte width)
        {
            uint v = 0;
            for (int i = 0; i < width; i++)
            {
                v = (v << 8) | (uint)(mem.ReadMemory(addr + (uint)i) & 0xFF);   // MSB first
            }
            return v;
        }

        /// <summary>
        /// Write the instruction bytes to microword memory at <see cref="Program"/> plus a NOOP
        /// terminator so the boundary fetch of the next instruction reads a defined byte.
        /// </summary>
        private static void WriteCode(IMicroMemory mem, byte[] code)
        {
            for (uint i = 0; i < code.Length; i++)
            {
                mem.Write(Program + i, 1, code[i]);
            }
            // Run of NOOP terminators (see the functional side / NoopTerminatorRun for why a run).
            for (uint i = 0; i < NoopTerminatorRun; i++)
            {
                mem.Write(Program + (uint)code.Length + i, 1, 0x03);
            }
        }
    }
}
