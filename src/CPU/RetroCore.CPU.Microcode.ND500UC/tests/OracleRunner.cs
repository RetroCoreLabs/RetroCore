//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Memory; using RetroCore.SystemBus;
using NUnit.Framework;
using Nd500Reg = RetroCore.CPU.ND500.IND500Cpu.ND500Register;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// The DIFFERENTIAL ORACLE driver (milestone 3b part B - the first
    /// functional-vs-microword run for the CLASSIC ND-500): runs the SAME
    /// instruction bytes, from the SAME seeded architectural state and the SAME
    /// seeded memory, through BOTH engines - one macro instruction each - and
    /// compares the resulting <see cref="OracleState"/> plus any checked memory
    /// cells.
    /// </summary>
    /// <remarks>
    /// <para><b>Under test</b>: the microword <see cref="CpuND500UC"/> ticking the
    /// REAL CONT-STORE-10611 microcode - booted through the real init path to
    /// IDLE, then entered through the real dispatch sequence 011377-011401 and
    /// run until the prefetch retires exactly one instruction (PRF,EOP).</para>
    /// <para><b>Answer key</b>: the functional CpuND500 interpreter
    /// (package RetroCore.CPU.ND500 - the SINTRAN-proven CPU), run one instruction
    /// (one ExecuteOne call - the same convention
    /// as the ND5000 package's MacroInstructionOracle, which this driver
    /// mirrors).</para>
    /// <para><b>Outcomes</b>: MATCH (all compared state equal), DIVERGE (a
    /// difference - a FINDING to adjudicate: engine bug / wrong DispatchMap500
    /// row / functional-CPU bug, in that order of suspicion, with the MICROCODE
    /// as the authority), UNSUPPORTED (the microword engine threw
    /// NotImplementedException - coverage data, not failure). A functional-side
    /// throw is NOT tolerated - the answer key must answer.</para>
    /// </remarks>
    internal static class OracleRunner
    {
        /// <summary>Both engines start the instruction at this byte address.</summary>
        public const uint Program = 0x5000;

        private const int IdleLow = 0x120C;             // 011014B
        private const int IdleHigh = 0x1211;            // 011021B
        private const int DispatchEntry = 0x12FF;       // 011377B

        // NOOP (0x03) terminator run after the instruction bytes: the microword
        // PRF,EOP decodes the NEXT instruction to close the boundary, so the byte
        // after the instruction must decode (NOOP maps to the bare JMPMAP word
        // 000452B and is never executed - only decoded).
        private const int NoopTerminatorRun = 8;

        /// <summary>Outcome classification of one oracle case.</summary>
        public enum Outcome
        {
            /// <summary>All compared registers, flags and memory cells match.</summary>
            Match = 0,

            /// <summary>A compared value differs - a finding to adjudicate.</summary>
            Diverge = 1,

            /// <summary>The microword engine threw NotImplementedException -
            /// counted coverage data.</summary>
            Unsupported = 2,
        }

        /// <summary>A memory cell to seed into both engines / check after the run.</summary>
        public readonly struct MemCell
        {
            /// <summary>Byte address.</summary>
            public readonly uint Addr;

            /// <summary>Width in bytes (1/2/4).</summary>
            public readonly byte Width;

            /// <summary>Seed value (ignored for checks - actual bytes are read back).</summary>
            public readonly uint Value;

            /// <summary>Creates a cell.</summary>
            public MemCell(uint addr, byte width, uint value)
            {
                Addr = addr;
                Width = width;
                Value = value;
            }
        }

        /// <summary>
        /// One logical-to-physical page mapping for a TRANSLATED oracle run
        /// (milestone 6). Logical pages live in data segment 0; both CPUs are
        /// configured so the SAME logical page reaches the SAME physical page -
        /// each through its own table format (classic 16-bit entries for the
        /// microword engine, ND-05.009.4 32-bit entries for the functional CPU;
        /// the formats DIFFER, see TICK-MODEL milestone 6 - equivalence is in
        /// the MAPPING, not the encoding).
        /// </summary>
        public readonly struct MmuPage
        {
            /// <summary>Logical page number (LA >> 11) within data segment 0.</summary>
            public readonly uint LogicalPage;

            /// <summary>Physical page number (physical = page * 2048 + offset).</summary>
            public readonly uint PhysicalPage;

            /// <summary>Creates a mapping.</summary>
            public MmuPage(uint logicalPage, uint physicalPage)
            {
                LogicalPage = logicalPage;
                PhysicalPage = physicalPage;
            }
        }

        // ----- The classic-table layout staged for translated runs (engine
        // side; all physical byte addresses in the 64KB test memory).
        // PSTBASE = 0 (the LARG constant of microword 007771 is 0 in this
        // image - SINTRAN would patch it). -----
        private const uint MmuPs = 1;               // process segment number (PST entry 1)
        private const uint MmuDitPage = 2;          // DIT page (PST[PS] direct -> page 2 = 0x1000)
        private const uint MmuPsn = 3;              // data segment 0's physical segment number
        private const uint MmuIndexPage = 1;        // single-index page of PSN 3 (0x800)

        /// <summary>The outcome of one both-engine run.</summary>
        public sealed class Result
        {
            /// <summary>The classification.</summary>
            public Outcome Outcome;

            /// <summary>The register/flag/memory diff (answer-key value first);
            /// empty on MATCH.</summary>
            public string Diff = "";

            /// <summary>The NotImplementedException message on UNSUPPORTED.</summary>
            public string UnsupportedReason = "";

            /// <summary>Micro state (null on UNSUPPORTED).</summary>
            public OracleState? Micro;

            /// <summary>Functional (answer key) state.</summary>
            public OracleState? Functional;
        }

        /// <summary>
        /// Runs one instruction on both engines from the same seed and compares.
        /// P is forced to <see cref="Program"/> on both sides.
        /// </summary>
        /// <param name="code">The instruction bytes at <see cref="Program"/>.</param>
        /// <param name="seed">The architectural seed (both engines).</param>
        /// <param name="memSeed">Cells seeded into both memories.</param>
        /// <param name="memCheck">Cells compared after the run.</param>
        /// <param name="mmu">Translated-run mappings (milestone 6).</param>
        /// <param name="dataWritePermit">Write permit for translated runs.</param>
        /// <param name="functionalInstructions">How many macro instructions the
        /// functional answer key executes (milestone 8: the CALL/ENTS/RET round
        /// trips are multi-instruction runs).</param>
        /// <param name="microCompletions">How many PRF,EOP completions the
        /// microword engine runs for; 0 = same as
        /// <paramref name="functionalInstructions"/>. NOTE: a CALL never
        /// executes its own PRF,EOP (002347B dispatches the target's ENTS with
        /// PRF,PCONT), so a program with CALLs completes one FEWER per CALL.</param>
        /// <param name="privileged">Seed S1/ST1 bit 1 (PIA - "privileged
        /// instructions allowed") on BOTH sides - the page-op/RIOM privilege
        /// gate (milestone 12). The bit sits outside the compared flag set.</param>
        /// <param name="microSetup">Extra microword-engine staging invoked after
        /// the standard seed, before dispatch (milestone 12: PUWP table bits).</param>
        /// <param name="functionalSetup">The functional twin (SetPGUBit etc.).</param>
        /// <param name="budgetOverride">Microword budget for the whole run,
        /// replacing the per-completion default. The STRING family needs it: a
        /// BY SMOVE burns ~11 microwords PER ELEMENT, so a six-byte move
        /// overruns the 64-word default and throws before it can be compared.
        /// 0 = keep the default.</param>
        public static Result RunBoth(byte[] code, OracleState seed,
            MemCell[]? memSeed = null, MemCell[]? memCheck = null, MmuPage[]? mmu = null,
            bool dataWritePermit = true, int functionalInstructions = 1, int microCompletions = 0,
            bool privileged = false, Action<CpuND500UC>? microSetup = null,
            Action<RetroCore.CPU.ND500.CpuND500>? functionalSetup = null,
            int budgetOverride = 0)
        {
            Result r = new Result();
            if (microCompletions == 0)
            {
                microCompletions = functionalInstructions;
            }

            uint[] microMem;
            try
            {
                r.Micro = RunMicro(code, seed, memSeed, memCheck, mmu, dataWritePermit, microCompletions, out microMem,
                    privileged, microSetup, null, budgetOverride);
            }
            catch (NotImplementedException nie)
            {
                r.Outcome = Outcome.Unsupported;
                r.UnsupportedReason = nie.Message;
                return r;
            }

            r.Functional = RunFunctional(code, seed, memSeed, memCheck, mmu, dataWritePermit, functionalInstructions, out uint[] funcMem,
                privileged, functionalSetup);

            string diff = r.Functional.Diff(r.Micro);
            if (memCheck != null)
            {
                for (int i = 0; i < memCheck.Length; i++)
                {
                    if (funcMem[i] != microMem[i])
                    {
                        if (diff.Length != 0)
                        {
                            diff += "; ";
                        }
                        diff += $"mem[{memCheck[i].Addr:X}]={funcMem[i]:X8}!={microMem[i]:X8}";
                    }
                }
            }
            r.Diff = diff;
            r.Outcome = diff.Length == 0 ? Outcome.Match : Outcome.Diverge;
            return r;
        }

        /// <summary>
        /// One instruction on the MICROWORD ENGINE ALONE (milestone 7 - the
        /// host-math cross-check axis, the FppHostMathCrossCheckTests pattern):
        /// the run's result is GOLDEN; the caller decodes it back to a host
        /// double and asserts closeness to C# truth. Independent of the
        /// functional CPU - the axis that catches bugs both engines share
        /// (survey §1.2).
        /// </summary>
        public static OracleState RunMicroOnly(byte[] code, OracleState seed,
            MemCell[]? memSeed, MemCell[]? memCheck, out uint[] memVals, int microCompletions = 1,
            bool privileged = false, Action<CpuND500UC>? microSetup = null,
            Action<CpuND500UC>? microInspect = null, int budgetOverride = 0,
            Action<CpuND500UC>? microPerTick = null)
        {
            return RunMicro(code, seed, memSeed, memCheck, null, true, microCompletions, out memVals,
                privileged, microSetup, microInspect, budgetOverride, microPerTick);
        }

        /// <summary>
        /// One instruction on the microword engine: boot the REAL init path to
        /// IDLE, stage program + memory, seed the architectural state, enter the
        /// real dispatch sequence and tick until the prefetch retires exactly one
        /// instruction.
        /// </summary>
        private static OracleState RunMicro(byte[] code, OracleState seed,
            MemCell[]? memSeed, MemCell[]? memCheck, MmuPage[]? mmu, bool dataWritePermit,
            int microCompletions, out uint[] memVals,
            bool privileged = false, Action<CpuND500UC>? microSetup = null,
            Action<CpuND500UC>? microInspect = null, int budgetOverride = 0,
            Action<CpuND500UC>? microPerTick = null)
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            if (!cpu.RunUntil(IdleLow, IdleHigh, 200))
            {
                throw new InvalidOperationException("init path did not reach IDLE");
            }
            cpu.Run(10);                                // settle into the 011014/011015 spin

            ArrayMicroMemory mem = new ArrayMicroMemory(64 * 1024);
            for (uint i = 0; i < code.Length; i++)
            {
                mem.Bytes[Program + i] = code[i];
            }
            for (uint i = 0; i < NoopTerminatorRun; i++)
            {
                mem.Bytes[Program + (uint)code.Length + i] = 0x03;
            }
            if (memSeed != null)
            {
                for (int i = 0; i < memSeed.Length; i++)
                {
                    mem.Write(memSeed[i].Addr, memSeed[i].Width, memSeed[i].Value);
                }
            }
            cpu.Memory = mem;

            if (mmu != null)
            {
                // ── milestone 6: translated run - stage the CLASSIC tables the
                // REAL walker reads (16-bit entries; PSTBASE = 0) ──
                // PST[PS] = direct -> the DIT page; PST[PSN] = single-index ->
                // the index page; index entries at laPage*2.
                mem.Write(MmuPs * 2, 2, MmuDitPage);                        // PST[1]: mode 0 direct, page 2
                mem.Write(MmuPsn * 2, 2, 0x4000u | MmuIndexPage);           // PST[3]: mode 1 single-index
                // DIT (domain 0): data capability table at +100B; segment 0's
                // capability = [write-permitted] + PSN (bit 15 = WPM; 12-bit PSN
                // per the walker's 7777B masks). A read-only run (milestone 6b)
                // drops the WPM bit - the walker moves its complement into DCSEG
                // bit 7 (012135-012137) and the TSB entry denies writes.
                mem.Write(MmuDitPage * 2048 + 64 + 0 * 2, 2, (dataWritePermit ? 0x8000u : 0u) | MmuPsn);
                for (int i = 0; i < mmu.Length; i++)
                {
                    mem.Write(MmuIndexPage * 2048 + mmu[i].LogicalPage * 2, 2, mmu[i].PhysicalPage);
                }

                // The per-process MM state a REAL 3START would establish
                // (011506-011517): DPROCC = PON (data paging on, process 0),
                // scratch slot 0 = the PROCC restore image the walker reloads
                // (012140-012143, 012551-012554); IPROCC = 0 (instruction side
                // physical - the vertical slice). AL#17 = the packed context
                // word (IPROCC<<24 | DPROCC<<16 | PS) the PS walk reads at
                // 012025; AM#15/AM#14 = main/alternative domain 0.
                cpu.Regs.Dmm.Con1Write(0xF8);          // 370B, as 000645B at the start
                cpu.Regs.Dmm.Procc = MmsChannel.ProccPon;
                cpu.Regs.Dmm.Scrf[0] = (ushort)MmsChannel.ProccPon;
                cpu.Regs.Imm.Scrf[0] = 0;
                cpu.Regs.Al[15] = (MmsChannel.ProccPon << 16) | MmuPs;      // AL#17 (octal)
                cpu.Regs.Am[13] = 0;                                        // AM#15: main domain
                cpu.Regs.Am[12] = 0;                                        // AM#14: alternative domain
            }

            // Seed AFTER the boot (the init path clears S1/registers it owns).
            Registers r = cpu.Regs;
            r.P = Program;
            r.L = seed.L;
            r.B = seed.B;
            r.R = seed.R;
            for (int i = 0; i < 4; i++)
            {
                r.X[i] = seed.X[i];
                r.Am[i] = seed.A[i];
                r.Al[i] = seed.E[i];
            }
            r.S1 = PackFlags(seed);
            if (privileged)
            {
                // S1 bit 1 = privileged instructions allowed (the page-op/RIOM
                // entry gate `ALU,AND A,XD,S1 B,BM#1`; same bit as the
                // functional PIA - milestone 12).
                r.S1 |= 1u << 1;
            }
            // TOS home on the microword side = AM#7 (the ENTS overflow compare
            // 002421B `A,AM#34 B,AM#7 COND,MCRY` - milestone 8, INFERRED home).
            r.Am[7] = seed.Tos;
            // THA home on the microword side = AL#7: the context LOAD table
            // drives register-22 (THA) into it at 010451B, and the trap
            // dispatch reads a handler address through it at 011623B.
            r.Al[7] = seed.Tha;
            microSetup?.Invoke(cpu);

            // The real dispatch sequence (the taken-3START exit idiom): 011377
            // DP:=P / 011400 PRF,START / 011401 JMPMAP PRF,PCONT.
            cpu.State.Mpc = DispatchEntry;
            cpu.Tick();
            cpu.Tick();
            cpu.Tick();

            // Tick until PRF,EOP retires the requested number of instructions
            // (the whole microword that carries the EOP has executed by then -
            // memory writes included). A translated run may take a TSB-miss
            // micro trap first: the REAL walker (~150 words) runs before the
            // instruction retries - hence the larger budget. Milestone 8:
            // multi-instruction runs (CALL/ENTS/RET round trips) scale the
            // budget per completion; a CALL itself never EOPs (002347B uses
            // PRF,PCONT), its ~10 words ride on the following ENTS's slice.
            // Milestone 12: budgetOverride covers the long-running one-off
            // instructions (CPGU/CWIP sweep the whole 1024-group PUWP table -
            // ~15K microwords in one macro instruction).
            int budget = budgetOverride > 0 ? budgetOverride : (mmu != null ? 800 : 64) * microCompletions;
            int guard = 0;
            // ── The CS PATH ring: every microword address visited on this run.
            // A run that does not retire is nearly always a DISPATCH problem
            // (the map sent the opcode to the illegal entry 000453B and the
            // trap writer's ~60 words then eat the budget), and the parked
            // address alone cannot tell that apart from a genuine long
            // instruction. Printing the path makes the first hop - the map
            // entry - visible, which is the answer 90% of the time. Cheap: the
            // ring is only formatted on the failure throw. ──
            ushort[] path = new ushort[budget + 1];
            int pathCount = 0;
            while (cpu.Prefetch.InstructionsCompleted < microCompletions)
            {
                if (pathCount < path.Length)
                {
                    path[pathCount++] = (ushort)cpu.State.Mpc;
                }
                microPerTick?.Invoke(cpu);   // per-tick register-walk hook (diagnostics)
                cpu.Tick();
                if (++guard > budget)
                {
                    System.Text.StringBuilder sb = new System.Text.StringBuilder();
                    for (int i = 0; i < pathCount; i++)
                    {
                        sb.Append(Convert.ToString(path[i], 8)).Append(' ');
                    }
                    throw new InvalidOperationException(
                        $"instruction did not retire within {budget} microwords (parked at CS {Convert.ToString(cpu.State.Mpc, 8)}B)"
                        + $"; opcode 0x{cpu.Prefetch.Opcode:X4} dispatched to {Convert.ToString(cpu.Prefetch.MapEntry, 8)}B"
                        + $" ({DispatchMap500.Lookup(cpu.Prefetch.Opcode).Grade}); CS path: {sb}");
                }
            }

            memVals = ReadBackMicro(mem, memCheck);
            microInspect?.Invoke(cpu);
            return SnapshotMicro(cpu);
        }

        private static uint PackFlags(OracleState seed)
        {
            uint s1 = 0;
            if (seed.Zro != 0)
            {
                s1 |= Registers.S1Zero;
            }
            if (seed.Cry != 0)
            {
                s1 |= Registers.S1Carry;
            }
            if (seed.Sgn != 0)
            {
                s1 |= Registers.S1Sign;
            }
            if (seed.Ovfl != 0)
            {
                s1 |= Registers.S1Overflow;
            }
            if (seed.K != 0)
            {
                // K = S1/ST1 bit 8 on BOTH sides (milestone 7 pin - Registers.S1K;
                // the functional Registers.cs packs/unpacks K at bit 8 as well).
                s1 |= Registers.S1K;
            }
            return s1;
        }

        private static OracleState SnapshotMicro(CpuND500UC cpu)
        {
            Registers r = cpu.Regs;
            OracleState s = new OracleState
            {
                P = r.P,
                L = r.L,
                B = r.B,
                R = r.R,
                Zro = (r.S1 & Registers.S1Zero) != 0 ? 1 : 0,
                Cry = (r.S1 & Registers.S1Carry) != 0 ? 1 : 0,
                Sgn = (r.S1 & Registers.S1Sign) != 0 ? 1 : 0,
                Ovfl = (r.S1 & Registers.S1Overflow) != 0 ? 1 : 0,
                K = (r.S1 & Registers.S1K) != 0 ? 1 : 0,
                Tos = r.Am[7],          // TOS home = AM#7 (milestone 8/9)
                Tha = r.Al[7],          // THA home = AL#7 (010451B / 011623B)
            };
            for (int i = 0; i < 4; i++)
            {
                s.X[i] = r.X[i];
                s.A[i] = r.Am[i];
                s.E[i] = r.Al[i];
            }
            return s;
        }

        private static uint[] ReadBackMicro(ArrayMicroMemory mem, MemCell[]? memCheck)
        {
            if (memCheck == null)
            {
                return Array.Empty<uint>();
            }
            uint[] vals = new uint[memCheck.Length];
            for (int i = 0; i < memCheck.Length; i++)
            {
                vals[i] = mem.Read(memCheck[i].Addr, memCheck[i].Width);
            }
            return vals;
        }

        /// <summary>
        /// One instruction on the FUNCTIONAL CpuND500 ALONE - the twin of
        /// <see cref="RunMicroOnly"/>. Needed for the string instructions the
        /// microword dispatch map does not claim (SMOVN, SFILLN, SCOPA/SCOPT,
        /// the SMV* family, the scan/skip/span group): those cannot be run
        /// differentially at all, so the only way to pin their behaviour is to
        /// execute the answer key on its own and read the memory back.
        /// </summary>
        /// <param name="code">The instruction bytes at <see cref="Program"/>.</param>
        /// <param name="seed">The architectural seed.</param>
        /// <param name="memSeed">Cells seeded into memory.</param>
        /// <param name="memCheck">Cells read back after the run.</param>
        /// <param name="memVals">The read-back values.</param>
        /// <param name="functionalInstructions">Macro instructions to execute.</param>
        /// <param name="privileged">
        /// Whether privileged instructions are allowed.
        /// </param>
        /// <param name="functionalSetup">
        /// Called with the processor just before the first instruction.
        /// </param>
        /// <returns>The final architectural state.</returns>
        public static OracleState RunFunctionalOnly(byte[] code, OracleState seed,
            MemCell[]? memSeed, MemCell[]? memCheck, out uint[] memVals,
            int functionalInstructions = 1, bool privileged = false, Action<RetroCore.CPU.ND500.CpuND500>? functionalSetup = null)
        {
            return RunFunctional(code, seed, memSeed, memCheck, null, true, functionalInstructions, out memVals, privileged, functionalSetup);
        }

        /// <summary>
        /// One instruction on the functional CpuND500 (mirrors the ND5000
        /// package's MacroInstructionOracle.RunFunctional): seed the same state,
        /// run one ExecuteOne call per instruction.
        /// </summary>
        private static OracleState RunFunctional(byte[] code, OracleState seed,
            MemCell[]? memSeed, MemCell[]? memCheck, MmuPage[]? mmu, bool dataWritePermit,
            int functionalInstructions, out uint[] memVals,
            bool privileged = false, Action<RetroCore.CPU.ND500.CpuND500>? functionalSetup = null)
        {
            // A bus with nothing but 1 MB of RAM on it, from address 0.
            RetroCore.SystemBus.SystemBus mem = FunctionalMemory.Create(1 * 1024 * 1024);
            RetroCore.CPU.ND500.CpuND500 cpu = new RetroCore.CPU.ND500.CpuND500(
                new RetroCore.CPU.ND500.Registers(), mem);
            RetroCore.CPU.ND500.IND500Cpu icpu = cpu;

            if (mmu != null)
            {
                // ── milestone 6: the EQUIVALENT mapping on the functional CPU,
                // through ITS table format (ND-05.009.4 32-bit entries) - the
                // guest PST at PSTP + the shadow capability table (PS = 0 keeps
                // the capability read on the shadow PCB). Data MMU only - the
                // vertical slice fetches instructions physically on both sides. ──
                const uint pstp = 0x80000;              // functional guest PST
                const uint ptPage = 0x81000 / 2048;     // one single-index page table
                cpu.PSTP = pstp;
                // PST[PSN] = single-index (PS_ASI in bits 31-30 = 01), page table page.
                WriteFuncMem(mem, pstp + MmuPsn * 4, 4, (1u << 30) | ptPage);
                for (int i = 0; i < mmu.Length; i++)
                {
                    // 32-bit PTE: page number in bits 29-0, bit 31 = write protect (0).
                    WriteFuncMem(mem, ptPage * 2048 + mmu[i].LogicalPage * 4, 4, mmu[i].PhysicalPage);
                }
                // Seg 0 capability: DC_WRP (bit 15) mirrors the classic WPM bit.
                cpu.SetDataCapability(0, 0, (ushort)((dataWritePermit ? 0x8000 : 0) | MmuPsn));
                cpu.EnableDataMMU();
            }

            for (uint i = 0; i < code.Length; i++)
            {
                mem.WriteMemory(Program + i, code[i]);
            }
            for (uint i = 0; i < NoopTerminatorRun; i++)
            {
                mem.WriteMemory(Program + (uint)code.Length + i, 0x03);
            }
            if (memSeed != null)
            {
                for (int i = 0; i < memSeed.Length; i++)
                {
                    WriteFuncMem(mem, memSeed[i].Addr, memSeed[i].Width, memSeed[i].Value);
                }
            }

            icpu.WriteRegister(Nd500Reg.P, Program);
            icpu.WriteRegister(Nd500Reg.L, seed.L);
            icpu.WriteRegister(Nd500Reg.B, seed.B);
            icpu.WriteRegister(Nd500Reg.R, seed.R);
            for (int i = 0; i < 4; i++)
            {
                icpu.WriteRegister((Nd500Reg)((int)Nd500Reg.I1 + i), seed.X[i]);
                icpu.WriteRegister((Nd500Reg)((int)Nd500Reg.A1 + i), seed.A[i]);
                icpu.WriteRegister((Nd500Reg)((int)Nd500Reg.E1 + i), seed.E[i]);
            }
            // ST1: only the four main flags, at the SAME bit positions the
            // microword S1 uses (Z=5 C=6 S=7 O=9 - see OracleState remarks).
            icpu.WriteRegister(Nd500Reg.ST1, PackFlags(seed) | (privileged ? 1u << 1 : 0u));    // bit 1 = PIA
            cpu.regs.TOS = seed.Tos;                    // milestone 8: the ENTS overflow limit
            cpu.regs.THA = seed.Tha;                    // the tha=: store's source
            functionalSetup?.Invoke(cpu);

            cpu.regs.PC = Program;
            for (int n = 0; n < functionalInstructions; n++)
            {
                // One call is one whole instruction (or one trap taken). 0 means nothing ran.
                if (cpu.ExecuteOne() == 0)
                {
                    throw new InvalidOperationException(
                        $"functional instruction did not run at PC=0x{cpu.regs.PC:X8}");
                }
            }

            memVals = ReadBackFunc(mem, memCheck);

            uint st1 = icpu.ReadRegister(Nd500Reg.ST1);
            OracleState s = new OracleState
            {
                P = icpu.ReadRegister(Nd500Reg.P),
                L = icpu.ReadRegister(Nd500Reg.L),
                B = icpu.ReadRegister(Nd500Reg.B),
                R = icpu.ReadRegister(Nd500Reg.R),
                Zro = (st1 & Registers.S1Zero) != 0 ? 1 : 0,
                Cry = (st1 & Registers.S1Carry) != 0 ? 1 : 0,
                Sgn = (st1 & Registers.S1Sign) != 0 ? 1 : 0,
                Ovfl = (st1 & Registers.S1Overflow) != 0 ? 1 : 0,
                K = (st1 & Registers.S1K) != 0 ? 1 : 0,
                Tos = cpu.regs.TOS,     // milestone 9: TOS joins the compare
                Tha = cpu.regs.THA,     // THA joins the compare with tha=:
            };
            for (int i = 0; i < 4; i++)
            {
                s.X[i] = icpu.ReadRegister((Nd500Reg)((int)Nd500Reg.I1 + i));
                s.A[i] = icpu.ReadRegister((Nd500Reg)((int)Nd500Reg.A1 + i));
                s.E[i] = icpu.ReadRegister((Nd500Reg)((int)Nd500Reg.E1 + i));
            }
            return s;
        }

        // The RAM is byte-addressed; write/read MSB-first so both
        // engines' memory is byte-identical (the ND-500 is big-endian).
        private static void WriteFuncMem(RetroCore.SystemBus.SystemBus mem, uint addr, byte width, uint value)
        {
            for (int i = 0; i < width; i++)
            {
                int shift = (width - 1 - i) * 8;
                mem.WriteMemory(addr + (uint)i, (byte)((value >> shift) & 0xFF));
            }
        }

        private static uint[] ReadBackFunc(RetroCore.SystemBus.SystemBus mem, MemCell[]? memCheck)
        {
            if (memCheck == null)
            {
                return Array.Empty<uint>();
            }
            uint[] vals = new uint[memCheck.Length];
            for (int i = 0; i < memCheck.Length; i++)
            {
                uint v = 0;
                for (int b = 0; b < memCheck[i].Width; b++)
                {
                    v = (v << 8) | (uint)(mem.ReadMemory(memCheck[i].Addr + (uint)b) & 0xFF);
                }
                vals[i] = v;
            }
            return vals;
        }

        /// <summary>
        /// Per-family tally the corpus tests accumulate and print (the report the
        /// milestone asks for: match / diverge / unsupported per family).
        /// </summary>
        public sealed class Tally
        {
            /// <summary>Family name (for the printout).</summary>
            public readonly string Family;

            /// <summary>MATCH count.</summary>
            public int Match;

            /// <summary>DIVERGE count.</summary>
            public int Diverge;

            /// <summary>UNSUPPORTED count.</summary>
            public int Unsupported;

            private readonly System.Text.StringBuilder _diverges = new System.Text.StringBuilder();

            // ── NAMED, EXPECTED DIVERGENCES (2026-09-22) ─────────────────────────────────
            // A family gate that asserts ZERO diverges is the right default, and loosening it
            // to "a few are fine" would let a real regression in behind a known one. This
            // allows specific cases BY NAME instead, and it is deliberately awkward to abuse:
            //   - any divergence NOT on the list still fails, exactly as before;
            //   - an allowed case that STOPS diverging also fails, so the allowance cannot
            //     outlive the problem it documents and quietly hide a later regression.
            // Added for the single-precision rounding question (plan T4.2): three cases differ
            // by ONE ULP between the lanes (0.1+0.2 -> 3FCCCCCC vs 3FCCCCCD and the like). That
            // is an open, documented question about which rounding is right, not a pass.
            private readonly System.Collections.Generic.HashSet<string> _allowed
                = new System.Collections.Generic.HashSet<string>(System.StringComparer.Ordinal);
            private readonly System.Collections.Generic.HashSet<string> _allowedSeen
                = new System.Collections.Generic.HashSet<string>(System.StringComparer.Ordinal);

            /// <summary>Case names whose divergence is KNOWN and documented. Every other
            /// divergence still fails, and each name listed here MUST actually diverge.</summary>
            public void AllowKnownDiverge(params string[] caseNames)
            {
                for (int i = 0; i < caseNames.Length; i++)
                {
                    _allowed.Add(caseNames[i]);
                }
            }

            /// <summary>Creates a tally.</summary>
            public Tally(string family)
            {
                Family = family;
            }

            /// <summary>Counts one result (recording any divergence detail).</summary>
            public void Count(string caseName, Result r)
            {
                switch (r.Outcome)
                {
                    case Outcome.Match:
                        Match++;
                        break;
                    case Outcome.Unsupported:
                        Unsupported++;
                        if (Unsupported <= 3 && r.UnsupportedReason.Length != 0)
                        {
                            // Diagnostics: the first few reasons per family (a
                            // family that is EXPECTED green going unsupported
                            // is otherwise invisible in the tally).
                            _diverges.Append($"  UNSUPPORTED {caseName}: {r.UnsupportedReason}\n");
                        }
                        break;
                    default:
                        if (_allowed.Contains(caseName))
                        {
                            _allowedSeen.Add(caseName);
                            _diverges.Append($"  known-diverge {caseName}: {r.Diff}\n");
                            break;
                        }
                        Diverge++;
                        _diverges.Append($"  DIVERGE {caseName}: {r.Diff}\n");
                        break;
                }
            }

            /// <summary>Prints the tally and asserts ZERO diverges.</summary>
            public void AssertAndPrint()
            {
                TestContext.Out.WriteLine(
                    $"oracle tally [{Family}]: match={Match} diverge={Diverge} unsupported={Unsupported}"
                    + (_allowed.Count != 0 ? $" known-diverge={_allowedSeen.Count}/{_allowed.Count}" : ""));
                if (_diverges.Length != 0)
                {
                    TestContext.Out.WriteLine(_diverges.ToString());
                }
                Assert.That(Diverge, Is.Zero, $"{Family}: DIVERGE(s) found:\n{_diverges}");

                // An allowance that no longer fires is a stale allowance: the case now MATCHES,
                // so the documented problem is gone and the entry must be removed rather than
                // left to mask a future regression on that same case.
                foreach (string name in _allowed)
                {
                    Assert.That(_allowedSeen.Contains(name), Is.True,
                        $"{Family}: '{name}' is listed as a KNOWN divergence but did NOT diverge. "
                        + "If it is fixed, delete the AllowKnownDiverge entry; "
                        + "leaving it would hide a later regression on this case");
                }
                Assert.That(Match, Is.GreaterThan(0), $"{Family}: the family must have at least one MATCH");
            }
        }
    }
}
