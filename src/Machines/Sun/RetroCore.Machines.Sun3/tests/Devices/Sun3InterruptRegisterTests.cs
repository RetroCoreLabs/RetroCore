//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Sun3.Devices;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests.Devices
{
    /// <summary>
    /// Behavioural coverage for <see cref="Sun3InterruptRegister"/> --
    /// the OBIO 0x0A0000 interrupt aggregator. Verifies the gating rules,
    /// IPL priority resolution, edge-only event firing, and the
    /// clock-NMI-bypasses-INTS_ENAB special case lifted from legacy
    /// <c>MachineSun3Memory.IplCheck</c>.
    /// </summary>
    [TestFixture]
    public class Sun3InterruptRegisterTests
    {
        private static Sun3InterruptRegister Make()
        {
            return new Sun3InterruptRegister();
        }

        [Test]
        public void ResetState_NoEventsAndAllSourcesQuiet()
        {
            Sun3InterruptRegister reg = Make();
            int events = 0;
            reg.OnIplChanged += _ => events++;
            reg.Reset();
            Assert.That(reg.Register, Is.EqualTo((byte)0));
            Assert.That(reg.LastIplDriven, Is.EqualTo(0));
            Assert.That(events, Is.EqualTo(0), "Reset must not fire OnIplChanged -- CPU owns its own reset path.");
        }

        [Test]
        public void RawRegister_RoundTripsThroughByteIo()
        {
            Sun3InterruptRegister reg = Make();
            reg.WriteByte(Sun3InterruptRegister.OBIO_BASE, 0xA5);
            Assert.That(reg.ReadByte(Sun3InterruptRegister.OBIO_BASE), Is.EqualTo((byte)0xA5));
            Assert.That(reg.Register, Is.EqualTo((byte)0xA5));
        }

        [Test]
        public void ScsiPending_DeliversIpl2_WhenMasterEnabled()
        {
            Sun3InterruptRegister reg = Make();
            int lastIpl = -1;
            reg.OnIplChanged += ipl => lastIpl = ipl;

            // Master enable on; no source asserted yet
            reg.WriteByte(Sun3InterruptRegister.OBIO_BASE, Sun3InterruptRegister.IREG_INTS_ENAB);
            Assert.That(lastIpl, Is.EqualTo(-1), "Enable-only write must not fire when nothing is pending.");

            reg.SetScsiPending(true);
            Assert.That(lastIpl, Is.EqualTo(Sun3InterruptRegister.IplScsi));
            Assert.That(reg.LastIplDriven, Is.EqualTo(Sun3InterruptRegister.IplScsi));

            reg.SetScsiPending(false);
            Assert.That(lastIpl, Is.EqualTo(0));
        }

        [Test]
        public void ScsiPending_IsMasked_WhenIntsEnabClear()
        {
            Sun3InterruptRegister reg = Make();
            int fires = 0;
            reg.OnIplChanged += _ => fires++;
            // Master enable NOT set
            reg.SetScsiPending(true);
            Assert.That(fires, Is.EqualTo(0));
            Assert.That(reg.LastIplDriven, Is.EqualTo(0));
        }

        [Test]
        public void SccPending_OrsConsoleAndKeyboard_IntoSingleIpl6Signal()
        {
            Sun3InterruptRegister reg = Make();
            int lastIpl = -1;
            reg.OnIplChanged += ipl => lastIpl = ipl;
            reg.WriteByte(Sun3InterruptRegister.OBIO_BASE, Sun3InterruptRegister.IREG_INTS_ENAB);

            reg.SetSccConsolePending(true);
            Assert.That(lastIpl, Is.EqualTo(Sun3InterruptRegister.IplScc));

            reg.SetSccKeyboardPending(true);
            // Still IPL 6 -- no transition because the OR already drove the line
            Assert.That(lastIpl, Is.EqualTo(Sun3InterruptRegister.IplScc));

            // Release console; line stays high because keyboard still asserting
            reg.SetSccConsolePending(false);
            Assert.That(lastIpl, Is.EqualTo(Sun3InterruptRegister.IplScc));

            // Release keyboard; line drops
            reg.SetSccKeyboardPending(false);
            Assert.That(lastIpl, Is.EqualTo(0));
        }

        [Test]
        public void LancePending_DeliversIpl3()
        {
            Sun3InterruptRegister reg = Make();
            int lastIpl = -1;
            reg.OnIplChanged += ipl => lastIpl = ipl;
            reg.WriteByte(Sun3InterruptRegister.OBIO_BASE, Sun3InterruptRegister.IREG_INTS_ENAB);

            reg.SetLancePending(true);
            Assert.That(lastIpl, Is.EqualTo(Sun3InterruptRegister.IplLance));
        }

        [Test]
        public void VideoPending_RequiresVideoEnab()
        {
            Sun3InterruptRegister reg = Make();
            int lastIpl = -1;
            reg.OnIplChanged += ipl => lastIpl = ipl;
            reg.WriteByte(Sun3InterruptRegister.OBIO_BASE, Sun3InterruptRegister.IREG_INTS_ENAB);

            reg.SetVideoPending(true);
            Assert.That(lastIpl, Is.EqualTo(-1), "Video must be gated by IREG_VIDEO_ENAB.");

            reg.WriteByte(Sun3InterruptRegister.OBIO_BASE,
                (byte)(Sun3InterruptRegister.IREG_INTS_ENAB | Sun3InterruptRegister.IREG_VIDEO_ENAB));
            Assert.That(lastIpl, Is.EqualTo(Sun3InterruptRegister.IplVideo));
            // SunOS sun3/interreg.h: IR_ENA_VID4, "enable video level 4 interrupt".
            Assert.That(lastIpl, Is.EqualTo(4));
        }

        [Test]
        public void ClockPending_ToIpl7_RequiresIntsEnab()
        {
            // Legacy semantics from MachineSun3Memory.IplCheck +
            // Cpu68K.Interrupts.cs:312 ("if ((!_InterruptControllerEnabled))
            // return;" -- WITHOUT the level-7 rider). Clearing the master
            // INTS_ENAB suppresses ALL interrupts including the clock NMI
            // at IPL 7. The kernel relies on this in locore.s early init.
            //
            // Earlier port had the IPL-7 path bypassing INTS_ENAB and that
            // produced a 1054-deep NMI storm during SunOS 4.1.1 boot.
            Sun3InterruptRegister reg = Make();
            int lastIpl = -1;
            reg.OnIplChanged += ipl => lastIpl = ipl;

            // CLOCK_ENAB_7 set but master INTS_ENAB clear -- IPL 7 is gated.
            reg.WriteByte(Sun3InterruptRegister.OBIO_BASE, Sun3InterruptRegister.IREG_CLOCK_ENAB_7);
            reg.SetClockPending(true);
            Assert.That(lastIpl, Is.EqualTo(-1),
                "Clock at IPL 7 must NOT reach CPU when INTS_ENAB is cleared.");

            // Enable master -- the latched clock-at-7 must now reach the CPU.
            reg.WriteByte(Sun3InterruptRegister.OBIO_BASE,
                (byte)(Sun3InterruptRegister.IREG_CLOCK_ENAB_7 | Sun3InterruptRegister.IREG_INTS_ENAB));
            Assert.That(lastIpl, Is.EqualTo(7),
                "With INTS_ENAB set, IPL 7 clock must be delivered.");

            // Deassert + clear INTS_ENAB to ensure full reset between tests.
            reg.SetClockPending(false);
        }

        [Test]
        public void ClockPending_ToIpl5_RequiresIntsEnab()
        {
            Sun3InterruptRegister reg = Make();
            int lastIpl = -1;
            reg.OnIplChanged += ipl => lastIpl = ipl;

            // CLOCK_ENAB_5 selected but INTS_ENAB clear -- IPL 5 is gated.
            reg.WriteByte(Sun3InterruptRegister.OBIO_BASE, Sun3InterruptRegister.IREG_CLOCK_ENAB_5);
            reg.SetClockPending(true);
            Assert.That(lastIpl, Is.EqualTo(-1));

            // Enable master -- the latched clock-at-5 must now reach the CPU.
            reg.WriteByte(Sun3InterruptRegister.OBIO_BASE,
                (byte)(Sun3InterruptRegister.IREG_CLOCK_ENAB_5 | Sun3InterruptRegister.IREG_INTS_ENAB));
            Assert.That(lastIpl, Is.EqualTo(5));
        }

        [Test]
        public void ClockPending_WithNoEnableBits_IsIgnored()
        {
            Sun3InterruptRegister reg = Make();
            int fires = 0;
            reg.OnIplChanged += _ => fires++;
            // No CLOCK_ENAB_5 or CLOCK_ENAB_7 -- pulse must be ignored.
            reg.SetClockPending(true);
            reg.SetClockPending(false);
            Assert.That(fires, Is.EqualTo(0));
        }

        [Test]
        public void Priority_HighestSourceWins()
        {
            Sun3InterruptRegister reg = Make();
            int lastIpl = -1;
            reg.OnIplChanged += ipl => lastIpl = ipl;
            reg.WriteByte(Sun3InterruptRegister.OBIO_BASE,
                (byte)(Sun3InterruptRegister.IREG_INTS_ENAB | Sun3InterruptRegister.IREG_VIDEO_ENAB));

            reg.SetScsiPending(true);                 // IPL 2
            Assert.That(lastIpl, Is.EqualTo(2));

            reg.SetVideoPending(true);                // IPL 4 (with VIDEO_ENAB set; SunOS IR_ENA_VID4)
            Assert.That(lastIpl, Is.EqualTo(4));

            reg.SetLancePending(true);                // IPL 3, below video -- no transition
            Assert.That(lastIpl, Is.EqualTo(4));

            reg.SetSccKeyboardPending(true);          // IPL 6 takes over
            Assert.That(lastIpl, Is.EqualTo(6));

            // Add the NMI clock at IPL 7 on top.
            reg.WriteByte(Sun3InterruptRegister.OBIO_BASE,
                (byte)(Sun3InterruptRegister.IREG_INTS_ENAB
                     | Sun3InterruptRegister.IREG_VIDEO_ENAB
                     | Sun3InterruptRegister.IREG_CLOCK_ENAB_7));
            reg.SetClockPending(true);
            Assert.That(lastIpl, Is.EqualTo(7));
        }

        [Test]
        public void SoftInts_OnlyRaiseLevel_HigherThanHardware()
        {
            Sun3InterruptRegister reg = Make();
            int lastIpl = -1;
            reg.OnIplChanged += ipl => lastIpl = ipl;

            // INTS_ENAB + SOFT_INT_3 -- soft int IPL 3
            reg.WriteByte(Sun3InterruptRegister.OBIO_BASE,
                (byte)(Sun3InterruptRegister.IREG_INTS_ENAB | Sun3InterruptRegister.IREG_SOFT_INT_3));
            Assert.That(lastIpl, Is.EqualTo(3));

            // Adding a higher hardware source (SCC IPL 6) wins over soft 3.
            reg.SetSccConsolePending(true);
            Assert.That(lastIpl, Is.EqualTo(6));

            // Clearing the SCC drops back to soft-int IPL 3.
            reg.SetSccConsolePending(false);
            Assert.That(lastIpl, Is.EqualTo(3));
        }

        [Test]
        public void RedundantSameStateTransitions_DoNotFireEvent()
        {
            Sun3InterruptRegister reg = Make();
            int fires = 0;
            reg.OnIplChanged += _ => fires++;
            reg.WriteByte(Sun3InterruptRegister.OBIO_BASE, Sun3InterruptRegister.IREG_INTS_ENAB);

            reg.SetScsiPending(true);   // 0 → 2
            reg.SetScsiPending(true);   // 2 → 2 (no-op)
            reg.SetScsiPending(false);  // 2 → 0
            reg.SetScsiPending(false);  // 0 → 0 (no-op)
            Assert.That(fires, Is.EqualTo(2));
        }

        [Test]
        public void ToggleIntsEnab_GatesAndUngatesPendingSources()
        {
            Sun3InterruptRegister reg = Make();
            int lastIpl = -1;
            reg.OnIplChanged += ipl => lastIpl = ipl;

            // Enable first, raise SCC, then disable -- IPL must drop to 0.
            reg.WriteByte(Sun3InterruptRegister.OBIO_BASE, Sun3InterruptRegister.IREG_INTS_ENAB);
            reg.SetSccConsolePending(true);
            Assert.That(lastIpl, Is.EqualTo(Sun3InterruptRegister.IplScc));

            reg.WriteByte(Sun3InterruptRegister.OBIO_BASE, 0);
            Assert.That(lastIpl, Is.EqualTo(0));

            // Re-enable -- pending source must reach CPU again.
            reg.WriteByte(Sun3InterruptRegister.OBIO_BASE, Sun3InterruptRegister.IREG_INTS_ENAB);
            Assert.That(lastIpl, Is.EqualTo(Sun3InterruptRegister.IplScc));
        }

        [Test]
        public void NotifyCpuAcknowledged_RefiresOnIplChanged_WhenSourceStillAsserted()
        {
            // C2d.1 regression gate. Pre-fix the aggregator latched
            // _lastIplDriven at the asserted IPL and dropped every subsequent
            // assertion of the same level until the level transitioned. After
            // the IACK re-arm hook, NotifyCpuAcknowledged resets the latch and
            // re-evaluates -- if the source is still pending the event fires
            // again so the CPU can take the next interrupt.
            Sun3InterruptRegister reg = Make();
            int fires = 0;
            int lastIpl = -1;
            reg.OnIplChanged += ipl => { fires++; lastIpl = ipl; };

            // Enable + raise SCSI -> first OnIplChanged(2) fires.
            reg.WriteByte(Sun3InterruptRegister.OBIO_BASE, Sun3InterruptRegister.IREG_INTS_ENAB);
            reg.SetScsiPending(true);
            Assert.That(fires, Is.EqualTo(1));
            Assert.That(lastIpl, Is.EqualTo(Sun3InterruptRegister.IplScsi));
            Assert.That(reg.LastIplDriven, Is.EqualTo(Sun3InterruptRegister.IplScsi));

            // CPU acks the interrupt. The SCSI source has NOT released its
            // line yet -- the aggregator must re-fire OnIplChanged(2) on
            // the next NotifyCpuAcknowledged so the CPU re-takes the IRQ.
            reg.NotifyCpuAcknowledged(Sun3InterruptRegister.IplScsi);
            Assert.That(fires, Is.EqualTo(2), "Re-arm must re-fire OnIplChanged while the source is still asserted.");
            Assert.That(lastIpl, Is.EqualTo(Sun3InterruptRegister.IplScsi));
            Assert.That(reg.LastIplDriven, Is.EqualTo(Sun3InterruptRegister.IplScsi));
        }

        [Test]
        public void NotifyCpuAcknowledged_FiresWithIpl0_WhenAllSourcesReleased()
        {
            // After IACK + the source dropping its IRQ via status-register
            // read, the aggregator should report IPL 0 so the CPU doesn't
            // re-take a phantom interrupt.
            Sun3InterruptRegister reg = Make();
            int fires = 0;
            int lastIpl = -1;
            reg.OnIplChanged += ipl => { fires++; lastIpl = ipl; };

            reg.WriteByte(Sun3InterruptRegister.OBIO_BASE, Sun3InterruptRegister.IREG_INTS_ENAB);
            reg.SetSccConsolePending(true);
            Assert.That(fires, Is.EqualTo(1));
            Assert.That(lastIpl, Is.EqualTo(Sun3InterruptRegister.IplScc));

            // Chip releases its IRQ as part of the ISR's RR3 read.
            reg.SetSccConsolePending(false);
            Assert.That(fires, Is.EqualTo(2));
            Assert.That(lastIpl, Is.EqualTo(0));

            // Subsequent CPU IACK notification finds nothing pending --
            // the re-arm is a no-op event-wise (lastIpl stays 0; the
            // count must not bump because RecomputeIpl only fires on a
            // genuine transition).
            int firesBefore = fires;
            reg.NotifyCpuAcknowledged(Sun3InterruptRegister.IplScc);
            Assert.That(fires, Is.EqualTo(firesBefore), "Re-arm with no pending source must not produce a fake event.");
            Assert.That(lastIpl, Is.EqualTo(0));
        }

        // Peek-does-not-mutate contract for the Cli chip browser: a peek
        // returns the register byte without firing the access trace hook;
        // a live read still fires it.
        [Test]
        public void PeekByte_DoesNotFireAccessTrace_LiveReadStillDoes()
        {
            Sun3InterruptRegister reg = Make();
            reg.WriteByte(Sun3InterruptRegister.OBIO_BASE, 0x21);
            int reads = 0;
            reg.OnRegisterAccess += (value, isWrite) => { if (!isWrite) reads++; };

            Assert.That(reg.PeekByte(Sun3InterruptRegister.OBIO_BASE), Is.EqualTo((byte)0x21));
            Assert.That(reads, Is.EqualTo(0), "peek must not fire OnRegisterAccess");

            Assert.That(reg.ReadByte(Sun3InterruptRegister.OBIO_BASE), Is.EqualTo((byte)0x21));
            Assert.That(reads, Is.EqualTo(1), "live read fires OnRegisterAccess");
        }
    }
}
