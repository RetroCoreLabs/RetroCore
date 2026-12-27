//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.CPU.Microcode.ND5000UC;
using RetroCore.Machines.Accp.Devices;
using NUnit.Framework;

namespace RetroCore.Machines.Accp.Tests
{
    /// <summary>
    /// The card's start/stop microprogram test, driven against the REAL microword CpuND5000UC.
    /// <para>
    /// This is the P4.1 seam (task #11): <see cref="IControlStoreSink.StartMicroprogram"/> has
    /// so far only ever answered <see langword="false"/> (a sink that stores microwords is not a
    /// microengine), and the card honestly reports the start/stop failure. Here the sink holds a
    /// real <see cref="CpuND5000UC"/>: the firmware's own test microwords land in its control
    /// store, and the ARM strobe (register 0x0017, the same one the octobus STARTMIC path uses)
    /// sets Mpc and ticks the engine.
    /// </para>
    /// <para>
    /// <b>Measurement first.</b> Two hand-decodes of this firmware have already produced wrong
    /// answers (see Nd5000CsaFailureTraceTests) - so this fixture REPORTS what the engine did
    /// with the firmware's test program (which addresses were written, where the start pointed,
    /// what the ticks did, and what the selftest verdict block holds) and asserts only what is
    /// independently known: that the boot completes and the instrument ran. The pass condition -
    /// word[6] of the read-back at 0x001144F0 coming back 0x0100 - becomes an assertion only
    /// once a run has shown it honestly true.
    /// </para>
    /// </summary>
    [TestFixture]
    [Category("Slow")]
    public sealed class Nd5000RealCpuStartTests
    {
        /// <summary>
        /// The machine holds no firmware bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when the EPROM file is not
        /// installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(AccpMachine));
        }

        /// <summary>
        /// The selftest verdict block the start/stop test reads back; word[6] == 0x0100 is the
        /// firmware's only pass condition (carve: HANDOFF-ACCP-LINK-SEAM-CONTRACT-2026-08-04).
        /// </summary>
        private const uint VerdictBlock = 0x001144F0;

        /// <summary>
        /// A sink backed by the real microword CPU: microwords go into its control store, and a
        /// start request runs the engine at the latched address for a bounded tick budget.
        /// </summary>
        private sealed class RealCpuSink : IControlStoreSink
        {
            public readonly CpuND5000UC Cpu;
            public readonly List<string> Log = new List<string>();
            public readonly List<int> WrittenAddresses = new List<int>();
            public int Starts;

            /// <summary>Read-back honesty, same as ControlStoreAdapter: unwritten words say so.</summary>
            private readonly bool[] _written = new bool[ControlStore.WordCount];

            public RealCpuSink()
            {
                Cpu = new CpuND5000UC();
                // 1 MB of plain RAM: the firmware's test microprogram is self-contained, but an
                // engine with no memory throws on the first memory op - give it somewhere to land
                // so the log shows WHAT it did rather than a null-memory refusal.
                Cpu.Memory = new ArrayMicroMemory(1 << 20);
            }

            public int WordCount => ControlStore.WordCount;

            public void WriteWord(int address, ulong hi, ulong lo)
            {
                Cpu.Cs.WriteWord(address, hi, lo);
                _written[address] = true;
                WrittenAddresses.Add(address);
                // The firmware-authored test words are the CONTRACT here - log them raw so the
                // decode can be checked against the field tables without re-running the boot.
                Log.Add($"WRITE @0o{Convert.ToString(address, 8)} hi={hi:X16} lo={lo:X16}");
            }

            public bool TryReadWord(int address, out ulong hi, out ulong lo)
            {
                if (address < 0 || address >= ControlStore.WordCount || !_written[address])
                {
                    hi = 0;
                    lo = 0;
                    return false;
                }
                hi = Cpu.Cs.Hi[address];
                lo = Cpu.Cs.Lo[address];
                return true;
            }

            public bool StartMicroprogram(int address)
            {
                Starts++;
                Cpu.State.Mpc = (ushort)address;

                // Bounded run: the firmware's start/stop test program is a handful of words, so
                // give it room without letting a runaway hang the boot. Log the Mpc trail
                // (compressed) and whatever stops the engine - an unimplemented microword names
                // the next thing to implement, exactly the MailboxClrKickTests recipe.
                var trail = new StringBuilder();
                int lastMpc = -1;
                int ticks = 0;
                string stop = "budget";
                try
                {
                    for (; ticks < 10_000; ticks++)
                    {
                        int mpc = Cpu.State.Mpc;
                        if (mpc != lastMpc && trail.Length < 400)
                        {
                            trail.Append(Convert.ToString(mpc, 8)).Append(' ');
                            lastMpc = mpc;
                        }
                        Cpu.Tick();
                    }
                }
                catch (Exception ex)
                {
                    stop = ex.Message;
                }

                Log.Add($"START @0o{Convert.ToString(address, 8)} ticks={ticks} stop='{stop}' trail={trail}");
                return true;
            }
        }

        private static ushort ReadWord(AccpMachine machine, uint address)
        {
            return (ushort)((machine.Bus.ReadMemory(address) << 8) | machine.Bus.ReadMemory(address + 1));
        }

        /// <summary>
        /// Boot the card with the real-CPU sink and report the whole start/stop story.
        /// </summary>
        [Test]
        public void StartStopSelftest_AgainstRealMicrowordCpu_Reported()
        {
            RealCpuSink sink = new RealCpuSink();
            AccpMachine machine = new AccpMachine(new AccpMachineConfig { ControlStoreSink = sink });

            // The link's own operation trace, uncapped enough to reach the start/stop test at the
            // END of the boot: the question is what 8 halfwords the final 0x3FF0 write shifted,
            // because its committed LO half came back 0 where the verdict wants 0x0100 at
            // halfword 6 - the burst content decides link-assembly-bug vs firmware-intent.
            if (machine.ControlStoreLink != null)
            {
                machine.ControlStoreLink.TraceEnabled = true;
                machine.ControlStoreLink.TraceLimit = 500_000;
            }

            long total = 0;
            const long Budget = 120_000_000;
            while (total < Budget)
            {
                long ran = machine.Run(1024 * 1024);
                if (ran == 0) break;
                total += ran;
            }

            TestContext.Out.WriteLine($"instructions run: {total:N0}");
            TestContext.Out.WriteLine($"microwords written: {sink.WrittenAddresses.Count} " +
                $"addresses [ {string.Join(" ", FormatAddresses(sink.WrittenAddresses))} ]");
            TestContext.Out.WriteLine($"starts: {sink.Starts}");
            foreach (string line in sink.Log)
            {
                TestContext.Out.WriteLine(line);
            }

            if (machine.ControlStoreLink != null)
            {
                var trace = machine.ControlStoreLink.Trace;
                // A tail of the trace only ever shows the LAST address the firmware touched
                // (0x3FF0), which is why the Control Store sample test's address-0 write has never
                // been read in order. Print a WINDOW around every COMMIT instead: the commit is the
                // moment data and address are paired, so the 24 entries before it are exactly the
                // SHIFT / ADDR-LATCH sequence that produced the word. Bounded by the commit count,
                // not by the 233k-entry trace length. [address-0 window, standoff section 37]
                TestContext.Out.WriteLine($"link trace entries: {trace.Count} - COMMIT windows:");
                for (int i = 0; i < trace.Count; i++)
                {
                    if (trace[i] == null || trace[i].IndexOf("COMMIT", StringComparison.Ordinal) < 0)
                        continue;
                    TestContext.Out.WriteLine($"  --- commit at trace[{i}], preceding 24 entries:");
                    for (int j = Math.Max(0, i - 24); j <= i; j++)
                    {
                        TestContext.Out.WriteLine("    " + trace[j]);
                    }
                }
                // The unrecognised-command census. A write completed by a word the link does not
                // model is dropped silently and leaves no other trace, which is the leading
                // explanation for only 8 microwords arriving (standoff section 50).
                TestContext.Out.WriteLine(
                    $"unknown command words: {machine.ControlStoreLink.UnknownCommands} total, "
                    + $"{machine.ControlStoreLink.UnknownCommandCounts.Count} distinct");
                foreach (var kv in machine.ControlStoreLink.UnknownCommandCounts)
                {
                    TestContext.Out.WriteLine($"    0x{kv.Key:X4} x{kv.Value}");
                }

                // Full command census, sorted by count so the dominant traffic is first. Settles
                // how often each MODELLED word actually fires - the question two tables of
                // ACCP-COMPLETE-REFERENCE.md answer differently for 0x2018.
                TestContext.Out.WriteLine("command word census (all writes to 0x220000):");
                var keys = new System.Collections.Generic.List<ushort>(
                    machine.ControlStoreLink.CommandCounts.Keys);
                keys.Sort((a, b) => machine.ControlStoreLink.CommandCounts[b]
                    .CompareTo(machine.ControlStoreLink.CommandCounts[a]));
                for (int k = 0; k < keys.Count; k++)
                {
                    TestContext.Out.WriteLine(
                        $"    0x{keys[k]:X4} x{machine.ControlStoreLink.CommandCounts[keys[k]]}");
                }

                // MICRO-ARM entries matter too - they are where a start is requested.
                for (int i = 0; i < trace.Count; i++)
                {
                    if (trace[i] != null && trace[i].IndexOf("MICRO-ARM", StringComparison.Ordinal) >= 0)
                        TestContext.Out.WriteLine($"  MICRO-ARM at trace[{i}]: {trace[i]}");
                }
            }

            var verdict = new StringBuilder("verdict block @0x001144F0:");
            for (uint w = 0; w < 8; w++)
            {
                verdict.Append($" [{w}]={ReadWord(machine, VerdictBlock + w * 2):X4}");
            }
            TestContext.Out.WriteLine(verdict.ToString());

            // Assert only what is independently known - the boot ran and the seam was exercised.
            Assert.That(total, Is.GreaterThan(0), "the card must boot");
            Assert.That(sink.Starts + sink.WrittenAddresses.Count, Is.GreaterThan(0),
                "the control-store link must have driven the sink - if not, the link wiring broke");
        }

        private static IEnumerable<string> FormatAddresses(List<int> addresses)
        {
            // Compress: unique addresses in first-seen order, capped.
            var seen = new HashSet<int>();
            int emitted = 0;
            for (int i = 0; i < addresses.Count && emitted < 40; i++)
            {
                if (seen.Add(addresses[i]))
                {
                    yield return "0o" + Convert.ToString(addresses[i], 8);
                    emitted++;
                }
            }
            if (seen.Count > 40) yield return $"... ({seen.Count} unique)";
        }
    }
}
