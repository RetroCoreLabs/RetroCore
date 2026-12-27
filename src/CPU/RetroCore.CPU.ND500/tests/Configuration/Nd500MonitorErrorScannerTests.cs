//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Configuration
{
    /// <summary>
    /// The ND-500 monitor error scanner, checked against the exact text the monitor printed on
    /// 2026-08-27 and against the command echoes it must NOT react to.
    /// </summary>
    /// <remarks>
    /// The monitor answers a failed command with a line of text and then returns to its prompt as
    /// if nothing happened, so a harness that waits for the prompt sees success. Every string below
    /// is one that was actually observed, not invented for the test.
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    public class Nd500MonitorErrorScannerTests
    {
        /// <summary>
        /// Every failure message observed on 2026-08-27 is recognised.
        /// </summary>
        [TestCase("ND-500(0) error:      Verification of ACCP parameter pointer failed")]
        [TestCase("Error when loading Control Store.")]
        [TestCase("ND-5000 timeout:      ACCP was terminated; Microprogram has stopped")]
        [TestCase("DESCRIPTION FILE ERROR: DESCRIPTION-FILE")]
        [TestCase("NO SUCH FILE NAME")]
        [TestCase("SYSTEM UNAVAILABLE")]
        public void RealMonitorFailures_AreRecognised(string line)
        {
            Assert.That(Nd500MonitorErrorScanner.TryFindError(line, out string offending, out string meaning),
                Is.True, $"this line was printed by the real monitor and must be caught: {line}");
            Assert.That(offending, Is.Not.Empty);
            Assert.That(meaning, Is.Not.Empty, "an error must come with what it means, not just a match");
        }

        /// <summary>
        /// The scanner reports the ROOT cause when a run contains the whole cascade.
        /// </summary>
        /// <remarks>
        /// This is the load-bearing behaviour. VPARP failing is why the control store never loads,
        /// which is why there is no microprogram, which is why the watchdog goes unanswered. All
        /// four lines appear in one run. Reporting the LAST one sends the reader to the ACCP, which
        /// is working fine.
        /// </remarks>
        [Test]
        public void WholeCascade_ReportsTheRootCauseFirst()
        {
            const string run =
                "ND-5000: start-swapper\r\n" +
                "> Loading Control Store\r\n" +
                "Error when loading Control Store.\r\n" +
                "ND-500(0) error:      Verification of ACCP parameter pointer failed\r\n" +
                "ND-5000 timeout:      ACCP was terminated; Microprogram has stopped\r\n";

            Assert.That(Nd500MonitorErrorScanner.TryFindError(run, out string offending, out _), Is.True);
            Assert.That(offending, Does.Contain("Verification of ACCP parameter pointer failed"),
                "the VPARP line is the root cause and must be the one reported, not the last "
                + "message printed");

            string report = Nd500MonitorErrorScanner.BuildReport(run);
            Assert.That(report, Does.Contain("[ROOT      ]"));
            Assert.That(report, Does.Contain("[downstream]"),
                "the knock-on messages must be listed AND labelled, so the cascade is visible as "
                + "one fault rather than four problems");
        }

        /// <summary>
        /// Clean output produces no error.
        /// </summary>
        [Test]
        public void HealthyOutput_ReportsNothing()
        {
            const string ok =
                "ND-5000: version\r\n" +
                "Subsystem part: 88. 6.16 REV.-J04\r\n" +
                "Cpu type......:  5000\r\n" +
                "ND-5000: \r\n";

            Assert.That(Nd500MonitorErrorScanner.TryFindError(ok, out _, out _), Is.False);
            Assert.That(Nd500MonitorErrorScanner.BuildReport(ok), Is.Empty);
        }

        /// <summary>
        /// Command echoes must NOT be mistaken for failures.
        /// </summary>
        /// <remarks>
        /// A detector that cries wolf gets switched off, which is worse than not having one. The
        /// boot batch legitimately puts SET-UNAVAILABLE on the screen, and SET-AVAILABLE is the
        /// success case - neither may match the "SYSTEM UNAVAILABLE" refusal.
        /// </remarks>
        [TestCase("@SET-UNAVAILABLE $'THE COMPUTER IS BEING WARM-STARTED$'")]
        [TestCase("@SET-AVAILABLE")]
        [TestCase("ND-5000: LOAD-CONTROL-STORE")]
        [TestCase("@CC ***  ND-5000 TEST START  ***")]
        public void CommandEchoes_AreNotFlaggedAsErrors(string echo)
        {
            Assert.That(Nd500MonitorErrorScanner.TryFindError(echo, out string offending, out _),
                Is.False,
                $"a command echo must not be reported as a failure: {echo} (matched: {offending})");
        }

        /// <summary>
        /// Empty and null input are safe and report nothing.
        /// </summary>
        [Test]
        public void EmptyInput_IsSafe()
        {
            Assert.That(Nd500MonitorErrorScanner.TryFindError(null, out _, out _), Is.False);
            Assert.That(Nd500MonitorErrorScanner.TryFindError("", out _, out _), Is.False);
            Assert.That(Nd500MonitorErrorScanner.BuildReport(null), Is.Empty);
        }

        /// <summary>
        /// The reported line is the WHOLE line, so the reader gets the monitor's own wording.
        /// </summary>
        [Test]
        public void ReportedLine_IsTheWholeLine_NotJustThePattern()
        {
            const string run = "prev line\r\nND-500(0) error:      Verification of ACCP parameter pointer failed\r\nnext line";

            Nd500MonitorErrorScanner.TryFindError(run, out string offending, out _);

            Assert.That(offending, Does.StartWith("ND-500(0) error:"));
            Assert.That(offending, Does.Not.Contain("prev line"));
            Assert.That(offending, Does.Not.Contain("next line"));
        }
    }
}
