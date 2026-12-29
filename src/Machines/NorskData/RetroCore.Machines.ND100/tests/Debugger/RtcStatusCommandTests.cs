//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;

using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100;
using NUnit.Framework;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Machines.ND100.Tests.Rebuilt;

namespace RetroCore.Machines.ND100.Tests.Debugger
{
    /// <summary>
    /// "rtc status" and "rtc reset": the health of the ND-100 real-time clock from the command line.
    /// </summary>
    /// <remarks>
    /// The clock should go off 50 times per second. In wall-clock pacing NDBusRTC counts what
    /// happened to every pulse that came due; "rtc status" prints those counters and "rtc reset"
    /// zeroes them. The commands run through the real parser and the text is read back from the
    /// debugger output event, so what is compared is what the operator sees.
    ///
    /// The last two tests hold the other half of the feature: time spent stopped at the prompt
    /// must not be counted as pulses the clock owes, or looking at the numbers would spoil them.
    /// </remarks>
    [TestFixture]
    [NonParallelizable] // redirects the process-wide debugger output while a test runs
    public class RtcStatusCommandTests
    {
        // Register offsets on the clock device (IOX 10-13).
        private const int ReadDataRegister = 0;
        private const int WriteControlWord = 3;

        // SINTRAN's two control words: 162001B starts the clock (bit 15 = restart),
        // 062001B is written by the clock interrupt handler on every pulse.
        private const ushort RestartControl = 0xE401;
        private const ushort PerPulseControl = 0x6401;

        private readonly List<string> _out = new List<string>();
        private Logger.LogDestination _savedDestination;
        private Logger.LogMessage _handler;
        private long _fakeNowMs;

        [SetUp]
        public void SetUp()
        {
            _out.Clear();
            _savedDestination = Logger.GetDebuggerDestination();
            Logger.SetDebuggerDestination(Logger.LogDestination.Event);
            Logger.SetDebuggerLevel(Logger.LogLevel.Information);
            _handler = (Logger.CoreLogMessage msg) => { lock (_out) _out.Add(msg.LogMessage ?? ""); };
            Logger.OnLogDebugger += _handler;
        }

        [TearDown]
        public void TearDown()
        {
            Logger.OnLogDebugger -= _handler;
            Logger.SetDebuggerDestination(_savedDestination);
        }

        // (old: NewNd100(CommandParser parser) typed "nd" at the old command reader and took the
        // machine it made. Here the test makes the machine, and the commands of that machine
        // are run through the script reader (SetUpScriptRunner), which stands where the old
        // command reader stood.)
        private static ND100Machine NewNd100()
        {
            return new ND100Machine(MachineEnvironment.Test);
        }

        private static NDBusRTC FindRtc(ND100Machine m)
        {
            var devs = m.mem.GetIODevices16();
            for (int i = 0; i < devs.Count; i++)
                if (devs[i] is NDBusRTC r) return r;
            Assert.Fail("the ND-100 machine has no real-time clock");
            return null;
        }

        /// <summary>Run one command and return exactly the lines it printed.</summary>
        private string[] Run(SetUpScriptRunner parser, string command)
        {
            // (old: the lines came back through the debugger output event of the logger into
            // _out. Here a command writes its lines to the one who ran it.)
            parser.Clear();
            parser.RunText(command);
            return parser.Lines.ToArray();
        }

        /// <summary>Clock the device until it has looked at host time once (the tick countdown reloads).</summary>
        private static void PollOnce(NDBusRTC rtc)
        {
            ushort before = rtc.Read(ReadDataRegister);
            for (int i = 0; i < 1_000_000; i++)
            {
                rtc.Clock();
                ushort now = rtc.Read(ReadDataRegister);
                if (now > before) return;
                before = now;
            }
            Assert.Fail("the clock never reloaded its tick countdown");
        }

        private void PulseAfter20Ms(NDBusRTC rtc)
        {
            _fakeNowMs += 20;
            PollOnce(rtc);
        }

        private static void IdentifyAndRearm(NDBusRTC rtc)
        {
            rtc.DbgIdent(rtc.InterruptLevel);
            rtc.Write(WriteControlWord, PerPulseControl);
        }

        /// <summary>
        /// A wall-clock machine on a host clock the test owns, after SINTRAN's clock start, with
        /// ten pulses: eight raised, two lost because pulse 7 was left unidentified for 60 ms.
        /// </summary>
        private NDBusRTC WallClockWithTenPulsesTwoLost(ND100Machine nd100)
        {
            NDBusRTC rtc = FindRtc(nd100);
            _fakeNowMs = 0;
            rtc.TimeSourceMs = () => _fakeNowMs;
            Assert.That(nd100.SetCpuConfigValue("rtc", "ticks"), Is.True);
            Assert.That(nd100.SetCpuConfigValue("rtc", "wall"), Is.True);   // schedule starts at fake time 0
            rtc.Write(WriteControlWord, RestartControl);

            for (int i = 0; i < 6; i++)
            {
                PulseAfter20Ms(rtc);
                IdentifyAndRearm(rtc);
            }
            PulseAfter20Ms(rtc);        // pulse 7: raised, not identified
            PulseAfter20Ms(rtc);        // pulse 8: lost
            PulseAfter20Ms(rtc);        // pulse 9: lost
            IdentifyAndRearm(rtc);
            PulseAfter20Ms(rtc);        // pulse 10: raised
            IdentifyAndRearm(rtc);
            return rtc;
        }

        [Test]
        public void CommandTable_HasBothRtcCommands_AsTwoWordKeys()
        {
            // (old: the old command reader's table was read for the keys "RTC STATUS",
            // "RTC RESET" and "RTC". Here the two commands are asked for by typing them: a
            // command that is not there is an error, one that is there is not.)
            ND100Machine nd100 = NewNd100();
            SetUpScriptRunner parser = new SetUpScriptRunner(nd100);

            parser.RunText("nd100.rtc.status");
            Assert.That(parser.Errors, Is.Empty, "'nd100.rtc.status' must be registered");
            parser.RunText("nd100.rtc.reset");
            Assert.That(parser.Errors, Is.Empty, "'nd100.rtc.reset' must be registered");
            parser.RunText("rtc");
            Assert.That(parser.Errors, Is.Not.Empty,
                "there is no one-word 'rtc' command; a bare 'rtc' lists the two-word commands");
        }

        [Test]
        public void RtcStatus_WallClock_PrintsEveryCounterAndTheVerdict()
        {
            ND100Machine nd100 = NewNd100();
            SetUpScriptRunner parser = new SetUpScriptRunner(nd100);
            WallClockWithTenPulsesTwoLost(nd100);

            string[] lines = Run(parser, "nd100.rtc.status");

            Assert.That(lines, Is.EqualTo(new[]
            {
                "RTC: wall clock, 50 pulses per second (nd100.config.set rtc wall)",
                "  counted since SINTRAN restarted the clock (restart no. 1)",
                "  due                   10",
                "  raised                 8",
                "  lost while pending     2   <- previous pulse not identified within 20 ms",
                "  while interrupt off    0",
                "  dropped after stall    0",
                "  late (over 20 ms)      0   max lag 0 ms",
                "  -> 2 of 10 pulses lost (20.0 %), 0 delivered late",
            }), "printed:\n" + string.Join("\n", lines));
        }

        /// <summary>
        /// The last line keeps "lost" and "late" apart. A pulse delivered more than 20 ms after
        /// it was due reached the ND-100, so it is not lost - but it must not be hidden behind
        /// "no pulse lost" either. Seen on a real one hour run: 180624 due, none lost, 300 late,
        /// worst 422 ms, and the line said only "no pulse lost".
        /// </summary>
        [Test]
        public void RtcStatus_VerdictLine_NamesLostAndLateSeparately()
        {
            ND100Machine nd100 = NewNd100();
            SetUpScriptRunner parser = new SetUpScriptRunner(nd100);
            NDBusRTC rtc = FindRtc(nd100);
            _fakeNowMs = 0;
            rtc.TimeSourceMs = () => _fakeNowMs;
            Assert.That(nd100.SetCpuConfigValue("rtc", "ticks"), Is.True);
            Assert.That(nd100.SetCpuConfigValue("rtc", "wall"), Is.True);
            rtc.Write(WriteControlWord, RestartControl);

            // Nothing has come due.
            string[] lines = Run(parser, "nd100.rtc.status");
            Assert.That(lines[8], Is.EqualTo("  -> no pulse has come due yet"));

            // One pulse on time: nothing lost, nothing late.
            PulseAfter20Ms(rtc);
            IdentifyAndRearm(rtc);
            lines = Run(parser, "nd100.rtc.status");
            Assert.That(lines[8], Is.EqualTo("  -> no pulse lost, none late (1 due)"));

            // The clock is not looked at for 120 ms. The six pulses owed (due at 40 ... 140 ms)
            // are all delivered, 100, 80, 60, 40, 20 and 0 ms late: four are over 20 ms late.
            _fakeNowMs += 120;
            for (int i = 0; i < 6; i++)
            {
                PollOnce(rtc);
                IdentifyAndRearm(rtc);
            }
            lines = Run(parser, "nd100.rtc.status");
            Assert.That(lines[2], Is.EqualTo("  due                    7"));
            Assert.That(lines[3], Is.EqualTo("  raised                 7"));
            Assert.That(lines[7], Is.EqualTo("  late (over 20 ms)      4   max lag 100 ms"));
            Assert.That(lines[8], Is.EqualTo("  -> 0 lost, 4 delivered late (57.1 %), worst 100 ms"));

            // Then one pulse is left unidentified and the next one comes due: that one is lost.
            // The line now carries both numbers.
            PulseAfter20Ms(rtc);        // raised, not identified
            PulseAfter20Ms(rtc);        // lost
            IdentifyAndRearm(rtc);
            lines = Run(parser, "nd100.rtc.status");
            Assert.That(lines[4], Is.EqualTo("  lost while pending     1   <- previous pulse not identified within 20 ms"));
            Assert.That(lines[8], Is.EqualTo("  -> 1 of 9 pulses lost (11.1 %), 4 delivered late (44.4 %), worst 100 ms"));
        }

        /// <summary>
        /// New with the move (2026-12-28): pulses thrown away after a stall are lost pulses too.
        /// The last line counts them together with the ones lost while pending, and the
        /// "dropped after stall" line says why. No old test let the clock stall, so a last line
        /// that left the dropped pulses out went unseen.
        /// </summary>
        [Test]
        public void RtcStatus_AfterAStall_CountsTheDroppedPulsesAsLost()
        {
            ND100Machine nd100 = NewNd100();
            SetUpScriptRunner parser = new SetUpScriptRunner(nd100);
            NDBusRTC rtc = FindRtc(nd100);
            _fakeNowMs = 0;
            rtc.TimeSourceMs = () => _fakeNowMs;
            Assert.That(nd100.SetCpuConfigValue("rtc", "ticks"), Is.True);
            Assert.That(nd100.SetCpuConfigValue("rtc", "wall"), Is.True);
            rtc.Write(WriteControlWord, RestartControl);

            PulseAfter20Ms(rtc);
            IdentifyAndRearm(rtc);

            // The clock is not looked at for 1.5 s: far over the limit for catching up.
            _fakeNowMs += 1500;
            PollOnce(rtc);
            IdentifyAndRearm(rtc);

            long dropped = rtc.PulsesDroppedByCatchupLimit;
            long due = rtc.PulsesDue;
            Assert.That(dropped, Is.GreaterThan(0), "the stall dropped pulses");
            Assert.That(rtc.PulsesLostWhilePending, Is.Zero, "nothing was lost the other way");

            string[] lines = Run(parser, "nd100.rtc.status");
            Assert.That(lines[6], Does.StartWith("  dropped after stall"));
            Assert.That(lines[6], Does.EndWith("   <- the clock was not looked at for over 1 s"));
            Assert.That(lines[8], Does.StartWith("  -> " + dropped + " of " + due + " pulses lost ("), string.Join("\n", lines));
        }

        [Test]
        public void RtcStatus_TickPacing_SaysTheCountersOnlyRunOnTheWallClock()
        {
            ND100Machine nd100 = NewNd100();
            SetUpScriptRunner parser = new SetUpScriptRunner(nd100);
            Assert.That(nd100.SetCpuConfigValue("rtc", "ticks"), Is.True);

            string[] lines = Run(parser, "nd100.rtc.status");

            Assert.That(lines, Is.EqualTo(new[]
            {
                "RTC: CPU ticks, one pulse per fixed number of clock ticks (Config rtc ticks). "
                + "The pulse counters only run on the wall clock (nd100.config.set rtc wall).",
            }), "printed:\n" + string.Join("\n", lines));
        }

        [Test]
        public void RtcReset_ZeroesTheCounters_AndStatusSaysWhereTheCountStarts()
        {
            ND100Machine nd100 = NewNd100();
            SetUpScriptRunner parser = new SetUpScriptRunner(nd100);
            NDBusRTC rtc = WallClockWithTenPulsesTwoLost(nd100);

            string[] reset = Run(parser, "nd100.rtc.reset");
            Assert.That(reset, Is.EqualTo(new[] { "RTC pulse counters set to zero. Pulses are counted from now." }));
            Assert.That(rtc.PulsesDue, Is.Zero, "due");
            Assert.That(rtc.PulsesLostWhilePending, Is.Zero, "lost while pending");

            string[] lines = Run(parser, "nd100.rtc.status");
            Assert.That(lines.Length, Is.EqualTo(9), "printed:\n" + string.Join("\n", lines));
            Assert.That(Regex.IsMatch(lines[1], @"^  counted since 'nd100.rtc.reset' at \d\d:\d\d:\d\d$"), Is.True, lines[1]);
            Assert.That(lines[2], Is.EqualTo("  due                    0"));
            Assert.That(lines[8], Is.EqualTo("  -> no pulse has come due yet"));

            // Two clean pulses after the reset are counted, and nothing is called lost.
            PulseAfter20Ms(rtc);
            IdentifyAndRearm(rtc);
            PulseAfter20Ms(rtc);
            IdentifyAndRearm(rtc);
            lines = Run(parser, "nd100.rtc.status");
            Assert.That(lines[2], Is.EqualTo("  due                    2"));
            Assert.That(lines[8], Is.EqualTo("  -> no pulse lost, none late (2 due)"));

            // When SINTRAN restarts the clock again, that takes over the "counted since" line.
            rtc.Write(WriteControlWord, RestartControl);
            lines = Run(parser, "nd100.rtc.status");
            Assert.That(lines[1], Is.EqualTo("  counted since SINTRAN restarted the clock (restart no. 2)"));

            // So does a change of time base seen in between: back on the wall clock the counters
            // were zeroed by the switch, not by the earlier "rtc reset".
            Run(parser, "nd100.rtc.reset");
            Assert.That(nd100.SetCpuConfigValue("rtc", "ticks"), Is.True);
            Run(parser, "nd100.rtc.status");
            Assert.That(nd100.SetCpuConfigValue("rtc", "wall"), Is.True);
            lines = Run(parser, "nd100.rtc.status");
            Assert.That(lines[1], Is.EqualTo("  counted since SINTRAN restarted the clock (restart no. 2)"));
        }

        [Test]
        public void RtcReset_TickPacing_SaysThereIsNothingToReset()
        {
            ND100Machine nd100 = NewNd100();
            SetUpScriptRunner parser = new SetUpScriptRunner(nd100);
            Assert.That(nd100.SetCpuConfigValue("rtc", "ticks"), Is.True);

            string[] lines = Run(parser, "nd100.rtc.reset");

            Assert.That(lines, Is.EqualTo(new[]
            {
                "nd100.rtc.reset: nothing to reset. The pulse counters only run on the wall clock (nd100.config.set rtc wall).",
            }));
        }

        /// <summary>
        /// After the CPU pump comes back to the prompt, host time that passes there is not owed
        /// to the ND-100 as clock pulses. Real host time, on purpose: this is the Stopwatch path.
        /// </summary>
        private static void AssertNoPulsesOwedAfterWaitingAtThePrompt(NDBusRTC rtc)
        {
            rtc.ResetPacingCounters();
            Thread.Sleep(1300);         // far longer than the clock's 200 ms catch-up limit

            // The CPU runs again: the first look at host time must not find a stall.
            for (int i = 0; i < 4; i++)
                PollOnce(rtc);

            // Without the hold the first look finds the clock about 1300 ms behind: the lag is
            // over the 200 ms limit and some 64 pulses are dropped.
            Assert.That(rtc.PulsesDroppedByCatchupLimit, Is.Zero,
                "1.3 s at the prompt was counted as a stall and its pulses were dropped");
            Assert.That(rtc.MaxLagMs, Is.LessThan(500), "time at the prompt showed up as lag");
        }

        [Test]
        public void TimeAtThePrompt_AfterStep_IsNotCountedAsOwedPulses()
        {
            ND100Machine nd100 = NewNd100();
            SetUpScriptRunner parser = new SetUpScriptRunner(nd100);
            // ticks then wall: the wall-clock schedule starts now, so nothing is owed from the
            // time it took to build the machine.
            Assert.That(nd100.SetCpuConfigValue("rtc", "ticks"), Is.True);
            Assert.That(nd100.SetCpuConfigValue("rtc", "wall"), Is.True);
            NDBusRTC rtc = FindRtc(nd100);

            // (old: parser.ParseCommand("step 1") - the old debugger's step, which ran the machine
            // for one instruction and came back to the prompt. Here: the shared debugger's step.)
            using RetroCore.Debugger.Dap.Server.DapDebugSession debugger = new RetroCore.Debugger.Dap.Server.DapDebugSession();
            debugger.Attach(nd100);
            Assert.That(debugger.SendRequest(new RetroCore.Debugger.Dap.Protocol.Messages.DapRequest
            {
                Command = RetroCore.Debugger.Dap.Protocol.Constants.DapCommands.StepIn,
                Arguments = new RetroCore.Debugger.Dap.Protocol.Requests.StepInRequest { ThreadId = 1 },
            }).Success, Is.True);

            AssertNoPulsesOwedAfterWaitingAtThePrompt(rtc);
        }

        [Test]
        public void TimeAtThePrompt_AfterABreakOutOfCont_IsNotCountedAsOwedPulses()
        {
            ND100Machine nd100 = NewNd100();
            SetUpScriptRunner parser = new SetUpScriptRunner(nd100);
            Assert.That(nd100.SetCpuConfigValue("rtc", "wall"), Is.True);
            NDBusRTC rtc = FindRtc(nd100);

            // CONT pumps the CPU on its own thread until something stops it; then break in the
            // way Ctrl-E does. Whatever the empty machine executes does not matter here - only
            // that the pump ran and came back to the prompt.
            // (old: new Thread(() => parser.ParseCommand("cont")) - the old debugger's CONT ran
            // the machine on the thread it was typed on. Here the machine is run on the thread.)
            var pump = new Thread(() => nd100.Run(int.MaxValue)) { IsBackground = true };
            pump.Start();
            Thread.Sleep(300);
            // (old: nd100.UserBreakRequested = true; nd100.StopCpu("test break"); - here one call
            // of the machine sets the break flag and stops the CPU.)
            nd100.RequestUserBreak("test break");
            Assert.That(pump.Join(10_000), Is.True, "CONT did not come back to the prompt after the break");

            AssertNoPulsesOwedAfterWaitingAtThePrompt(rtc);
        }
    }
}
