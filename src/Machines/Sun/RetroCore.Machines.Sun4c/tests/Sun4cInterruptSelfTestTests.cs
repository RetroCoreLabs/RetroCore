//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using RetroCore.Abstractions.Paths;
using RetroCore.Chips.Sun;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.Sun4c.Tests
{
    /// <summary>
    /// The OpenBoot 2.9 power-on interrupt test on the SPARCstation 2: "Counter Interrupt Level 14
    /// Test".
    /// </summary>
    /// <remarks>
    /// The test (SS2 PROM 0xFFE87A18, read 2026-10-29) maps the interrupt register and the
    /// counters, writes 0 to the interrupt register and 0x10000000 to limit 1, sets %g6 to 0x1E,
    /// writes 0x81 to the interrupt register and then polls %g6 for 0x10000 loops of six
    /// instructions. The level 14 trap handler clears %g6; if it is still set the POST prints
    /// "FAILURE: INTR (f3000000) Interrupt Level 14 Failure" on ttya. The report records the
    /// counter, the interrupt register and the CPU through the test.
    /// <para><b>Why it failed (measured 2026-10-29)</b></para>
    /// The test runs with the cache off in boot state (system enable 0x00), so the wait loop is
    /// fetched from the EPROM, a word at a time through its 8-bit port. Limit 1 = 0x10000000 is
    /// 262,144 microseconds, and the loop must outlast it. With one CPU clock per instruction at
    /// 40 MHz the 65,536 loops took 9.8 ms (counter 1 at 0x00999C00 when the loop gave up). Since
    /// <see cref="Sun4cEprom"/> charges the EPROM byte cycles (seven 20 MHz bus clocks each, four
    /// per instruction), the interrupt arrives after 30,661 loops and the handler clears %g6.
    /// </remarks>
    [TestFixture]
    public class Sun4cInterruptSelfTestTests
    {
        // The POST runs its interrupt tests before the PROM looks for SBus cards.
        private const string AfterTheInterruptTests = "Probing /sbus";
        private const int Instructions = 100_000_000;

        // The 32 MB memory test is the long one; the PROM starts from the network at about 910 million.
        private const long SelfTestInstructions = 1_500_000_000;

        private const uint Level14TestEntry = 0xFFE8_7A18;
        private const uint WaitLoopFirst = 0xFFE8_7A98;
        private const uint WaitLoopLast = 0xFFE8_7AAC;
        private const uint WaitLoopEnd = 0xFFE8_7AB0;
        private const uint Level14TrapType = 0x1E;
        private const int LinesKept = 200;
        private const int StationAddressBytes = 6;

        [Test]
        [Explicit("Boots the SS2 PROM through its power-on interrupt tests (up to 100 million instructions); run by name.")]
        public void OpenBoot29_Ss2_PassesTheLevel14InterruptTest()
        {
            Sun4cMachine m = new Sun4cMachine("ss2");
            string root = RetroCorePaths.GetMachineHome("Sun4c");
            m.ConfigureFromArgs(new[] { "--slot1=turbogx+" });
            // The SS2 PROM is not kept in the repository; it is in the machine's ROM folder in the
            // data folder. Require fails the test, naming the file and the folder, when it is missing.
            TestRoms.Require(typeof(Sun4cMachine));
            Assert.That(m.TryLoadRomFromDirectory(root), Is.True,
                $"the ROM lookup found the ss2 PROM, but the machine's own loader did not find it under {root}");
            m.Reset();

            StringBuilder ttya = new StringBuilder();
            m.SccConsole.OnChannelATransmit += b => ttya.Append(b >= 0x20 && b < 0x7F ? ((char)b).ToString() : b == 0x0A ? "\n" : "");

            StringBuilder log = new StringBuilder();
            int lines = 0;
            int loops = 0;
            int level14Traps = 0;
            bool inTest = false;
            int executed = 0;
            for (; executed < Instructions; executed++)
            {
                uint pc = m.Sparc.State.PC;
                if (pc == Level14TestEntry)
                {
                    inTest = true;
                    loops = 0;
                    if (lines++ < LinesKept) log.AppendLine($"#{executed:N0}  level 14 test entered: {State(m)}");
                }
                if (inTest)
                {
                    if (pc == WaitLoopFirst)
                    {
                        if ((loops % 8192) == 0 && lines++ < LinesKept) log.AppendLine($"#{executed:N0}  wait loop {loops}: {State(m)}");
                        loops++;
                    }
                    else if (pc == WaitLoopEnd)
                    {
                        if (lines++ < LinesKept) log.AppendLine($"#{executed:N0}  wait loop left after {loops}: {State(m)}");
                        inTest = false;
                    }
                    else if ((pc & 0xFFFF_F000u) == (m.Sparc.State.TBR & 0xFFFF_F000u) && (pc & 0xFu) == 0
                        && (pc < WaitLoopFirst || pc > WaitLoopLast))
                    {
                        if (((pc >> 4) & 0xFF) == Level14TrapType) level14Traps++;
                        if (lines++ < LinesKept) log.AppendLine($"#{executed:N0}  trap 0x{(pc >> 4) & 0xFF:X2} taken: {State(m)}");
                    }
                }
                try
                {
                    m.Step();
                }
                catch (System.Exception)
                {
                    // Keep the place and the console when the machine throws, or the run says nothing.
                    log.AppendLine($"#{executed:N0}  threw at PC 0x{pc:X8}: {State(m)}");
                    log.AppendLine("--- ttya ---").Append(ttya);
                    TestContext.Out.WriteLine(log.ToString());
                    throw;
                }
                if ((executed & 0xFFFF) == 0 && ttya.ToString().Contains(AfterTheInterruptTests)) break;
            }
            log.AppendLine($"stopped after {executed:N0} instructions");
            log.AppendLine("--- ttya ---").Append(ttya);
            File.WriteAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "sun4c-ss2-level14-selftest.txt"), log.ToString());
            TestContext.Out.WriteLine(log.ToString());

            Assert.That(ttya.ToString(), Does.Contain(AfterTheInterruptTests), log.ToString());
            Assert.That(level14Traps, Is.GreaterThan(0), log.ToString());
            Assert.That(ttya.ToString(), Does.Not.Contain("Interrupt Level 14 Failure"), log.ToString());
        }

        /// <summary>
        /// The power-on self-tests of the SPARCstation 2 and IPX PROMs: cache, memory, floating
        /// point, interrupts. The PROM starts from the network only when all of them passed; after a
        /// failure it says so and waits at its prompt.
        /// </summary>
        [Explicit("Boots the PROM through its power-on self-tests (up to 1.5 billion instructions, one to three minutes); run by name.")]
        [TestCase("ss2")]
        [TestCase("ipx")]
        public void OpenBoot29_PassesItsPowerOnSelfTests(string model)
        {
            Sun4cMachine m = new Sun4cMachine(model);
            string root = RetroCorePaths.GetMachineHome("Sun4c");
            Assert.That(m.TryLoadRomFromDirectory(root), Is.True, $"the {model} PROM is not under {root}");
            m.Reset();
            StringBuilder ttya = new StringBuilder();
            m.SccConsole.OnChannelATransmit += b => ttya.Append(b >= 0x20 && b < 0x7F ? ((char)b).ToString() : b == 0x0A ? "\n" : "");

            long executed = 0;
            byte[] station = new byte[StationAddressBytes];
            bool startedTheNetwork = false;
            while (executed < SelfTestInstructions && !startedTheNetwork)
            {
                executed += m.Run(1_000_000);
                startedTheNetwork = m.Lance!.Chip.CopyPhysicalAddress(station);
            }

            string text = ttya.ToString();
            TestContext.Out.WriteLine($"{executed:N0} executed, PC 0x{m.Sparc.State.PC:X8}\n{text}");
            Assert.That(text, Does.Not.Contain("FAILURE").And.Not.Contain("Unexpected Trap").And.Not.Contain("FAILED"));
            Assert.That(startedTheNetwork, Is.True, "the PROM did not go on to start from the network");
        }

        // Counter 1, limit 1, the interrupt register, and the CPU's view, read without side effects.
        private static string State(Sun4cMachine m)
        {
            Sun4cCounterTimer ct = m.CounterTimer;
            uint counter1 = Peek32(ct, Sun4cCounterTimer.DefaultBase + 0x08);
            uint limit1 = Peek32(ct, Sun4cCounterTimer.DefaultBase + 0x0C);
            uint psr = m.Sparc.State.PSR;
            return $"counter1 0x{counter1:X8} limit1 0x{limit1:X8} intreg 0x{m.InterruptRegister.Register:X2} IPL {m.InterruptRegister.HighestIpl}"
                + $" CPU pending {m.Sparc.PendingInterruptLevel} PSR 0x{psr:X8} (ET {(psr >> 5) & 1}, PIL {(psr >> 8) & 0xF}) %g6 0x{m.Sparc.Registers.G6:X}"
                + $" system enable 0x{m.SystemEnable.Register:X2} (cache {(m.SystemEnable.CacheEnabled ? "on" : "off")}, {(m.SystemEnable.NotBoot ? "not boot" : "boot state")})";
        }

        private static uint Peek32(Sun4cCounterTimer ct, uint address)
        {
            return ((uint)ct.PeekByte(address) << 24) | ((uint)ct.PeekByte(address + 1) << 16)
                | ((uint)ct.PeekByte(address + 2) << 8) | ct.PeekByte(address + 3);
        }
    }
}
