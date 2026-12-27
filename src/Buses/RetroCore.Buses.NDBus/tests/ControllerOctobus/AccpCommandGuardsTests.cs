using RetroCore.Buses.NDBus;
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests.ControllerOctobus
{
    /// <summary>
    /// Pins <see cref="AccpCommandGuards"/> to what the REAL ACCP firmware was measured to answer.
    /// </summary>
    /// <remarks>
    /// Every expected value below is a row of the real-firmware state matrix (test
    /// <c>AccpCommandStateMatrixTests</c> in the Accp machine test project; raw output kept in the
    /// ND5000UC repo, <c>docs/REAL-ACCP-COMMAND-STATE-MATRIX-2026-09-18.md</c>). States:
    /// S0 fresh, S1 CMSYSPAR given, S2 + LPARP, S3 + STARTMIC (running), S4 + ENKICK.
    /// <see cref="AccpCommandGuards.Accepted"/> stands for "the firmware acked or returned data".
    /// </remarks>
    [TestFixture]
    public sealed class AccpCommandGuardsTests
    {
        private const int Ok = AccpCommandGuards.Accepted;

        private static readonly AccpGuardState S0 = new AccpGuardState(false, false, false, false);
        private static readonly AccpGuardState S1 = new AccpGuardState(false, true, false, false);
        private static readonly AccpGuardState S2 = new AccpGuardState(false, true, true, false);
        private static readonly AccpGuardState S3 = new AccpGuardState(true, true, true, false);
        private static readonly AccpGuardState S4 = new AccpGuardState(true, true, true, true);

        /// <summary>One measured matrix row: command, then the verdict in S0..S4.</summary>
        [TestCase(0x0D, 13, Ok, Ok, Ok, Ok, TestName = "0D read-back sys params: nak 13 until CMSYSPAR")]
        [TestCase(0x12, 1, 1, Ok, -1, -1, TestName = "12 VPARP: nak 1 without pointer, -1 running")]
        [TestCase(0x13, 1, 1, Ok, -1, -1, TestName = "13 LOCSM")]
        [TestCase(0x15, 1, 1, Ok, -1, -1, TestName = "15 DUCS")]
        [TestCase(0x14, Ok, Ok, Ok, -1, -1, TestName = "14 LOCSD: -1 running (measured at full length)")]
        [TestCase(0x16, Ok, Ok, Ok, -1, -1, TestName = "16 DCSD: -1 running (measured at full length)")]
        [TestCase(0x3C, 1, 1, Ok, -1, -1, TestName = "3C DUCC")]
        [TestCase(0x34, 1, 1, Ok, Ok, -2, TestName = "34 LAOB32M: nak -2 with kicks enabled")]
        [TestCase(0x35, 1, 1, Ok, Ok, -2, TestName = "35 RAIB32M")]
        [TestCase(0x25, Ok, Ok, Ok, Ok, -2, TestName = "25 RAIB32D")]
        [TestCase(0x22, Ok, Ok, Ok, -1, -1, TestName = "22 RMIR")]
        [TestCase(0x24, Ok, Ok, Ok, -1, -1, TestName = "24 RAIB16")]
        [TestCase(0x3B, Ok, Ok, Ok, -1, -1, TestName = "3B DCCD")]
        [TestCase(0x1B, Ok, Ok, Ok, -1, -1, TestName = "1B RUNTST")]
        [TestCase(0x1C, 0, 0, 0, Ok, Ok, TestName = "1C STOPMIC: nak 0 when NOT running")]
        [TestCase(0x19, 6, 6, 6, 6, 6, TestName = "19 hole: nak 6")]
        [TestCase(0x2E, 6, 6, 6, 6, 6, TestName = "2E hole: nak 6")]
        [TestCase(0x18, Ok, Ok, Ok, Ok, Ok, TestName = "18 AMICTRAP: never refused")]
        [TestCase(0x28, Ok, Ok, Ok, Ok, Ok, TestName = "28 RASTS: never refused")]
        [TestCase(0x30, Ok, Ok, Ok, Ok, Ok, TestName = "30 RTEST: never refused")]
        [TestCase(0x0E, Ok, Ok, Ok, Ok, Ok, TestName = "0E CMSYSPAR: never refused")]
        [TestCase(0x11, Ok, Ok, Ok, Ok, Ok, TestName = "11 LPARP: never refused")]
        [TestCase(0x31, Ok, Ok, Ok, Ok, Ok, TestName = "31 ENKICK: never refused")]
        [TestCase(0x32, Ok, Ok, Ok, Ok, Ok, TestName = "32 DISKICK: never refused")]
        [TestCase(0x39, Ok, Ok, Ok, Ok, Ok, TestName = "39 CPURES: never refused")]
        public void VerdictMatchesTheRealFirmware(int command, int s0, int s1, int s2, int s3, int s4)
        {
            byte c = (byte)command;
            Assert.That(AccpCommandGuards.Evaluate(c, S0), Is.EqualTo(s0), "S0 fresh");
            Assert.That(AccpCommandGuards.Evaluate(c, S1), Is.EqualTo(s1), "S1 CMSYSPAR given");
            Assert.That(AccpCommandGuards.Evaluate(c, S2), Is.EqualTo(s2), "S2 + LPARP");
            Assert.That(AccpCommandGuards.Evaluate(c, S3), Is.EqualTo(s3), "S3 running");
            Assert.That(AccpCommandGuards.Evaluate(c, S4), Is.EqualTo(s4), "S4 running + kicks");
        }

        /// <summary>STARTMIC acks while stopped (the S3 prefix) and naks -1 while running.</summary>
        [Test]
        public void StartMicIsRefusedOnlyWhileRunning()
        {
            Assert.That(AccpCommandGuards.Evaluate(0x36, S2), Is.EqualTo(Ok));
            Assert.That(AccpCommandGuards.Evaluate(0x36, S3), Is.EqualTo(-1));
        }

        /// <summary>
        /// Matrix state S5, running with NO parameter pointer: the running guard wins (-1) for
        /// the commands that carry both guards; the pointer-only commands still answer 1.
        /// </summary>
        [Test]
        public void RunningGuardIsTestedBeforeThePointerGuard()
        {
            AccpGuardState s5 = new AccpGuardState(true, true, false, false);
            Assert.That(AccpCommandGuards.Evaluate(0x12, s5), Is.EqualTo(-1));
            Assert.That(AccpCommandGuards.Evaluate(0x13, s5), Is.EqualTo(-1));
            Assert.That(AccpCommandGuards.Evaluate(0x15, s5), Is.EqualTo(-1));
            Assert.That(AccpCommandGuards.Evaluate(0x3C, s5), Is.EqualTo(-1));
            Assert.That(AccpCommandGuards.Evaluate(0x34, s5), Is.EqualTo(1));
            Assert.That(AccpCommandGuards.Evaluate(0x35, s5), Is.EqualTo(1));
        }

        /// <summary>
        /// Parameter lengths, as measured by the real-firmware sweep: the first length that got
        /// an answer (0x14 and 0x21 from the paced long-length test). 0 = takes none, or parameters come from
        /// memory (0x13, 0x15, 0x34, 0x35, 0x3C).
        /// </summary>
        [TestCase(0x0F, 1)] [TestCase(0x38, 1)]
        [TestCase(0x16, 2)] [TestCase(0x20, 2)] [TestCase(0x26, 2)]
        [TestCase(0x29, 2)] [TestCase(0x2A, 2)] [TestCase(0x36, 2)]
        [TestCase(0x11, 4)] [TestCase(0x1E, 4)] [TestCase(0x23, 4)]
        [TestCase(0x27, 4)] [TestCase(0x2C, 4)] [TestCase(0x33, 4)]
        [TestCase(0x0E, 6)] [TestCase(0x2D, 6)]
        [TestCase(0x2B, 8)] [TestCase(0x3A, 8)]
        [TestCase(0x21, 16)] [TestCase(0x14, 20)]
        [TestCase(0x13, 0)] [TestCase(0x15, 0)] [TestCase(0x1C, 0)] [TestCase(0x1F, 0)]
        [TestCase(0x30, 0)] [TestCase(0x32, 0)] [TestCase(0x39, 0)]
        public void MinimumParameterBytesMatchTheRealFirmware(int command, int expected)
        {
            Assert.That(AccpCommandGuards.MinimumParameterBytes((byte)command), Is.EqualTo(expected));
        }

        /// <summary>LOCSD and DCSD read their parameters before the guards; STARTMIC does not.</summary>
        [Test]
        public void OnlyLocsdAndDcsdCheckLengthBeforeTheGuards()
        {
            Assert.That(AccpCommandGuards.LengthIsCheckedBeforeGuards(0x14), Is.True);
            Assert.That(AccpCommandGuards.LengthIsCheckedBeforeGuards(0x16), Is.True);
            Assert.That(AccpCommandGuards.LengthIsCheckedBeforeGuards(0x36), Is.False);
            Assert.That(AccpCommandGuards.LengthIsCheckedBeforeGuards(0x12), Is.False);
        }

        /// <summary>Only arm 0x0D's refusal is the short two-byte nak (measured <c>FF 0D</c>).</summary>
        [Test]
        public void OnlyCode13IsTheShortNak()
        {
            Assert.That(AccpCommandGuards.NakIsShortForm(13), Is.True);
            Assert.That(AccpCommandGuards.NakIsShortForm(1), Is.False);
            Assert.That(AccpCommandGuards.NakIsShortForm(-1), Is.False);
            Assert.That(AccpCommandGuards.NakIsShortForm(6), Is.False);
        }
    }
}
