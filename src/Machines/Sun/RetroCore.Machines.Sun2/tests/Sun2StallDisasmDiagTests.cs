//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// HackerCorp Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.Sun2.Tests
{
    /// <summary>
    /// Dump the raw PROM bytes around whichever address POST is stuck on, read through the
    /// machine's own bus so the dump shows exactly what the CPU fetched.
    /// </summary>
    /// <remarks>
    /// Hand-decoding these bytes is how the earlier stall at <c>0xEF0F0A</c> was solved: the
    /// listing named the two reads being compared, which named the mapping that was wrong.
    /// Guessing at a stall address without reading its instructions has failed here repeatedly.
    /// </remarks>
    [TestFixture]
    [Category("Diagnostic")]
    [Explicit("Investigation tools, not regression checks: they run POST to completion "
        + "(~21 million instructions each) and would add roughly nine minutes to every ordinary "
        + "run of this suite. Not [Ignore]d — they are real and still work; run one by name, e.g. "
        + "--filter ReportDiagnosticCheckpointProgress, when the machine misbehaves again.")]
    public class Sun2StallDisasmDiagTests
    {
        /// <summary>
        /// The machine holds no PROM bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when the Sun-2/120 boot PROM
        /// is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Sun2Machine));
        }

        [TestCase(0x0F90u)]
        [TestCase(0x51A0u)]
        [TestCase(0x5200u)]
        [TestCase(0x4DC0u)]
        public void DumpPromBytesAroundTheStall(uint offset)
        {
            Sun2Machine machine = new Sun2Machine();
            machine.Reset();

            // 0xEF0000 is the PROM base inside OBIO (space 1).
            const uint PromBase = 0x00EF0000;
            const int ObioSpace = 1;

            uint from = PromBase + offset;
            uint to = from + 0x60;

            for (uint a = from; a < to; a += 16)
            {
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                sb.Append("0x").Append(a.ToString("X6")).Append("  ");
                for (uint b = 0; b < 16; b++)
                {
                    sb.Append(machine.Cpu68010.State.PhysicalBus!.ReadPhysical(a + b, ObioSpace).ToString("X2"));
                    sb.Append(' ');
                }

                TestContext.Out.WriteLine(sb.ToString());
            }

            Assert.Pass("Dump written to the test output.");
        }

        /// <summary>
        /// Run POST long enough to get through the PROM's RAM clear loop and report where it
        /// goes next.
        /// </summary>
        /// <remarks>
        /// The clear loop at <c>0xEF0FB8</c> writes one longword per pass over the whole of main
        /// memory, so it needs tens of millions of instructions. A step budget sized for ordinary
        /// POST checks makes a healthy machine look hung — which is exactly the wrong conclusion
        /// to draw, and was nearly drawn here. This runs until the PC actually leaves that loop.
        /// </remarks>
        [Test]
        public void RunPastTheRamClearLoop()
        {
            Sun2Machine machine = new Sun2Machine();
            machine.Reset();

            const uint ClearLoopLow = 0x00EF0FB0;
            const uint ClearLoopHigh = 0x00EF0FC4;
            const int Budget = 400_000_000;

            bool enteredClear = false;
            int stepsInClear = 0;

            for (int i = 0; i < Budget; i++)
            {
                uint pc = (uint)machine.Cpu68010.State.PC;

                if (pc >= ClearLoopLow && pc < ClearLoopHigh)
                {
                    enteredClear = true;
                    stepsInClear++;
                }
                else if (enteredClear)
                {
                    TestContext.Out.WriteLine("left the clear loop after " + stepsInClear
                        + " steps in it (" + i + " total), now at 0x" + pc.ToString("X8"));
                    break;
                }

                try
                {
                    machine.Run(1);
                }
                catch (System.Exception ex)
                {
                    TestContext.Out.WriteLine("THREW at step " + i + ", PC=0x" + pc.ToString("X8")
                        + ": " + ex.GetType().Name + " " + ex.Message);
                    break;
                }
            }

            // Whatever happened, keep going a while and report the new resting place.
            System.Collections.Generic.HashSet<uint> seen = new System.Collections.Generic.HashSet<uint>();
            for (int j = 0; j < 3_000_000; j++)
            {
                seen.Add((uint)machine.Cpu68010.State.PC);
                try { machine.Run(1); }
                catch { break; }
            }

            TestContext.Out.WriteLine("after the clear: " + seen.Count + " distinct PCs, final PC=0x"
                + ((uint)machine.Cpu68010.State.PC).ToString("X8"));
            TestContext.Out.WriteLine("DIAG=0x" + machine.DiagRegister.Value.ToString("X4")
                + "  boot state=" + machine.SystemEnable.BootState);

            Assert.Pass("Report written to the test output.");
        }

        /// <summary>
        /// Follow POST by its own checkpoint numbers rather than by program counter.
        /// </summary>
        /// <remarks>
        /// <para>The PROM writes a progress code to the diagnostic register before each stage
        /// (<c>MOVES.B D0,$0B.W</c> under DFC=3). Watching that byte change is the only progress
        /// signal that does not depend on guessing which loop is legitimate: a memory test that
        /// runs for two million instructions and a genuine hang look identical from the PC alone,
        /// and mistaking one for the other has cost time here already.</para>
        /// <para>A run that ends on a code it never leaves names the stage that actually failed.</para>
        /// </remarks>
        [Test]
        public void ReportDiagnosticCheckpointProgress()
        {
            Sun2Machine machine = new Sun2Machine();
            machine.Reset();

            const int Budget = 300_000_000;

            ushort last = 0xFFFF;
            int lastChangeStep = 0;
            int changes = 0;

            for (int i = 0; i < Budget; i++)
            {
                ushort code = machine.DiagRegister.Value;
                if (code != last)
                {
                    TestContext.Out.WriteLine("step " + i.ToString("N0")
                        + "  DIAG 0x" + code.ToString("X4")
                        + "  PC=0x" + ((uint)machine.Cpu68010.State.PC).ToString("X8")
                        + "  (held " + (i - lastChangeStep).ToString("N0") + " steps)");
                    last = code;
                    lastChangeStep = i;
                    changes++;
                }

                try
                {
                    machine.Run(1);
                }
                catch (System.Exception ex)
                {
                    TestContext.Out.WriteLine("THREW at step " + i.ToString("N0")
                        + ", PC=0x" + ((uint)machine.Cpu68010.State.PC).ToString("X8")
                        + ": " + ex.GetType().Name + " " + ex.Message);
                    break;
                }
            }

            TestContext.Out.WriteLine("---");
            TestContext.Out.WriteLine("checkpoints seen : " + changes);
            TestContext.Out.WriteLine("final DIAG       : 0x" + machine.DiagRegister.Value.ToString("X4"));
            TestContext.Out.WriteLine("final PC         : 0x" + ((uint)machine.Cpu68010.State.PC).ToString("X8"));
            TestContext.Out.WriteLine("boot state       : " + machine.SystemEnable.BootState);

            Assert.Pass("Report written to the test output.");
        }

        /// <summary>
        /// After POST completes, does anything reach the framebuffer?
        /// </summary>
        /// <remarks>
        /// Measured headlessly and on instruction count, not on wall-clock, so the answer does not
        /// depend on how fast a host happens to run. POST alone needs roughly twenty million
        /// instructions, which is well past what a host's boot timeout allows — so a blank screen
        /// in the UI could mean either "never boots" or "not given time", and only this test can
        /// tell the two apart.
        /// </remarks>
        [Test]
        public void ReportFramebufferContentAfterPost()
        {
            Sun2Machine machine = new Sun2Machine();
            machine.Reset();

            const int Budget = 400_000_000;
            int firstNonBlankStep = -1;

            for (int i = 0; i < Budget; i++)
            {
                // Only sample now and then — walking a megapixel buffer every instruction would
                // dominate the run and tell us nothing extra.
                if ((i & 0xFFFFF) == 0 && firstNonBlankStep < 0 && CountSetBits(machine) > 0)
                {
                    firstNonBlankStep = i;
                    TestContext.Out.WriteLine("first framebuffer write by step " + i.ToString("N0")
                        + "  PC=0x" + ((uint)machine.Cpu68010.State.PC).ToString("X8"));
                }

                try
                {
                    machine.Run(1);
                }
                catch
                {
                    break;
                }
            }

            int set = CountSetBits(machine);
            TestContext.Out.WriteLine("non-zero VRAM bytes : " + set.ToString("N0"));
            TestContext.Out.WriteLine("non-FF   VRAM bytes : " + machine.BwTwo.CountNonFFVramBytes().ToString("N0"));
            TestContext.Out.WriteLine("final PC   : 0x" + ((uint)machine.Cpu68010.State.PC).ToString("X8"));
            TestContext.Out.WriteLine("final DIAG : 0x" + machine.DiagRegister.Value.ToString("X4"));
            TestContext.Out.WriteLine("boot state : " + machine.SystemEnable.BootState);

            Assert.Pass("Report written to the test output.");
        }

        /// <summary>
        /// Does the PROM ever transmit anything to the keyboard, and to the serial console?
        /// </summary>
        /// <remarks>
        /// Wiring the keyboard responder changed nothing, and there are two very different
        /// reasons that could be so: the PROM never probes the keyboard, or it does and our
        /// handler is not on the path. Counting the bytes on each channel separates them, and
        /// the serial-console count says outright whether the banner is going down the wire
        /// instead of to the screen.
        /// </remarks>
        [Test]
        public void ReportSccTrafficDuringBoot()
        {
            Sun2Machine machine = new Sun2Machine();
            machine.Reset();

            System.Text.StringBuilder kbd = new System.Text.StringBuilder();
            System.Text.StringBuilder serialA = new System.Text.StringBuilder();
            int kbdCount = 0;
            int serialCount = 0;

            machine.SccKeyboardMouse.OnChannelATransmit += b =>
            {
                kbdCount++;
                if (kbdCount <= 40) kbd.Append(b.ToString("X2")).Append(' ');
            };

            machine.SccSerial.OnChannelATransmit += b =>
            {
                serialCount++;
                if (serialCount <= 200)
                {
                    serialA.Append(b >= 0x20 && b < 0x7F ? (char)b : '.');
                }
            };

            for (int i = 0; i < 300_000_000; i++)
            {
                try { machine.Run(1); }
                catch { break; }
            }

            TestContext.Out.WriteLine("keyboard channel A transmits : " + kbdCount + "   [" + kbd + "]");
            TestContext.Out.WriteLine("serial   channel A transmits : " + serialCount);
            TestContext.Out.WriteLine("serial text: " + serialA);
            TestContext.Out.WriteLine("non-zero VRAM bytes: " + machine.BwTwo.CountNonZeroVramBytes());

            Assert.Pass("Report written to the test output.");
        }

        /// <summary>
        /// Find where the PROM settles once POST is finished, and dump the instructions there.
        /// </summary>
        /// <remarks>
        /// POST completes and then nothing reaches the screen or either serial channel, so the
        /// monitor is waiting on something. This locates the loop by counting program counters
        /// after POST rather than guessing, then prints the surrounding PROM bytes so the loop
        /// can be hand-decoded — the same method that solved the two earlier stalls.
        /// </remarks>
        [Test]
        public void ReportWhereThePromSettlesAfterPost()
        {
            Sun2Machine machine = new Sun2Machine();
            machine.Reset();

            // Get POST out of the way first — roughly 21 million instructions.
            for (int i = 0; i < 25_000_000; i++)
            {
                try { machine.Run(1); }
                catch { break; }
            }

            TestContext.Out.WriteLine("after POST: DIAG=0x" + machine.DiagRegister.Value.ToString("X4")
                + " boot=" + machine.SystemEnable.BootState);

            System.Collections.Generic.Dictionary<uint, int> hits = new System.Collections.Generic.Dictionary<uint, int>();
            for (int i = 0; i < 500_000; i++)
            {
                uint pc = (uint)machine.Cpu68010.State.PC;
                hits.TryGetValue(pc, out int n);
                hits[pc] = n + 1;
                try { machine.Run(1); }
                catch { break; }
            }

            System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<uint, int>> top =
                new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<uint, int>>(hits);
            top.Sort((a, b) => b.Value.CompareTo(a.Value));

            TestContext.Out.WriteLine(hits.Count + " distinct PCs over 500k steps; hottest:");
            uint lowest = uint.MaxValue;
            for (int i = 0; i < top.Count && i < 12; i++)
            {
                TestContext.Out.WriteLine("   0x" + top[i].Key.ToString("X8") + "  " + top[i].Value + " hits");
                if (top[i].Key < lowest) lowest = top[i].Key;
            }

            // Dump a window of PROM around the hot region so the loop can be decoded by hand.
            const int ObioSpace = 1;
            uint from = (lowest & ~0xFu) - 0x20;
            for (uint a = from; a < from + 0xA0; a += 16)
            {
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                sb.Append("0x").Append(a.ToString("X6")).Append("  ");
                for (uint b = 0; b < 16; b++)
                {
                    sb.Append(machine.Cpu68010.State.PhysicalBus!.ReadPhysical(a + b, ObioSpace).ToString("X2"));
                    sb.Append(' ');
                }

                TestContext.Out.WriteLine(sb.ToString());
            }

            ref RetroCore.CPU.MC68K.CpuState st = ref machine.Cpu68010.State;
            TestContext.Out.WriteLine("SFC=" + st.SFC + " DFC=" + st.DFC
                + " D0=0x" + st.D0.ToString("X8") + " D1=0x" + st.D1.ToString("X8")
                + " A0=0x" + st.A0.ToString("X8") + " A5=0x" + st.A5.ToString("X8")
                + " A2=0x" + st.A2.ToString("X8") + " A3=0x" + st.A3.ToString("X8")
                + " A4=0x" + st.A4.ToString("X8"));

            // The loop polls a device through A3/A4. Which device is it actually reaching?
            // A virtual address means nothing on its own once the MMU is live, and guessing
            // from the number alone is how the last three wrong theories started.
            uint[] pollVas = { st.A2, st.A3, st.A3 + 5, st.A4, st.A4 + 2, st.A4 + 3 };
            for (int i = 0; i < pollVas.Length; i++)
            {
                uint va = pollVas[i];
                bool t = machine.Cpu68010.State.Translator!.TestAddress(
                    va,
                    RetroCore.Abstractions.Cpu.AccessKind.Read,
                    5,
                    out uint ppa, out int pspace,
                    out RetroCore.Abstractions.Cpu.TranslationFault pfault);

                string value = "??";
                if (t)
                {
                    value = machine.Cpu68010.State.PhysicalBus!.ReadPhysical(ppa, pspace).ToString("X2");
                }

                TestContext.Out.WriteLine("  VA 0x" + va.ToString("X6")
                    + " -> ok=" + t + " pa=0x" + ppa.ToString("X6") + " space=" + pspace
                    + " value=0x" + value
                    + (pfault == RetroCore.Abstractions.Cpu.TranslationFault.None
                        ? string.Empty : " fault=" + pfault));
            }

            Assert.Pass("Report written to the test output.");
        }

        /// <summary>
        /// Stop on the PROM's console status poll and report exactly which register it reads.
        /// </summary>
        /// <remarks>
        /// The poll at <c>0xEF51CA</c> is <c>BTST #0,(0,A0,D1.W)</c>, and it always finds the bit
        /// set, so the PROM thinks a character is forever waiting. Either the console device is
        /// genuinely reporting that, or <c>A0</c> points somewhere no chip claims and the poll is
        /// reading a floating <c>0xFF</c> — whose bit 0 is also set. Only the resolved address
        /// and the device that owns it can tell those apart, so this reports both rather than
        /// reasoning from the register number.
        /// </remarks>
        [Test]
        public void ReportConsolePollTarget()
        {
            Sun2Machine machine = new Sun2Machine();
            machine.Reset();

            // The BTST that decides "is a character waiting?".
            const uint PollPc = 0x00EF51CA;
            const int Budget = 60_000_000;

            bool reached = false;
            for (int i = 0; i < Budget; i++)
            {
                if ((uint)machine.Cpu68010.State.PC == PollPc)
                {
                    reached = true;
                    break;
                }

                try { machine.Run(1); }
                catch { break; }
            }

            if (!reached)
            {
                TestContext.Out.WriteLine("never reached the console poll at 0x" + PollPc.ToString("X8"));
                Assert.Pass("Report written to the test output.");
                return;
            }

            ref RetroCore.CPU.MC68K.CpuState st = ref machine.Cpu68010.State;
            uint a0 = (uint)st.A0;
            uint index = (uint)st.D1;
            uint statusVa = a0 + index;
            uint dataVa = a0 + index + 2;

            TestContext.Out.WriteLine("at the poll: A0=0x" + a0.ToString("X8")
                + " D1=0x" + index.ToString("X8")
                + "  consoleType($0668)=0x"
                + machine.Cpu68010.State.PhysicalBus!.ReadPhysical(0x0668, SpaceObmemForTest).ToString("X2"));

            uint[] probe = { statusVa, dataVa };
            string[] label = { "status", "data  " };
            for (int i = 0; i < probe.Length; i++)
            {
                bool t = machine.Cpu68010.State.Translator!.TestAddress(
                    probe[i],
                    RetroCore.Abstractions.Cpu.AccessKind.Read,
                    5,
                    out uint pa, out int space,
                    out RetroCore.Abstractions.Cpu.TranslationFault fault);

                string value = "??";
                if (t)
                {
                    try
                    {
                        value = machine.Cpu68010.State.PhysicalBus!.ReadPhysical(pa, space).ToString("X2");
                    }
                    catch (System.Exception ex)
                    {
                        value = ex.GetType().Name;
                    }
                }

                TestContext.Out.WriteLine("  " + label[i] + " VA 0x" + probe[i].ToString("X6")
                    + " -> ok=" + t + " pa=0x" + pa.ToString("X6") + " space=" + space
                    + " value=0x" + value
                    + (fault == RetroCore.Abstractions.Cpu.TranslationFault.None
                        ? string.Empty : " fault=" + fault));
            }

            Assert.Pass("Report written to the test output.");
        }

        /// <summary>
        /// Is the AM9513 timer actually being programmed and firing?
        /// </summary>
        /// <remarks>
        /// Wiring the chip changed nothing, and there are three quite different reasons that
        /// could be: the PROM never reaches it (wrong address, so the writes go nowhere), it
        /// reaches it but never arms a counter, or it arms one that never fires. Counting
        /// interrupts and reading back the chip's own armed/status bits separates them. The
        /// tick cell the PROM waits on is read too, because that is the thing that must move.
        /// </remarks>
        [Test]
        public void ReportTimerActivity()
        {
            Sun2Machine machine = new Sun2Machine();
            machine.Reset();

            int fired = 0;
            byte firstTimerId = 0xFF;
            machine.Stc.OnInterruptTimer += (bool state, byte timerId) =>
            {
                if (state) fired++;
                if (firstTimerId == 0xFF) firstTimerId = timerId;
            };

            for (int i = 0; i < 40_000_000; i++)
            {
                try { machine.Run(1); }
                catch { break; }
            }

            TestContext.Out.WriteLine("timer interrupts fired : " + fired
                + "   first timer id: " + firstTimerId);
            TestContext.Out.WriteLine("STC status  : 0x" + machine.Stc.Status.ToString("X4"));
            TestContext.Out.WriteLine("STC armed   : 0x" + machine.Stc.ArmedBits.ToString("X2")
                + "   (0x00 means the PROM never armed a counter — so its writes are not landing)");
            TestContext.Out.WriteLine("STC outputs : 0x" + machine.Stc.OutputBits.ToString("X2"));

            // The RAM cell POST spins on, at $0482. It must be incrementing.
            uint tick = 0;
            for (int b = 0; b < 4; b++)
            {
                tick = (tick << 8) | machine.Cpu68010.State.PhysicalBus!.ReadPhysical(0x0482u + (uint)b, SpaceObmemForTest);
            }

            TestContext.Out.WriteLine("tick cell $0482 = 0x" + tick.ToString("X8"));
            TestContext.Out.WriteLine("final PC  : 0x" + ((uint)machine.Cpu68010.State.PC).ToString("X8"));

            Assert.Pass("Report written to the test output.");
        }

        /// <summary>
        /// Watch the two RAM cells the final stall depends on, and report who writes them.
        /// </summary>
        /// <remarks>
        /// The wait loop at <c>0xEF0B56</c> reads a "done" flag at <c>$05E5</c> and a tick
        /// counter at <c>$0482</c>. On entry the flag is already <c>0xDE</c> and the counter is
        /// -1, so the loop takes its fast path and then waits on a deadline that can never pass.
        /// Naming the instruction that last touched each cell says which earlier stage set them
        /// that way — and, just as usefully, whether anything set them at all. Tracing backwards
        /// from the stuck value beats guessing at which subsystem "should" own it.
        /// </remarks>
        [Test]
        public void ReportWritersOfTheStallCells()
        {
            Sun2Machine machine = new Sun2Machine();
            machine.Reset();

            const uint TickCell = 0x0482;
            const uint FlagCell = 0x05E5;
            const int Budget = 24_000_000;
            const int MaxReported = 30;

            uint lastTick = ReadLong(machine, TickCell);
            byte lastFlag = machine.Cpu68010.State.PhysicalBus!.ReadPhysical(FlagCell, SpaceObmemForTest);
            int tickChanges = 0;
            int flagChanges = 0;

            TestContext.Out.WriteLine("initial: $0482=0x" + lastTick.ToString("X8")
                + "  $05E5=0x" + lastFlag.ToString("X2"));

            for (int i = 0; i < Budget; i++)
            {
                uint pc = (uint)machine.Cpu68010.State.PC;

                try { machine.Run(1); }
                catch { break; }

                uint tick = ReadLong(machine, TickCell);
                if (tick != lastTick)
                {
                    tickChanges++;
                    if (tickChanges <= MaxReported)
                    {
                        TestContext.Out.WriteLine("step " + i.ToString("N0") + "  $0482: 0x"
                            + lastTick.ToString("X8") + " -> 0x" + tick.ToString("X8")
                            + "  written near PC=0x" + pc.ToString("X8"));
                    }
                    lastTick = tick;
                }

                byte flag = machine.Cpu68010.State.PhysicalBus!.ReadPhysical(FlagCell, SpaceObmemForTest);
                if (flag != lastFlag)
                {
                    flagChanges++;
                    if (flagChanges <= MaxReported)
                    {
                        TestContext.Out.WriteLine("step " + i.ToString("N0") + "  $05E5: 0x"
                            + lastFlag.ToString("X2") + " -> 0x" + flag.ToString("X2")
                            + "  written near PC=0x" + pc.ToString("X8"));
                    }
                    lastFlag = flag;
                }
            }

            TestContext.Out.WriteLine("---");
            TestContext.Out.WriteLine("$0482 changed " + tickChanges + " times, final 0x" + lastTick.ToString("X8"));
            TestContext.Out.WriteLine("$05E5 changed " + flagChanges + " times, final 0x" + lastFlag.ToString("X2"));
            TestContext.Out.WriteLine("final PC: 0x" + ((uint)machine.Cpu68010.State.PC).ToString("X8"));

            Assert.Pass("Report written to the test output.");
        }

        /// <summary>
        /// Which OBIO addresses does the PROM touch that no chip claims?
        /// </summary>
        /// <remarks>
        /// <para>The recurring Sun-2 question has been "where does the PROM think this device
        /// lives?", and it has been answered twice by inference and twice wrongly. This answers
        /// it by observation instead: OBIO deliberately has no unmapped handler in the machine,
        /// so a test can install one that records rather than faults, and every recorded address
        /// is somewhere the firmware expected a register and found nothing.</para>
        /// <para>The recorder does not throw, so the bus falls back to its default byte and the
        /// run continues exactly as it would without this test attached.</para>
        /// </remarks>
        [Test]
        public void ReportUnclaimedObioAddresses()
        {
            Sun2Machine machine = new Sun2Machine();
            machine.Reset();

            System.Collections.Generic.Dictionary<uint, int> reads = new System.Collections.Generic.Dictionary<uint, int>();
            System.Collections.Generic.Dictionary<uint, int> writes = new System.Collections.Generic.Dictionary<uint, int>();

            machine.Cpu68010.State.PhysicalBus!.SetSpaceUnmappedAccessHandler(
                SpaceObioForTest,
                (uint pa, int space, bool isRead) =>
                {
                    System.Collections.Generic.Dictionary<uint, int> target = isRead ? reads : writes;
                    target.TryGetValue(pa, out int n);
                    target[pa] = n + 1;
                },
                defaultByte: 0xFF);

            for (int i = 0; i < 24_000_000; i++)
            {
                try { machine.Run(1); }
                catch { break; }
            }

            Dump("unclaimed OBIO WRITES", writes);
            Dump("unclaimed OBIO READS", reads);

            TestContext.Out.WriteLine("final PC: 0x" + ((uint)machine.Cpu68010.State.PC).ToString("X8"));
            Assert.Pass("Report written to the test output.");
        }

        /// <summary>Print an address-hit table, busiest first.</summary>
        /// <param name="title">Heading for the table.</param>
        /// <param name="hits">Address to access-count map.</param>
        private static void Dump(string title, System.Collections.Generic.Dictionary<uint, int> hits)
        {
            System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<uint, int>> list =
                new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<uint, int>>(hits);
            list.Sort((a, b) => b.Value.CompareTo(a.Value));

            TestContext.Out.WriteLine("--- " + title + " (" + list.Count + " distinct) ---");
            for (int i = 0; i < list.Count && i < 24; i++)
            {
                TestContext.Out.WriteLine("   0x" + list[i].Key.ToString("X6") + "  " + list[i].Value);
            }
        }

        /// <summary>
        /// Does ANY interrupt source assert during boot, and does the CPU ever accept one?
        /// </summary>
        /// <remarks>
        /// The cell the stall waits on is only ever advanced by an interrupt handler, and it
        /// never moves. Before hunting the right timer, establish whether interrupts happen at
        /// all: the bwtwo's 66 Hz VSYNC and both SCCs are registered with the device scheduler,
        /// so at least one of them should be asserting long before POST ends. If none is, the
        /// missing timer is a symptom and the interrupt path is the real fault.
        /// </remarks>
        [Test]
        public void ReportInterruptActivityDuringBoot()
        {
            Sun2Machine machine = new Sun2Machine();
            machine.Reset();

            int bwtwoAsserts = 0;
            int kbdAsserts = 0;
            int serialAsserts = 0;

            machine.BwTwo.OnIRQ += state => { if (state) bwtwoAsserts++; };
            machine.SccKeyboardMouse.OnInterruptChanged += state => { if (state) kbdAsserts++; };
            machine.SccSerial.OnInterruptChanged += state => { if (state) serialAsserts++; };

            int sawPendingLevel = 0;
            int maxPending = 0;

            for (int i = 0; i < 24_000_000; i++)
            {
                int pending = machine.Cpu68010.PendingInterruptLevel;
                if (pending > 0)
                {
                    sawPendingLevel++;
                    if (pending > maxPending) maxPending = pending;
                }

                try { machine.Run(1); }
                catch { break; }
            }

            TestContext.Out.WriteLine("bwtwo VSYNC asserts : " + bwtwoAsserts);
            TestContext.Out.WriteLine("SCC kbd   asserts   : " + kbdAsserts);
            TestContext.Out.WriteLine("SCC ser   asserts   : " + serialAsserts);
            TestContext.Out.WriteLine("steps with a pending IPL : " + sawPendingLevel
                + "   highest level seen: " + maxPending);
            TestContext.Out.WriteLine("device scheduler : "
                + (machine.DeviceScheduler == null
                    ? "NULL — no device is ever ticked"
                    : machine.DeviceScheduler.DeviceCount + " devices registered"));

            // Separate the three ways "no interrupt" can happen: the scheduler never runs, it
            // runs but never fires a device, or devices fire but their enable bits are clear.
            if (machine.DeviceScheduler != null)
            {
                TestContext.Out.WriteLine("scheduler CurrentTick     : "
                    + machine.DeviceScheduler.CurrentTick.ToString("N0")
                    + "   (0 means ProcessTick is never called from the run loop)");
                TestContext.Out.WriteLine("ProcessTick calls         : "
                    + RetroCore.Machines.Base.Scheduler.DeviceScheduler.DebugProcessTickCallCount.ToString("N0"));
                TestContext.Out.WriteLine("device executions         : "
                    + RetroCore.Machines.Base.Scheduler.DeviceScheduler.DebugDeviceExecutionCount.ToString("N0")
                    + "   (0 with a non-zero tick count means no device is ever due)");

                System.Collections.Generic.List<string> info = machine.DeviceScheduler.GetScheduledDeviceInfo();
                for (int i = 0; i < info.Count; i++)
                {
                    TestContext.Out.WriteLine("   " + info[i]);
                }
            }

            TestContext.Out.WriteLine("bwtwo IsEnabled : " + machine.BwTwo.IsEnabled
                + "   (Tick() returns immediately when false, so no VSYNC at all)");
            TestContext.Out.WriteLine("final PC : 0x" + ((uint)machine.Cpu68010.State.PC).ToString("X8"));

            Assert.Pass("Report written to the test output.");
        }

        /// <summary>
        /// How far does the VMEbus Sun-2/50 get, and where does it stop?
        /// </summary>
        /// <remarks>
        /// The /120 is now healthy, so the /50 is the remaining variant. Same method that solved
        /// the /120: follow the DIAG checkpoints, then report the resting PC and the unclaimed
        /// OBIO addresses — the latter is what settled two address questions that inference had
        /// got wrong. The /50 differs only in its memory layout (PROM 0x40_0000, bwtwo OBMEM
        /// 0x00_0000, SCC1 0x08_0000), so a stall early in POST points straight at those.
        /// </remarks>
        [Test]
        public void ReportSun2_50Progress()
        {
            Sun2Machine machine = Fixtures.Sun2TestFixtureFactory.Create("50");
            machine.Reset();

            System.Collections.Generic.Dictionary<uint, int> unclaimed = new System.Collections.Generic.Dictionary<uint, int>();
            machine.Cpu68010.State.PhysicalBus!.SetSpaceUnmappedAccessHandler(
                SpaceObioForTest,
                (uint pa, int space, bool isRead) =>
                {
                    unclaimed.TryGetValue(pa, out int n);
                    unclaimed[pa] = n + 1;
                },
                defaultByte: 0xFF);

            ushort last = 0xFFFF;
            int changes = 0;

            for (int i = 0; i < 40_000_000; i++)
            {
                ushort code = machine.DiagRegister.Value;
                if (code != last)
                {
                    if (changes < 30)
                    {
                        TestContext.Out.WriteLine("step " + i.ToString("N0") + "  DIAG 0x" + code.ToString("X4")
                            + "  PC=0x" + ((uint)machine.Cpu68010.State.PC).ToString("X8"));
                    }
                    last = code;
                    changes++;
                }

                try { machine.Run(1); }
                catch (System.Exception ex)
                {
                    TestContext.Out.WriteLine("THREW at step " + i.ToString("N0")
                        + ", PC=0x" + ((uint)machine.Cpu68010.State.PC).ToString("X8")
                        + ": " + ex.GetType().Name + " " + ex.Message);
                    break;
                }
            }

            TestContext.Out.WriteLine("---");
            TestContext.Out.WriteLine("checkpoints : " + changes);
            TestContext.Out.WriteLine("final DIAG  : 0x" + machine.DiagRegister.Value.ToString("X4"));
            TestContext.Out.WriteLine("final PC    : 0x" + ((uint)machine.Cpu68010.State.PC).ToString("X8"));
            TestContext.Out.WriteLine("boot state  : " + machine.SystemEnable.BootState);
            TestContext.Out.WriteLine("VRAM bytes  : " + machine.BwTwo.CountNonZeroVramBytes());
            Dump("unclaimed OBIO (reads+writes merged)", unclaimed);

            Assert.Pass("Report written to the test output.");
        }

        /// <summary>
        /// Does the DISCOVERY constructor find a PROM on disk and boot?
        /// </summary>
        /// <remarks>
        /// <para>Every other test here hands the machine PROM bytes the fixture factory looked up. A real
        /// launch does not: the SDL host, the Avalonia UI and the CLI all construct
        /// <c>new Sun2Machine()</c>, which resolves the PROM from
        /// <c>Documents\RetroCore\Machines\Sun2\ROMs</c>. Nothing exercised that path, so the
        /// machine could pass every test and still start dead for a user with no PROM
        /// installed.</para>
        /// <para>Diagnostic rather than a regression check because it depends on the user's
        /// Documents folder, which a clean checkout will not have.</para>
        /// </remarks>
        [Test]
        public void ReportDiscoveryConstructorFindsPromOnDisk()
        {
            string root = System.IO.Path.Combine(
                RetroCore.Abstractions.Paths.RetroCorePaths.ResolveUserDataRoot(),
                "Machines", "Sun2", "ROMs");

            TestContext.Out.WriteLine("looking in: " + root);
            if (System.IO.Directory.Exists(root))
            {
                string[] files = System.IO.Directory.GetFiles(root);
                for (int i = 0; i < files.Length; i++)
                {
                    TestContext.Out.WriteLine("   " + System.IO.Path.GetFileName(files[i])
                        + "  " + new System.IO.FileInfo(files[i]).Length + " bytes");
                }
            }
            else
            {
                TestContext.Out.WriteLine("   (directory does not exist)");
            }

            // The discovery ctor — exactly what a host does.
            Sun2Machine machine = new Sun2Machine();
            machine.Reset();

            for (int i = 0; i < 30_000_000; i++)
            {
                try { machine.Run(1); }
                catch { break; }
            }

            TestContext.Out.WriteLine("boot state : " + machine.SystemEnable.BootState
                + "   (False means POST passed, so a real PROM was found and ran)");
            TestContext.Out.WriteLine("final PC   : 0x" + ((uint)machine.Cpu68010.State.PC).ToString("X8"));
            TestContext.Out.WriteLine("VRAM bytes : " + machine.BwTwo.CountNonZeroVramBytes());

            Assert.Pass("Report written to the test output.");
        }

        /// <summary>OBIO space index, repeated here so the test does not depend on machine internals.</summary>
        private const int SpaceObioForTest = 1;

        /// <summary>Read a big-endian longword from OBMEM.</summary>
        /// <param name="machine">Machine to read from.</param>
        /// <param name="address">Physical OBMEM address.</param>
        /// <returns>The 32-bit value.</returns>
        private static uint ReadLong(Sun2Machine machine, uint address)
        {
            uint v = 0;
            for (uint b = 0; b < 4; b++)
            {
                v = (v << 8) | machine.Cpu68010.State.PhysicalBus!.ReadPhysical(address + b, SpaceObmemForTest);
            }

            return v;
        }

        /// <summary>OBMEM space index, repeated here so the test does not depend on machine internals.</summary>
        private const int SpaceObmemForTest = 0;

        /// <summary>Count the non-zero bytes in the bwtwo's 1 bpp video memory.</summary>
        /// <param name="machine">Machine whose framebuffer to inspect.</param>
        /// <returns>Number of non-zero bytes; zero means nothing has been drawn.</returns>
        /// <remarks>
        /// Uses the chip's own counter rather than a private copy of the same walk, so the number
        /// here and the number the chip reports can never drift apart.
        /// </remarks>
        private static int CountSetBits(Sun2Machine machine) => machine.BwTwo.CountNonZeroVramBytes();
    }
}
