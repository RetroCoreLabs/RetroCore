using System;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Diagnostics
{
    /// <summary>
    /// The MPM trace's optional register snapshot: X/B/A/L captured at each recorded access.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this instrument exists</b></para>
    /// The trace stamps every access with <c>Nd100ExecutingPc</c>. That field says what the
    /// ND-100 was RUNNING at the access - it does NOT say who performed it, and it cannot say
    /// where a written value came from. When the writer IS ND-100 code, its source pointer is in
    /// an address register, and on the ND-100 only B and X can be address registers. That is what
    /// this snapshot captures.
    ///
    /// <para><b>The claim this comment used to make, and why it is gone</b></para>
    /// It used to say the writer of SINTRAN descriptor byte <c>0o24</c> was <c>ENT0</c>
    /// (<c>0o11302</c>), "a block-copy loop". **Retracted 2026-09-23.** Those five words are
    /// <c>RADD</c>/<c>JNC</c>/<c>RADD</c>/<c>RADD</c>/<c>JMP</c> - register operations and a
    /// branch, with no memory reference at all, so they cannot write anything. They are a WAIT
    /// loop, and the writes were stamped with them only because the ND-100 happened to be
    /// spinning there. Kept as a warning: the field name <c>Pc</c> is what made that misreading
    /// easy, which is why it is now <c>Nd100ExecutingPc</c>.
    ///
    /// <para><b>Why a test and not just the feature</b></para>
    /// This project has repeatedly shipped instruments with NO CALLER, whose silence then read
    /// as a measurement. These tests exist so the snapshot is proven to be reachable and proven
    /// to distinguish "not captured" from "captured zero" - the distinction that makes an empty
    /// field safe to read.
    /// </remarks>
    [TestFixture]
    public class MpmTraceRegisterSnapshotTests
    {
        private const uint Base = 0x00420000;

        private static MpmAccessTrace ArmedTrace()
        {
            MpmAccessTrace t = new MpmAccessTrace(64, "regsnap-test");
            t.EnableWindow(Base, 0x100);
            return t;
        }

        /// <summary>
        /// A debug read of the traced memory gives the byte and leaves no line in the trace; a real read leaves one.
        /// </summary>
        [Test]
        public void A_debug_read_is_not_recorded()
        {
            MpmAccessTrace t = ArmedTrace();
            TracingRam ram = new TracingRam(Base, 0x100, "traced", t);
            ram.Write(Base + 0x10, 0xAB);
            long before = t.TotalRecorded;

            IMemoryDevice device = ram;
            Assert.That(device.PeekByte(Base + 0x10), Is.EqualTo(0xAB));
            Assert.That(t.TotalRecorded, Is.EqualTo(before), "a debug read was recorded");

            device.ReadByte(Base + 0x10);
            Assert.That(t.TotalRecorded, Is.EqualTo(before + 1), "a real read was not recorded");
        }

        /// <summary>
        /// With no supplier attached the entry reports HasNd100Regs=false - the pre-existing
        /// behaviour, and the thing that makes a blank field readable as "not captured".
        /// </summary>
        [Test]
        public void No_supplier_means_not_captured_rather_than_zero()
        {
            MpmAccessTrace t = ArmedTrace();

            t.Record(true, Base + 0x10, 0xAB, 1, 0x1234, MpmAccessTrace.SpaceData);

            MpmAccessTrace.Entry[] rows = t.Snapshot();
            Assert.That(rows.Length, Is.EqualTo(1), "the write should have been recorded");
            Assert.That(rows[0].HasNd100Regs, Is.False,
                "with no Nd100RegsSource attached the row must say the registers were NOT captured - "
                + "otherwise a zero field reads as 'the registers held zero', which is the "
                + "confusion this flag exists to prevent");
            Assert.That(rows[0].Nd100XB, Is.EqualTo(0u));
            Assert.That(rows[0].Nd100AL, Is.EqualTo(0u));
        }

        /// <summary>
        /// The supplier is called and both packed words land in the entry, in the documented
        /// halves: X low / B high, A low / L high.
        /// </summary>
        [Test]
        public void Supplier_fills_both_packed_words_in_the_documented_halves()
        {
            MpmAccessTrace t = ArmedTrace();

            // Deliberately distinct values so a swapped half cannot pass.
            const ushort x = 0x1111;
            const ushort b = 0x2222;
            const ushort a = 0x3333;
            const ushort l = 0x4444;

            t.Nd100RegsSource = delegate (out uint xb, out uint al)
            {
                xb = (uint)x | ((uint)b << 16);
                al = (uint)a | ((uint)l << 16);
            };

            t.Record(true, Base + 0x20, 0xCD, 1, 0x1234, MpmAccessTrace.SpaceData);

            MpmAccessTrace.Entry[] rows = t.Snapshot();
            Assert.That(rows.Length, Is.EqualTo(1));
            Assert.That(rows[0].HasNd100Regs, Is.True, "the supplier was attached, so the row must say so");
            Assert.That(rows[0].Nd100XB & 0xFFFF, Is.EqualTo((uint)x), "X belongs in the LOW half of Xb");
            Assert.That((rows[0].Nd100XB >> 16) & 0xFFFF, Is.EqualTo((uint)b), "B belongs in the HIGH half of Xb");
            Assert.That(rows[0].Nd100AL & 0xFFFF, Is.EqualTo((uint)a), "A belongs in the LOW half of Al");
            Assert.That((rows[0].Nd100AL >> 16) & 0xFFFF, Is.EqualTo((uint)l), "L belongs in the HIGH half of Al");
        }

        /// <summary>
        /// A copy loop writes many bytes while Nd100ExecutingPc never changes, so only the
        /// registers can separate them. This reproduces that shape - one executing PC throughout,
        /// a source pointer stepping once per byte - and proves the trace recovers the walk.
        /// The shape is real even though ENT0 turned out not to be an instance of it.
        /// </summary>
        [Test]
        public void A_copy_loop_at_one_pc_is_separable_only_by_the_registers()
        {
            MpmAccessTrace t = ArmedTrace();

            // C# has no octal literal, so these are decimal with the octal in the comment -
            // the radix that matters here is the one SINTRAN quotes.
            ushort src = 512;             // 0o1000, the "source buffer" the loop reads from
            const uint loopPc = 4802;     // 0o11302, an arbitrary loop address for the shape

            t.Nd100RegsSource = delegate (out uint xb, out uint al)
            {
                xb = (uint)src;   // X = the stepping source pointer, B unused
                al = 0u;
            };

            for (uint i = 0; i < 8; i++)
            {
                t.Record(true, Base + 0x40 + i, 0xE0 + i, 1, loopPc, MpmAccessTrace.SpaceData);
                src++;
            }

            MpmAccessTrace.Entry[] rows = t.Snapshot();
            Assert.That(rows.Length, Is.EqualTo(8));

            // The pc cannot tell the eight writes apart...
            for (int i = 0; i < rows.Length; i++)
            {
                Assert.That(rows[i].Nd100ExecutingPc, Is.EqualTo(loopPc),
                    "every write in a copy loop carries the same executing PC - which is exactly "
                    + "why that field cannot name the source of any individual byte");
            }

            // ...but the recorded source pointer walks, one per byte, and that IS the answer.
            for (int i = 0; i < rows.Length; i++)
            {
                Assert.That(rows[i].Nd100XB & 0xFFFF, Is.EqualTo((uint)(512 + i)),   // 0o1000 + i
                    "the source pointer must be recoverable per byte from the register snapshot");
            }
        }

        /// <summary>
        /// With no writer supplier, every row reports <c>unattributed</c> - never a guess at the
        /// CPU. This is the whole point of the field.
        /// </summary>
        [Test]
        public void No_writer_supplier_means_unattributed_not_cpu()
        {
            MpmAccessTrace t = ArmedTrace();

            t.Record(true, Base + 0x10, 0xAB, 1, 0x1234, MpmAccessTrace.SpaceData);

            MpmAccessTrace.Entry[] rows = t.Snapshot();
            Assert.That(rows[0].Writer, Is.EqualTo(MpmAccessTrace.WriterUnattributed));
            Assert.That(MpmAccessTrace.WriterName(rows[0].Writer), Is.EqualTo("unattributed"),
                "an unproven writer must SAY it is unproven - reporting it as the CPU is the "
                + "mistake that attributed 1064 writes to a wait loop with no memory reference");
        }

        /// <summary>
        /// A supplied writer identity reaches the row and prints under its own name.
        /// </summary>
        [Test]
        public void Supplied_writer_identity_is_recorded_and_named()
        {
            MpmAccessTrace t = ArmedTrace();
            byte who = MpmAccessTrace.WriterDeviceDma;
            t.WriterSource = () => who;

            t.Record(true, Base + 0x10, 0xAB, 1, 0x1234, MpmAccessTrace.SpaceData);
            who = MpmAccessTrace.WriterNd500PortB;
            t.Record(true, Base + 0x14, 0xCD, 1, 0x1234, MpmAccessTrace.SpaceData);

            MpmAccessTrace.Entry[] rows = t.Snapshot();
            Assert.That(rows[0].Writer, Is.EqualTo(MpmAccessTrace.WriterDeviceDma));
            Assert.That(rows[1].Writer, Is.EqualTo(MpmAccessTrace.WriterNd500PortB));
            Assert.That(MpmAccessTrace.WriterName(rows[0].Writer), Is.EqualTo("device-dma"));
            Assert.That(MpmAccessTrace.WriterName(rows[1].Writer), Is.EqualTo("nd500-portB"));
        }

        /// <summary>
        /// A filtered-out access must not call the supplier at all. A diagnostic that runs work
        /// on traffic it then discards is how an instrument starts changing the timing of the
        /// thing it measures.
        /// </summary>
        [Test]
        public void An_access_outside_the_window_does_not_call_the_supplier()
        {
            MpmAccessTrace t = ArmedTrace();
            int calls = 0;

            t.Nd100RegsSource = delegate (out uint xb, out uint al)
            {
                calls++;
                xb = 1u;
                al = 1u;
            };

            t.Record(true, Base + 0x9000, 0x11, 1, 0x1234, MpmAccessTrace.SpaceData); // outside
            Assert.That(calls, Is.EqualTo(0), "a filtered access must not pay for a register snapshot");
            Assert.That(t.Snapshot().Length, Is.EqualTo(0));

            t.Record(true, Base + 0x30, 0x22, 1, 0x1234, MpmAccessTrace.SpaceData);   // inside
            Assert.That(calls, Is.EqualTo(1), "an admitted access must snapshot exactly once");
        }
    }
}
