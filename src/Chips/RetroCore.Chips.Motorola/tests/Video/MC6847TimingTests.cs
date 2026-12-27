//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.Motorola.Video.MC6847;

namespace RetroCore.Chips.Motorola.Tests.Video
{
    /// <summary>
    /// The times of the MC6847's sync signals, against figures 7, 8 and 13 of Motorola's data sheet.
    /// </summary>
    /// <remarks>
    /// One call of <c>Tick(1)</c> is one CPU cycle, four clocks of the VDG. A line is 227.5 clocks, so
    /// four fields of 262 lines are a whole number of cycles: 59 605.
    /// </remarks>
    [TestFixture]
    public sealed class MC6847TimingTests
    {
        private const int CyclesInFourFields = 59_605;

        private long _cycle;
        private int _lineSyncs;
        private int _lineReleases;
        private int _fieldSyncs;
        private long _fieldSyncAt;
        private long _fieldReleaseAt;
        private int _lineSyncsAtFieldSync;
        private int _pictures;

        /// <summary>The chip alone makes fields of 262 lines, 60.05 a second at 3.579545 MHz.</summary>
        [Test]
        public void ChipAlone_FourFields_Take59605Cycles()
        {
            MC6847VDG vdg = Watch(VdgFieldPadding.None);
            RunToFieldSync(vdg);
            long start = _cycle;
            _lineSyncs = 0;
            for (int i = 0; i < 4; i++) RunToFieldSync(vdg);

            Assert.That(_cycle - start, Is.EqualTo(CyclesInFourFields).Within(1), "cycles");
            Assert.That(_lineSyncs, Is.EqualTo(4 * 262), "line syncs");
            Assert.That(vdg.Capabilities.RefreshRate, Is.EqualTo(60.05).Within(0.01));
        }

        /// <summary>FS falls when the 192 visible lines are done and stays low for 32 lines (figure 8).</summary>
        [Test]
        public void FieldSync_FallsAfterThePicture_AndIsLowFor32Lines()
        {
            MC6847VDG vdg = Watch(VdgFieldPadding.None);
            RunToFieldSync(vdg);
            Assert.That(_lineSyncsAtFieldSync, Is.EqualTo(192));
            Assert.That(_pictures, Is.EqualTo(1), "the picture is done when FS falls");

            RunCycles(vdg, 5000);
            Assert.That(_fieldReleaseAt - _fieldSyncAt, Is.EqualTo(32 * 56.875).Within(1));
        }

        /// <summary>Each fall of HS is followed by its rise: 16.5 clocks later, so within five cycles (figure 7).</summary>
        [Test]
        public void LineSync_IsReleasedAfterEachLine()
        {
            MC6847VDG vdg = Watch(VdgFieldPadding.None);
            for (int i = 0; i < 100_000; i++)
            {
                int syncs = _lineSyncs;
                RunCycles(vdg, 1);
                if (_lineSyncs == syncs) continue;
                Assert.That(_lineReleases, Is.EqualTo(syncs), "released before the next fall");
                RunCycles(vdg, 5);
                Assert.That(_lineReleases, Is.EqualTo(_lineSyncs), "released five cycles after the fall");
            }
        }

        /// <summary>
        /// The European Dragon boards make 312 lines out of the 262. On the Dragon 32 the line syncs go
        /// on through the added lines; on the Dragon 64 the chip's clock is stopped and there are none.
        /// </summary>
        /// <param name="padding">How the board adds the lines.</param>
        /// <param name="lineSyncs">The line syncs in one field.</param>
        [TestCase(VdgFieldPadding.LinesWithSync, 312)]
        [TestCase(VdgFieldPadding.ClockStopped, 262)]
        public void EuropeanBoard_Has312Lines(VdgFieldPadding padding, int lineSyncs)
        {
            MC6847VDG vdg = Watch(padding);
            RunToFieldSync(vdg);
            Assert.That(_lineSyncsAtFieldSync, Is.EqualTo(192));
            long start = _cycle;
            _lineSyncs = 0;
            for (int i = 0; i < 8; i++) RunToFieldSync(vdg);

            Assert.That(_cycle - start, Is.EqualTo(8 * 17_745).Within(1), "cycles: 312 lines of 56.875");
            Assert.That(_lineSyncs, Is.EqualTo(8 * lineSyncs), "line syncs");

            // The first 25 added lines come while FS is low, the other 25 after its rise.
            RunCycles(vdg, 5000);
            Assert.That(_fieldReleaseAt - _fieldSyncAt, Is.EqualTo((32 + 25) * 56.875).Within(1));
            Assert.That(vdg.Capabilities.RefreshRate, Is.EqualTo(50.43).Within(0.01));
        }

        /// <summary>The added lines of a stopped clock start 24 lines after FS falls: a gap of 26 line times.</summary>
        [Test]
        public void ClockStopped_NoLineSync_From24LinesAfterFieldSync()
        {
            MC6847VDG vdg = Watch(VdgFieldPadding.ClockStopped);
            RunToFieldSync(vdg);
            _lineSyncs = 0;
            RunCycles(vdg, (int)(24.5 * 56.875));
            Assert.That(_lineSyncs, Is.EqualTo(24));
            RunCycles(vdg, (int)(24.3 * 56.875));
            Assert.That(_lineSyncs, Is.EqualTo(24), "none while the clock is stopped");
            RunCycles(vdg, (int)(1.5 * 56.875));
            Assert.That(_lineSyncs, Is.EqualTo(25));
        }

        /// <summary>Makes a chip and counts its signals.</summary>
        /// <param name="padding">How the board adds lines.</param>
        /// <returns>The chip.</returns>
        private MC6847VDG Watch(VdgFieldPadding padding)
        {
            _cycle = 0;
            _lineSyncs = _lineReleases = _fieldSyncs = _pictures = 0;
            MC6847VDG vdg = new MC6847VDG(padding: padding);
            vdg.OnHsync += active =>
            {
                if (active) _lineSyncs++;
                else _lineReleases++;
            };
            vdg.OnVsync += active =>
            {
                if (!active)
                {
                    _fieldReleaseAt = _cycle;
                    return;
                }

                _fieldSyncs++;
                _fieldSyncAt = _cycle;
                _lineSyncsAtFieldSync = _lineSyncs;
            };
            vdg.PictureDone += () => _pictures++;
            return vdg;
        }

        /// <summary>Runs until the next fall of FS.</summary>
        /// <param name="vdg">The chip.</param>
        private void RunToFieldSync(MC6847VDG vdg)
        {
            int before = _fieldSyncs;
            for (int i = 0; i < 30_000 && _fieldSyncs == before; i++) RunCycles(vdg, 1);
            Assert.That(_fieldSyncs, Is.EqualTo(before + 1));
        }

        /// <summary>Runs the chip for some CPU cycles.</summary>
        /// <param name="vdg">The chip.</param>
        /// <param name="cycles">How many.</param>
        private void RunCycles(MC6847VDG vdg, int cycles)
        {
            for (int i = 0; i < cycles; i++)
            {
                _cycle++;
                vdg.Tick(1);
            }
        }
    }
}
