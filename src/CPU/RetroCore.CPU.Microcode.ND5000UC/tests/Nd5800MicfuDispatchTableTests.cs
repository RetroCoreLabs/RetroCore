//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Pins the ND-5800 B30 MICFU dispatch table: which micro-functions the real hardware
    /// implements, and which it routes to <c>MSG_ILLEG</c>.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this test exists</b></para>
    /// The table decides what the CPU does with every mailbox message SINTRAN posts, and our
    /// servicer models 22 micro-functions against it. Six of those are ILLEGAL on this
    /// generation, and four legal arms have no member at all - facts that stay invisible unless
    /// something checks them. Carved 2026-08-30 from the RAW <c>MICRO-5800-B30.DATA</c>
    /// (16 bytes per word, ABS_ADDR = bits 31..16), never a rendered listing.
    ///
    /// <para><b>The calibration, and why it can be trusted</b></para>
    /// <c>MICRO-5800-B30.LABE</c> places <c>MSG_ILLEG</c> at <c>0o15221</c>. The dispatch table is
    /// a consecutive run of arms based at <c>0o15224</c>, indexed by MICFU. FOUR independent
    /// agreements fix that base, and three of them were not used to derive it:
    ///  - arm <c>0o15246</c> targets <c>0o15660</c>, which the LABE names <c>MSG_STARTP0</c>.
    ///  - arm <c>0o15247</c> targets <c>0o15671</c>, which the LABE names <c>MSG_START</c>.
    ///  - arm <c>0o25</c> 3TRACO targets <c>0o15671</c> as well, and the bus reference states
    ///    independently that 3START and 3TRACO share a handler.
    ///  - arm <c>0o44</c> is 3RPREG in <c>N500-SYMBOLS</c>, and the classic table's 0o44 lands on
    ///    a word that is literally a read of the P register.
    ///
    /// <para><b>What a failure here means</b></para>
    /// Not a broken emulator - a broken PREMISE. Several conclusions rest on this table, so if it
    /// changes, re-read those before touching any servicer code.
    /// </remarks>
    [TestFixture]
    public class Nd5800MicfuDispatchTableTests
    {
        /// <summary>
        /// MSG_ILLEG entry address, octal 15221, from MICRO-5800-B30.LABE.
        /// </summary>
        private const int MsgIllegAddress = 6801;

        /// <summary>
        /// Dispatch table base, octal 15224. Index into it with the MICFU code.
        /// </summary>
        private const int DispatchBase = 6804;

        /// <summary>
        /// Path to a file in the test project's <c>MC</c> content folder.
        /// </summary>
        /// <param name="fileName">The bare file name.</param>
        /// <returns>The full path beside the test binaries.</returns>
        private static string ImagePath(string fileName)
        {
            return Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", fileName);
        }

        /// <summary>
        /// Loads the real B30 control-store image.
        /// </summary>
        /// <returns>The loaded control store.</returns>
        private static ControlStore LoadStore()
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(ImagePath("MICRO-5800-B30.DATA"));
            return cs;
        }

        /// <summary>
        /// The jump target of one dispatch arm: ABS_ADDR, bits 31..16 of the 128-bit word.
        /// </summary>
        /// <param name="cs">The loaded B30 control store.</param>
        /// <param name="micfu">The micro-function code indexing the table.</param>
        /// <returns>The arm's absolute jump target.</returns>
        private static int ArmTarget(ControlStore cs, int micfu)
        {
            Microword w = new Microword(cs.Hi[DispatchBase + micfu], cs.Lo[DispatchBase + micfu]);
            return (int)((w.RawLo >> 16) & 0xFFFF);
        }

        /// <summary>
        /// The labelled arms must land exactly on their LABE entry addresses.
        /// </summary>
        /// <remarks>
        /// Asserted FIRST and separately: if the base is wrong, every other assertion in this file
        /// is meaningless, and a table that is merely SHIFTED still yields plausible-looking
        /// targets. That is the failure mode this guards against.
        /// </remarks>
        [Test]
        public void DispatchBase_IsCalibratedByTheLabelledArms()
        {
            ControlStore cs = LoadStore();

            Assert.Multiple(() =>
            {
                Assert.That(ArmTarget(cs, 0x12), Is.EqualTo(0x1BB0),
                    "arm 0o22 STARTP0 must reach MSG_STARTP0 at 0o15660");
                Assert.That(ArmTarget(cs, 0x13), Is.EqualTo(0x1BB9),
                    "arm 0o23 3START must reach MSG_START at 0o15671");
                Assert.That(ArmTarget(cs, 0x15), Is.EqualTo(ArmTarget(cs, 0x13)),
                    "3TRACO 0o25 must share 3START's handler - the bus reference states this independently");
            });
        }

        /// <summary>
        /// 3SWMESS and 3FITRNSF are ILLEGAL on this generation.
        /// </summary>
        /// <remarks>
        /// This is the fact behind the ND5000 divergence warning in the servicer: we SERVICE both,
        /// and real hardware answers 5ERANSWER. It also settles a swapper-path question - because
        /// 3SWMESS is never a MICFU the CPU executes, the MICFU=5 that LNEWSWAP reads out of
        /// SWPINFO is a marker for the ND-100 driver's own routing, not a command to the CPU.
        /// </remarks>
        [Test]
        public void SwapperMessageAndFileTransfer_AreIllegalOnTheB30()
        {
            ControlStore cs = LoadStore();

            Assert.Multiple(() =>
            {
                Assert.That(ArmTarget(cs, 0x05), Is.EqualTo(MsgIllegAddress),
                    "0o5 3SWMESS must route to MSG_ILLEG on the ND-5800");
                Assert.That(ArmTarget(cs, 0x17), Is.EqualTo(MsgIllegAddress),
                    "0o27 3FITRNSF must route to MSG_ILLEG on the ND-5800");
            });
        }

        /// <summary>
        /// STARTP0 is LEGAL here and ILLEGAL on the classic ND-500.
        /// </summary>
        /// <remarks>
        /// This assertion exists to stop a plausible tidy-up: folding the classic and ND-5000
        /// illegal lists into one shared list would flag a legal 5800 function as a fault, trading
        /// a silent wrong answer for a loud one. The divergence check must stay generation-scoped.
        /// </remarks>
        [Test]
        public void StartProcessZero_IsLegalHere_UnlikeTheClassicGeneration()
        {
            ControlStore cs = LoadStore();

            Assert.That(ArmTarget(cs, 0x12), Is.Not.EqualTo(MsgIllegAddress),
                "0o22 STARTP0 is implemented on the ND-5800 even though the classic table rejects it");
        }

        /// <summary>
        /// The full legal set, so a change anywhere in the table is caught.
        /// </summary>
        /// <remarks>
        /// Checking only the codes someone thought to name would miss a drift elsewhere, so every
        /// arm from 0 to 0o47 is asserted either legal or illegal.
        ///
        /// Legal arms with NO <c>N5MicroFunction</c> member today: 0o42 3PRTR, 0o45 3MPCL,
        /// 0o46 33MON, 0o47 3IDLE - hardware functions we do not model.
        /// </remarks>
        [Test]
        public void LegalMicfuSet_MatchesTheCarvedTable()
        {
            ControlStore cs = LoadStore();

            int[] expectedLegal =
            {
                0x01,        // 0o1  3RMICV
                0x08, 0x09,  // 0o10 DMEMRD, 0o11 DMEMWR
                0x0A,        // 0o12 CACHE
                0x0B, 0x0C,  // 0o13 RESIRD, 0o14 RESIWR
                0x12, 0x13,  // 0o22 STARTP0, 0o23 3START
                0x14, 0x15,  // 0o24 3MONCO, 0o25 3TRACO
                0x16,        // 0o26 3WMONCO
                0x18, 0x19,  // 0o30 PHYSRD, 0o31 PHYSWR
                0x1C, 0x1D,  // 0o34 3MONO, 0o35 3WMEP
                0x22,        // 0o42 3PRTR
                0x24, 0x25,  // 0o44 3RPREG, 0o45 3MPCL
                0x26, 0x27   // 0o46 33MON, 0o47 3IDLE
            };

            System.Collections.Generic.HashSet<int> legal =
                new System.Collections.Generic.HashSet<int>(expectedLegal);

            Assert.Multiple(() =>
            {
                for (int micfu = 0; micfu < 0x28; micfu++)
                {
                    bool isLegal = ArmTarget(cs, micfu) != MsgIllegAddress;
                    Assert.That(isLegal, Is.EqualTo(legal.Contains(micfu)),
                        "MICFU 0o" + System.Convert.ToString(micfu, 8)
                        + " legality changed - re-read the carve before trusting anything built on it");
                }
            });
        }
    }
}
