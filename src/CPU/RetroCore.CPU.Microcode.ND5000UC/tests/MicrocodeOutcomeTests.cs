using RetroCore.CPU.Microcode.ND5000UC;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Pins the meaning of the low control-store addresses, so the "DUMMY is a dead end" mistake
    /// cannot be reintroduced by the next probe that needs a terminal condition.
    /// </summary>
    /// <remarks>
    /// The mistake these guard against is not hypothetical: every probe in this project once tested
    /// <c>mpc == 0x43 || mpc == 0x44 || mpc == 0x45</c> and called it a dead end, which reported
    /// healthy machines as dead and manufactured a false "all five entries die identically"
    /// finding. See <see cref="MicrocodeOutcomes"/> for the decoded words and friction lesson #37.
    /// </remarks>
    [TestFixture]
    public class MicrocodeOutcomeTests
    {
        /// <summary>
        /// The return tail must never be reported as a failure, however many times it is seen -
        /// a healthy trap run passes through it three times.
        /// </summary>
        [Test]
        public void ReturnTail_IsNeverAFailure_AtAnyRepeatCount()
        {
            foreach (ushort mpc in new ushort[] { MicrocodeOutcomes.Dummy2, MicrocodeOutcomes.Dummy1 })
            {
                Assert.That(MicrocodeOutcomes.IsReturnTail(mpc), Is.True,
                    $"0o{System.Convert.ToString(mpc, 8)} is part of the subroutine return tail");

                Assert.That(MicrocodeOutcomes.Classify(mpc, 1),
                    Is.EqualTo(MicroOutcome.PassingThrough));
                Assert.That(MicrocodeOutcomes.Classify(mpc, 1000),
                    Is.EqualTo(MicroOutcome.PassingThrough),
                    "DUMMY_1 RETURNS and DUMMY_2 falls into it - repetition does not make them a hang");
            }
        }

        /// <summary>
        /// A single sighting of a self-looping word proves nothing, because every one of these
        /// jumps to itself only while COND,MSEXO holds.
        /// </summary>
        [Test]
        public void SelfLoopingWord_IsNotAHangOnOneSighting()
        {
            foreach (ushort mpc in new ushort[]
            {
                MicrocodeOutcomes.Nothing, MicrocodeOutcomes.Fatal,
                MicrocodeOutcomes.Dummy, MicrocodeOutcomes.Dumsc14,
            })
            {
                Assert.That(MicrocodeOutcomes.IsSelfLooping(mpc), Is.True);
                Assert.That(MicrocodeOutcomes.Classify(mpc, 1), Is.EqualTo(MicroOutcome.Running),
                    "one sample cannot distinguish a self-loop from a word passed through once");
            }
        }

        /// <summary>
        /// Past the threshold a self-looping word IS a hang, and FATAL is reported distinctly.
        /// </summary>
        [Test]
        public void SelfLoopingWord_BecomesAHangPastTheThreshold()
        {
            int over = MicrocodeOutcomes.SelfLoopHangThreshold + 1;

            Assert.That(MicrocodeOutcomes.Classify(MicrocodeOutcomes.Dummy, over),
                Is.EqualTo(MicroOutcome.SelfLoopHang));
            Assert.That(MicrocodeOutcomes.Classify(MicrocodeOutcomes.Nothing, over),
                Is.EqualTo(MicroOutcome.SelfLoopHang));
            Assert.That(MicrocodeOutcomes.Classify(MicrocodeOutcomes.Dumsc14, over),
                Is.EqualTo(MicroOutcome.SelfLoopHang));

            Assert.That(MicrocodeOutcomes.Classify(MicrocodeOutcomes.Fatal, over),
                Is.EqualTo(MicroOutcome.Fatal),
                "FATAL is worth telling apart from an ordinary self-loop");
        }

        /// <summary>
        /// An ordinary address is Running whatever the repeat count - the classifier must not
        /// invent a hang for a normal spin loop elsewhere in the store.
        /// </summary>
        [Test]
        public void OrdinaryAddress_IsAlwaysRunning()
        {
            Assert.That(MicrocodeOutcomes.Classify(0x29B8, 1), Is.EqualTo(MicroOutcome.Running));
            Assert.That(MicrocodeOutcomes.Classify(0x29B8, 10000), Is.EqualTo(MicroOutcome.Running),
                "IDLE (0o24670) polls by design; only the named self-loopers are hang candidates");
            Assert.That(MicrocodeOutcomes.IsReturnTail(0x29B8), Is.False);
            Assert.That(MicrocodeOutcomes.IsSelfLooping(0x29B8), Is.False);
        }

        /// <summary>
        /// The constants must match the octal labels they are named for - a wrong radix here would
        /// silently mis-classify every probe that used them.
        /// </summary>
        [Test]
        public void Constants_MatchTheirOctalLabels()
        {
            Assert.That(MicrocodeOutcomes.Trap, Is.EqualTo(0x40));      // 0o100
            Assert.That(MicrocodeOutcomes.Nothing, Is.EqualTo(0x41));   // 0o101
            Assert.That(MicrocodeOutcomes.Fatal, Is.EqualTo(0x42));     // 0o102
            Assert.That(MicrocodeOutcomes.Dummy, Is.EqualTo(0x43));     // 0o103
            Assert.That(MicrocodeOutcomes.Dummy2, Is.EqualTo(0x44));    // 0o104
            Assert.That(MicrocodeOutcomes.Dummy1, Is.EqualTo(0x45));    // 0o105
            Assert.That(MicrocodeOutcomes.Dumsc14, Is.EqualTo(0x46));   // 0o106

            Assert.That(System.Convert.ToString(MicrocodeOutcomes.Dummy1, 8), Is.EqualTo("105"));
            Assert.That(MicrocodeOutcomes.LabelFor(MicrocodeOutcomes.Dummy1), Is.EqualTo("DUMMY_1"));
            Assert.That(MicrocodeOutcomes.LabelFor(0x29B8), Is.Null);
        }
    }
}
