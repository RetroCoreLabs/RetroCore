using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Apple.Keyboard;
using NUnit.Framework;

namespace RetroCore.Chips.Apple.Tests
{
    /// <summary>
    /// The keyboard sleeps between commands: the scheduler skips the clocks it says have nothing
    /// to do, and a command byte wakes it. These tests check that skipping changes nothing the Mac
    /// can see: the answer comes out on the same clock as with single clocks.
    /// </summary>
    [TestFixture]
    public class MacKeyboardSleepTests
    {
        // The Inquiry command: the keyboard answers it with the pending key or "no key".
        private const byte Inquiry = 0x10;

        [Test]
        public void WithNoCommandWaiting_TheKeyboardSleepsUntilWoken()
        {
            MacKeyboard kbd = new MacKeyboard();
            Assert.That(kbd.ClocksUntilWork(), Is.EqualTo(IWakeableDevice.NoWorkUntilWoken));
        }

        [Test]
        public void ACommandByte_WakesTheKeyboard_AndItSaysHowLongUntilTheAnswer()
        {
            MacKeyboard kbd = new MacKeyboard();
            int wakes = 0;
            kbd.AttachWake(() => wakes++, 979_200.0);
            kbd.ReceiveByte(Inquiry);
            Assert.That(wakes, Is.EqualTo(1), "the command byte wakes the keyboard before it is taken");
            Assert.That(kbd.ClocksUntilWork(), Is.EqualTo(4000), "4000 clocks only count; the 4001st answers");
        }

        [TestCase(1L)]
        [TestCase(1000L)]
        [TestCase(4000L)]
        public void OneCallForManyClocks_AnswersOnTheSameClockAsSingleClocks(long firstCall)
        {
            // Single clocks: count the clock the answer goes out on.
            MacKeyboard single = new MacKeyboard();
            int singleAnsweredAt = -1;
            int clock = 0;
            single.OnByteSent += b => { if (singleAnsweredAt < 0) singleAnsweredAt = clock; };
            single.ReceiveByte(Inquiry);
            for (clock = 1; clock <= 5000 && singleAnsweredAt < 0; clock++) single.Clock(new SchedulerTick(0, clock));

            // The same clocks, first as one call that stands for firstCall clocks, then single.
            MacKeyboard batched = new MacKeyboard();
            int batchedAnsweredAt = -1;
            long now = 0;
            batched.OnByteSent += b => { if (batchedAnsweredAt < 0) batchedAnsweredAt = (int)now; };
            batched.ReceiveByte(Inquiry);
            now = firstCall;
            batched.Clock(new SchedulerTick(0, now, firstCall));
            while (batchedAnsweredAt < 0 && now < 5000)
            {
                now++;
                batched.Clock(new SchedulerTick(0, now));
            }

            Assert.That(singleAnsweredAt, Is.EqualTo(4001));
            Assert.That(batchedAnsweredAt, Is.EqualTo(singleAnsweredAt));
            Assert.That(batched.ClocksUntilWork(), Is.EqualTo(IWakeableDevice.NoWorkUntilWoken), "asleep again once answered");
        }

        [Test]
        public void ACallThatOverrunsTheDelay_StillAnswersOnce()
        {
            MacKeyboard kbd = new MacKeyboard();
            int answers = 0;
            kbd.OnByteSent += b => answers++;
            kbd.ReceiveByte(Inquiry);
            kbd.Clock(new SchedulerTick(0, 10_000, 10_000));
            Assert.That(answers, Is.EqualTo(1));
        }
    }
}
