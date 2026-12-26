//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.Apple.Tests.Harness;

namespace RetroCore.Chips.Apple.Tests
{
    /// <summary>
    /// Tests for the ADB transceiver CROSS-VALIDATION HARNESS itself (not for any
    /// transceiver model). These prove the harness's recorder, shift-decoder and
    /// trace comparator behave correctly — so that, when the real implementations
    /// (a hand-written HLE and the LLE PIC1654S core) arrive, a passing/failing
    /// comparison can be trusted. The harness is validated here with a trivial
    /// deterministic <see cref="FakeEchoTransceiver"/>; no firmware logic is involved.
    /// </summary>
    [TestFixture]
    public class AdbCrossValidationHarnessTests
    {
        /// <summary>
        /// The harness records the fake's shift-out, and the shift-decoder recovers the
        /// exact byte the fake transmitted (proves CB1-edge + CB2-sample decoding).
        /// </summary>
        [Test]
        public void Harness_DecodesShiftedByte_FromFakeTransceiver()
        {
            FakeEchoTransceiver fake = new FakeEchoTransceiver();
            AdbCrossValidationHarness harness = new AdbCrossValidationHarness(fake);

            harness.WriteNewAction(FakeEchoTransceiver.CommandValue);

            byte[] decoded = harness.Trace.DecodeShiftedOutBytes();
            Assert.That(decoded.Length, Is.EqualTo(1), "exactly one byte should have been shifted out");
            Assert.That(decoded[0], Is.EqualTo(FakeEchoTransceiver.EchoByte),
                "decoded byte must match the byte the fake shifted (trace: " + harness.Trace.Dump() + ")");
        }

        /// <summary>
        /// Eight bits shifted out means exactly eight CB1 rising edges.
        /// </summary>
        [Test]
        public void Harness_CountsEightClockEdges_PerByte()
        {
            FakeEchoTransceiver fake = new FakeEchoTransceiver();
            AdbCrossValidationHarness harness = new AdbCrossValidationHarness(fake);

            harness.WriteNewAction(FakeEchoTransceiver.CommandValue);

            Assert.That(harness.Trace.CountClockRisingEdges(), Is.EqualTo(8));
        }

        /// <summary>
        /// IRQ is recorded asserting before the byte and de-asserting after it (the
        /// first and last events the fake emits).
        /// </summary>
        [Test]
        public void Harness_RecordsIrqAssertThenDeassert_AroundShift()
        {
            FakeEchoTransceiver fake = new FakeEchoTransceiver();
            AdbCrossValidationHarness harness = new AdbCrossValidationHarness(fake);

            harness.WriteNewAction(FakeEchoTransceiver.CommandValue);

            System.Collections.Generic.IReadOnlyList<PinEvent> ev = harness.Trace.Events;
            Assert.That(ev.Count, Is.GreaterThan(2));
            Assert.That(ev[0].Pin, Is.EqualTo(TransceiverPin.Irq));
            Assert.That(ev[0].Level, Is.True, "IRQ should assert first");
            Assert.That(ev[ev.Count - 1].Pin, Is.EqualTo(TransceiverPin.Irq));
            Assert.That(ev[ev.Count - 1].Level, Is.False, "IRQ should de-assert last");
        }

        /// <summary>
        /// A non-command newaction produces no output (the fake only acts on its command
        /// value) — confirms the harness records nothing spurious.
        /// </summary>
        [Test]
        public void Harness_RecordsNothing_ForNonCommandNewAction()
        {
            FakeEchoTransceiver fake = new FakeEchoTransceiver();
            AdbCrossValidationHarness harness = new AdbCrossValidationHarness(fake);

            harness.WriteNewAction(0x00);
            harness.WriteNewAction(0x02);
            harness.WriteNewAction(0x03);

            Assert.That(harness.Trace.Count, Is.EqualTo(0));
        }

        /// <summary>
        /// Two identical runs produce logically identical traces (divergence = -1) — the
        /// "both implementations agree" case the cross-validation relies on.
        /// </summary>
        [Test]
        public void Comparator_ReportsNoDivergence_ForIdenticalRuns()
        {
            PinTrace a = RunFakeCommand();
            PinTrace b = RunFakeCommand();

            Assert.That(PinTrace.FirstLogicalDivergence(a, b), Is.EqualTo(-1));
        }

        /// <summary>
        /// The comparator pinpoints the first differing event when two traces diverge —
        /// the "HLE disagrees with the firmware" case must be caught, not glossed over.
        /// </summary>
        [Test]
        public void Comparator_PinpointsFirstDivergence_WhenTracesDiffer()
        {
            PinTrace reference = new PinTrace();
            reference.Record(0, TransceiverPin.Cb2Out, true);
            reference.Record(0, TransceiverPin.Cb1, false);
            reference.Record(0, TransceiverPin.Cb1, true);

            PinTrace wrong = new PinTrace();
            wrong.Record(0, TransceiverPin.Cb2Out, true);
            wrong.Record(0, TransceiverPin.Cb1, false);
            wrong.Record(0, TransceiverPin.Cb1, false); // diverges at index 2 (level differs)

            Assert.That(PinTrace.FirstLogicalDivergence(reference, wrong), Is.EqualTo(2));
        }

        /// <summary>
        /// A length mismatch (one trace a prefix of the other) is reported as a divergence
        /// just past the shorter trace — a truncated/extra-byte HLE must not pass.
        /// </summary>
        [Test]
        public void Comparator_ReportsDivergence_OnLengthMismatch()
        {
            PinTrace shortTrace = new PinTrace();
            shortTrace.Record(0, TransceiverPin.Irq, true);

            PinTrace longTrace = new PinTrace();
            longTrace.Record(0, TransceiverPin.Irq, true);
            longTrace.Record(1, TransceiverPin.Irq, false);

            Assert.That(PinTrace.FirstLogicalDivergence(shortTrace, longTrace), Is.EqualTo(1));
        }

        /// <summary>
        /// The harness tick counter advances exactly with <see cref="AdbCrossValidationHarness.TickFor"/>.
        /// </summary>
        [Test]
        public void Harness_TickCounter_Advances()
        {
            FakeEchoTransceiver fake = new FakeEchoTransceiver();
            AdbCrossValidationHarness harness = new AdbCrossValidationHarness(fake);

            Assert.That(harness.CurrentTick, Is.EqualTo(0));
            harness.TickFor(5);
            Assert.That(harness.CurrentTick, Is.EqualTo(5));
            harness.TickFor(3);
            Assert.That(harness.CurrentTick, Is.EqualTo(8));
        }

        private static PinTrace RunFakeCommand()
        {
            FakeEchoTransceiver fake = new FakeEchoTransceiver();
            AdbCrossValidationHarness harness = new AdbCrossValidationHarness(fake);
            harness.WriteNewAction(FakeEchoTransceiver.CommandValue);
            return harness.Trace;
        }
    }
}
