//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Microcode.ND5000UC;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Locks in the AFLAG composer's handling of ATRAP and FATAL - in particular that an
    /// unknown bit position stays unknown rather than being guessed.
    /// </summary>
    /// <remarks>
    /// The BM05/BM06 cause experiment needs ATRAP and FATAL separately representable. It does
    /// NOT need their AFLAG positions guessed, and these tests exist to make the difference
    /// enforceable rather than a matter of discipline.
    /// </remarks>
    [TestFixture]
    public class AflagComposerTests
    {
        /// <summary>
        /// ATRAP defaults to AFLAG bit 5, and FATAL defaults to not-modelled - each for its own
        /// reason, both from the 2026-08-04 B30 microword sweep.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This test REPLACED one asserting that BOTH defaulted to not-modelled. That was right
        /// while the positions were unknown and is wrong now: <c>ATRAP_CHK1</c> @0o16601 tests
        /// <c>BM05</c> on the AFLAG word and branches to <c>TRAP_ATRP1</c> @0o16614, so ATRAP IS
        /// bit 5. Leaving it unassigned would now hide a signal the microcode demonstrably reads.
        /// </para>
        /// <para>
        /// FATAL stays unassigned, and that is a POSITIVE finding rather than a gap: no
        /// <c>AND A,BMnn B,SC13</c> microword's branch reaches <c>TRAP_FATAL</c> @0o12575 at all.
        /// FATAL travels as a trap-WORD value classified by <c>TRAP_ACCP</c> @0o13313, so giving
        /// it an AFLAG bit would invent a hardware path that does not exist.
        /// </para>
        /// </remarks>
        [Test]
        public void AtrapDefaultsToBit5_AndFatalStaysNotModelled()
        {
            AccessModule access = new AccessModule();

            Assert.Multiple(() =>
            {
                Assert.That(access.AflagAtrapBit, Is.EqualTo(AccessModule.AsyncTrapBit),
                    "ATRAP is AFLAG bit 5 - the SAME bit as the async-trap indication, not a "
                    + "separate position (ATRAP_CHK1 @0o16601 -> TRAP_ATRP1 @0o16614)");
                Assert.That(access.AflagAtrapBit, Is.EqualTo(5),
                    "and that bit is 5");
                Assert.That(access.AflagFatalBit, Is.EqualTo(AccessModule.BitNotModelled),
                    "FATAL must stay not-modelled - it is a trap-WORD payload, not a flag");
            });

            access.Atrap = 1;
            Assert.That(access.ReadAflag(), Is.EqualTo(1u << 5),
                "a raised ATRAP must now be visible to the microcode at bit 5");

            access.Atrap = 0;
            access.Fatal = 1;
            Assert.That(access.ReadAflag(), Is.EqualTo(0u),
                "NEGATIVE: FATAL must contribute NOTHING to AFLAG. If this ever fails, someone "
                + "has given FATAL a bit position and invented a signal path the hardware "
                + "does not have");
        }

        /// <summary>
        /// NEGATIVE / anti-double-count: ATRAP and the async-trap indication share bit 5, so
        /// raising both must still yield exactly one bit - not a doubled or shifted value.
        /// </summary>
        /// <remarks>
        /// Worth pinning because <see cref="AccessModule.Atrap"/> and
        /// <see cref="AccessModule.AsyncTrapPending"/> are separate fields that OR into the SAME
        /// position. A future change that gave either its own bit would break the microcode's
        /// dispatch while every individual test above still passed.
        /// </remarks>
        [Test]
        public void AtrapAndAsyncTrapPending_ShareBit5_WithoutDoubleCounting()
        {
            AccessModule access = new AccessModule();
            access.Atrap = 1;
            access.AsyncTrapPending = 1;

            Assert.That(access.ReadAflag(), Is.EqualTo(1u << 5),
                "both signals name the same hardware line and must land on bit 5 exactly once");
        }

        /// <summary>
        /// Once a position IS assigned from evidence, the signal must appear at exactly that
        /// bit and nowhere else.
        /// </summary>
        [Test]
        public void Atrap_And_Fatal_WithAssignedPositions_AppearAtExactlyThoseBits()
        {
            AccessModule access = new AccessModule();
            access.AflagAtrapBit = 13;
            access.AflagFatalBit = 14;

            access.Atrap = 1;
            Assert.That(access.ReadAflag(), Is.EqualTo(1u << 13), "ATRAP only, at bit 13");

            access.Atrap = 0;
            access.Fatal = 1;
            Assert.That(access.ReadAflag(), Is.EqualTo(1u << 14), "FATAL only, at bit 14");
        }

        /// <summary>
        /// The firmware's MREG-upper literals must decode to the signal set the ACCP-init
        /// agent enumerated from the image.
        /// </summary>
        /// <param name="mregUpper">MREG-upper byte as written by the firmware.</param>
        /// <param name="expectedAobf">Expected AOBF.</param>
        /// <param name="expectedAtrap">Expected ATRAP.</param>
        /// <param name="expectedFatal">Expected FATAL.</param>
        [TestCase(0xF0, 1, 1, 1, TestName = "Mreg_0xF0_IrqPaths_SetsAobfAtrapAndFatal")]
        [TestCase(0xD8, 1, 1, 0, TestName = "Mreg_0xD8_KickShape_SetsAobfAndAtrapNotFatal")]
        [TestCase(0xD0, 1, 1, 0, TestName = "Mreg_0xD0_SetsAobfAndAtrapNotFatal")]
        [TestCase(0x00, 0, 0, 0, TestName = "Mreg_0x00_ClearsEverything")]
        [TestCase(0x20, 0, 0, 1, TestName = "Mreg_0x20_ConsoleBackDoor_FatalWithoutAtrap")]
        [TestCase(0x10, 0, 1, 0, TestName = "Mreg_0x10_ConsoleBackDoor_AtrapWithoutFatal")]
        public void WriteModeRegisterUpper_DecodesTheImageLiterals(
            int mregUpper, int expectedAobf, int expectedAtrap, int expectedFatal)
        {
            AccessModule access = new AccessModule();
            access.WriteModeRegisterUpper((byte)mregUpper);

            Assert.That(access.AobFull, Is.EqualTo(expectedAobf), "AOBF");
            Assert.That(access.Atrap, Is.EqualTo(expectedAtrap), "ATRAP");
            Assert.That(access.Fatal, Is.EqualTo(expectedFatal), "FATAL");
        }

        /// <summary>
        /// Reproduces the artefact the ACCP-init agent warned about: under the NARROW
        /// auto-clear reading, reading AOB after a 0xF0 delivery manufactures the exact
        /// phase-3 stimulus (FATAL set, ATRAP clear) with no operator involvement.
        /// </summary>
        /// <remarks>
        /// This test asserts the artefact EXISTS. It is not a bug to be fixed here - it is the
        /// consequence of an unresolved conflict in ND-05.020.01, and the reason the cause
        /// experiment must be run under both readings and compared. If someone later settles
        /// the conflict on the wide reading, this test should be updated with that evidence,
        /// not deleted.
        /// </remarks>
        [Test]
        public void NarrowAutoClear_AfterFatalDelivery_ManufacturesThePhase3Stimulus()
        {
            AccessModule access = new AccessModule();
            Assert.That(access.AobReadClearsWide, Is.False, "NARROW must be the default");

            access.WriteModeRegisterUpper(0xF0);
            Assert.That(access.Atrap, Is.EqualTo(1));
            Assert.That(access.Fatal, Is.EqualTo(1));

            access.ReadAob();

            Assert.That(access.Atrap, Is.EqualTo(0), "narrow read clears ATRAP");
            Assert.That(access.Fatal, Is.EqualTo(1),
                "narrow read leaves FATAL standing - this IS the phase-3 stimulus, self-inflicted");
        }

        /// <summary>
        /// Under the WIDE reading the same sequence leaves no window, so no artefact.
        /// </summary>
        [Test]
        public void WideAutoClear_AfterFatalDelivery_LeavesNoFatalWindow()
        {
            AccessModule access = new AccessModule();
            access.AobReadClearsWide = true;

            access.WriteModeRegisterUpper(0xF0);
            access.ReadAob();

            Assert.That(access.Atrap, Is.EqualTo(0), "wide read clears ATRAP");
            Assert.That(access.Fatal, Is.EqualTo(0), "wide read clears FATAL too - no window");
        }
    }
}
