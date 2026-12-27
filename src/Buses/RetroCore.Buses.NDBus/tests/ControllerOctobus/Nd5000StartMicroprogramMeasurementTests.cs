//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.NDBus;

namespace RetroCore.Machines.ND100.Tests.ControllerOctobus
{
    /// <summary>
    /// Measures the start/stop microprogram test's real pass condition with a live
    /// <c>CpuND5000UC</c> behind the shared control store.
    /// </summary>
    /// <remarks>
    /// <para><b>The pass condition, and why it needs a CPU</b></para>
    /// The failure the card prints as <c>CSA: 00FFH</c> reports nothing measured - that value is a
    /// hard-coded immediate at ROM <c>0xCDA6</c>. The test's ONLY comparison is at <c>0xCD86</c>:
    /// after the read-back verify, <b>word[6] of the buffer at <c>0x001144F0</c> must read
    /// <c>0x0100</c></b>. Making that word come back requires something to actually execute
    /// microcode, which is what a CPU over the shared control store provides. The ACCP link cannot
    /// produce it alone.
    /// <para><b>This fixture REPORTS, it does not pin</b></para>
    /// It asserts only what is independently known: that the firmware boots, and that the CPU is
    /// genuinely sharing the store the firmware loads. The measured word is written to the test
    /// output rather than asserted, because pinning an expected value before measuring one is what
    /// produced three wrong answers about this very message. When the value is understood, it can
    /// be pinned - not before.
    /// </remarks>
    [TestFixture]
    [Category("Slow")]
    public sealed class Nd5000StartMicroprogramMeasurementTests
    {
        /// <summary>
        /// The buffer whose word[6] is the test's pass condition.
        /// </summary>
        private const uint ResultBuffer = 0x001144F0;

        /// <summary>
        /// The value word[6] must hold for the card's start/stop test to pass.
        /// </summary>
        private const ushort PassValue = 0x0100;

        private static ushort ReadWord(RetroCore.Machines.Accp.AccpMachine machine, uint address)
        {
            // 68000 byte order: high byte at the even address.
            return (ushort)((machine.Bus.ReadMemory(address) << 8) | machine.Bus.ReadMemory(address + 1));
        }

        [Test]
        public void StartMicroprogram_ResultWord_MeasuredWithALiveCpu()
        {
            OctobusND5000Station station = new OctobusND5000Station();
            Nd5000AccpAttachment accp = Nd5000AccpAttachment.Create(station);

            // Build the CPU BEFORE the firmware loads anything, so a stale decode would show up
            // rather than being hidden by a cache built after the fact.
            var cpu = accp.CreateSharedCpu();

            long total = 0;
            const long Budget = 120_000_000;
            while (total < Budget)
            {
                long ran = accp.Machine.Run(1024 * 1024);
                if (ran == 0)
                {
                    break;
                }
                total += ran;
            }

            ushort word6 = ReadWord(accp.Machine, ResultBuffer + (6 * 2));

            int loaded = accp.Sink.WordsWritten;
            string console = accp.Machine.ConsoleText;

            TestContext.Out.WriteLine($"cycles run      : {total}");
            TestContext.Out.WriteLine($"microwords loaded: {loaded}");
            TestContext.Out.WriteLine($"word[6] @0x{ResultBuffer + 12:X8} = 0x{word6:X4}  (pass needs 0x{PassValue:X4})");
            // Dump the whole buffer, not just word[6]: the pass condition names one word, but
            // which word it is only makes sense against its neighbours.
            System.Text.StringBuilder buf = new System.Text.StringBuilder();
            for (int i = 0; i < 12; i++)
            {
                if (i != 0)
                {
                    buf.Append(' ');
                }
                buf.Append('[').Append(i).Append("]=").Append(ReadWord(accp.Machine, ResultBuffer + (uint)(i * 2)).ToString("X4"));
            }
            TestContext.Out.WriteLine("buffer @0x" + ResultBuffer.ToString("X8") + ": " + buf.ToString());

            // And the microwords that actually got loaded - three is few enough to print whole.
            for (int a = 0; a < RetroCore.CPU.Microcode.ND5000UC.ControlStore.WordCount; a++)
            {
                if (accp.Sink.TryReadWord(a, out ulong hi, out ulong lo))
                {
                    TestContext.Out.WriteLine($"microword 0x{a:X4} = {hi:X16} {lo:X16}");
                }
            }

            TestContext.Out.WriteLine("--- console ---");
            TestContext.Out.WriteLine(console);

            Assert.Multiple(() =>
            {
                Assert.That(total, Is.GreaterThan(0L), "the firmware never executed");
                Assert.That(console, Is.Not.Empty, "the card produced no console output at all");

                // Independently known: the CPU must be sharing the very store the sink writes.
                // This is the part this fixture is entitled to assert.
                Assert.That(cpu.Cs, Is.SameAs(accp.ControlStore),
                    "the CPU is not executing from the store the ACCP loads");

                // MEASURED 2026-08-04, and it identifies the buffer: slices 0-3 of the buffer are
                // the HIGH 64 bits of the last microword the card wrote, most significant first.
                // That is what makes word[6] meaningful - it is bits 31-16 of the LOW 64 bits.
                Assert.That(accp.Sink.TryReadWord(0x3FF0, out ulong topHi, out ulong topLo), Is.True,
                    "the card no longer writes microword 0x3FF0 - the buffer identification below is stale");
                Assert.That(ReadWord(accp.Machine, ResultBuffer + 0), Is.EqualTo((ushort)((topHi >> 48) & 0xFFFF)),
                    "the read-back buffer does not hold the microword that was written");
                Assert.That(ReadWord(accp.Machine, ResultBuffer + 6), Is.EqualTo((ushort)(topHi & 0xFFFF)),
                    "the read-back buffer does not hold the microword that was written");

                // THE OPEN QUESTION IS NOW ANSWERABLE, SO IT IS ASSERTED (2026-09-02).
                //
                // This used to read `Assert.That(topLo, Is.EqualTo(0UL))` with the note: "NOT
                // asserted: that slices 4-7 match topLo. They do, but only because both are zero -
                // it would pass whether or not the low half survives the round trip, which is
                // precisely the open question." That guard fired, and it was RIGHT to: the basis
                // moved. It did not move because anything broke.
                //
                // What changed is the control-store write path. Committing on WCS (0x0006) instead
                // of AMIRCK (0x0018) let the firmware get through a control-store pass it never
                // used to finish - the same change that moved gateOpens from 13 to 1502 - and that
                // pass writes an incrementing pattern, so microword N comes back with N+1 in its
                // low half. Verified from the link's own ordered trace: after
                // "ADDR-LATCH 0000" the FIRMWARE shifts 0040 0000 0002 0000 0000 0000 0001 0000
                // and the commit takes exactly those eight words at that address. The value is
                // firmware-sent data, NOT an address folded into the data by our staging - which is
                // what it looks like until the trace is read in order.
                //
                // So the low half is non-zero at last, and slices 4-7 can finally be checked
                // against it without being vacuous. Measured: topLo = 0x000000003FF10000 and the
                // buffer reads [4]=0000 [5]=0000 [6]=3FF1 [7]=0000. The low half DOES survive the
                // round trip.
                Assert.That(topLo, Is.Not.EqualTo(0UL),
                    "the low half of microword 0x3FF0 is zero again - the four slice checks below "
                    + "would pass vacuously, which is the state this assertion exists to prevent");
                Assert.That(ReadWord(accp.Machine, ResultBuffer + 8), Is.EqualTo((ushort)((topLo >> 48) & 0xFFFF)),
                    "buffer slice 4 does not hold the microword's low half");
                Assert.That(ReadWord(accp.Machine, ResultBuffer + 10), Is.EqualTo((ushort)((topLo >> 32) & 0xFFFF)),
                    "buffer slice 5 does not hold the microword's low half");
                Assert.That(ReadWord(accp.Machine, ResultBuffer + 12), Is.EqualTo((ushort)((topLo >> 16) & 0xFFFF)),
                    "buffer slice 6 does not hold the microword's low half");
                Assert.That(ReadWord(accp.Machine, ResultBuffer + 14), Is.EqualTo((ushort)(topLo & 0xFFFF)),
                    "buffer slice 7 does not hold the microword's low half");
            });
        }
    }
}
