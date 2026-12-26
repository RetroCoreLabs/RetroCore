//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.NorskData.OBCON;
using RetroCore.Machines.Accp.Devices;
using NUnit.Framework;

namespace RetroCore.Machines.Accp.Tests
{
    /// <summary>
    /// The signature matrix and the CPU model class it selects.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Two layers are tested separately, because they can fail for different reasons:
    /// </para>
    /// <para>
    ///  - the pure transpose arithmetic in <see cref="AccpSignatureMatrix"/>, which is fast and exact.
    ///  - the same sequence driven through the real firmware, which proves the arithmetic matches what the ROM actually does.
    /// </para>
    /// </remarks>
    [TestFixture]
    public sealed class AccpSignatureMatrixTests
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

        private const int Budget = 40_000_000;

        /// <summary>
        /// Runs the machine to the instruction budget, or until it stops advancing.
        /// </summary>
        /// <param name="machine">
        /// The machine to run.
        /// </param>
        /// <returns>
        /// The number of instructions executed.
        /// </returns>
        private static long RunToBudget(AccpMachine machine)
        {
            long total = 0;
            while (total < Budget)
            {
                long ran = machine.Run(256 * 1024);
                if (ran == 0) break;
                total += ran;
            }
            return total;
        }

        /// <summary>
        /// Applies the firmware's own transpose to a read sequence, so a test can check
        /// the inverse without trusting the code under test.
        /// </summary>
        /// <param name="reads">
        /// The sixteen words the command port returns, in read order.
        /// </param>
        /// <returns>
        /// The sixteen matrix words the firmware would build.
        /// </returns>
        /// <remarks>
        /// This is the transpose exactly as carved at firmware <c>0x7D7E</c> and
        /// <c>0x7DA2</c>: <c>matrix[bit] bit w = read[w] bit bit</c>. It is written out
        /// again here on purpose - reusing the production helper would make the test
        /// agree with itself rather than with the firmware.
        /// </remarks>
        private static ushort[] Transpose(ushort[] reads)
        {
            ushort[] matrix = new ushort[AccpSignatureMatrix.WordCount];
            for (int bit = 0; bit < AccpSignatureMatrix.WordCount; bit++)
            {
                ushort value = 0;
                for (int w = 0; w < AccpSignatureMatrix.WordCount; w++)
                {
                    if (((reads[w] >> bit) & 1) != 0)
                        value |= (ushort)(1 << w);
                }
                matrix[bit] = value;
            }
            return matrix;
        }

        /// <summary>
        /// The computed reads, put through the firmware's transpose, must produce the
        /// matrix that was asked for.
        /// </summary>
        [Test]
        public void ReadsForMatrix_RoundTripsThroughTheFirmwareTranspose()
        {
            ushort[] wanted = new ushort[AccpSignatureMatrix.WordCount];
            // A deliberately irregular pattern - an all-zero or all-ones matrix would
            // round-trip even if the bit indices were swapped.
            wanted[0] = 0x0001;
            wanted[2] = 0x7F55;
            wanted[3] = 0x7F55;
            wanted[6] = 0x1234;
            wanted[9] = 0xFFFF;
            wanted[15] = 0x8000;

            ushort[] reads = AccpSignatureMatrix.ReadsForMatrix(wanted);
            ushort[] got = Transpose(reads);

            for (int i = 0; i < AccpSignatureMatrix.WordCount; i++)
                Assert.That(got[i], Is.EqualTo(wanted[i]), $"matrix word {i}");
        }

        /// <summary>
        /// Each class sequence must satisfy the conditions the firmware's chain at
        /// 0x110A tests.
        /// </summary>
        /// <param name="cpuClass">
        /// The class to build a sequence for.
        /// </param>
        /// <remarks>
        /// Class 1 needs words 3, 6 and 2 all equal to the sentinel; class 2 needs word
        /// 3 equal and the other two different; class 3 needs all three different.
        /// </remarks>
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void ReadsForCpuClass_SatisfiesTheFirmwareConditions(int cpuClass)
        {
            // The class chain reads the matrix after BOTH passes, so the test has to model
            // both - transpose, then the phase-4 rewrite.
            ushort[] matrix = Transpose(AccpSignatureMatrix.ReadsForCpuClass(cpuClass));
            for (int i = 0; i < AccpSignatureMatrix.WordCount; i++)
                matrix[i] = AccpSignatureMatrix.Phase4Forward(matrix[i]);

            ushort w3 = matrix[AccpSignatureMatrix.ClassSelectorWord];
            ushort w6 = matrix[AccpSignatureMatrix.SecondaryWordA];
            ushort w2 = matrix[AccpSignatureMatrix.SecondaryWordB];

            const ushort S = AccpSignatureMatrix.AbsentSentinel;

            if (cpuClass == 1)
            {
                Assert.That(w3, Is.EqualTo(S), "class 1 needs word 3 = sentinel");
                Assert.That(w6, Is.EqualTo(S), "class 1 needs word 6 = sentinel");
                Assert.That(w2, Is.EqualTo(S), "class 1 needs word 2 = sentinel");
            }
            else if (cpuClass == 2)
            {
                Assert.That(w3, Is.EqualTo(S), "class 2 needs word 3 = sentinel");
                Assert.That(w6, Is.Not.EqualTo(S), "class 2 needs word 6 != sentinel");
                Assert.That(w2, Is.Not.EqualTo(S), "class 2 needs word 2 != sentinel");
            }
            else
            {
                Assert.That(w3, Is.Not.EqualTo(S), "class 3 needs word 3 != sentinel");
                Assert.That(w6, Is.Not.EqualTo(S), "class 3 needs word 6 != sentinel");
                Assert.That(w2, Is.Not.EqualTo(S), "class 3 needs word 2 != sentinel");
            }
        }

        /// <summary>
        /// Phase 4 must reproduce the value the real firmware produced.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This is the anchor for the whole phase-4 model. A class-2 sequence built to make
        /// phase 3 yield <c>0x7F55</c> in word 3 was run through the actual ROM, and the
        /// matrix came back holding <c>0x7A59</c>. If <see cref="AccpSignatureMatrix.Phase4Forward"/>
        /// stops agreeing with that, the model has drifted from the machine.
        /// </para>
        /// <para>
        /// Zero must also map to zero, which is what lets the untouched matrix words stay
        /// "not the sentinel" for classes 2 and 3.
        /// </para>
        /// </remarks>
        [Test]
        public void Phase4Forward_MatchesTheValueTheFirmwareProduced()
        {
            Assert.That(AccpSignatureMatrix.Phase4Forward(0x7F55), Is.EqualTo(0x7A59),
                        "measured on the real ROM: phase 3 word 0x7F55 becomes 0x7A59");
            Assert.That(AccpSignatureMatrix.Phase4Forward(0x0000), Is.EqualTo(0x0000),
                        "an all-zero matrix must survive phase 4 unchanged");
        }

        /// <summary>
        /// The phase-4 inverse must round-trip through the forward model.
        /// </summary>
        /// <remarks>
        /// Every value phase 4 can actually produce must be reachable. Bits 7 and 15 are
        /// dropped by phase 4, so only outputs without those bits are required to
        /// round-trip - which is why the sweep skips the rest rather than asserting on
        /// values the hardware cannot emit.
        /// </remarks>
        [Test]
        public void Phase4Inverse_RoundTripsForEveryProducibleValue()
        {
            int checkedCount = 0;
            for (int wanted = 0; wanted <= 0xFFFF; wanted++)
            {
                // Phase 4 never sets bit 7 or bit 15, so these are not producible.
                if ((wanted & 0x8080) != 0) continue;

                ushort back = AccpSignatureMatrix.Phase4Forward(
                    AccpSignatureMatrix.Phase4Inverse((ushort)wanted));
                Assert.That(back, Is.EqualTo((ushort)wanted), $"round trip for 0x{wanted:X4}");
                checkedCount++;
            }

            Assert.That(checkedCount, Is.GreaterThan(16000), "the sweep must actually cover the space");
        }

        /// <summary>
        /// The ECO field comes from read word 10, not read word 11.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <c>Cmd1F_ReadEcoLevels</c> extracts the ECO level with
        /// <c>eco(s) = (matrix[s] &gt;&gt; 11) &amp; 0x0F</c>, carved at firmware <c>0x9FB0</c>
        /// (<c>lea 0x114550,A0</c>), <c>0x9FBA</c> (<c>asr #11</c>) and <c>0x9FC0</c>
        /// (<c>and #0x0F</c>), with <c>0x0F</c> printed as <c>00</c> meaning "absent".
        /// </para>
        /// <para>
        /// Older documentation also gave a "through the transpose" form of that formula
        /// which sourced bit 0 of the ECO field from <b>read word 11</b>. That is wrong:
        /// phase 4 overwrites matrix bit 11 with bit 10 before the field is read, so bit 0
        /// of the ECO value comes from <b>read word 10</b>. Bits 1-3 come from read words
        /// 12, 13 and 14 and pass through phase 4 untouched.
        /// </para>
        /// <para>
        /// This test does not check the model against itself. It feeds an arbitrary
        /// sequence to the real ROM, lets the firmware build the matrix, reads the matrix
        /// back out of machine memory, and compares the ECO field the firmware would print
        /// against both candidate formulas. The <c>read[11]</c> form is asserted to FAIL for
        /// at least one selector, so a regression that reinstates it cannot pass quietly.
        /// </para>
        /// </remarks>
        [Test]
        public void EcoField_ComesFromReadWord10_NotReadWord11()
        {
            // Arbitrary, irregular, and NOT derived from any desired matrix - the point is
            // to let the firmware do whatever it does and then check the arithmetic.
            ushort[] reads = new ushort[AccpSignatureMatrix.WordCount]
            {
                0x0000, 0xFFFF, 0x1234, 0x8001,
                0x0F0F, 0xA5A5, 0x5A5A, 0x00FF,
                0xF00F, 0x0FF0, 0xC3C3, 0x3C3C,
                0x9669, 0x6996, 0xDEAD, 0xBEEF
            };

            AccpMachineConfig config = new AccpMachineConfig();
            config.SignatureMatrixReads = reads;

            AccpMachine machine = new AccpMachine(config);
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 2;
            peer.ReplyContent = new byte[] { 0x00, 0x08 };
            peer.Attach(machine);

            RunToBudget(machine);

            int mismatchesForWord10 = 0;
            int mismatchesForWord11 = 0;

            for (int s = 0; s < AccpSignatureMatrix.WordCount; s++)
            {
                ushort finalWord = machine.ReadWordBE((uint)(0x00114550 + s * 2));
                int ecoActual = (finalWord >> 11) & 0x0F;

                // Bits 1-3 are common to both candidates; only bit 0 differs.
                int common = (((reads[12] >> s) & 1) << 1)
                           | (((reads[13] >> s) & 1) << 2)
                           | (((reads[14] >> s) & 1) << 3);

                int ecoFromWord10 = ((reads[10] >> s) & 1) | common;
                int ecoFromWord11 = ((reads[11] >> s) & 1) | common;

                if (ecoActual != ecoFromWord10) mismatchesForWord10++;
                if (ecoActual != ecoFromWord11) mismatchesForWord11++;

                TestContext.Out.WriteLine(
                    $"s={s,2} matrix=0x{finalWord:X4} eco={ecoActual:X1} " +
                    $"fromRead10={ecoFromWord10:X1} fromRead11={ecoFromWord11:X1}");
            }

            Assert.That(mismatchesForWord10, Is.EqualTo(0),
                        "eco bit 0 must come from read word 10 - phase 4 copies bit 10 into bit 11");

            // Guard against a vacuous pass: the two formulas must actually differ on this
            // input, otherwise the test proves nothing about which one is right.
            Assert.That(mismatchesForWord11, Is.GreaterThan(0),
                        "the read[11] form must be observably WRONG, or this test is vacuous");
        }

        /// <summary>
        /// The command port must serve whole sixteen-word bursts and nothing else.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This is the port's own contract, independent of what the resulting matrix
        /// means. It is what distinguishes "the sequence arrived in order" from "the
        /// sequence arrived mis-phased", which is the failure that produced matrix word 3
        /// = <c>0x3D4C</c> under the earlier reset-on-write design.
        /// </para>
        /// <para>
        /// Measured on this firmware: three complete bursts (48 consumed reads) and three
        /// disarmed dummy reads from <c>0x7BD2</c>, one per call to
        /// <c>CmdPortWithLatchGate</c>. Exact counts are not asserted - they depend on how
        /// far the boot gets - but the invariants below hold regardless.
        /// </para>
        /// </remarks>
        [Test]
        public void SignaturePort_ServesWholeBurstsOnly()
        {
            AccpMachineConfig config = new AccpMachineConfig();
            config.SignatureMatrixReads = AccpSignatureMatrix.ReadsForCpuClass(2);

            AccpMachine machine = new AccpMachine(config);
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 2;
            peer.ReplyContent = new byte[] { 0x00, 0x05 };
            peer.Attach(machine);

            RunToBudget(machine);

            AccpSignatureReadPort? port = machine.SignaturePort;
            Assert.That(port, Is.Not.Null, "the config sequence must reach the machine");

            TestContext.Out.WriteLine($"total word reads  = {port!.TotalWordReads}");
            TestContext.Out.WriteLine($"bursts armed      = {port.BurstsArmed}");
            TestContext.Out.WriteLine($"idle reads served = {port.IdleReadsServed}");
            TestContext.Out.WriteLine($"mid-burst writes  = {port.MidBurstWritesIgnored}");

            // The builder is the only consumer, and it always takes exactly sixteen.
            Assert.That(port.TotalWordReads % AccpSignatureMatrix.WordCount, Is.EqualTo(0),
                        "every consumed read must belong to a complete sixteen-word burst");

            // The transpose must actually have run at least once, or this proves nothing.
            Assert.That(port.TotalWordReads, Is.GreaterThan(0),
                        "the builder burst must have run");

            // An arm that is never followed by a full burst would silently truncate one.
            long completedBursts = port.TotalWordReads / AccpSignatureMatrix.WordCount;
            Assert.That(port.BurstsArmed, Is.GreaterThanOrEqualTo(completedBursts),
                        "each completed burst needs an arming write");
        }

        /// <summary>
        /// Driven through the real firmware, a class-2 sequence must make the firmware
        /// record class 2 and accept an ND-5500.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This is the test that proves the transpose derivation is right rather than
        /// merely self-consistent. ND-5500 is chosen deliberately: it is accepted ONLY in
        /// class 2, and unlike ND-5800 it is never written as a default anywhere, so the
        /// console can only report it if the reply was consumed AND the class came out as
        /// intended.
        /// </para>
        /// <para>
        /// Model digit 5 gives <c>0x5000 | (5 &lt;&lt; 8)</c> = <c>0x5500</c>, matched at
        /// firmware <c>0x119A</c>.
        /// </para>
        /// <para>
        /// A constant cannot substitute for the sequence: with every read equal the
        /// transpose can only produce matrix words of <c>0x0000</c> or <c>0xFFFF</c>, never
        /// <c>0x7F55</c>. So a pass here means the ordered sequence genuinely arrived.
        /// </para>
        /// <para>
        /// Two firmware stages have to be inverted to get here, not one:
        /// <see cref="AccpSignatureMatrix.ReadsForMatrix"/> undoes the transpose, and
        /// <see cref="AccpSignatureMatrix.Phase4Inverse"/> undoes the rewrite the builder
        /// applies afterwards at <c>0x7DD0</c>. Getting only the first of those right
        /// produced <c>0x7A59</c> in matrix word 3 instead of <c>0x7F55</c>, and the run
        /// stayed in class 3.
        /// </para>
        /// </remarks>
        [Test]
        public void SignatureSequence_EstablishesClass2AndAcceptsNd5500()
        {
            AccpMachineConfig config = new AccpMachineConfig();
            config.SignatureMatrixReads = AccpSignatureMatrix.ReadsForCpuClass(2);

            AccpMachine machine = new AccpMachine(config);
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 2;
            peer.ReplyContent = new byte[] { 0x00, 0x05 };   // status good, model digit 5
            peer.Attach(machine);

            RunToBudget(machine);

            string console = machine.ConsoleText;

            // Distinguishes "the port never served" from "the port served but the
            // builder routine at 0x7D26 never ran". If the matrix is all zeros the
            // transpose never happened at all.
            TestContext.Out.WriteLine("--- matrix at 0x00114550 ---");
            for (uint off = 0; off <= 0x1E; off += 2)
                TestContext.Out.WriteLine($"  word {off / 2,2} (+0x{off:X2}) = 0x{machine.ReadWordBE(0x00114550u + off):X4}");
            TestContext.Out.WriteLine($"expected word 3 = 0x{AccpSignatureMatrix.AbsentSentinel:X4}");

            AccpSignatureReadPort? port = machine.SignaturePort;
            if (port != null)
            {
                TestContext.Out.WriteLine($"port total word reads    = {port.TotalWordReads}");
                TestContext.Out.WriteLine($"port bursts armed        = {port.BurstsArmed}");
                TestContext.Out.WriteLine($"port idle reads served   = {port.IdleReadsServed}");
                TestContext.Out.WriteLine($"port mid-burst writes    = {port.MidBurstWritesIgnored}");
                TestContext.Out.WriteLine($"port read index now      = {port.ReadIndex}");

                // Every burst consumes exactly sixteen entries, so a total that is not a
                // multiple of sixteen means one was cut short.
                Assert.That(port.TotalWordReads % AccpSignatureMatrix.WordCount, Is.EqualTo(0),
                            "every armed burst must consume exactly sixteen entries");
            }
            else
            {
                TestContext.Out.WriteLine("NO SIGNATURE PORT - the config sequence never reached the machine");
            }

            TestContext.Out.WriteLine($"0x1131F6 class = 0x{machine.ReadWordBE(0x001131F6):X4}");
            TestContext.Out.WriteLine($"0x1131F8 model = 0x{machine.ReadWordBE(0x001131F8):X4}");
            TestContext.Out.WriteLine($"0x1131FA valid = 0x{machine.ReadWordBE(0x001131FA):X4}");
            TestContext.Out.WriteLine(console);

            Assert.That(console, Does.Contain("CPU model: ND-5500"),
                        "a class-2 signature plus model digit 5 must report ND-5500");
            Assert.That(console, Does.Not.Contain("has incorrect CPU model setting"),
                        "ND-5500 is inside class 2 and must be accepted");
        }

        /// <summary>
        /// ND-5600 must be REFUSED even in class 2, because this EPROM revision has no
        /// comparison for it.
        /// </summary>
        /// <remarks>
        /// <para>
        /// ND-60230-5-EN Function 156a WRSYSINFO lists ND-5600 under CPU type 2, but the
        /// firmware's class-2 chain makes exactly three comparisons - <c>0x1194</c>
        /// <c>0x5400</c>, <c>0x119A</c> <c>0x5500</c>, <c>0x11A0</c> <c>0x5700</c> - and
        /// there is no <c>0x5600</c> test. This test pins that divergence so nobody
        /// "corrects" the class table to match the manual.
        /// </para>
        /// <para>
        /// The class assertion below is load-bearing, not decoration. Class 3 also refuses
        /// <c>0x5600</c>, so without proving the run reached class 2 this test would pass
        /// vacuously - which is exactly what it did while the class could not be set.
        /// </para>
        /// <para>
        /// Note the class is stored with <c>move.b</c> at <c>0x1184</c>, so the byte at
        /// <c>0x001131F6</c> is the class and reading a word there yields <c>0x02xx</c>.
        /// </para>
        /// </remarks>
        [Test]
        public void Nd5600_IsRefusedInClass2_DivergingFromWrsysinfo()
        {
            AccpMachineConfig config = new AccpMachineConfig();
            config.SignatureMatrixReads = AccpSignatureMatrix.ReadsForCpuClass(2);

            AccpMachine machine = new AccpMachine(config);
            AccpMfBusControllerPeer peer = new AccpMfBusControllerPeer();
            peer.StationNumber = 2;
            peer.ReplyContent = new byte[] { 0x00, 0x06 };   // digit 6 -> 0x5600
            peer.Attach(machine);

            RunToBudget(machine);

            // Prove we are actually in class 2 first - see the remarks. The class is a
            // BYTE, so compare the high byte of the word at 0x001131F6.
            Assert.That(machine.ReadWordBE(0x001131F6) >> 8, Is.EqualTo(2),
                        "the run must reach class 2, or the refusal below proves nothing");

            Assert.That(machine.ConsoleText, Does.Contain("has incorrect CPU model setting"),
                        "the firmware has no 0x5600 comparison, so ND-5600 must be refused");
        }
    }
}
