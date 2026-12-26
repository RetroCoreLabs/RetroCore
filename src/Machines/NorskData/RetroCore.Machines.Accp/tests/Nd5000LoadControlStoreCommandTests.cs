//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Machines.Accp.Devices;
using NUnit.Framework;

namespace RetroCore.Machines.Accp.Tests
{
    /// <summary>
    /// The <c>LOAD-CONTROL-STORE</c> console command, typed at the card's own prompt.
    /// <para>
    /// WHY THIS FIXTURE EXISTS. A boot trace showed every control-store-looking operation using
    /// command word <c>0x2018</c> at address 0 - never <c>0x0018</c>, which is the word the
    /// carve ties to <c>0x741E</c>, the routine behind this console command. So booting the card
    /// does NOT exercise the addressed control-store write path at all, and any claim that it
    /// does was an inference from the wrong traffic. Typing the command is the only way to make
    /// the firmware take that path.
    /// </para>
    /// <para>
    /// Syntax, from the firmware's own command table:
    /// <c>LOAD-CONTROL-STORE &lt;CS address&gt; &lt;127-112&gt; &lt;111-096&gt; &lt;095-080&gt;
    /// &lt;079-064&gt; &lt;063-048&gt; &lt;047-032&gt; &lt;031-016&gt; &lt;015-000&gt;</c> -
    /// nine fields, the address then eight 16-bit halves, most significant first.
    /// </para>
    /// </summary>
    [TestFixture]
    [Category("Slow")]
    public sealed class Nd5000LoadControlStoreCommandTests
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

        private sealed class RecordingSink : IControlStoreSink
        {
            public readonly List<(int Address, ulong Hi, ulong Lo)> Writes =
                new List<(int, ulong, ulong)>();

            public int WordCount => 16384;

            public void WriteWord(int address, ulong hi, ulong lo) => Writes.Add((address, hi, lo));

            public bool TryReadWord(int address, out ulong hi, out ulong lo)
            {
                for (int i = Writes.Count - 1; i >= 0; i--)
                {
                    if (Writes[i].Address == address)
                    {
                        hi = Writes[i].Hi;
                        lo = Writes[i].Lo;
                        return true;
                    }
                }
                hi = 0;
                lo = 0;
                return false;
            }
        }

        /// <summary>Runs until the card's prompt appears.</summary>
        private static bool RunToPrompt(AccpMachine machine, long budget = 200_000_000L)
        {
            long total = 0;
            bool seen = false;
            while (total < budget)
            {
                long ran = machine.Run(1024 * 1024);
                if (ran == 0) break;
                total += ran;
                if (machine.ConsoleText.Contains("ACCP:")) { seen = true; break; }
            }

            if (seen) { machine.Run(4_000_000); }   // let the reader arm itself
            return seen;
        }

        /// <summary>Types a line one character at a time, letting the 3-deep FIFO drain.</summary>
        private static void Type(AccpMachine machine, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                machine.PrimaryConsole.TryWriteByte((byte)text[i]);
                machine.Run(400_000);
            }
            machine.Run(30_000_000);
        }

        /// <summary>
        /// Types the command and reports what reached the ND-5000.
        /// <para>
        /// Deliberately a REPORT on the outcome rather than a pinned expectation: the command's
        /// number base and exact field separator are not settled, so the first thing to learn is
        /// what the card does with the line. It DOES assert the two things already known - that
        /// the card echoes and answers, so the console path is alive - which keeps a silent
        /// non-response from reading as success.
        /// </para>
        /// </summary>
        [Test]
        public void LoadControlStoreCommand_DrivesTheAddressedWritePath()
        {
            RecordingSink sink = new RecordingSink();
            AccpMachine machine = new AccpMachine(new AccpMachineConfig { ControlStoreSink = sink });
            Nd5000ControlStoreLink link = machine.ControlStoreLink!;

            Assert.That(RunToPrompt(machine), Is.True, "never reached the ACCP: prompt");

            // Everything before this point is boot traffic; only what follows is the command.
            int writesBefore = sink.Writes.Count;
            int performsBefore = link.PerformCommands;
            link.Trace.Clear();
            link.TraceEnabled = true;

            int before = machine.ConsoleText.Length;

            // Address 0x0100, then eight halves, most significant first.
            Type(machine, "LOAD-CONTROL-STORE 100 1122 3344 5566 7788 99AA BBCC DDEE F001\r");

            string added = machine.ConsoleText.Substring(before);

            TestContext.Out.WriteLine("--- console response ---");
            TestContext.Out.WriteLine(added);
            TestContext.Out.WriteLine($"writes before={writesBefore} after={sink.Writes.Count}");
            TestContext.Out.WriteLine($"performs before={performsBefore} after={link.PerformCommands}");
            TestContext.Out.WriteLine(
                $"latch writes low(0x330000)={link.LatchWritesLow} high(0x330001)={link.LatchWritesHigh} "
                + $"gateOpens={link.GateOpens} latch=0x{link.Latch:X2} latchHigh=0x{link.LatchHigh:X2}");
            TestContext.Out.WriteLine("--- link trace for the command ---");
            for (int i = 0; i < link.Trace.Count && i < 40; i++)
            {
                TestContext.Out.WriteLine($"  {i,3}: {link.Trace[i]}");
            }

            for (int i = writesBefore; i < sink.Writes.Count; i++)
            {
                TestContext.Out.WriteLine(
                    $"  write @0x{sink.Writes[i].Address:X4} = {sink.Writes[i].Hi:X16}{sink.Writes[i].Lo:X16}");
            }

            Assert.Multiple(() =>
            {
                Assert.That(added, Does.Contain("LOAD"),
                    "the card must echo the typed command - if not, the console path is dead and "
                    + "nothing below this line means anything");
                Assert.That(added, Does.Contain("- OK -"),
                    $"the card must report the load succeeded. Got:\n{added}");

                // THE WHOLE POINT. One microword must have reached the ND-5000, at the address
                // typed, carrying the eight halves typed - shifted there by the REAL firmware
                // over the REAL register protocol, not by a harness replaying a carve.
                Assert.That(sink.Writes.Count, Is.EqualTo(writesBefore + 1),
                    "the command must produce exactly one control-store write");

                Assert.That(sink.Writes[writesBefore].Address, Is.EqualTo(0x0100),
                    "the address typed on the command line - it arrives as the NINTH gated word");
                Assert.That(sink.Writes[writesBefore].Hi, Is.EqualTo(0x1122334455667788UL),
                    "fields 127-112 through 079-064, most significant first");
                Assert.That(sink.Writes[writesBefore].Lo, Is.EqualTo(0x99AABBCCDDEEF001UL),
                    "fields 063-048 through 015-000");
            });
        }
    }
}
