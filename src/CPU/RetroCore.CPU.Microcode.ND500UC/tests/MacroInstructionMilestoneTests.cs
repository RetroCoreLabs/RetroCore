//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// MILESTONE 3a: the FIRST real macro instructions execute end to end through
    /// the REAL microcode of CONT-STORE-10611. From IDLE, the engine enters macro
    /// dispatch the way the real start path does (011377-011401 octal: DP:=P /
    /// PRF,ISAMP; PRF,START; JMPMAP PRF,PCONT - the full 3START context-load chain
    /// is shortcut by staging P and the macro registers directly), then executes
    /// W-type register instructions through their real map entries:
    /// </summary>
    /// <remarks>
    /// <para>Instructions covered (entries semantic-verified in the map doc
    /// <c>ND500-STANDARD-OPCODE-MAP-2026-08-11.md</c>):</para>
    /// <list type="bullet">
    /// <item>Wn + (opcodes 124B-127B) -> entry 000047B: `ALU,A+B ORA ORB ORD ORT
    ///   JMPMAP PRF,EOP SLOW2 W,PMEM ST,SAVA` - the whole integer add in ONE
    ///   microword, register and operand delivered by the OR-logic.</item>
    /// <item>Wn := (opcodes 014B-017B) -> entry 000002B: `ALU,BDIR ORB ORD ORT
    ///   JMPMAP PRF,EOP SLOW2 W,PMEM ST,SAVA` - register load/move.</item>
    /// <item>if=go (opcodes 304B/305B) -> entry 000270B: `COND,ZRO JMP SET
    ///   PRF,CEOPT 266` + the shared dispatch word 000266B `JMPMAP PRF,EOP SLOW2` -
    ///   a second instruction FAMILY (conditional branch riding the main-status Z
    ///   flag the previous ADD's ST,SAVA wrote).</item>
    /// </list>
    /// <para>Macro register homes are pinned by the context save/restore JMPREL
    /// tables at CS 010362+/010422+: I1-I4 = X#0-3 (so the tests stage and read
    /// <c>Regs.X</c>). Termination: an unmapped opcode dispatches to the real
    /// illegal entry 000453B (`ALU,OR A,XD,S2 B,BM#1 D,S2 REP SLOW1` - set S2 bit 1
    /// and spin), which is byte-real microcode behavior for undefined codes.</para>
    /// </remarks>
    [TestFixture]
    public class MacroInstructionMilestoneTests
    {
        private const int IdleLow = 0x120C;             // 011014B
        private const int IdleHigh = 0x1211;            // 011021B
        private const int DispatchEntry = 0x12FF;       // 011377B - DP:=P, PRF,ISAMP
        private const int EntryAddW = 0x027;            // 000047B - Wn +
        private const int EntryLoadW = 0x002;           // 000002B - Wn :=
        private const int EntryIfEqualGo = 0x0B8;       // 000270B - if=go
        private const int SharedBranchDispatch = 0x0B6; // 000266B - JMPMAP PRF,EOP
        private const int IllegalEntry = 0x12B;         // 000453B - illegal-code handler

        private const uint ProgramBase = 0x100;         // byte address of the staged program

        /// <summary>
        /// Boots the REAL init path to IDLE, stages a macro program in an attached
        /// memory, sets P at it, and parks the microprogram counter on the real
        /// dispatch sequence 011377-011401 (the way the taken-3START exit enters
        /// macro execution - context load shortcut for 3a).
        /// </summary>
        private static CpuND500UC DispatchReady(byte[] program, out ArrayMicroMemory memory)
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True, "init path must reach IDLE first");
            cpu.Run(10);                                // settle into the 011014/011015 spin

            memory = new ArrayMicroMemory(4096);
            for (int i = 0; i < program.Length; i++)
            {
                memory.Bytes[ProgramBase + i] = program[i];
            }
            cpu.Memory = memory;
            cpu.Regs.P = ProgramBase;
            cpu.State.Mpc = DispatchEntry;
            return cpu;
        }

        /// <summary>
        /// Runs the three dispatch words 011377/011400/011401 and asserts the
        /// JMPMAP landed on the expected first entry.
        /// </summary>
        private static void RunDispatch(CpuND500UC cpu, int expectedFirstEntry)
        {
            cpu.Tick();                                 // 011377: DP := P, PRF,ISAMP
            Assert.That((int)cpu.State.Mpc, Is.EqualTo(0x1300), "011377 must fall through to 011400");
            Assert.That(cpu.Regs.Dp, Is.EqualTo(cpu.Regs.P), "011377: DP := P");
            cpu.Tick();                                 // 011400: PRF,START (decodes the first instruction)
            Assert.That((int)cpu.State.Mpc, Is.EqualTo(0x1301), "011400 must fall through to 011401");
            Assert.That(cpu.Prefetch.HasInstruction, Is.True, "PRF,START must have decoded an instruction");
            cpu.Tick();                                 // 011401: JMPMAP PRF,PCONT
            Assert.That((int)cpu.State.Mpc, Is.EqualTo(expectedFirstEntry),
                $"JMPMAP must dispatch to CS {Convert.ToString(expectedFirstEntry, 8)}B, went to {Convert.ToString(cpu.State.Mpc, 8)}B");
        }

        /// <summary>
        /// THE MILESTONE: two back-to-back W register ADDs (entry 000047B, one
        /// microword each) execute through the real microcode with hand-computed
        /// results, and the final JMPMAP dispatches the NEXT (unmapped) opcode to
        /// the real illegal entry 000453B - two instructions back to back is the
        /// cleanest end-of-instruction proof.
        /// </summary>
        [Test]
        public void WAdd_RegisterToRegister_And_Constant_Through_Real_Microcode()
        {
            byte[] program =
            {
                0x55, 0xD0,     // "W2 + W1"  : opcode 125B (Wn+, n=2), operand address code 0xD0 = register R1
                0x54, 0x02,     // "W1 + 2"   : opcode 124B (Wn+, n=1), short-constant operand 2
                0x00,           // unmapped opcode -> illegal entry 000453B (terminator)
            };
            CpuND500UC cpu = DispatchReady(program, out _);
            cpu.Regs.X[0] = 0x11111111;                 // I1 (macro W1)
            cpu.Regs.X[1] = 0x22222222;                 // I2 (macro W2)
            cpu.Regs.X[2] = 0xDEADBEEF;                 // I3 - must stay untouched
            cpu.Regs.X[3] = 0x0BADF00D;                 // I4 - must stay untouched

            RunDispatch(cpu, EntryAddW);

            long ticksAtFirstEntry = cpu.TickCount;
            cpu.Tick();                                 // 000047: the WHOLE first ADD (one microword)
            Assert.That(cpu.Regs.X[1], Is.EqualTo(0x33333333u), "W2 := W2 + W1 (X#1 = I2)");
            Assert.That((int)cpu.State.Mpc, Is.EqualTo(EntryAddW),
                "JMPMAP PRF,EOP must dispatch straight into the SECOND add's entry (same entry 000047B)");

            cpu.Tick();                                 // 000047 again: W1 + short constant 2
            Assert.That(cpu.Regs.X[0], Is.EqualTo(0x11111113u), "W1 := W1 + 2 (sign-extended short constant)");
            Assert.That((int)cpu.State.Mpc, Is.EqualTo(IllegalEntry),
                "the terminator's unmapped opcode must dispatch to the illegal entry 000453B");
            Assert.That(cpu.TickCount - ticksAtFirstEntry, Is.EqualTo(2),
                "each W register ADD is exactly ONE microword");

            // Untouched registers and the P track (P addresses the CURRENT
            // instruction - now the terminator).
            Assert.That(cpu.Regs.X[2], Is.EqualTo(0xDEADBEEFu), "I3 untouched");
            Assert.That(cpu.Regs.X[3], Is.EqualTo(0x0BADF00Du), "I4 untouched");
            Assert.That(cpu.Regs.P, Is.EqualTo(ProgramBase + 4), "P tracks the current (terminator) instruction");

            // Hand-computed data status after the second add (0x11111111 + 2):
            // positive, nonzero, no carry, no overflow.
            Assert.That(cpu.Regs.S1 & Registers.S1Zero, Is.Zero, "Z clear");
            Assert.That(cpu.Regs.S1 & Registers.S1Sign, Is.Zero, "S clear");
            Assert.That(cpu.Regs.S1 & Registers.S1Carry, Is.Zero, "C clear");
            Assert.That(cpu.Regs.S1 & Registers.S1Overflow, Is.Zero, "O clear");

            // The illegal entry is REAL microcode: ALU,OR A,XD,S2 B,BM#1 D,S2 REP
            // SLOW1 - it sets S2 bit 1 (illegal instruction code). Since milestone
            // 5 the armed trap system (TRAPONOFF=1, the IDLE head left it armed)
            // then FORCES the trap entry 000627B out of the REP - the next tick
            // executes 000453B once, the tick after lands in the micro-trap
            // sorter (000627B is `JMP 011022`).
            cpu.Tick();                                 // 000453B: S2 |= bit 1, REP
            Assert.That((int)cpu.State.Mpc, Is.EqualTo(IllegalEntry), "000453B executes once");
            Assert.That(cpu.Regs.S2 & 2u, Is.Not.Zero, "S2 bit 1 (illegal instruction code) set by 000453B");
            cpu.Tick();                                 // trap force -> 000627B -> JMP 011022
            Assert.That((int)cpu.State.Mpc, Is.EqualTo(0x1212), "the trap force lands in the sorter at 011022B");
            Assert.That(cpu.Regs.TrapForces, Is.EqualTo(1), "exactly one hardware trap force");
            Assert.That((cpu.Regs.TrapOnOff, cpu.Regs.TrapLatched), Is.EqualTo((1u, true)), "the trap is latched, and the trap system stays on");
        }

        /// <summary>
        /// Hand-computed flag semantics: an ADD to exactly zero sets Z and C
        /// (carry out of bit 31), clears S and O - the data-status contract of
        /// ND-05.009.4 ch.11.1 via the microword's ST,SAVA.
        /// </summary>
        [Test]
        public void WAdd_To_Zero_Sets_Z_And_Carry()
        {
            byte[] program =
            {
                0x54, 0xD1,     // "W1 + W2"
                0x00,           // terminator
            };
            CpuND500UC cpu = DispatchReady(program, out _);
            cpu.Regs.X[0] = 5;
            cpu.Regs.X[1] = 0xFFFFFFFB;                 // -5

            RunDispatch(cpu, EntryAddW);
            cpu.Tick();

            Assert.That(cpu.Regs.X[0], Is.EqualTo(0u), "5 + (-5) = 0");
            Assert.That(cpu.Regs.S1 & Registers.S1Zero, Is.Not.Zero, "Z set");
            Assert.That(cpu.Regs.S1 & Registers.S1Carry, Is.Not.Zero, "C set (carry out of the adder)");
            Assert.That(cpu.Regs.S1 & Registers.S1Sign, Is.Zero, "S clear");
            Assert.That(cpu.Regs.S1 & Registers.S1Overflow, Is.Zero, "O clear");
        }

        /// <summary>
        /// SECOND FAMILY - conditional branch, TAKEN: W1+W2 gives zero (Z set via
        /// ST,SAVA), if=go (entry 000270B, COND,ZRO + PRF,CEOPT) branches through
        /// the shared dispatch word 000266B, and the instruction at the branch
        /// TARGET executes while the fall-through instruction does not.
        /// </summary>
        [Test]
        public void IfEqualGo_Taken_Branches_The_Prefetch()
        {
            byte[] program =
            {
                0x54, 0xD1,     // 0: "W1 + W2" -> 0, Z=1
                0xC4, 0x06,     // 2: if=go +6 (displacement relative to the branch instruction START -> target = 8)
                0x57, 0x03,     // 4: "W4 + 3" - fall-through, must NOT execute
                0x00, 0x00,     // 6: padding (never decoded)
                0x56, 0x04,     // 8: "W3 + 4" - branch target
                0x00,           // 10: terminator
            };
            CpuND500UC cpu = DispatchReady(program, out _);
            cpu.Regs.X[0] = 5;
            cpu.Regs.X[1] = 0xFFFFFFFB;                 // -5 -> sum 0 -> Z
            cpu.Regs.X[2] = 100;                        // I3 (macro W3)
            cpu.Regs.X[3] = 200;                        // I4 (macro W4)

            RunDispatch(cpu, EntryAddW);
            cpu.Tick();                                 // the ADD (Z=1 saved to S1)
            Assert.That((int)cpu.State.Mpc, Is.EqualTo(EntryIfEqualGo), "next dispatch = if=go entry 000270B");

            cpu.Tick();                                 // 000270: SET COND,ZRO + PRF,CEOPT, JMP 266
            Assert.That((int)cpu.State.Mpc, Is.EqualTo(SharedBranchDispatch), "000270B jumps to the shared dispatch word 000266B");

            cpu.Tick();                                 // 000266: JMPMAP PRF,EOP -> the TARGET instruction's entry
            Assert.That((int)cpu.State.Mpc, Is.EqualTo(EntryAddW), "branch taken: target ADD dispatched");
            Assert.That(cpu.Regs.P, Is.EqualTo(ProgramBase + 8), "P = branch target (start-relative displacement)");

            cpu.Tick();                                 // the target ADD: W3 + 4
            Assert.That(cpu.Regs.X[2], Is.EqualTo(104u), "target instruction executed (W3 += 4)");
            Assert.That(cpu.Regs.X[3], Is.EqualTo(200u), "fall-through instruction did NOT execute (W4 unchanged)");
            Assert.That((int)cpu.State.Mpc, Is.EqualTo(IllegalEntry), "terminator dispatched to 000453B");
            Assert.That(cpu.Regs.P, Is.EqualTo(ProgramBase + 10), "P at the terminator");
        }

        /// <summary>
        /// Conditional branch NOT taken: a nonzero sum clears Z, PRF,CEOPT falls
        /// through, and the fall-through instruction executes.
        /// </summary>
        [Test]
        public void IfEqualGo_NotTaken_FallsThrough()
        {
            byte[] program =
            {
                0x54, 0xD1,     // 0: "W1 + W2" -> 6, Z=0
                0xC4, 0x06,     // 2: if=go +6 - NOT taken
                0x57, 0x03,     // 4: "W4 + 3" - fall-through, MUST execute
                0x00,           // 6: terminator
                0x00,           // 7: (padding)
                0x56, 0x04,     // 8: "W3 + 4" - target side, must NOT execute
            };
            CpuND500UC cpu = DispatchReady(program, out _);
            cpu.Regs.X[0] = 5;
            cpu.Regs.X[1] = 1;                          // sum 6, Z clear
            cpu.Regs.X[2] = 100;
            cpu.Regs.X[3] = 200;

            RunDispatch(cpu, EntryAddW);
            cpu.Tick();                                 // ADD -> 6, Z=0
            cpu.Tick();                                 // 000270 (CEOPT arms: not taken)
            cpu.Tick();                                 // 000266 JMPMAP PRF,EOP -> fall-through
            Assert.That((int)cpu.State.Mpc, Is.EqualTo(EntryAddW), "fall-through ADD dispatched");
            Assert.That(cpu.Regs.P, Is.EqualTo(ProgramBase + 4), "P = fall-through instruction");

            cpu.Tick();                                 // W4 + 3
            Assert.That(cpu.Regs.X[3], Is.EqualTo(203u), "fall-through executed (W4 += 3)");
            Assert.That(cpu.Regs.X[2], Is.EqualTo(100u), "target-side instruction did NOT execute");
            Assert.That((int)cpu.State.Mpc, Is.EqualTo(IllegalEntry), "terminator dispatched to 000453B");
        }

        /// <summary>
        /// Register move through the real load entry 000002B (Wn := with a
        /// register-mode operand): B-bus OR delivery + ORD destination without ORA.
        /// </summary>
        [Test]
        public void WLoad_RegisterToRegister_Through_Entry2()
        {
            byte[] program =
            {
                0x0D, 0xD2,     // "W2 := W3" : opcode 015B (Wn:=, n=2), operand register R3
                0x00,           // terminator
            };
            CpuND500UC cpu = DispatchReady(program, out _);
            cpu.Regs.X[1] = 0;
            cpu.Regs.X[2] = 0xCAFEBABE;

            RunDispatch(cpu, EntryLoadW);
            cpu.Tick();                                 // 000002: ALU,BDIR ORB ORD ORT ... ST,SAVA

            Assert.That(cpu.Regs.X[1], Is.EqualTo(0xCAFEBABEu), "W2 := W3");
            Assert.That(cpu.Regs.X[2], Is.EqualTo(0xCAFEBABEu), "source unchanged");
            // BDIR is a logic function: S from bit 31, C/O cleared, Z clear.
            Assert.That(cpu.Regs.S1 & Registers.S1Sign, Is.Not.Zero, "S set (0xCAFEBABE bit 31)");
            Assert.That(cpu.Regs.S1 & Registers.S1Zero, Is.Zero, "Z clear");
            Assert.That(cpu.Regs.S1 & Registers.S1Carry, Is.Zero, "C clear (logic op)");
            Assert.That((int)cpu.State.Mpc, Is.EqualTo(IllegalEntry), "terminator dispatched");
        }

        /// <summary>
        /// The dispatch-map reconstruction carries its evidence grades (the oracle
        /// contract): the rows 3a rides on are semantic-verified, the user area is
        /// manual-documented, and unmapped codes route to the illegal entry.
        /// </summary>
        [Test]
        public void DispatchMap_Grades_And_IllegalRouting()
        {
            Assert.That(DispatchMap500.Lookup(0x54).Entry, Is.EqualTo((ushort)EntryAddW));
            Assert.That(DispatchMap500.Lookup(0x54).Grade, Is.EqualTo(MapGrade.SemanticVerified));
            Assert.That(DispatchMap500.Lookup(0x57).Entry, Is.EqualTo((ushort)EntryAddW), "register variants share the entry");
            Assert.That(DispatchMap500.Lookup(0xC4).Entry, Is.EqualTo((ushort)EntryIfEqualGo));
            Assert.That(DispatchMap500.Lookup(0xC5).Entry, Is.EqualTo((ushort)EntryIfEqualGo), "both displacement sizes share the entry");
            Assert.That(DispatchMap500.Lookup(0xFC34).Entry, Is.EqualTo((ushort)EntryAddW), "BYn + shares the add entry via ORT");
            Assert.That(DispatchMap500.Lookup(0x9E).Entry, Is.EqualTo((ushort)0x15C), "guide ch.16 user area: 236B -> 534B");
            Assert.That(DispatchMap500.Lookup(0x9E).Grade, Is.EqualTo(MapGrade.ManualDocumented));
            // 3c UPDATE: GO's semantics were confirmed by the differential
            // oracle (Oracle_Go_And_Noop) and the row was upgraded
            // FamilyInferred -> OracleVerified; the 266/452 ENTRY pick itself
            // stays unobservable (identical words - the grade's documented limit).
            Assert.That(DispatchMap500.Lookup(0xC0).Grade, Is.EqualTo(MapGrade.OracleVerified), "GO semantics oracle-verified 2026-08-11");
            Assert.That(DispatchMap500.Lookup(0x00).Entry, Is.EqualTo(DispatchMap500.IllegalEntry), "unmapped -> 000453B");
            Assert.That(DispatchMap500.Lookup(0x00).Grade, Is.EqualTo(MapGrade.Unmapped));
        }

        /// <summary>
        /// Trace summary for the report/TICK-MODEL: distinct control-store words
        /// and ticks per macro instruction on the taken-branch program.
        /// </summary>
        [Test]
        public void Macro_Dispatch_Trace_Summary()
        {
            byte[] program =
            {
                0x54, 0xD1,     // W1 + W2 -> 0 (Z)
                0xC4, 0x06,     // if=go +6 (taken)
                0x57, 0x03,
                0x00, 0x00,
                0x56, 0x04,     // target: W3 + 4
                0x00,
            };
            CpuND500UC cpu = DispatchReady(program, out _);
            cpu.Regs.X[0] = 5;
            cpu.Regs.X[1] = 0xFFFFFFFB;
            cpu.Regs.X[2] = 100;

            int[] before = new int[ControlStore.WordCount];
            Array.Copy(cpu.ExecCount, before, before.Length);
            long ticksBefore = cpu.TickCount;

            // 3 dispatch words + ADD + (270 + 266) + target ADD = 7 ticks to the
            // illegal-entry dispatch.
            for (int i = 0; i < 7; i++)
            {
                cpu.Tick();
            }
            Assert.That((int)cpu.State.Mpc, Is.EqualTo(IllegalEntry), "parked on the terminator's illegal entry");
            Assert.That(cpu.Prefetch.InstructionsCompleted, Is.EqualTo(3), "ADD, if=go, target ADD completed");

            int distinct = 0;
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int a = 0; a < ControlStore.WordCount; a++)
            {
                int n = cpu.ExecCount[a] - before[a];
                if (n > 0)
                {
                    distinct++;
                    sb.Append(Convert.ToString(a, 8)).Append('x').Append(n).Append(' ');
                }
            }
            TestContext.Out.WriteLine($"macro-dispatch ticks: {cpu.TickCount - ticksBefore}, distinct words: {distinct}");
            TestContext.Out.WriteLine(sb.ToString());
            TestContext.Out.WriteLine("per instruction: W+ = 1 tick (entry 47), if=go = 2 ticks (270 + 266), dispatch preamble = 3 ticks (11377/11400/11401)");
            Assert.That(distinct, Is.EqualTo(6), "11377, 11400, 11401, 47, 270, 266");
        }
    }
}
