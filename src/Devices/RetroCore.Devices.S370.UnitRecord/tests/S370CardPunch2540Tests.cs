//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using NUnit.Framework;

namespace RetroCore.Devices.S370.UnitRecord.Tests
{
    /// <summary>
    /// The 2540 punch through the real channel subsystem (GA24-3312-9 pages 13, 19, 29).
    /// </summary>
    [TestFixture]
    public sealed class S370CardPunch2540Tests
    {
        private UnitRecordTestRig _rig = null!;

        [SetUp]
        public void SetUp() => _rig = new UnitRecordTestRig();

        [TearDown]
        public void TearDown() => _rig.Dispose();

        [Test]
        public void Punched_cards_reach_the_host_file_with_short_cards_blank_filled()
        {
            string path = Path.Combine(_rig.Folder, "punch.txt");
            _rig.Punch.AttachOutput(path, S370PunchOutputFormat.Text);
            StartPunch(10);

            Ebcdic(0x1000, "HELLO");
            Ebcdic(0x1100, "WORLD 2");
            Assert.That(UnitRecordTestRig.UnitStatus(Write(0x1000, 5)), Is.EqualTo(UnitRecordTestRig.ChannelEnd | UnitRecordTestRig.DeviceEnd));
            Assert.That(UnitRecordTestRig.UnitStatus(Write(0x1100, 7)), Is.EqualTo(UnitRecordTestRig.ChannelEnd | UnitRecordTestRig.DeviceEnd));

            _rig.Punch.DetachOutput();
            Assert.That(File.ReadAllText(path), Is.EqualTo("HELLO\nWORLD 2\n"));
            Assert.That(_rig.Punch.PunchedCards.Count, Is.EqualTo(2));
            Assert.That(_rig.Punch.PunchedCards[0][5], Is.EqualTo(0x40), "page 13: the following columns are blank");
            Assert.That(_rig.Punch.CardsStacked(0), Is.EqualTo(2));
        }

        [Test]
        public void Write_gives_device_end_175_ms_after_channel_end()
        {
            StartPunch(10);
            Ebcdic(0x1000, "X");
            _rig.Ccw(0x100, S370CardPunch2540.CommandWriteP1, 0x1000, UnitRecordTestRig.SLI, 1);
            ulong ce = _rig.Run(UnitRecordTestRig.PunchAddress, 0x100);
            Assert.That(UnitRecordTestRig.UnitStatus(ce), Is.EqualTo(UnitRecordTestRig.ChannelEnd));
            long ceAt = _rig.Now;
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.WaitInterruption(UnitRecordTestRig.PunchAddress)), Is.EqualTo(UnitRecordTestRig.DeviceEnd));
            Assert.That(_rig.Now - ceAt, Is.InRange(174_980_000L, 175_020_000L), "page 29: 175 ms at 300 cards per minute");
        }

        [Test]
        public void Write_when_not_ready_is_unit_check_intervention_required()
        {
            Ebcdic(0x1000, "X");
            ulong csw = Write(0x1000, 1);
            Assert.That(UnitRecordTestRig.UnitStatus(csw), Is.EqualTo(UnitRecordTestRig.UnitCheck));
            Assert.That(_rig.Sense(UnitRecordTestRig.PunchAddress, 1)[0], Is.EqualTo(S370CardPunch2540.SenseInterventionRequired));
        }

        [Test]
        public void Read_and_select_stacker_to_the_punch_is_command_reject()
        {
            StartPunch(10);
            _rig.Ccw(0x100, 0x02, 0x1000, 0, 80);
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.Run(UnitRecordTestRig.PunchAddress, 0x100)), Is.EqualTo(UnitRecordTestRig.UnitCheck));
            Assert.That(_rig.Sense(UnitRecordTestRig.PunchAddress, 1)[0], Is.EqualTo(S370CardPunch2540.SenseCommandReject));
        }

        private void StartPunch(int blanks)
        {
            _rig.Punch.LoadBlankCards(blanks);
            _rig.Punch.PressStart();
            Assert.That(UnitRecordTestRig.UnitStatus(_rig.WaitInterruption(UnitRecordTestRig.PunchAddress)), Is.EqualTo(UnitRecordTestRig.DeviceEnd));
        }

        /// <summary>
        /// Write, feed, select stacker P1 (SLI on) chained to a no-op.
        /// </summary>
        private ulong Write(uint data, ushort count)
        {
            _rig.Ccw(0x100, S370CardPunch2540.CommandWriteP1, data, (byte)(UnitRecordTestRig.CC | UnitRecordTestRig.SLI), count);
            _rig.Ccw(0x108, 0x03, 0, 0, 1);
            return _rig.Run(UnitRecordTestRig.PunchAddress, 0x100);
        }

        private void Ebcdic(uint at, string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                Assert.That(S370CodePage.Default.TryFromUnicode(s[i], out byte e), Is.True);
                _rig.Memory[at + i] = e;
            }
        }
    }
}
