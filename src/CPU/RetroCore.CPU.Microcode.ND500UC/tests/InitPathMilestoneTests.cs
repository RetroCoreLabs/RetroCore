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
    /// THE MILESTONE: from MICRO-START 0, the real CONT-STORE-10611 init path runs to
    /// completion and the engine parks in the IDLE loop (011014-011021 octal),
    /// spinning on the S2 trap tests forever while S2 = 0 - exactly what the hardware
    /// does after MASTER-CLEAR + MICRO-START 0 (deep-dive section 2, guide ch. 13).
    /// </summary>
    [TestFixture]
    public class InitPathMilestoneTests
    {
        private const int IdleLow = 0x120C;         // 011014B
        private const int IdleHigh = 0x1211;        // 011021B

        private static CpuND500UC FreshCpu()
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            return cpu;
        }

        /// <summary>
        /// The init path reaches the IDLE loop within a small bounded tick count
        /// (the traced path is ~60 words: prefetch clear, constants, cache init,
        /// TSB/scratch init, status wipe, communication regs).
        /// </summary>
        [Test]
        public void Init_Reaches_IdleLoop_Within_Budget()
        {
            CpuND500UC cpu = FreshCpu();
            bool reached = cpu.RunUntil(IdleLow, IdleHigh, 200);
            Assert.That(reached, Is.True,
                $"never reached IDLE; parked at CS {Convert.ToString(cpu.State.Mpc, 8)}B after {cpu.TickCount} ticks");
            TestContext.Out.WriteLine($"ticks to IDLE: {cpu.TickCount}");
        }

        /// <summary>
        /// With S2 = 0 the engine SPINS inside 011014-011021 for 1000 further ticks -
        /// the milestone assertion. (The actual spin is the two-word 011014/011015
        /// TRAP-test cycle; 011016-011021 only run when a trap bit is up.)
        /// </summary>
        [Test]
        public void Idle_Spins_Forever_With_S2_Zero()
        {
            CpuND500UC cpu = FreshCpu();
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True);

            for (int i = 0; i < 1000; i++)
            {
                cpu.Tick();
                Assert.That((int)cpu.State.Mpc, Is.InRange(IdleLow, IdleHigh),
                    $"left the IDLE loop to CS {Convert.ToString(cpu.State.Mpc, 8)}B at spin tick {i}");
            }
            Assert.That(cpu.Regs.S2, Is.EqualTo(0u), "nothing may set S2 while idle");
        }

        /// <summary>
        /// The four register-file constants land exactly where the guide (ch. 2) and
        /// the disassembly say the init path writes them:
        /// 000633B AM#4 := 140100B,0B (float -1.0 most half), 000634B AL#4 := 0,
        /// 000635B AD#5 := 0 (float 0.0), 000636B/000637B AM#6/AL#6 := 040100B,0B / 0
        /// (float +1.0), 000640B AD#37 := sign-extended 177777B (integer -1).
        /// </summary>
        [Test]
        public void Init_Writes_The_Four_RegisterFile_Constants()
        {
            CpuND500UC cpu = FreshCpu();
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True);

            Assert.That(cpu.Regs.Am[4], Is.EqualTo(0xC0400000u), "AM#4 = float -1.0 (140100B,0B)");
            Assert.That(cpu.Regs.Al[4], Is.EqualTo(0u), "AL#4");
            Assert.That(cpu.Regs.Am[5], Is.EqualTo(0u), "AM#5 = float 0.0");
            Assert.That(cpu.Regs.Al[5], Is.EqualTo(0u), "AL#5");
            Assert.That(cpu.Regs.Am[6], Is.EqualTo(0x40400000u), "AM#6 = float +1.0 (040100B,0B)");
            Assert.That(cpu.Regs.Al[6], Is.EqualTo(0u), "AL#6");
            Assert.That(cpu.Regs.Am[31], Is.EqualTo(0xFFFFFFFFu), "AM#37 = integer -1 most half");
            Assert.That(cpu.Regs.Al[31], Is.EqualTo(0xFFFFFFFFu), "AL#37 = integer -1 least half");
        }

        /// <summary>
        /// The status wipe and the communication registers land: S1/S2 cleared
        /// (000654B/000656B), TE cleared at 007567B, AL#10 := 1 / AM#10 := 0 at
        /// 007565B/007566B (message-in-progress bookkeeping), and the IDLE head keeps
        /// TRAPONOFF armed.
        /// </summary>
        [Test]
        public void Init_Wipes_Statuses_And_Sets_CommRegs()
        {
            CpuND500UC cpu = FreshCpu();
            // Make the wipe observable: preload junk the init path must clear.
            cpu.Regs.S1 = 0xDEAD;
            cpu.Regs.S2 = 0;            // S2 stays 0 - a fake trap bit would divert the IDLE tests
            cpu.Regs.Te = 0xBEEF;
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True);
            cpu.Run(10);                // a few idle iterations so 011014B ran

            Assert.That(cpu.Regs.S1, Is.EqualTo(0u), "S1 wiped at 000656B");
            Assert.That(cpu.Regs.S2, Is.EqualTo(0u), "S2 wiped at 000654B");
            Assert.That(cpu.Regs.Te, Is.EqualTo(0u), "TE cleared at 007567B before entering IDLE");
            Assert.That(cpu.Regs.Al[8], Is.EqualTo(1u), "AL#10 := 1 at 007565B");
            Assert.That(cpu.Regs.Am[8], Is.EqualTo(0u), "AM#10 := 0 at 007566B");
            Assert.That(cpu.Regs.TrapOnOff, Is.EqualTo(1u), "IDLE head arms TRAPONOFF every iteration");
        }

        /// <summary>
        /// The external units the init path strobes are counted no-ops: the cache
        /// clears (ICLCACH on the taken branch), the control regs (ICON0/DCON0,
        /// ICON1/DCON1), the TSB strobes (ITSB/DTSB) and the scratch-file clear loop
        /// (8 x DSCRF via LC/LCDECR/F,REP). Their DSEL write counters prove the path
        /// really drove them.
        /// </summary>
        [Test]
        public void Init_Strobes_External_Units_As_Counted_Noops()
        {
            CpuND500UC cpu = FreshCpu();
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True);

            long[] d = cpu.Regs.DselWrites;
            Assert.That(d[0x364], Is.EqualTo(1), "D,CSCNT (1544B) cleared once at 000630B");
            Assert.That(d[0x31B], Is.EqualTo(1), "D,ICSEG (1433B) cleared once at 000623B");
            Assert.That(d[0x314], Is.EqualTo(2), "D,ICON0 (1424B): 000641B and 010324B");
            Assert.That(d[0x324], Is.EqualTo(2), "D,DCON0 (1444B): 000642B and 010322B");
            Assert.That(d[0x313], Is.EqualTo(1), "D,ICON1 (1423B) at 000644B");
            Assert.That(d[0x323], Is.EqualTo(1), "D,DCON1 (1443B) at 000645B");
            Assert.That(d[0x31D], Is.EqualTo(1), "D,ITSB (1435B) at 000652B");
            Assert.That(d[0x32D], Is.EqualTo(1), "D,DTSB (1455B) at 000651B");
            Assert.That(d[0x326], Is.EqualTo(8), "D,DSCRF (1446B): the LC=7 F,REP clear loop runs 8 times");
            Assert.That(d[0x315], Is.EqualTo(1), "D,ICLCACH (1425B) on the partitions-present branch at 010314B");
            Assert.That(d[0x36D], Is.EqualTo(0), "UNLOCK (1555B) must NOT fire on the init path");
            Assert.That(cpu.Regs.ExternalSourceReads, Is.GreaterThan(0), "cache/TSB status polls answered idle");
        }

        /// <summary>
        /// Setting S2 bit 5 (ACTIVATE from the ND-100, NEC-01 §3.17.3) makes the IDLE
        /// dispatch leave the spin and reach the activate handler entry at 007570B -
        /// the S2 register model is live, not a stub.
        /// </summary>
        [Test]
        public void Idle_Leaves_Spin_On_S2_Activate_Bit()
        {
            CpuND500UC cpu = FreshCpu();
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True);
            cpu.Run(10);                                        // settle into the spin

            cpu.Regs.S2 = 1u << 5;                              // ACTIVATE
            bool reachedHandler = false;
            for (int i = 0; i < 20 && !reachedHandler; i++)
            {
                cpu.Tick();
                reachedHandler = cpu.State.Mpc == 0xF78;        // 007570B
            }
            Assert.That(reachedHandler, Is.True,
                $"activate never dispatched; at CS {Convert.ToString(cpu.State.Mpc, 8)}B");
        }

        /// <summary>
        /// Trace summary for the report: dumps the set of distinct control-store
        /// addresses the init path executed (excluding the idle spin) - the
        /// documentation of what milestone 1 actually runs.
        /// </summary>
        [Test]
        public void Init_Trace_Summary()
        {
            CpuND500UC cpu = FreshCpu();
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True);
            long ticksToIdle = cpu.TickCount;

            int distinct = 0;
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int a = 0; a < ControlStore.WordCount; a++)
            {
                if (cpu.ExecCount[a] > 0)
                {
                    distinct++;
                    sb.Append(Convert.ToString(a, 8)).Append('x').Append(cpu.ExecCount[a]).Append(' ');
                }
            }
            TestContext.Out.WriteLine($"ticks to IDLE: {ticksToIdle}, distinct words: {distinct}");
            TestContext.Out.WriteLine(sb.ToString());
            Assert.That(distinct, Is.GreaterThan(40), "the init path is dozens of words, not a shortcut");
        }
    }
}
