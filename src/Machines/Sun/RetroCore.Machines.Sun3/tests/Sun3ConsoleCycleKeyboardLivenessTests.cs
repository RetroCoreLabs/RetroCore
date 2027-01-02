//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.Zilog.SCC.Z8530;
using RetroCore.Machines.Sun3.Devices;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Machine-level regression guard for the "console.show ttya → host input
    /// → console.hide → keyboard dies" symptom that landed in 2026-05-27
    /// (commit <c>f8fa5da29</c>). The chip-level invariant
    /// (<c>Z8530SCCTests.ReadRR2_OnChannelB_NoInterruptPending_ReturnsSpecialReceiveNullCode</c>)
    /// guards the RR2 status code in isolation; this fixture nails down the
    /// same property through the wired Sun-3 machine — that draining the
    /// console SCC's RX FIFO is the SOLE retirement path for an Rx
    /// interrupt, and that no machine-side IACK helper sneaks in and churns
    /// /INT.
    /// </summary>
    /// <remarks>
    /// <para>The original bug was an IPL-6 storm: <c>console.show ttya</c>
    /// pushed host bytes into the console SCC's RX FIFO with Rx-IE enabled
    /// and nobody draining them; the previous <c>OnCpuInterruptAcknowledged</c>
    /// implementation called <c>_sccConsole.InterruptAck(0)</c> on every IPL-6
    /// IACK, which de-asserted and immediately re-asserted /INT while the
    /// FIFO still held bytes. That churn pinned the 68020 and starved the
    /// keyboard (it shares IPL 6 via the OR-combine in
    /// <see cref="Sun3InterruptRegister"/>). This fixture exercises the
    /// post-fix invariants without booting SunOS (~1.5B instructions);
    /// SunOS-driven coverage is in the separate diagnostic harness
    /// <c>Sun3_60_ConsoleTtyaRxStormDiagnosticTests</c>.</para>
    /// </remarks>
    [TestFixture]
    public sealed class Sun3ConsoleCycleKeyboardLivenessTests
    {
        // Sun-3 SCC console (zs0) sits at OBIO 0x00020000 with channelPin=2,
        // dataCommandPin=1 (see Sun3Machine.cs:433-434). Address decode:
        //   bit 2 = channel selector (1=A, 0=B)
        //   bit 1 = data-vs-control selector (1=data, 0=control)
        // Yielding the four port addresses below.
        private const uint AddrChBControl = 0x00020000;
        private const uint AddrChBData = 0x00020002;
        private const uint AddrChAControl = 0x00020004;
        private const uint AddrChAData = 0x00020006;

        // WR1, receive interrupt mode = bits 4:3. Value 0x10 = "Rx interrupt on
        // all received characters" (FUNC_RX_INT_ON_ALL_CHARACTER), the mode
        // SunOS leaves enabled on ttya while the device is opened.
        private const byte WR1_RxIntOnAllChars = 0x10;

        // WR9.MIE (Master Interrupt Enable) = bit 3 = 0x08. Without it the
        // chip never raises /INT no matter how many bytes pile up.
        private const byte WR9_MasterInterruptEnable = 0x08;

        // Sun-3 WR0 register-pointer protocol: first control-port write
        // selects which WRn (low 3 bits) and applies "Point High" (bit 3) for
        // indices 8..15; second control-port write is the value for that WRn.
        private static void PointAt(Z8530SCC scc, uint controlPort, byte regIndex)
        {
            byte wr0 = (byte)(regIndex & 0x07);
            if (regIndex >= 8) wr0 |= (1 << 3); // Point high command
            scc.WriteByte(controlPort, wr0);
        }

        /// <summary>
        /// Configure the console SCC channel A the way SunOS does (WR9 MIE
        /// + WR1 Rx-int on all chars) so injected ttya bytes will assert
        /// /INT. No CPU execution; we exercise the chip wiring directly.
        /// </summary>
        private static void ConfigureTtyaForRxInterrupts(Z8530SCC scc)
        {
            PointAt(scc, AddrChAControl, 9);
            scc.WriteByte(AddrChAControl, WR9_MasterInterruptEnable);

            PointAt(scc, AddrChAControl, 1);
            scc.WriteByte(AddrChAControl, WR1_RxIntOnAllChars);
        }

        [Test]
        public void TtyaRx_AssertsIrq_AndDrainingTheFifoClearsIt()
        {
            // PRIMARY INVARIANT: a single host byte injected into ttya's RX
            // FIFO must (a) raise /INT exactly once and (b) /INT must fall
            // ONLY when the guest reads the data port — never spontaneously,
            // never via an IACK shortcut.
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();

            int rises = 0;
            int falls = 0;
            machine.SccConsole.OnInterruptChanged += asserted =>
            {
                if (asserted) rises++;
                else falls++;
            };

            ConfigureTtyaForRxInterrupts(machine.SccConsole);

            // No bytes queued yet — /INT must be deasserted.
            int risesAfterConfig = rises;
            int fallsAfterConfig = falls;

            // Inject one byte the way `console.show ttya` would.
            bool queued = machine.SccConsole.TryQueueReceiveData(channelA: true, data: (byte)'r');
            Assert.That(queued, Is.True, "TryQueueReceiveData must accept a byte into a non-full FIFO.");

            Assert.That(rises, Is.EqualTo(risesAfterConfig + 1),
                "Injecting a byte with WR9.MIE + WR1.RxIntOnAll must assert /INT exactly once.");
            Assert.That(falls, Is.EqualTo(fallsAfterConfig),
                "No host action has drained the FIFO yet — /INT must NOT have fallen.");

            // The drain path is the guest reading the data port. This is the
            // SOLE retirement path for an Rx interrupt (Sun3Machine.cs:790-822).
            byte received = machine.SccConsole.ReadByte(AddrChAData);
            Assert.That(received, Is.EqualTo((byte)'r'),
                "ReadByte on ChA data port must pop the FIFO head byte unchanged.");

            Assert.That(falls, Is.EqualTo(fallsAfterConfig + 1),
                "Draining the FIFO must clear the Rx-IP bit and deassert /INT exactly once.");
        }

        [Test]
        public void TtyaRx_IrqStaysAsserted_UntilGuestDrainsTheFifo()
        {
            // Locks in: NOTHING on the machine side (no Tick, no internal
            // wiring) silently drops /INT before the guest reads the data
            // port. The pre-fix bug fabricated an InterruptAck on the
            // console SCC during every IPL-6 IACK, which de-asserted /INT
            // and immediately re-asserted it because the FIFO still held
            // bytes — a churn that never drained.
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();

            int rises = 0;
            int falls = 0;
            machine.SccConsole.OnInterruptChanged += asserted =>
            {
                if (asserted) rises++;
                else falls++;
            };

            ConfigureTtyaForRxInterrupts(machine.SccConsole);
            machine.SccConsole.TryQueueReceiveData(channelA: true, data: (byte)'X');

            int risesBeforeIdle = rises;
            int fallsBeforeIdle = falls;

            // Simulate the OR-aggregated IPL-6 path doing its work without
            // the guest draining the SCC FIFO. The aggregator's
            // NotifyCpuAcknowledged + the machine-level IACK handler must
            // NOT touch the SCC's /INT state — the comment block in
            // Sun3Machine.OnCpuInterruptAcknowledged (case 6:) explains why.
            for (int i = 0; i < 4; i++)
            {
                machine.InterruptRegister.NotifyCpuAcknowledged(Sun3InterruptRegister.IplScc);
            }

            Assert.That(rises, Is.EqualTo(risesBeforeIdle),
                "Multiple IPL-6 IACKs without a FIFO drain must NOT cause spurious /INT rises (no churn).");
            Assert.That(falls, Is.EqualTo(fallsBeforeIdle),
                "Multiple IPL-6 IACKs without a FIFO drain must NOT cause spurious /INT falls (no churn).");

            // Drain — /INT falls exactly once.
            machine.SccConsole.ReadByte(AddrChAData);
            Assert.That(falls, Is.EqualTo(fallsBeforeIdle + 1),
                "After the guest reads the data port, /INT must fall exactly once.");
        }

        [Test]
        public void TtyaRx_AfterDrain_RR2OnChannelB_ReadsNoInterruptPendingCode()
        {
            // Machine-level mirror of Z8530SCCTests
            // ReadRR2_OnChannelB_NoInterruptPending_ReturnsSpecialReceiveNullCode.
            // The Sun-3 wiring of the console SCC (channelPin/dataCommandPin)
            // exercises a different bus-address decode than the chip-level
            // test; both must agree that RR2 returns the no-int status code
            // when the FIFO is empty.
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();
            ConfigureTtyaForRxInterrupts(machine.SccConsole);

            // WR2 base vector = 0x00 (as SunOS leaves it).
            PointAt(machine.SccConsole, AddrChAControl, 2);
            machine.SccConsole.WriteByte(AddrChAControl, 0x00);

            // Inject + drain — return to "no interrupt pending".
            machine.SccConsole.TryQueueReceiveData(channelA: true, data: (byte)'a');
            machine.SccConsole.ReadByte(AddrChAData);

            // Now read RR2 via channel B. With no IRQ pending, the chip must
            // return the status code 011 in bits 3:1 (special-receive/no-int)
            // = 0x06, NOT 0x00 (the buggy "Ch B Tx Buffer Empty" code).
            PointAt(machine.SccConsole, AddrChBControl, 2);
            byte rr2 = machine.SccConsole.ReadByte(AddrChBControl);

            Assert.That(rr2, Is.EqualTo((byte)0x06),
                "RR2 on ChB with no IRQ pending must encode 011 (no-int), not 000 (Ch B Tx).");
        }
    }
}
