//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Configuration; using RetroCore.CPU.ND500.Configuration;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.Buses.NDBus;
using NUnit.Framework;

namespace RetroCore.Buses.NDBus.Tests.ControllerOctobus
{
    /// <summary>
    /// The X5ACT doorbell self-discovery sniff and the two configuration keys that tune it, checked
    /// against what the real ND-5800 B30 microcode actually does.
    /// </summary>
    /// <remarks>
    /// <para><b>The microcode facts these tests are anchored to</b></para>
    /// All from the byte-verified reference
    /// <c>docs\ND5000-ND100-MESSAGE-PROCESSING-REFERENCE-2026-08-23.md</c>, which grades each of
    /// these [V] against the real microwords:
    ///  - The per-CPU extension block is <c>ext = header + SAMSON_CPU*256</c>.
    ///  - <c>X5CPU</c> is halfword index 4, byte offset <c>+0x08</c>.
    ///  - <c>X5ACT</c> is halfword index 5, byte offset <c>+0x0A</c> - confirmed by microword
    ///    <c>0o24716</c>, whose raw ADACT overlay is <c>ORCON=0x0A</c>, and polled by the IDLE loop
    ///    at <c>0o24702</c>.
    ///  - <c>X5PRO</c> is halfword index 6, byte offset <c>+0x0C</c> - written by <c>PRNOWR</c> at
    ///    <c>0o025420-21</c>.
    ///  - Doorbell polarity: <c>XMSINIT</c> initialises X5ACT to <c>-1</c>. NON-ZERO means nothing
    ///    pending, ZERO means work pending. SINTRAN wakes an idle CPU with a single
    ///    <c>X5ACT := 0</c> (<c>ACT51</c>, one <c>STZTX</c>) and sends no kick at all.
    ///  - <b>The microcode re-arms X5ACT by writing 1, NOT -1</b> - microword <c>0o24722</c>'s
    ///    literal 1, at <c>IDLE_2</c>, and it re-arms BEFORE consuming the message.
    /// </remarks>
    [TestFixture]
    [Category("ND5000")]
    public class OctobusDoorbellSniffConfigTests
    {
        // A window big enough to hold a plausible header + extension block, at the conventional
        // 5MPM base. The sniff sanity-checks that the whole ext block lies inside the window.
        private const uint MpmStart = 0x00420000;
        private const uint MpmSize = 0x00010000;

        // Geometry the sniff must accept: ext = header + cpu*256, X5ACT = ext + 0x0A.
        private const int CpuNumber = 1;
        private const uint Header = MpmStart + 0x1000;
        private const uint ExtBlock = Header + CpuNumber * 256;
        private const uint X5actAddress = ExtBlock + 0x0A;

        private static OctobusND5000Station NewStation(out RAM ram)
        {
            ram = new RAM(MpmStart, MpmSize, "doorbell-sniff-test-mpm");
            var station = new OctobusND5000Station();
            station.AttachSharedMemory(ram, MpmStart, MpmSize);
            return station;
        }

        /// <summary>
        /// Fill X5CPU and X5PRO so the extension block looks XMSINIT-initialised rather than blank.
        /// </summary>
        /// <remarks>
        /// Written through the station's own <c>WriteNd100Word</c> rather than poking the RAM, so
        /// the seed uses exactly the big-endian halfword layout that <c>ReadNd100Word</c> - the
        /// call the require-init check actually makes - reads back. Writing the bytes by hand would
        /// risk a test that passes against the wrong byte order.
        /// </remarks>
        private static void MarkExtBlockInitialised(OctobusND5000Station station)
        {
            // X5CPU at ext+0x08 = MPACTIVE(1); X5PRO at ext+0x0C = -1 (idle). Both non-zero, which
            // is what the require-init check is actually testing for.
            station.WriteNd100Word(ExtBlock + 0x08, 0x0001);
            station.WriteNd100Word(ExtBlock + 0x0C, 0xFFFF);
        }

        // ─────────────────────────────────────────────────────────────────────────
        // POSITIVE: the discovery path works on the transition the microcode produces
        // ─────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// The first doorbell after XMSINIT is a -1 to 0 transition, and the sniff latches the
        /// mailbox geometry from it.
        /// </summary>
        [Test]
        public void MinusOneToZero_SelfDiscoversTheMailbox()
        {
            OctobusND5000Station station = NewStation(out RAM ram);
            Assert.That(station.ExtBlockBase, Is.EqualTo(0u), "nothing discovered before the write");

            station.OnMpmActivationWrite(X5actAddress, wasMinusOne: true);

            Assert.That(station.ExtBlockBase, Is.EqualTo(ExtBlock),
                "X5ACT is ext+0x0A, so ext must be recovered as the write address minus 10");
            Assert.That(station.MailboxHeaderBase, Is.EqualTo(Header),
                "the header sits CPU*256 bytes below the extension block");
        }

        // ─────────────────────────────────────────────────────────────────────────
        // NEGATIVE: things that must NOT latch
        // ─────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// A write that was not preceded by -1 is not an X5ACT signature and must not self-discover.
        /// </summary>
        /// <remarks>
        /// This is the case the microcode creates for EVERY doorbell after the first: IDLE_2 re-arms
        /// X5ACT to 1, so the steady-state ring is 1 to 0, not -1 to 0. Latching on it would accept
        /// any zero-write in the window as a mailbox.
        /// </remarks>
        [Test]
        public void NotPrecededByMinusOne_DoesNotSelfDiscover()
        {
            OctobusND5000Station station = NewStation(out RAM ram);

            station.OnMpmActivationWrite(X5actAddress, wasMinusOne: false);

            Assert.That(station.ExtBlockBase, Is.EqualTo(0u),
                "only the -1 to 0 transition is an X5ACT signature in the fallback path");
        }

        /// <summary>
        /// A -1 to 0 write whose implied geometry falls outside the shared-memory window is rejected.
        /// </summary>
        [Test]
        public void ImplausibleGeometry_IsRejected()
        {
            OctobusND5000Station station = NewStation(out RAM ram);

            // Just above the window start: ext would be below it, so the header cannot fit.
            station.OnMpmActivationWrite(MpmStart + 2, wasMinusOne: true);

            Assert.That(station.ExtBlockBase, Is.EqualTo(0u),
                "a candidate whose header would sit outside the window is not a mailbox");
        }

        // ─────────────────────────────────────────────────────────────────────────
        // octobus_sniff_require_init
        // ─────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// With require-init on, an all-zero extension block is refused: XMSINIT would have set
        /// X5CPU and X5PRO, so a blank block is an isolated cell rather than the real mailbox.
        /// </summary>
        [Test]
        public void RequireInit_RejectsAnUninitialisedExtBlock()
        {
            OctobusND5000Station station = NewStation(out RAM ram);
            Assert.That(station.SetConfigValue("octobus_sniff_require_init", "on"), Is.True);

            // RAM is zero-filled, so X5CPU and X5PRO are both 0 - not XMSINIT-initialised.
            station.OnMpmActivationWrite(X5actAddress, wasMinusOne: true);

            Assert.That(station.ExtBlockBase, Is.EqualTo(0u),
                "an all-zero ext block must be refused while require-init is on");
        }

        /// <summary>
        /// The positive control for the test above: the same write, with X5CPU and X5PRO set as
        /// XMSINIT leaves them, is accepted.
        /// </summary>
        /// <remarks>
        /// Without this control the rejection test proves nothing - a sniff that refuses everything
        /// would pass it. Two inputs that differ only in the thing under test must reach two
        /// different outcomes, or the check never discriminated.
        /// </remarks>
        [Test]
        public void RequireInit_AcceptsAnInitialisedExtBlock()
        {
            OctobusND5000Station station = NewStation(out RAM ram);
            Assert.That(station.SetConfigValue("octobus_sniff_require_init", "on"), Is.True);
            MarkExtBlockInitialised(station);

            station.OnMpmActivationWrite(X5actAddress, wasMinusOne: true);

            Assert.That(station.ExtBlockBase, Is.EqualTo(ExtBlock),
                "an XMSINIT-initialised block must still be accepted - otherwise require-init "
                + "rejects everything and the machine simply never latches");
        }

        /// <summary>
        /// Require-init is OFF by default, so the blank block that the test above refuses is
        /// accepted out of the box.
        /// </summary>
        [Test]
        public void RequireInit_IsOffByDefault()
        {
            OctobusND5000Station station = NewStation(out RAM ram);

            station.OnMpmActivationWrite(X5actAddress, wasMinusOne: true);

            Assert.That(station.ExtBlockBase, Is.EqualTo(ExtBlock),
                "default behaviour must not change - this setting is opt-in");
        }

        // ─────────────────────────────────────────────────────────────────────────
        // octobus_sniff_repeat
        // ─────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// A repeat threshold of 2 withholds the latch on the first -1 to 0 transition.
        /// </summary>
        /// <remarks>
        /// <para><b>Read this before turning the setting on</b></para>
        /// The microcode re-arms X5ACT to 1, not to -1 (microword <c>0o24722</c>, IDLE_2). So after
        /// XMSINIT the genuine doorbell produces exactly ONE -1 to 0 transition; every ring after
        /// that is 1 to 0 and does not count here. A threshold of 2 or more therefore cannot be
        /// satisfied by the genuine doorbell alone, and the machine will sit looking idle rather
        /// than reporting an error.
        ///
        /// That is why the key defaults to 0 and why the README says to turn it on only to test a
        /// specific mis-latch. This test pins the withholding behaviour so the trade-off stays
        /// visible instead of being rediscovered from a silent hang.
        /// </remarks>
        [Test]
        public void SniffRepeat_TwoWithholdsTheLatchOnASingleTransition()
        {
            OctobusND5000Station station = NewStation(out RAM ram);
            Assert.That(station.SetConfigValue("octobus_sniff_repeat", "2"), Is.True);

            station.OnMpmActivationWrite(X5actAddress, wasMinusOne: true);

            Assert.That(station.ExtBlockBase, Is.EqualTo(0u),
                "one transition is below a threshold of two, so the latch is withheld");
        }

        /// <summary>
        /// The same address reaching the threshold does latch.
        /// </summary>
        [Test]
        public void SniffRepeat_LatchesOnceTheThresholdIsReached()
        {
            OctobusND5000Station station = NewStation(out RAM ram);
            Assert.That(station.SetConfigValue("octobus_sniff_repeat", "2"), Is.True);

            station.OnMpmActivationWrite(X5actAddress, wasMinusOne: true);
            station.OnMpmActivationWrite(X5actAddress, wasMinusOne: true);

            Assert.That(station.ExtBlockBase, Is.EqualTo(ExtBlock),
                "the second transition on the SAME address meets the threshold");
        }

        /// <summary>
        /// The repeat count is per address, so two different one-shot cells never add up to a latch.
        /// </summary>
        /// <remarks>
        /// This is the whole point of the setting: a spurious cell fires once. If the counter were
        /// global, two unrelated one-shots would satisfy a threshold of two and the setting would
        /// make the wrong-cell problem worse rather than better.
        /// </remarks>
        [Test]
        public void SniffRepeat_CountsPerAddress_NotGlobally()
        {
            OctobusND5000Station station = NewStation(out RAM ram);
            Assert.That(station.SetConfigValue("octobus_sniff_repeat", "2"), Is.True);

            station.OnMpmActivationWrite(X5actAddress, wasMinusOne: true);
            station.OnMpmActivationWrite(X5actAddress + 0x100, wasMinusOne: true);

            Assert.That(station.ExtBlockBase, Is.EqualTo(0u),
                "two different addresses at one hit each must not satisfy a threshold of two");
        }

        /// <summary>
        /// A threshold of 0 or 1 means "latch on the first transition", so default behaviour is
        /// unchanged.
        /// </summary>
        [TestCase("0")]
        [TestCase("1")]
        public void SniffRepeat_ZeroOrOne_LatchesImmediately(string threshold)
        {
            OctobusND5000Station station = NewStation(out RAM ram);
            Assert.That(station.SetConfigValue("octobus_sniff_repeat", threshold), Is.True);

            station.OnMpmActivationWrite(X5actAddress, wasMinusOne: true);

            Assert.That(station.ExtBlockBase, Is.EqualTo(ExtBlock),
                "a threshold below two must not change the default latch-on-first behaviour");
        }

        // ─────────────────────────────────────────────────────────────────────────
        // Regression guard on the offsets themselves
        // ─────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// The recovered extension block proves the sniff still uses byte offset 0x0A for X5ACT.
        /// </summary>
        /// <remarks>
        /// Anchored to microword <c>0o24716</c>, whose raw ADACT overlay is <c>ORCON=0x0A</c>. If
        /// someone changes the sniff to use a different displacement this fails, rather than the
        /// machine silently latching a mailbox 2 bytes out and failing much later somewhere else.
        /// </remarks>
        [Test]
        public void X5actDisplacement_IsTenBytes_MatchingMicroword0o24716()
        {
            OctobusND5000Station station = NewStation(out RAM ram);

            station.OnMpmActivationWrite(X5actAddress, wasMinusOne: true);

            Assert.That(X5actAddress - station.ExtBlockBase, Is.EqualTo(0x0Au),
                "X5ACT is halfword index 5 = byte offset 0x0A - see microword 0o24716 ORCON=0x0A");
            Assert.That(station.ExtBlockBase - station.MailboxHeaderBase,
                Is.EqualTo((uint)(CpuNumber * 256)),
                "ext = header + SAMSON_CPU*256 (INIT_ADRP)");
        }
    }
}
