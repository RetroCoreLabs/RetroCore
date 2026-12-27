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
    /// 2026-08-24 - the AM#37 CALL-TRANSFER INTERLOCK and the monitor-call
    /// capability gate at 002356B/002357B, run WITHOUT a SINTRAN boot.
    /// <para><b>What AM#37 is.</b> Carved from the RAW CONT-STORE-10611 words
    /// (DSEL, bits 115-106, reads 0637B = <c>D,AM#37</c> on every writer, and the
    /// immediates come from the raw CS0/SARG part - so none of this rests on the
    /// rendered <c>CONT-STORE-10611.md</c> listing):</para>
    /// <list type="table">
    /// <item><term>002346B</term><description><c>ALU,FZRO D,AM#37</c> - AM#37 := 0.
    /// The CALL transfer word, one after 002345B <c>A,P D,L SET COND,ENTER
    /// PRF,START</c>. The only word in the whole 8192-word image that writes an
    /// UNCONDITIONAL zero.</description></item>
    /// <item><term>002414B</term><description><c>ALU,BDIR AD,PC B,AL#37 D,AM#37
    /// JMPMAP PRF,EOP</c> - the 002412B-002414B return, which RESTORES both PC
    /// and the interlock from AL#37, so its value is data.</description></item>
    /// <item><term>002450B</term><description><c>ALU,FONE D,AM#37 JMPMAP PRF,EOP</c>
    /// - AM#37 := -1, the ENTER/ENTS completion.</description></item>
    /// <item><term>002453B, 010542B, 011734B</term><description>SARG 177777 -&gt;
    /// AM#37 := -1.</description></item>
    /// <item><term>011370B</term><description>SARG 177777 -&gt; AM#37 := -1, on the
    /// page-fault walk tail's NO-CALL arm (reached from 010200B / 010202B /
    /// 010301B / 012336B / 012340B).</description></item>
    /// <item><term>011624B</term><description>SARG 000001 -&gt; AM#37 := +1, the THA
    /// trap-vector handler read (011622B-011626B); 011617B <c>A-1 A,AM#37
    /// COND,MZRO</c> reads that +1 back as the double-trap test.</description></item>
    /// </list>
    /// <para>The page-fault walk tail spells the meaning out: 012335B latches
    /// <c>AM#37 == 0</c> and 012336B branches on it - zero resumes the CALL at its
    /// saved anchor (012337B <c>A,AM#36 D,DP</c>), non-zero goes to 011370B and
    /// keeps P. So <b>AM#37 == 0 means exactly "a CALL transfer is in flight"</b>.</para>
    /// <para><b>Why the gate matters.</b> The instruction-MMU capability walk ends
    /// at 012251B-012253B; an INDIRECT capability (bit 15 - a monitor call or
    /// another domain) jumps to 002354B, where 002356B <c>A,AM#37 SET COND,MZRO</c>
    /// plus 002357B <c>C,SEQ T,NEXT F,JMP 002353B</c> demand AM#37 == 0. Anything
    /// else falls into 002353B <c>S2 |= BM#3</c> = instruction sequence error,
    /// which traps, runs the THA-VEC lookup and prints TRAP HANDLER MISSING.
    /// MEASURED on the cpu-stat boot: 88 gate visits whose last AM#37 writer was
    /// 002346B passed; the 2 whose last writer was 011370B / 011624B took the ISE
    /// arm, and that IS the TRAP HANDLER MISSING failure.</para>
    /// <para><b>What these tests assert.</b> That the ISE arm is the microcode
    /// working correctly - a legitimate refusal of an entry into an indirect
    /// capability that did not come through a CALL - and that the engine's
    /// instrument names the writer that decided it. They are the fast stand-in
    /// for a 4-minute boot: no SINTRAN, no disc, a handful of ticks each.</para>
    /// </summary>
    [TestFixture]
    public sealed class Am37CallInterlockGateTests
    {
        // Control-store addresses, octal in the name, hex in the value.
        private const int Cs002346 = 0x4E6;      // FZRO D,AM#37            - CALL transfer
        private const int Cs002353 = 0x4EB;      // S2 |= BM#3              - ISE arm
        private const int Cs002356 = 0x4EE;      // A,AM#37 SET COND,MZRO   - the gate
        private const int Cs002357 = 0x4EF;      // C,SEQ T,NEXT F,JMP 002353
        private const int Cs002360 = 0x4F0;      // A,AL#36 D,AM#31         - the PASS arm
        private const int Cs002414 = 0x50C;      // B,AL#37 D,AM#37         - restore from AL#37
        private const int Cs002450 = 0x528;      // FONE D,AM#37            - ENTER done
        private const int Cs002453 = 0x52B;      // SARG 177777 D,AM#37
        private const int Cs010542 = 0x1162;     // SARG 177777 D,AM#37
        private const int Cs011370 = 0x12F8;     // SARG 177777 D,AM#37     - walk tail, no CALL
        private const int Cs011624 = 0x1394;     // SARG 000001 D,AM#37     - THA vector read
        private const int Cs011734 = 0x13DC;     // SARG 177777 D,AM#37

        /// <summary>DSEL code for <c>D,AM#37</c>: 0600B (AM base) + 37B = 0637B.</summary>
        private const int DselAm37 = 0x19F;

        /// <summary>S2 bit 3 - BM#3, the instruction-sequence-error bit 002353B ORs in.</summary>
        private const uint S2InstructionSequenceError = 1u << 3;

        private static CpuND500UC FreshEngine()
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            return cpu;
        }

        /// <summary>
        /// Runs 002346B <c>ALU,FZRO D,AM#37 CSAVE C,SEQ T,NEXT F,JMP 002350</c> -
        /// the CALL transfer word - on its own.
        /// <para>The word CONSUMES a condition it does not select: the selection is
        /// COND,ENTER, latched one word earlier by 002345B <c>A,P D,L SET
        /// COND,ENTER PRF,START</c> (does the CALL target hold an ENTER?). 002345B
        /// itself cannot run here because its PRF,START needs a decodable
        /// instruction stream at P, which is a whole macro-program fixture for a
        /// test about a register write. So the selection is seeded directly, which
        /// is exactly what 002345B would have left behind. The AM#37 write is
        /// unconditional in the word, so which way the branch then goes is
        /// irrelevant to what is being measured.</para>
        /// </summary>
        private static void RunTheCallTransferWord(CpuND500UC cpu)
        {
            cpu.State.CondSelected = Conditions.CondEnter;      // as 002345B leaves it
            cpu.State.Mpc = Cs002346;
            cpu.Run(1);
        }

        /// <summary>
        /// THE CARVE, pinned against the real image: every microword this
        /// investigation names really does write AM#37, and really does write the
        /// value claimed. If a later field-extraction change moves DSEL or SARG
        /// this test fails LOUDLY instead of quietly invalidating the reasoning
        /// built on top of it.
        /// </summary>
        [Test]
        public void Am37_Writers_AreExactlyTheCarvedWordsWithTheCarvedValues()
        {
            CpuND500UC cpu = FreshEngine();

            // EXHAUSTIVE, not a spot check: sweep all 8192 words for DSEL 0637B.
            // The claim this whole investigation rests on is "002346B is the only
            // word that takes the interlock", and only a full sweep can say that.
            int[] writers = { Cs002346, Cs002414, Cs002450, Cs002453, Cs010542, Cs011370, Cs011624, Cs011734 };
            System.Collections.Generic.List<int> found = new System.Collections.Generic.List<int>();
            for (int a = 0; a < ControlStore.WordCount; a++)
            {
                if (cpu.Cache.Words[a].DSelect == DselAm37)
                {
                    found.Add(a);
                }
            }
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < found.Count; i++)
            {
                sb.Append(System.Convert.ToString(found[i], 8)).Append("B ");
            }
            Assert.That(found.ToArray(), Is.EqualTo(writers),
                $"the AM#37 writers in CONT-STORE-10611 must be exactly the carved eight; found: {sb}");

            // 002346B is the FZRO - the only zero. ALU,FZRO is an ALU function,
            // not an immediate, so the proof that it is zero is the ALU code plus
            // an empty SARG; the executed check is the next test.
            Assert.That((int)cpu.Cache.Words[Cs002346].Sarg, Is.EqualTo(0),
                "002346B carries no immediate - it is ALU,FZRO");

            // The -1 writers all carry SARG = 177777B, sign-extended to 0xFFFFFFFF.
            int[] minusOne = { Cs002453, Cs010542, Cs011370, Cs011734 };
            for (int i = 0; i < minusOne.Length; i++)
            {
                Assert.That((int)cpu.Cache.Words[minusOne[i]].Sarg, Is.EqualTo(0xFFFF),
                    $"CS {System.Convert.ToString(minusOne[i], 8)}B must carry SARG 177777B");
            }

            // 011624B is the ODD ONE OUT and the whole reason this file exists:
            // the THA trap-vector read writes +1, not -1, so 011617B's
            // `A-1 A,AM#37 SET COND,MZRO` double-trap test can see it.
            Assert.That((int)cpu.Cache.Words[Cs011624].Sarg, Is.EqualTo(1),
                "011624B (THA vector read) must carry SARG 000001B - the trap-handler-entered mark");

            // The gate itself: 002356B READS AM#37 (no destination) and 002357B
            // is the delayed C,SEQ that consumes the latched condition.
            Assert.That((int)cpu.Cache.Words[Cs002356].DSelect, Is.EqualTo(0),
                "002356B must not write anything - it only drives AM#37 into the condition");
            Assert.That((int)cpu.Cache.Words[Cs002356].Set, Is.Not.EqualTo(0),
                "002356B must SET the condition selection (COND,MZRO)");
            Assert.That((int)cpu.Cache.Words[Cs002357].CSeq, Is.Not.EqualTo(0),
                "002357B must consume the condition (C,SEQ)");
        }

        /// <summary>
        /// THE PASS ARM. 002346B <c>FZRO D,AM#37</c> is executed for real, then the
        /// gate: AM#37 == 0 -&gt; 002357B falls through to 002360B, the arm that
        /// carries an indirect capability on to 010470B (the ND-100 monitor call)
        /// or 012454B. This is the 88-out-of-90 case from the boot.
        /// </summary>
        [Test]
        public void Gate_AfterTheCallTransferWord_TakesThePassArm()
        {
            CpuND500UC cpu = FreshEngine();

            // Poison AM#37 first, so a gate that passes because the register
            // happened to start at zero cannot be mistaken for the real thing.
            cpu.Regs.Am[31] = 0xDEADBEEF;

            RunTheCallTransferWord(cpu);
            Assert.That(cpu.Regs.Am[31], Is.EqualTo(0u),
                "002346B FZRO D,AM#37 must zero the interlock");
            Assert.That(cpu.Am37LastWriterCs, Is.EqualTo(Cs002346),
                "the instrument must name 002346B as the writer");

            // The capability halfword the walk fetched. 0xC000 = bit 15 indirect
            // + bit 14 other machine, MEASURED at 012250B on the real boot as
            // segment 31's program capability.
            cpu.Regs.Am[28] = 0xC000;

            cpu.State.Mpc = Cs002356;
            cpu.Run(2);                                 // 002356B then 002357B
            Assert.That(cpu.State.Mpc, Is.EqualTo(Cs002360),
                $"AM#37 == 0 must fall through to 002360B, not the ISE arm; "
                + $"parked at CS {System.Convert.ToString(cpu.State.Mpc, 8)}B");

            Assert.That(cpu.Am37GateVisitCount, Is.EqualTo(1), "one gate visit recorded");
            CpuND500UC.Am37GateVisit[] gates = cpu.Am37Gates();
            Assert.That((int)gates[0].Cs, Is.EqualTo(Cs002356));
            Assert.That(gates[0].WriterCs, Is.EqualTo(Cs002346));
            Assert.That(gates[0].Am37, Is.EqualTo(0u));
            Assert.That(gates[0].Cap, Is.EqualTo(0xC000u));
        }

        /// <summary>
        /// THE FAILING CASE, reproduced: the walk tail's 011370B ran (no CALL in
        /// flight, AM#37 := -1) and the gate is then reached. The microcode takes
        /// the 002353B ISE arm and ORs BM#3 into S2 - which traps, runs the THA-VEC
        /// lookup, and prints TRAP HANDLER MISSING.
        /// <para>This asserts the CORRECT behaviour, not a workaround: the gate is
        /// the microcode's own detector for "an indirect capability was reached
        /// without a CALL", so making it pass here would hide the real defect
        /// (whatever put P into segment 31 outside a CALL) rather than fix it.</para>
        /// </summary>
        [Test]
        public void Gate_AfterTheWalkTail011370_TakesTheIseArm()
        {
            CpuND500UC cpu = FreshEngine();

            cpu.State.Mpc = Cs011370;
            cpu.Run(1);
            Assert.That(cpu.Regs.Am[31], Is.EqualTo(0xFFFFFFFFu),
                "011370B must write SARG 177777B sign-extended - the NO-CALL mark");
            Assert.That(cpu.Am37LastWriterCs, Is.EqualTo(Cs011370));

            cpu.Regs.Am[28] = 0xC000;                   // the indirect capability
            cpu.State.Mpc = Cs002356;
            cpu.Run(2);                                 // 002356B then 002357B
            Assert.That(cpu.State.Mpc, Is.EqualTo(Cs002353),
                $"AM#37 != 0 must take the ISE arm 002353B; parked at CS "
                + $"{System.Convert.ToString(cpu.State.Mpc, 8)}B");

            // THE POINT OF THE WHOLE INSTRUMENT: the gate record names the
            // microword that decided the verdict. Only ONE record so far - a
            // visit is recorded when the word EXECUTES, and 002353B is merely
            // where MPC now points.
            CpuND500UC.Am37GateVisit[] gates = cpu.Am37Gates();
            Assert.That(gates.Length, Is.EqualTo(1), "only the 002356B visit has executed yet");
            Assert.That(gates[0].WriterCs, Is.EqualTo(Cs011370),
                "the 002356B record must name 011370B as the writer that caused the ISE");
            Assert.That(gates[0].Am37, Is.EqualTo(0xFFFFFFFFu));

            // And the arm really does raise the instruction-sequence-error bit.
            uint before = cpu.Regs.S2;
            cpu.Run(1);                                 // 002353B  S2 |= BM#3
            Assert.That(cpu.Regs.S2 & S2InstructionSequenceError, Is.EqualTo(S2InstructionSequenceError),
                $"002353B must OR BM#3 into S2 (was 0x{before:X}, now 0x{cpu.Regs.S2:X})");
            gates = cpu.Am37Gates();
            Assert.That(gates.Length, Is.EqualTo(2), "now the ISE arm is recorded too");
            Assert.That((int)gates[1].Cs, Is.EqualTo(Cs002353));

            Assert.That(cpu.Am37GateReport(), Does.Contain("ISE arm"),
                "the report must say which arm was taken");
        }

        /// <summary>
        /// The SECOND failing case from the boot: the last AM#37 writer was
        /// 011624B, the THA trap-vector handler read, which marks +1 ("a trap
        /// handler is being entered"). 011624B itself is a MEM,RD4 word, so its
        /// value is pinned by the carve test above; here the +1 it produces is fed
        /// to the gate to prove the ISE arm is taken for +1 exactly as it is for
        /// -1 - the gate tests ZERO, not a sign.
        /// </summary>
        [Test]
        public void Gate_AfterTheTrapVectorRead011624_TakesTheIseArm()
        {
            CpuND500UC cpu = FreshEngine();

            // 011624B's effect, per the raw carve asserted above: AM#37 := +1.
            cpu.Regs.Am[31] = 1;
            cpu.Regs.Am[28] = 0xC000;

            cpu.State.Mpc = Cs002356;
            cpu.Run(2);
            Assert.That(cpu.State.Mpc, Is.EqualTo(Cs002353),
                $"AM#37 == +1 must take the ISE arm too; parked at CS "
                + $"{System.Convert.ToString(cpu.State.Mpc, 8)}B");
        }

        /// <summary>
        /// The ENTER/ENTS completion words really do RELEASE the interlock, which
        /// is why a gate reached after them (rather than after a CALL) fails. This
        /// pins the lifetime: 002346B takes it, 002450B / 002453B give it back.
        /// </summary>
        [Test]
        public void EnterCompletion_ReleasesTheInterlock()
        {
            CpuND500UC cpu = FreshEngine();

            RunTheCallTransferWord(cpu);
            Assert.That(cpu.Regs.Am[31], Is.EqualTo(0u), "002346B takes the interlock");

            // 010542B  ALU,ADIR A,XD,SARG SARG=177777 D,AM#37 SLOW2 - a release
            // with no sequencer or prefetch entanglement, so it runs standalone.
            // (002450B `FONE D,AM#37 JMPMAP PRF,EOP` is the ENTER-path twin but
            // its JMPMAP needs a live opcode-map output, i.e. a whole decoded
            // macro instruction; its DSEL is asserted statically in the carve
            // test above instead of executed here.)
            cpu.State.Mpc = Cs010542;
            cpu.Run(1);
            Assert.That(cpu.Regs.Am[31], Is.EqualTo(0xFFFFFFFFu),
                "010542B must release the interlock");
            Assert.That(cpu.Am37LastWriterCs, Is.EqualTo(Cs010542));

            RunTheCallTransferWord(cpu);
            Assert.That(cpu.Regs.Am[31], Is.EqualTo(0u));

            // 011734B  SARG 177777B D,AM#37 - another release, same shape.
            cpu.State.Mpc = Cs011734;
            cpu.Run(1);
            Assert.That(cpu.Regs.Am[31], Is.EqualTo(0xFFFFFFFFu),
                "011734B must release the interlock");
        }

        /// <summary>
        /// The instrument is diagnostic state, so a micro start must clear it -
        /// a stale "last writer" carried across a reset would be a lie in exactly
        /// the report it exists to produce.
        /// </summary>
        [Test]
        public void Instrument_ClearsOnReset()
        {
            CpuND500UC cpu = FreshEngine();

            cpu.State.Mpc = Cs011370;
            cpu.Run(1);
            cpu.State.Mpc = Cs002356;
            cpu.Run(2);
            Assert.That(cpu.Am37GateVisitCount, Is.GreaterThan(0));
            Assert.That(cpu.Am37LastWriterCs, Is.EqualTo(Cs011370));

            cpu.Reset();
            Assert.That(cpu.Am37LastWriterCs, Is.EqualTo(-1), "reset must forget the writer");
            Assert.That(cpu.Am37GateVisitCount, Is.EqualTo(0), "reset must empty the gate ring");
            Assert.That(cpu.Am37GateReport(), Does.Contain("never reached"));
        }
    }
}
