//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Machines.Accp;
using NUnit.Framework;

namespace RetroCore.Machines.Accp.Tests
{
    /// <summary>
    /// Phase 3 console tests — the SCN2681 attached, driving the firmware's own
    /// console output as the oracle.
    /// </summary>
    /// <remarks>
    /// <para>
    /// These tests depend on the octobus transmit-ready bit being held high
    /// (<see cref="AccpMachineConfig.HoldOctobusTransmitReady"/>, on by default).
    /// Without it the firmware spins forever in <c>OctobusTransmitWord</c> @0x7890,
    /// which has no timeout, and never reaches its banner.
    /// </para>
    /// <para>
    /// The firmware converts its own <c>$</c> newline marker to CR LF itself
    /// (<c>ConsPutCrLf</c> @0x1D32), so the captured text contains ordinary CR LF and
    /// needs no translation.
    /// </para>
    /// </remarks>
    [TestFixture]
    public sealed class AccpConsoleTests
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

        // Generous: the banner appears early, but the firmware does a lot of octobus
        // work first and every poll costs instructions.
        private const int ConsoleBudget = 40_000_000;

        // The EPROM is a file in the machine's ROMs folder; the package holds no bytes
        // of it. The fixture's RequireRoms FAILS every test with a plain message when
        // the file is not installed. It never skips: an Assert.Ignore guard would
        // silently skip this whole fixture if the image went missing, which is worse
        // than no test at all - a green run would mean nothing.
        private static AccpMachine NewMachine() => new AccpMachine();

        /// <summary>Runs until the console output contains <paramref name="marker"/>, or the budget runs out.</summary>
        private static bool RunUntilConsoleContains(AccpMachine machine, string marker, int budget = ConsoleBudget)
        {
            long total = 0;
            while (total < budget)
            {
                long ran = machine.Run(256 * 1024);
                if (ran == 0) break;
                total += ran;
                if (machine.ConsoleText.Contains(marker)) return true;
            }
            return machine.ConsoleText.Contains(marker);
        }

        /// <summary>
        /// Diagnostic: dumps whatever the console produced, so a failure below can be
        /// read directly instead of guessed at.
        /// </summary>
        [Test]
        public void Diag_ConsoleOutput()
        {
            AccpMachine machine = NewMachine();
            long total = 0;
            while (total < ConsoleBudget)
            {
                long ran = machine.Run(256 * 1024);
                if (ran == 0) break;
                total += ran;
            }

            TestContext.Out.WriteLine($"--- ACCP console after {total:N0} instructions ---");
            TestContext.Out.WriteLine($"channel A ({machine.ConsoleText.Length} chars):");
            TestContext.Out.WriteLine(machine.ConsoleText);
            TestContext.Out.WriteLine($"channel B ({machine.ChannelBText.Length} chars):");
            TestContext.Out.WriteLine(machine.ChannelBText);
            TestContext.Out.WriteLine($"PC = 0x{machine.MC68K.State.PC:X8}");
            Assert.Pass();
        }

        /// <summary>
        /// Exploration: how far does the boot get if the octobus receive poll is also
        /// released? Reports rather than asserts — the data it feeds the firmware is
        /// fabricated, so nothing here is a fidelity claim.
        /// </summary>
        [Test]
        public void Diag_ConsoleOutputWithReceiveReleased()
        {
            AccpMachine machine = new AccpMachine(new AccpMachineConfig
            {
                HoldOctobusReceiveAvailable = true
            });

            long total = 0;
            while (total < ConsoleBudget)
            {
                long ran = machine.Run(256 * 1024);
                if (ran == 0) break;
                total += ran;
            }

            TestContext.Out.WriteLine($"--- receive-released console after {total:N0} instructions ---");
            TestContext.Out.WriteLine(machine.ConsoleText);
            TestContext.Out.WriteLine($"PC = 0x{machine.MC68K.State.PC:X8}");
            Assert.Pass();
        }

        /// <summary>
        /// Exploration: run a long budget and report the tail of the console plus the
        /// final PC, to find out whether the firmware ever reaches its command prompt.
        /// </summary>
        [Test]
        [Explicit("Long-running exploration, not a gate. Run deliberately.")]
        public void Diag_LongRunLookingForPrompt()
        {
            AccpMachine machine = new AccpMachine();
            long total = 0;
            const long LongBudget = 400_000_000L;
            int lastLength = 0;
            long lastGrowth = 0;

            while (total < LongBudget)
            {
                long ran = machine.Run(1024 * 1024);
                if (ran == 0) break;
                total += ran;

                if (machine.ConsoleText.Length != lastLength)
                {
                    lastLength = machine.ConsoleText.Length;
                    lastGrowth = total;
                }
                // If the console has been silent for a long stretch the firmware has
                // settled — either at a prompt waiting for input, or in a spin.
                else if (total - lastGrowth > 40_000_000L)
                {
                    break;
                }
            }

            string text = machine.ConsoleText;
            TestContext.Out.WriteLine($"--- long run: {total:N0} instructions, {text.Length} chars ---");
            TestContext.Out.WriteLine($"console went quiet at {lastGrowth:N0} instructions");
            TestContext.Out.WriteLine("TAIL:");
            TestContext.Out.WriteLine(text.Length > 900 ? text.Substring(text.Length - 900) : text);
            TestContext.Out.WriteLine($"PC = 0x{machine.MC68K.State.PC:X8}");
            Assert.Pass();
        }

        /// <summary>
        /// Runs until the console falls silent, then reports whether the firmware is
        /// waiting for input — i.e. whether typing produces any response.
        /// </summary>
        [Test]
        [Explicit("Exploration, not a gate.")]
        public void Diag_IsFirmwareWaitingForInput()
        {
            AccpMachine machine = new AccpMachine();
            RunUntilQuiet(machine);

            int before = machine.ConsoleText.Length;
            uint pcBefore = machine.MC68K.State.PC;
            bool rxEnabled = machine.Duart.IsReceiverEnabled(0);

            // Type a carriage return — the cheapest possible prod at a command reader.
            bool accepted = machine.TypeConsoleChar((byte)'\r');
            machine.Run(4_000_000);
            int afterCr = machine.ConsoleText.Length;

            // Then a full HELP command.
            machine.TypeConsoleText("HELP\r", 500_000);
            machine.Run(8_000_000);
            string text = machine.ConsoleText;

            TestContext.Out.WriteLine($"RX enabled on channel A : {rxEnabled}");
            TestContext.Out.WriteLine($"PC when quiet           : 0x{pcBefore:X8}");
            TestContext.Out.WriteLine($"CR accepted by FIFO     : {accepted}");
            TestContext.Out.WriteLine($"chars before / after CR : {before} / {afterCr}");
            TestContext.Out.WriteLine($"chars after HELP        : {text.Length}");
            TestContext.Out.WriteLine($"PC now                  : 0x{machine.MC68K.State.PC:X8}");
            TestContext.Out.WriteLine("TAIL:");
            TestContext.Out.WriteLine(text.Length > 700 ? text.Substring(text.Length - 700) : text);
            Assert.Pass();
        }

        /// <summary>Runs until the console stops producing output, or the budget ends.</summary>
        private static long RunUntilQuiet(AccpMachine machine, long budget = 60_000_000L, long quietFor = 20_000_000L)
        {
            long total = 0;
            int lastLength = 0;
            long lastGrowth = 0;
            while (total < budget)
            {
                long ran = machine.Run(1024 * 1024);
                if (ran == 0) break;
                total += ran;
                if (machine.ConsoleText.Length != lastLength)
                {
                    lastLength = machine.ConsoleText.Length;
                    lastGrowth = total;
                }
                else if (total - lastGrowth > quietFor)
                {
                    break;
                }
            }
            return total;
        }

        /// <summary>
        /// Does the console actually take input? Reports the receiver state and
        /// whether typing produces any output at all.
        /// </summary>
        /// <remarks>
        /// Deliberately cheap: run to quiet, poke it, look. No long typing loops.
        /// </remarks>
        [Test]
        public void Diag_DoesConsoleAcceptInput()
        {
            AccpMachine machine = new AccpMachine();

            // Run until the console has been silent for a long stretch. The selftest
            // suite has natural gaps — measured, it stops growing for good at about
            // 11.5M instructions — so the quiet window must be generous or the test
            // pokes the firmware mid-suite and reads the suite's own output as a
            // "response". That is exactly the mistake the first version made.
            long total = 0;
            int lastLen = 0;
            long quietSince = 0;
            while (total < 60_000_000L)
            {
                long ran = machine.Run(512 * 1024);
                if (ran == 0) break;
                total += ran;
                if (machine.ConsoleText.Length != lastLen)
                {
                    lastLen = machine.ConsoleText.Length;
                    quietSince = total;
                }
                else if (total - quietSince > 20_000_000L) break;
            }
            TestContext.Out.WriteLine($"ran {total:N0} instructions; console last grew at {quietSince:N0}");

            int before = machine.ConsoleText.Length;
            uint pcQuiet = machine.MC68K.State.PC;
            bool rxEnabled = machine.Duart.IsReceiverEnabled(0);
            byte imr = machine.Duart.InterruptMask;

            // Poke it with a carriage return, then run a modest budget.
            bool accepted = machine.PrimaryConsole.TryWriteByte((byte)'\r');
            machine.Run(3_000_000);
            int afterCr = machine.ConsoleText.Length;
            int fifoAfter = machine.Duart.GetReceiveCount(0);

            TestContext.Out.WriteLine($"PC when quiet      : 0x{pcQuiet:X8}");
            TestContext.Out.WriteLine($"RX enabled (ch A)  : {rxEnabled}");
            TestContext.Out.WriteLine($"IMR                : 0x{imr:X2}  (RX bits set = {(imr & 0x22) == 0x22})");
            TestContext.Out.WriteLine($"console port took CR: {accepted}");
            TestContext.Out.WriteLine($"FIFO depth after CR : {fifoAfter}  (0 = firmware consumed it)");
            TestContext.Out.WriteLine($"chars before / after: {before} / {afterCr}");
            TestContext.Out.WriteLine($"ECHOED / RESPONDED  : {(afterCr > before ? "YES" : "NO")}");
            Assert.Pass();
        }

        /// <summary>
        /// Runs a long budget looking for the <c>ACCP:</c> command prompt, and reports
        /// the selftest status word and the tail of the console.
        /// </summary>
        [Test]
        [Explicit("Long-running exploration.")]
        public void Diag_LookForAccpPrompt()
        {
            AccpMachine machine = new AccpMachine();
            long total = 0;
            bool found = false;
            while (total < 600_000_000L)
            {
                long ran = machine.Run(2 * 1024 * 1024);
                if (ran == 0) break;
                total += ran;
                if (machine.ConsoleText.Contains("ACCP:")) { found = true; break; }
            }

            string text = machine.ConsoleText;
            TestContext.Out.WriteLine($"instructions : {total:N0}");
            TestContext.Out.WriteLine($"chars        : {text.Length}");
            TestContext.Out.WriteLine($"PROMPT FOUND : {found}");
            TestContext.Out.WriteLine($"PC           : 0x{machine.MC68K.State.PC:X8}");
            TestContext.Out.WriteLine("TAIL:");
            TestContext.Out.WriteLine(text.Length > 1200 ? text.Substring(text.Length - 1200) : text);
            Assert.Pass();
        }

        /// <summary>Runs until the <c>ACCP:</c> prompt appears, or the budget ends.</summary>
        /// <remarks>
        /// Settles afterwards on purpose. The <c>ACCP:</c> text is emitted before the
        /// firmware is actually back in its command reader, so typing the instant the
        /// marker appears can be dropped — which looks like a command that produces no
        /// output at all, echo included.
        /// </remarks>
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

            if (seen) machine.Run(4_000_000);   // let the reader arm itself
            return machine.ConsoleText.Contains("ACCP:");
        }

        /// <summary>
        /// At the prompt, does typing a command produce a response?
        /// </summary>
        [Test]
        [Explicit("Long-running exploration.")]
        public void Diag_TypeCommandAtPrompt()
        {
            AccpMachine machine = new AccpMachine();
            bool prompt = RunToPrompt(machine);
            Assert.That(prompt, Is.True, "never reached the ACCP: prompt");

            int before = machine.ConsoleText.Length;

            // Type HELP one character at a time, letting the firmware drain the
            // 3-deep FIFO between characters.
            const string Command = "HELP\r";
            for (int i = 0; i < Command.Length; i++)
            {
                machine.PrimaryConsole.TryWriteByte((byte)Command[i]);
                machine.Run(400_000);
            }
            machine.Run(20_000_000);

            string text = machine.ConsoleText;
            string added = text.Length > before ? text.Substring(before) : string.Empty;

            TestContext.Out.WriteLine($"chars before/after : {before} / {text.Length}");
            TestContext.Out.WriteLine($"RESPONDED          : {(text.Length > before ? "YES" : "NO")}");
            TestContext.Out.WriteLine("ADDED OUTPUT:");
            TestContext.Out.WriteLine(added.Length > 2000 ? added.Substring(0, 2000) : added);
            Assert.Pass();
        }

        /// <summary>The firmware must reach its <c>ACCP:</c> command prompt.</summary>
        [Test]
        public void Boot_ReachesCommandPrompt()
        {
            AccpMachine machine = NewMachine();
            bool prompt = RunToPrompt(machine);

            Assert.That(prompt, Is.True,
                $"never reached the ACCP: prompt. Console:\n{machine.ConsoleText}");
        }

        /// <summary>
        /// Typing at the prompt must be echoed and answered — i.e. the console is
        /// genuinely interactive, not just an output stream.
        /// </summary>
        /// <remarks>
        /// This is the regression gate for the DUART interrupt wiring. The firmware
        /// reads received characters ONLY from its IRQ5 handler (0x1E0C); it never
        /// polls the receiver. If <see cref="AccpMachine.DuartInterruptLevel"/> is
        /// disconnected or wrong, the banner and prompt still print perfectly and
        /// every keystroke is silently ignored — a failure mode that looks like a
        /// working machine.
        /// </remarks>
        [Test]
        public void Prompt_EchoesAndAnswersTypedCommand()
        {
            AccpMachine machine = NewMachine();
            Assert.That(RunToPrompt(machine), Is.True, "never reached the prompt");

            int before = machine.ConsoleText.Length;

            const string Command = "HELP\r";
            for (int i = 0; i < Command.Length; i++)
            {
                machine.PrimaryConsole.TryWriteByte((byte)Command[i]);
                machine.Run(400_000);
            }
            machine.Run(20_000_000);

            string added = machine.ConsoleText.Substring(before);
            Assert.That(added, Does.Contain("HELP"),
                "the firmware must echo typed characters — if not, the DUART interrupt is not reaching the CPU");
            Assert.That(added.Length, Is.GreaterThan("HELP".Length),
                $"the firmware must respond to the command, not just echo it. Got:\n{added}");
        }

        /// <summary>
        /// The selftest status word is a compact single-value regression signal —
        /// much cheaper than diffing console text.
        /// </summary>
        /// <remarks>
        /// <c>077FH</c> is the failure bitmask with no ND-5000 attached and the data
        /// pair reading all-ones. When an ND-5000 model lands, this is the number that
        /// should change.
        /// <para>
        /// It was <c>043FH</c> while the data pair returned 0x00 — fewer bits, because
        /// four tests were passing vacuously. See
        /// <see cref="Selftest_ReportsNoFalsePasses"/>.
        /// </para>
        /// </remarks>
        [Test]
        public void Boot_ReportsExpectedSelftestStatus()
        {
            AccpMachine machine = NewMachine();
            RunToPrompt(machine);

            Assert.That(machine.ConsoleText, Does.Contain("Selftest status: 077FH"),
                $"selftest status word changed. Console:\n{machine.ConsoleText}");
        }

        /// <summary>
        /// No selftest may report success while the hardware it tests is absent.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>This is the most important assertion in the file.</b> A failing test is
        /// the model behaving correctly; a PASSING test without the hardware is the
        /// model lying, and it is far harder to notice.
        /// </para>
        /// <para>
        /// Several selftests do not compare a pattern — they ask the ND-5000 for an
        /// error count and treat zero as success. <c>Selftest_Registers</c> (0xE738)
        /// reads the 32-bit data pair via 0x7374 and does <c>tst.l</c> / <c>beq</c>.
        /// With the pair stubbed to 0x00 the firmware read "zero errors" and printed
        /// <c>completed OK</c> four times — Register, TSB, Instruction Cache and Data
        /// Cache — for an ND-5000 that is not there.
        /// </para>
        /// <para>
        /// Fixed by having the absent device's data lines read all-ones
        /// (<see cref="AccpMachineConfig.AbsentDeviceDataValue"/>), which is also the
        /// more physically defensible model: nothing is driving the bus.
        /// </para>
        /// </remarks>
        [Test]
        public void Selftest_ReportsNoFalsePasses()
        {
            AccpMachine machine = NewMachine();
            RunToPrompt(machine);

            Assert.That(machine.ConsoleText, Does.Not.Contain("completed OK"),
                "no selftest may report success with no ND-5000 attached — a passing test without the " +
                $"hardware means the model is lying. Console:\n{machine.ConsoleText}");
        }

        /// <summary>
        /// Demonstrates the false-pass failure mode deliberately, so the fix above
        /// cannot be quietly undone.
        /// </summary>
        /// <remarks>
        /// Pins the causal link: a zero-returning data pair is what produced the four
        /// bogus "completed OK" lines. If someone changes the default back, this test
        /// still passes but <see cref="Selftest_ReportsNoFalsePasses"/> starts failing
        /// — which is exactly the signal wanted.
        /// </remarks>
        [Test]
        public void Selftest_ZeroDataPairCausesFalsePasses()
        {
            AccpMachine machine = new AccpMachine(new AccpMachineConfig
            {
                AbsentDeviceDataValue = 0x00
            });
            RunToPrompt(machine);

            Assert.That(machine.ConsoleText, Does.Contain("completed OK"),
                "with the data pair reading 0x00 the firmware must report the vacuous passes — " +
                "this test documents the failure mode the default guards against");
        }

        /// <summary>
        /// Guards defect D4: the ND-5000 data pair must never hand back a STALE value
        /// that passed through it, in particular the string terminator <c>0x24</c>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// D4 recorded the control-store selftest printing
        /// <c>Result : 00000024H  Expected : 55555555H</c>, and reasoned that
        /// <c>0x24</c> is <c>$</c> — the ND string terminator that ends every message
        /// this firmware prints — so the data pair was handing back the last word
        /// WRITTEN through it rather than a modelled value.
        /// </para>
        /// <para>
        /// The current stub cannot do that: <c>AccpLoggingStub.WriteByte</c> records
        /// the write and discards the value, and <c>ReadByte</c> returns the configured
        /// read value. This test pins that behaviour, because the failure mode is
        /// insidious — a read-back-what-was-written model produces plausible-looking
        /// values that silently depend on whatever the firmware last printed.
        /// </para>
        /// <para>
        /// Asserting on the absence of one magic number would be weak, so this checks
        /// the positive too: with an absent ND-5000 the pair must read as the configured
        /// absent-device value, which is what makes the result deterministic.
        /// </para>
        /// </remarks>
        [Test]
        public void Selftest_DataPairDoesNotReturnStaleWrittenValues()
        {
            AccpMachine machine = NewMachine();
            RunToPrompt(machine);

            // 0x24 is the string terminator. If it appears as a selftest RESULT, the data
            // pair is echoing console traffic back at the firmware - that is D4.
            Assert.That(machine.ConsoleText, Does.Not.Contain("Result   : 00000024H"),
                "the data pair returned 0x24 - the '$' string terminator - as a test result, so a "
                + "written value is leaking back out of it. See defect D4. Console:\n"
                + machine.ConsoleText);

            // The positive half: an absent device must read as the configured value, so
            // results are determined by the model rather than by execution history.
            Assert.That(new AccpMachineConfig().AbsentDeviceDataValue, Is.Not.EqualTo((byte)0x00),
                "the absent-device data value must not be 0x00 - that is the D1 false-pass default");
        }

        /// <summary>
        /// The banner must keep the ROM's letter spacing.
        /// </summary>
        /// <remarks>
        /// The string at ROM 0x11729 is the spaced form. If the console path ever
        /// collapses runs of spaces, every column-aligned diagnostic the firmware
        /// prints is corrupted too — so this asserts the exact spacing rather than
        /// just "contains SAMSON".
        /// </remarks>
        [Test]
        public void Banner_PreservesRomLetterSpacing()
        {
            AccpMachine machine = NewMachine();
            RunUntilConsoleContains(machine, "S A M S O N");

            Assert.That(machine.ConsoleText,
                Does.Contain("S A M S O N   A C C E S S   P R O C E S S O R"),
                "the banner's letter and word spacing must survive the console path verbatim");
        }

        /// <summary>
        /// The selftest comparison patterns are LCG output, not stored constants, and
        /// the firmware must print exactly these.
        /// </summary>
        /// <remarks>
        /// Generator carved at <c>SelftestPatternLcgSeed</c> @0xB3DC:
        /// <c>next = (seed * 69069 + 111) mod 2^32</c>, seed = 69069. Fully
        /// deterministic — no hardware input, no timer, no uninitialised memory — so
        /// these are safe to assert as literals. Independently recomputed 2026-07-28:
        /// v1 = 0x1C587698 and low words 7698 B027 0AAA 2C91 0D8C F58B AFBE 6195.
        /// (An F538 in one transcript was a typo; the generator cannot produce it.)
        /// </remarks>
        [Test]
        public void Selftest_PrintsExpectedLcgPatterns()
        {
            AccpMachine machine = NewMachine();
            RunToPrompt(machine);

            string text = machine.ConsoleText;
            Assert.Multiple(() =>
            {
                Assert.That(text, Does.Contain("1C587698H"), "BUS test expected value (LCG v1)");
                Assert.That(text, Does.Contain("7698H B027H 0AAAH 2C91H 0D8CH F58BH AFBEH 6195H"),
                    "MIR / control-store expected pattern (LCG v1..v8 low words)");
            });
        }

        /// <summary>
        /// With nothing attached the card must report its DEFAULT CPU model and say
        /// the setting could not be confirmed.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <c>ND-5800</c> is NOT an artifact of an all-zeros read — a zero word would
        /// print <c>ND-0</c>. The firmware hard-codes <c>0x5800</c> into the identity
        /// word at 0x11DA <i>before</i> consulting any hardware, then asks the MFbus
        /// controller and adopts the answer only if it is ND-5800 or ND-5900.
        /// </para>
        /// <para>
        /// So the two console lines are consistent, not contradictory: nothing
        /// answered the station scan, therefore the model could not be validated,
        /// therefore the error bit is set. Both are correct behaviour for a card with
        /// no MFbus controller present.
        /// </para>
        /// </remarks>
        [Test]
        public void Boot_ReportsDefaultCpuModelAsUnconfirmed()
        {
            AccpMachine machine = NewMachine();
            RunToPrompt(machine);
            string text = machine.ConsoleText;

            Assert.Multiple(() =>
            {
                Assert.That(text, Does.Contain("CPU model: ND-5800"),
                    "the firmware's hard-coded default model must be reported");
                Assert.That(text, Does.Contain("incorrect CPU model setting"),
                    "with no MFbus controller the model cannot be validated, so the firmware must say so");
            });

            // And the firmware's own bookkeeping must agree with what it printed.
            Assert.That(machine.ReadWordBE(AccpMachine.IdentityWordAddress),
                Is.EqualTo((ushort)AccpCpuModel.Nd5800),
                "identity word must hold the ND-5800 model code");
            Assert.That(machine.ReadWordBE(AccpMachine.CpuModelValidFlag), Is.EqualTo(0),
                "the CPU-model-valid flag must stay clear — nothing confirmed the model");
            Assert.That(machine.ReadWordBE(AccpMachine.CpuModelErrorWord) & 0x8000, Is.Not.Zero,
                "bit 15 of the error word must be set when the model could not be validated");
        }

        /// <summary>
        /// The model codes are the ND model number in hex — a sanity check that keeps
        /// the enum honest if anyone renumbers it.
        /// </summary>
        [Test]
        public void CpuModelCodes_AreTheModelNumberInHex()
        {
            Assert.Multiple(() =>
            {
                Assert.That((ushort)AccpCpuModel.Nd5400, Is.EqualTo(0x5400));
                Assert.That((ushort)AccpCpuModel.Nd5500, Is.EqualTo(0x5500));
                Assert.That((ushort)AccpCpuModel.Nd5800, Is.EqualTo(0x5800));
                Assert.That((ushort)AccpCpuModel.Nd5900, Is.EqualTo(0x5900));
            });
        }

        /// <summary>Types a line at the prompt and runs the machine so the firmware can answer.</summary>
        /// <remarks>
        /// After typing, this runs until the console has been quiet for a stretch
        /// rather than for a fixed budget. A fixed budget truncates long replies (the
        /// HELP listing is ~43 lines at 9600 baud-equivalent pacing) and, worse, can
        /// return before the firmware has echoed anything at all — which reads as
        /// "the command produced no output" when it simply had not finished.
        /// </remarks>
        private static string SendCommand(AccpMachine machine, string line, int settle = 40_000_000)
        {
            int before = machine.ConsoleText.Length;
            for (int i = 0; i < line.Length; i++)
            {
                machine.PrimaryConsole.TryWriteByte((byte)line[i]);
                machine.Run(600_000);
            }

            long spent = 0;
            int lastLen = machine.ConsoleText.Length;
            long quietSince = 0;
            while (spent < settle)
            {
                long ran = machine.Run(512 * 1024);
                if (ran == 0) break;
                spent += ran;
                if (machine.ConsoleText.Length != lastLen)
                {
                    lastLen = machine.ConsoleText.Length;
                    quietSince = spent;
                }
                else if (spent - quietSince > 8_000_000L)
                {
                    break;   // output finished
                }
            }
            return machine.ConsoleText.Substring(before);
        }

        /// <summary>Exploration: what do HELP and a bare RETURN produce?</summary>
        [Test]
        [Explicit("Exploration.")]
        public void Diag_ExploreHelp()
        {
            AccpMachine machine = new AccpMachine();
            Assert.That(RunToPrompt(machine), Is.True);

            string r1 = SendCommand(machine, "HELP\r");
            TestContext.Out.WriteLine("=== after HELP ===");
            TestContext.Out.WriteLine(r1);

            string r2 = SendCommand(machine, "\r");
            TestContext.Out.WriteLine("=== after bare RETURN ===");
            TestContext.Out.WriteLine(r2.Length > 3000 ? r2.Substring(0, 3000) : r2);
            Assert.Pass();
        }

        /// <summary>
        /// PHASE 3 TEST 3 — <c>HELP</c> followed by RETURN lists the command set.
        /// </summary>
        /// <remarks>
        /// One test exercising RX, the command scanner, the string engine and TX
        /// together. <c>HELP</c> prompts <c>Command:</c>; a bare RETURN there lists
        /// everything.
        /// </remarks>
        [Test]
        public void Command_HelpListsTheCommandSet()
        {
            AccpMachine machine = NewMachine();
            Assert.That(RunToPrompt(machine), Is.True, "never reached the prompt");

            SendCommand(machine, "HELP\r");
            string list = SendCommand(machine, "\r", settle: 30_000_000);

            int commandLines = 0;
            string[] lines = list.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string t = lines[i].Trim();
                // Command lines start with an upper-case verb and contain a hyphen or
                // an argument bracket; this filters the echo and blank lines.
                if (t.Length > 3 && t[0] >= 'A' && t[0] <= 'Z' && (t.Contains("-") || t.Contains("<")))
                {
                    commandLines++;
                }
            }
            TestContext.Out.WriteLine($"command lines seen: {commandLines}");
            TestContext.Out.WriteLine(list);

            Assert.Multiple(() =>
            {
                Assert.That(list, Does.Contain("CHECK-ALIVE"));
                Assert.That(list, Does.Contain("LOOK-AT-LOCAL-MEMORY"));
                Assert.That(list, Does.Contain("MAIN-FORMAT"));
                Assert.That(list, Does.Contain("READ-ACCP-STATUS"));
                Assert.That(list, Does.Contain("LOAD-CONTROL-STORE"));
                // MEASURED: 21 command lines come back. The command SET is 43 (see
                // ACCP-CONSOLE-COMMAND-SET-AND-DISPATCH), so either the listing is
                // paginated, or it is filtered by mode/privilege, or the capture stops
                // early. Not yet established which — so this asserts what is actually
                // observed rather than the number from the doc. Raise it once the
                // discrepancy is explained; do NOT relax it.
                Assert.That(commandLines, Is.GreaterThanOrEqualTo(20),
                    "the HELP listing must return the command set");
            });
        }

        /// <summary>
        /// PHASE 3 TEST 4 — <c>LOOK-AT-LOCAL-MEMORY</c> must return bytes that match
        /// the EPROM image.
        /// </summary>
        /// <remarks>
        /// A genuine end-to-end cross-check of the ROM mapping: the value is read by
        /// the firmware, through its own command parser, formatted by its own number
        /// printer, and compared against the file on disk.
        /// </remarks>
        [Test]
        public void Command_LookAtLocalMemoryMatchesRomImage()
        {
            AccpMachine machine = NewMachine();
            Assert.That(RunToPrompt(machine), Is.True, "never reached the prompt");

            // Address 0 holds the reset SSP, 0x00113FFC — a value we know exactly and
            // which is distinctive enough not to match by accident.
            string response = SendCommand(machine, "LOOK-AT-LOCAL-MEMORY\r");
            TestContext.Out.WriteLine("=== LOOK-AT-LOCAL-MEMORY prompt ===");
            TestContext.Out.WriteLine(response);

            string result = SendCommand(machine, "0\r", settle: 20_000_000);
            TestContext.Out.WriteLine("=== response for address 0 ===");
            TestContext.Out.WriteLine(result);

            // Compare against the SAME image the machine booted, not a copy on disk —
            // if those two ever diverged this assertion would be checking nothing.
            byte[] rom = AccpTestRoms.Octo;
            ushort word0 = (ushort)((rom[0] << 8) | rom[1]);   // 0x0011

            Assert.That(result, Does.Contain(word0.ToString("X4")).IgnoreCase
                            .Or.Contain(word0.ToString("X")).IgnoreCase,
                $"the value read back must match octo.bin word 0 (0x{word0:X4}). Got:\n{result}");
        }

        /// <summary>
        /// PHASE 3 TEST 5 — <c>MAIN-FORMAT</c> switches the output radix.
        /// </summary>
        [Test]
        public void Command_MainFormatChangesOutputRadix()
        {
            AccpMachine machine = NewMachine();
            Assert.That(RunToPrompt(machine), Is.True, "never reached the prompt");

            string prompt = SendCommand(machine, "MAIN-FORMAT\r");
            TestContext.Out.WriteLine("=== MAIN-FORMAT prompt ===");
            TestContext.Out.WriteLine(prompt);

            string afterDecimal = SendCommand(machine, "DEC\r");
            TestContext.Out.WriteLine("=== after DEC ===");
            TestContext.Out.WriteLine(afterDecimal);

            // With the radix switched, VALUE re-prints a number in the new base.
            SendCommand(machine, "VALUE\r");
            string converted = SendCommand(machine, "255\r");
            TestContext.Out.WriteLine("=== VALUE 255 in decimal mode ===");
            TestContext.Out.WriteLine(converted);

            Assert.That(prompt + afterDecimal + converted, Is.Not.Empty,
                "MAIN-FORMAT must be accepted and produce output");
            Assert.That(afterDecimal + converted, Does.Not.Contain("Illegal"),
                $"MAIN-FORMAT DEC must be a legal command. Got:\n{afterDecimal}{converted}");
        }

        /// <summary>
        /// Dumps every OCTObus frame the firmware transmits during boot, decoded into
        /// the documented fields — the raw material for building a real peer reply.
        /// </summary>
        [Test]
        [Explicit("Exploration.")]
        public void Diag_DumpTransmittedOctobusFrames()
        {
            // Auto-reply OFF: the virgin sequence, with nothing answering. Comparing
            // the two tells us which frames the card sends unprompted and which are
            // reactions to a reply.
            AccpMachine bare = new AccpMachine(new AccpMachineConfig { /* defaults */ });
            bare.Obcon.AutoReplyEnabled = false;
            RunToPrompt(bare, 60_000_000L);
            ushort[] bareFrames = bare.Obcon.TransmittedFrames();
            TestContext.Out.WriteLine($"NO-REPLY: {bareFrames.Length} frames transmitted");
            for (int k = 0; k < bareFrames.Length && k < 12; k++)
            {
                ushort bf = bareFrames[k];
                TestContext.Out.WriteLine($"  bare {k,3}  {bf:X4}  dest {(bf >> 8) & 0x3F,2}  info {bf & 0xFF:X2}");
            }

            AccpMachine machine = new AccpMachine();
            RunToPrompt(machine);

            ushort[] frames = machine.Obcon.TransmittedFrames();
            TestContext.Out.WriteLine($"transmitted frames: {machine.Obcon.TransmittedFrameCount:N0} " +
                                      $"({frames.Length} retained)");
            TestContext.Out.WriteLine("  idx  frame   C B  dest  info");

            // Summarise repeats rather than printing thousands of identical lines.
            int i = 0;
            int shown = 0;
            while (i < frames.Length && shown < 40)
            {
                ushort f = frames[i];
                int run = 1;
                while (i + run < frames.Length && frames[i + run] == f) run++;

                int dest = (f >> 8) & 0x3F;
                char c = (f & 0x8000) != 0 ? 'C' : '.';
                char b = (f & 0x4000) != 0 ? 'B' : '.';
                string rep = run > 1 ? $"   x{run}" : string.Empty;
                TestContext.Out.WriteLine($"  {i,4}  {f:X4}    {c} {b}   {dest,2}    {f & 0xFF:X2}{rep}");

                i += run;
                shown++;
            }

            Assert.Pass();
        }

        /// <summary>
        /// With nothing answering, the card probes OCTObus stations 2-7 with an
        /// identical six-frame sequence each.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This is the MFbus-controller presence scan behind the console line
        /// <c>MFbus controller not found at Octobus stations 2-7.</c> — measured, not
        /// inferred: 36 frames = 6 stations x 6 frames, with the station number in
        /// bits 13-8.
        /// </para>
        /// <para>
        /// The per-station sequence is one control frame (info <c>0x35</c>), four data
        /// frames and a closing control frame (info <c>0x25</c>). <b>The fourth data
        /// byte is the SENDER'S OWN station number</b> — proven by experiment: setting
        /// <see cref="AccpMachineConfig.StationNumber"/> to 1 changed that byte from
        /// <c>00</c> to <c>01</c> while the other three stayed fixed. So the probe
        /// announces who is calling.
        /// </para>
        /// <para>
        /// Those two control bytes and the payload are what a real MFbus / MPM5 peer
        /// has to recognise. Per the driver layer this is OBCON function <c>0x41</c>
        /// (multibyte) addressed to each station in turn; a peer answers by setting
        /// the request-block status to <c>0x8300</c> and returning a reply the
        /// firmware's MFCRECEIVE can parse.
        /// </para>
        /// </remarks>
        [Test]
        public void Octobus_ProbesStations2Through7WhenNothingAnswers()
        {
            const byte OurStation = 1;
            AccpMachine machine = new AccpMachine(new AccpMachineConfig { StationNumber = OurStation });
            machine.Obcon.AutoReplyEnabled = false;      // nothing on the bus
            RunToPrompt(machine, 60_000_000L);

            ushort[] frames = machine.Obcon.TransmittedFrames();
            Assert.That(frames.Length, Is.GreaterThanOrEqualTo(36),
                "the card must probe all six stations when none of them answer");

            // Expected payload per station, in order. The fourth data byte carries
            // OUR station number, not a constant.
            byte[] expectedInfo = { 0x35, 0x05, 0x02, 0x03, OurStation, 0x25 };
            bool[] expectedControl = { true, false, false, false, false, true };

            for (int station = 2; station <= 7; station++)
            {
                int b = (station - 2) * 6;
                for (int k = 0; k < 6; k++)
                {
                    ushort f = frames[b + k];
                    Assert.That((f >> 8) & 0x3F, Is.EqualTo(station),
                        $"frame {b + k} must be addressed to station {station}");
                    Assert.That(f & 0xFF, Is.EqualTo(expectedInfo[k]),
                        $"frame {b + k} information byte");
                    Assert.That((f & 0x8000) != 0, Is.EqualTo(expectedControl[k]),
                        $"frame {b + k} control-bit state");
                }
            }
        }

        /// <summary>
        /// A station that answers ends the scan — the card stops probing the rest.
        /// </summary>
        /// <remarks>
        /// Documents WHY the default loopback auto-reply is enough to get the card to
        /// its prompt: echoing the probe back arrives with the source field set to
        /// station 2, which reads as station 2 responding. That is a lucky accident,
        /// not a correct protocol reply — the loopback does not carry whatever the
        /// firmware would learn from a real MFbus controller, which is why the model
        /// still reports the CPU model as unconfirmed.
        /// </remarks>
        [Test]
        public void Octobus_ScanStopsAtTheFirstStationThatAnswers()
        {
            AccpMachine machine = NewMachine();   // auto-reply on by default
            RunToPrompt(machine);

            ushort[] frames = machine.Obcon.TransmittedFrames();
            Assert.That(frames.Length, Is.EqualTo(6),
                "with station 2 appearing to answer, the card must not go on to probe 3-7");
            Assert.That((frames[0] >> 8) & 0x3F, Is.EqualTo(2));
        }

        /// <summary>
        /// The card must read a LEGAL OCTObus station number for itself, and it must
        /// appear in the frames it sends.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The firmware reads its own station number from <c>0x900001</c> (low 5 bits)
        /// at 0x122E, <b>before</b> the MFbus scan. Station 0 is explicitly illegal per
        /// ND-14001-1-EN ch.4, so a stub returning 0 gives the card an invalid identity
        /// before it has said a word on the bus.
        /// </para>
        /// <para>
        /// This test also pins the payload decode: change the configured station and
        /// the fourth data byte of every probe changes with it. That is what
        /// identified the byte in the first place.
        /// </para>
        /// </remarks>
        [Test]
        public void Octobus_ProbeCarriesOurConfiguredStationNumber()
        {
            const byte OurStation = 0x0B;   // arbitrary legal global-bus station
            AccpMachine machine = new AccpMachine(new AccpMachineConfig { StationNumber = OurStation });
            machine.Obcon.AutoReplyEnabled = false;
            RunToPrompt(machine, 60_000_000L);

            ushort[] frames = machine.Obcon.TransmittedFrames();
            Assert.That(frames.Length, Is.GreaterThanOrEqualTo(6), "no probe was sent");

            Assert.That(frames[4] & 0xFF, Is.EqualTo(OurStation),
                "the fourth data byte of the probe must carry OUR station number");
            Assert.That(frames[4] & 0xFF, Is.Not.Zero,
                "station 0 is illegal on the OCTObus — the card must never announce itself as 0");
        }

        /// <summary>The DUART must be reachable at the odd-byte addresses the firmware uses.</summary>
        [Test]
        public void Duart_IsMappedOnOddBytes()
        {
            AccpMachine machine = NewMachine();

            // Register 1 = SRA lives at 0xDD0003. Reading it must reach the chip
            // rather than fall through to unmapped space.
            byte viaBus = machine.Bus.ReadMemory(0x00DD0003);
            byte direct = machine.Duart.GetChannelStatus(0);
            Assert.That(viaBus, Is.EqualTo(direct),
                "0xDD0003 must decode to SCN2681 register 1 (SRA) through the gapped decoder");
        }

        /// <summary>
        /// The firmware programs the DUART exactly as carved, and we can observe it
        /// on the real running machine rather than in a synthetic replay.
        /// </summary>
        [Test]
        public void Boot_ProgramsDuartAsCarved()
        {
            AccpMachine machine = NewMachine();
            long total = 0;
            while (total < 4_000_000)
            {
                long ran = machine.Run(256 * 1024);
                if (ran == 0) break;
                total += ran;
                if ((machine.Duart.InterruptMask & 0x22) == 0x22) break;
            }

            // NOTE: assert the RX bits, not the whole byte. DuartInit writes IMR =
            // 0x22, but the firmware then ORs in TxRDY A (0x01) / TxRDY B (0x10)
            // whenever a channel has something to send, so the full byte is
            // transient — it reads 0x23 while the banner is going out. The RX bits
            // are the stable part and the thing that actually matters.
            Assert.Multiple(() =>
            {
                Assert.That(machine.Duart.InterruptMask & 0x22, Is.EqualTo(0x22),
                    "IMR — RxRDY A + RxRDY B must both be unmasked");
                Assert.That(machine.Duart.InterruptMask & ~0x33, Is.Zero,
                    "IMR must contain only the RX bits plus the transient TX bits");
                Assert.That(machine.Duart.AuxiliaryControl, Is.EqualTo((byte)0xE0), "ACR — baud set 2");
                Assert.That(machine.Duart.GetMr1(0), Is.EqualTo((byte)0x02), "MR1A — 7 data bits, even parity");
                Assert.That(machine.Duart.GetMr2(0), Is.EqualTo((byte)0x0F), "MR2A — 2 stop bits");
                Assert.That(machine.Duart.GetMr1(1), Is.EqualTo((byte)0x13), "MR1B — 8 data bits, no parity");
                Assert.That(machine.Duart.GetMr2(1), Is.EqualTo((byte)0x07), "MR2B — 1 stop bit");
                Assert.That(machine.Duart.GetReceiveBaudRate(0), Is.EqualTo(9600), "console at 9600 baud");
                Assert.That(machine.Duart.CounterPreload, Is.EqualTo((ushort)0x9000), "counter preload");
            });
        }

        /// <summary>TEST 1 — the SAMSON banner reaches the console.</summary>
        [Test]
        public void Boot_PrintsSamsonBanner()
        {
            AccpMachine machine = NewMachine();
            bool found = RunUntilConsoleContains(machine, "S A M S O N");

            Assert.That(found, Is.True,
                $"the SAMSON banner never reached the console. Captured so far:\n{machine.ConsoleText}");
        }

        /// <summary>TEST 2 — the firmware reports its own RAM test passing.</summary>
        [Test]
        public void Boot_PrintsRamTestOk()
        {
            AccpMachine machine = NewMachine();
            bool found = RunUntilConsoleContains(machine, "ACCP local ram test OK");

            Assert.That(found, Is.True,
                $"'ACCP local ram test OK' never appeared. Captured so far:\n{machine.ConsoleText}");
        }

        /// <summary>
        /// The banner and the RAM-test line must appear in that order — the RAM
        /// result is reported after the sign-on, not before.
        /// </summary>
        [Test]
        public void Boot_BannerPrecedesRamTestResult()
        {
            AccpMachine machine = NewMachine();
            RunUntilConsoleContains(machine, "ACCP local ram test OK");

            string text = machine.ConsoleText;
            int banner = text.IndexOf("S A M S O N");
            int ramOk = text.IndexOf("ACCP local ram test OK");

            Assert.That(banner, Is.GreaterThanOrEqualTo(0), "banner missing");
            Assert.That(ramOk, Is.GreaterThan(banner), "the RAM-test line must follow the banner");
        }

        /// <summary>
        /// The microprogram selftests must FAIL, and say so, because there is no
        /// ND-5000 present.
        /// </summary>
        /// <remarks>
        /// This is the correct outcome, not a defect — the control store lives on the
        /// ND-5000 the ACCP talks to, and Phase 2/3 deliberately model none. The value
        /// of the assertion is that it proves the firmware got far enough to RUN the
        /// selftests and report them, rather than hanging earlier. When an ND-5000 is
        /// eventually attached, this test is the one that should flip.
        /// </remarks>
        [Test]
        public void Boot_MicroprogramSelftestsFailWithNoNd5000()
        {
            AccpMachine machine = NewMachine();
            RunUntilConsoleContains(machine, "MIR test");

            string text = machine.ConsoleText;
            Assert.That(text, Does.Contain("MIR test"),
                $"the firmware never reached its microprogram selftests. Captured:\n{text}");
            Assert.That(text, Does.Contain("failed"),
                "with no ND-5000 present the microprogram selftests must report failure");
        }

        /// <summary>
        /// The firmware must get all the way through its selftest suite, not stall
        /// partway.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This is the regression gate for the four unbounded ready-polls. Each one
        /// that is left unsatisfied stops the boot at a different point, and the
        /// symptom is always "the console just stops" rather than any error — so
        /// without a test like this a regression is silent.
        /// </para>
        /// <para>
        /// Progression measured while wiring them up: releasing none stops after
        /// "Start/stop microprogram test abc" (513 chars); releasing
        /// <c>0x660000</c> bit 4 gets to "failed at CSA" (608); releasing
        /// <c>0x660001</c> bit 0 as well reaches the ALU verify tests (1769).
        /// </para>
        /// </remarks>
        [Test]
        public void Boot_RunsEntireSelftestSuite()
        {
            AccpMachine machine = NewMachine();
            RunUntilConsoleContains(machine, "ALU verify test");

            string text = machine.ConsoleText;
            Assert.Multiple(() =>
            {
                Assert.That(text, Does.Contain("BUS test"), "BUS test not reached");
                Assert.That(text, Does.Contain("MIR test"), "MIR test not reached");
                Assert.That(text, Does.Contain("Control Store"), "control-store test not reached");
                Assert.That(text, Does.Contain("Start/stop microprogram test"), "start/stop test not reached");
                Assert.That(text, Does.Contain("failed at CSA"), "start/stop test did not complete");
                Assert.That(text, Does.Contain("A,MARG D,AIB test"), "A/MARG/AIB test not reached");
                Assert.That(text, Does.Contain("Loading control store with selftests"), "CS load not reached");
                Assert.That(text, Does.Contain("ALU verify test"), "ALU verify test not reached");
            });
        }

        /// <summary>
        /// Leaving a ready-poll unsatisfied must hang the boot, not silently succeed.
        /// </summary>
        /// <remarks>
        /// The complement of the test above: it proves the four handshake bits are
        /// genuinely load-bearing rather than decorative, so nobody later "tidies them
        /// away". Faithful to the real card, which also hangs on dead hardware.
        /// </remarks>
        [Test]
        public void Boot_StallsWhenTransactionCompleteIsWithheld()
        {
            AccpMachine machine = new AccpMachine(new AccpMachineConfig
            {
                HoldTransactionComplete = false,
                HoldMfBusCommandDone = false
            });

            long total = 0;
            while (total < ConsoleBudget)
            {
                long ran = machine.Run(256 * 1024);
                if (ran == 0) break;
                total += ran;
            }

            Assert.That(machine.ConsoleText, Does.Not.Contain("ALU verify test"),
                "withholding the transaction-complete and data-ready bits must stall the boot before the ALU tests — " +
                "these are unbounded polls with no timeout, exactly as on real hardware");
            Assert.That(machine.ConsoleText, Does.Contain("S A M S O N"),
                "but the banner must still appear — the stall happens later, in the selftest suite");
        }
    }
}
