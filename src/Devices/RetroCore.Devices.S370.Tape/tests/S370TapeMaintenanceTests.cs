//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Buses.S370Channel;

namespace RetroCore.Devices.S370.Tape.Tests
{
    /// <summary>
    /// Data Security Erase, Loop Write-To-Read, Diagnostic Mode Set, Request Track-In-Error after
    /// a nine-track NRZI read, device end on becoming ready, and bzip2 HET blocks, through the
    /// real <see cref="S370ChannelSubsystem"/> (IBM GA32-0021-1 pages 24-27, 37-45).
    /// </summary>
    [TestFixture]
    public sealed class S370TapeMaintenanceTests
    {
        // bzip2 -9 of 1000 bytes X'C1' followed by X'F1F2F3' (made with Python's bz2 module).
        private static readonly byte[] Bzip2Block =
        {
            0x42, 0x5A, 0x68, 0x39, 0x31, 0x41, 0x59, 0x26, 0x53, 0x59, 0x62, 0xC8, 0xF7, 0x0F, 0x00, 0x00,
            0x01, 0x80, 0x05, 0xA0, 0x00, 0x00, 0x80, 0x38, 0x08, 0x20, 0x00, 0x22, 0x3D, 0x46, 0x6A, 0x0C,
            0x01, 0x1E, 0x30, 0x95, 0x87, 0x8B, 0xB9, 0x22, 0x9C, 0x28, 0x48, 0x31, 0x64, 0x7B, 0x87, 0x80,
        };

        private TapeTestRig _rig = null!;

        [SetUp]
        public void SetUp() => _rig = new TapeTestRig(S370TapeProfile.Ibm3420Model3());

        [TearDown]
        public void TearDown() => _rig.Dispose();

        [Test]
        public void Data_security_erase_chained_after_erase_gap_erases_to_the_end_of_tape_marker()
        {
            WriteBlocks(3);
            Rewind();
            ForwardSpaceBlock();

            // Page 26: ERG then DSE chained. Channel end in initial status, device end at TI.
            _rig.Ccw(0x100, S370TapeCommand.EraseGap, 0, TapeTestRig.CC | TapeTestRig.SLI, 1);
            _rig.Ccw(0x108, S370TapeCommand.DataSecurityErase, 0, TapeTestRig.SLI, 1);
            ulong csw = _rig.Run(0x100);
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(TapeTestRig.ChannelEnd), "page 26: channel end in initial status");
            Assert.That(_rig.Drive.Busy, Is.True, "page 26: selecting the unit during DSE gives busy");

            // 2359 ft at 75 in/s is about 377 s.
            csw = _rig.WaitInterruption(limitNs: 1_000_000_000_000, tickNs: 10_000_000);
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(0x04), "device end only: unit exception never occurs");
            Assert.That(_rig.Image.BlockCount, Is.EqualTo(1), "the blocks after the starting point are erased");
            Assert.That(_rig.Drive.TapeIndicate, Is.True, "the erase ran to the end-of-tape marker");
            Assert.That(_rig.Sense()[4] & 0x20, Is.EqualTo(0x20), "sense byte 4 bit 2 tape indicate");
        }

        [Test]
        public void Data_security_erase_not_chained_after_erase_gap_is_command_reject()
        {
            _rig.Ccw(0x100, S370TapeCommand.DataSecurityErase, 0, TapeTestRig.SLI, 1);
            ulong csw = _rig.Run(0x100);
            Assert.That(TapeTestRig.UnitStatus(csw) & TapeTestRig.UnitCheck, Is.EqualTo(TapeTestRig.UnitCheck));
            Assert.That(_rig.Sense()[0] & 0x80, Is.EqualTo(0x80), "page 39 command reject item 3");
        }

        [Test]
        public void Data_security_erase_after_an_erase_gap_in_an_earlier_chain_is_command_reject()
        {
            _rig.Ccw(0x100, S370TapeCommand.EraseGap, 0, TapeTestRig.SLI, 1);
            _rig.Run(0x100);
            _rig.WaitInterruption();
            _rig.Ccw(0x100, S370TapeCommand.DataSecurityErase, 0, TapeTestRig.SLI, 1);
            ulong csw = _rig.Run(0x100);
            Assert.That(TapeTestRig.UnitStatus(csw) & TapeTestRig.UnitCheck, Is.EqualTo(TapeTestRig.UnitCheck), "must be chained immediately after the erase gap");
        }

        [Test]
        public void Loop_write_to_read_does_not_move_tape_and_shows_in_sense_byte_4()
        {
            WriteBlocks(2);
            Rewind();
            ForwardSpaceBlock();
            _rig.Bytes(0x2000, TapeTestRig.Fill(5, 40));
            _rig.Ccw(0x100, S370TapeCommand.LoopWriteToRead, 0x2000, 0, 40);
            ulong csw = _rig.Run(0x100);
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(TapeTestRig.CeDe));
            Assert.That(TapeTestRig.Residual(csw), Is.EqualTo(0), "all bytes went through the write path");
            Assert.That(_rig.Drive.Position, Is.EqualTo(1), "page 25: does not move tape");
            Assert.That(_rig.Image.BlockCount, Is.EqualTo(2), "nothing written");
            Assert.That(_rig.Sense()[1] & 0x04, Is.EqualTo(0), "page 25: does not change tape unit status (not write status)");
            _rig.Ccw(0x100, S370TapeCommand.LoopWriteToRead, 0x2000, 0, 40);
            _rig.Run(0x100);
            Assert.That(_rig.Sense()[4] & 0x04, Is.EqualTo(0x04), "page 43 sense byte 4 bit 5");
        }

        [Test]
        public void Loop_write_to_read_on_a_file_protected_reel_is_command_reject()
        {
            _rig.Reload(false);
            _rig.Ccw(0x100, S370TapeCommand.LoopWriteToRead, 0x2000, 0, 4);
            ulong csw = _rig.Run(0x100);
            Assert.That(TapeTestRig.UnitStatus(csw) & TapeTestRig.UnitCheck, Is.EqualTo(TapeTestRig.UnitCheck));
            Assert.That(_rig.Sense()[0] & 0x80, Is.EqualTo(0x80), "page 39 command reject item 1");
        }

        [Test]
        public void Diagnostic_mode_set_is_channel_end_device_end_and_a_write_after_it_in_the_chain_loses_tracks()
        {
            _rig.Ccw(0x100, S370TapeCommand.DiagnosticModeSet, 0, TapeTestRig.SLI, 1);
            Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x100)), Is.EqualTo(TapeTestRig.CeDe), "page 27 non-motion");

            _rig.Ccw(0x100, S370TapeCommand.DiagnosticModeSet, 0, TapeTestRig.CC | TapeTestRig.SLI, 1);
            _rig.Ccw(0x108, S370TapeCommand.Write, 0x2000, TapeTestRig.SLI, 4);
            CheckDiagnosticWrite(new byte[] { 0x80, 0x80, 0x80, 0x80 }, 0x0E, 0x08, 0x08);       // one track
            CheckDiagnosticWrite(new byte[] { 0xC1, 0xC1, 0xC1, 0xC1 }, 0x0E, 0x08, 0x48);       // three tracks
            CheckDiagnosticWrite(new byte[] { 0x80, 0x40, 0x80, 0x40 }, 0x0C, 0, 0);             // no successive ones
            _rig.Ccw(0x108, S370TapeCommand.LoopWriteToRead, 0x2000, TapeTestRig.SLI, 4);
            CheckDiagnosticWrite(new byte[] { 0x80, 0x80, 0x80, 0x80 }, 0x0E, 0x08, 0x08);

            // 800 BPI: no bits in track P (page 27); a byte with an even number of ones is wrong.
            _rig.Ccw(0x200, S370TapeCommand.ModeSet800, 0, TapeTestRig.SLI, 1);
            _rig.Run(0x200);
            _rig.Ccw(0x108, S370TapeCommand.Write, 0x2000, TapeTestRig.SLI, 4);
            CheckDiagnosticWrite(new byte[] { 0x03, 0x01, 0x01, 0x01 }, 0x0E, 0x08, 0x08);
            CheckDiagnosticWrite(new byte[] { 0x01, 0x01, 0x01, 0x01 }, 0x0C, 0, 0);

            // The next chain is not diagnosed (page 27).
            _rig.Bytes(0x2000, new byte[] { 0x03, 0x03, 0x03, 0x03 });
            _rig.Ccw(0x200, S370TapeCommand.Write, 0x2000, 0, 4);
            Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x200)), Is.EqualTo(TapeTestRig.CeDe));
        }

        [Test]
        public void Diagnostic_write_and_read_at_6250_are_command_reject()
        {
            using TapeTestRig rig = new TapeTestRig(S370TapeProfile.Ibm3420Model8());
            rig.Ccw(0x200, S370TapeCommand.ModeSet6250, 0, TapeTestRig.SLI, 1);
            rig.Run(0x200);
            rig.Ccw(0x100, S370TapeCommand.DiagnosticModeSet, 0, TapeTestRig.CC | TapeTestRig.SLI, 1);
            rig.Ccw(0x108, S370TapeCommand.Write, 0x2000, TapeTestRig.SLI, 4);
            Assert.That(TapeTestRig.UnitStatus(rig.Run(0x100)), Is.EqualTo(TapeTestRig.UnitCheck));
            Assert.That(rig.Sense()[0] & 0x80, Is.EqualTo(0x80), "reference behaviour");
        }

        private void CheckDiagnosticWrite(byte[] data, byte status, byte sense0, byte sense3)
        {
            _rig.Bytes(0x2000, data);
            Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x100)), Is.EqualTo(status), BitConverter.ToString(data));
            byte[] sense = _rig.Sense();
            Assert.That(sense[0], Is.EqualTo(sense0), BitConverter.ToString(data));
            Assert.That(sense[3] & 0xF8, Is.EqualTo(sense3), BitConverter.ToString(data));
        }

        [Test]
        public void Request_track_in_error_after_an_nrzi_read_takes_one_byte_and_the_next_read_is_good()
        {
            _rig.Ccw(0x100, S370TapeCommand.ModeSet800, 0, TapeTestRig.SLI, 1);
            _rig.Run(0x100);
            WriteBlocks(1);
            Rewind();
            _rig.Ccw(0x100, S370TapeCommand.Read, 0x3000, TapeTestRig.SLI, 100);
            _rig.Run(0x100);

            // Sense, then Request TIE with the sense byte 2 value (page 24: issued following
            // the NRZI read), then back over the block and read it again.
            byte tie = _rig.Sense()[2];
            _rig.Memory[0x2F00] = tie;
            _rig.Ccw(0x100, S370TapeCommand.RequestTrackInError, 0x2F00, 0, 1);
            ulong csw = _rig.Run(0x100);
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(TapeTestRig.CeDe), "burst command: CE DE at the end");
            BackspaceBlock();
            _rig.Ccw(0x108, S370TapeCommand.Read, 0x4000, TapeTestRig.SLI, 100);
            csw = _rig.Run(0x108);
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(TapeTestRig.CeDe));
            Assert.That(_rig.Drive.RequestedTrackInError, Is.EqualTo(tie));
            Assert.That(_rig.Slice(0x4000, 100), Is.EqualTo(TapeTestRig.Fill(0, 100)));
        }

        [Test]
        public void Request_track_in_error_after_an_nrzi_write_takes_the_byte_without_effect()
        {
            _rig.Ccw(0x100, S370TapeCommand.ModeSet800, 0, TapeTestRig.SLI, 1);
            _rig.Run(0x100);
            WriteBlocks(1);
            _rig.Ccw(0x100, S370TapeCommand.RequestTrackInError, 0x2F00, 0, 1);
            _rig.Memory[0x2F00] = 0x80;
            Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x100)), Is.EqualTo(TapeTestRig.CeDe), "page 24");
            Assert.That(_rig.Drive.RequestedTrackInError, Is.EqualTo(0), "only a read conditions a corrective read");
        }

        [Test]
        public void A_unit_that_answered_not_ready_gives_device_end_when_loaded()
        {
            _rig.Drive.Remove();
            _rig.Ccw(0x100, S370TapeCommand.Read, 0x2000, TapeTestRig.SLI, 10);
            ulong csw = _rig.Run(0x100);
            Assert.That(TapeTestRig.UnitStatus(csw) & TapeTestRig.UnitCheck, Is.EqualTo(TapeTestRig.UnitCheck), "not ready");

            _rig.Drive.Load(_rig.Image);
            csw = _rig.WaitInterruption();
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(0x04), "page 40 footnote: device end when the unit becomes ready");
        }

        [Test]
        public void Loading_a_unit_nobody_selected_gives_no_device_end()
        {
            _rig.Drive.Remove();
            _rig.Drive.Load(_rig.Image);
            Assert.Throws<TimeoutException>(() => _rig.WaitInterruption(limitNs: 1_000_000));
        }

        [Test]
        public void A_bzip2_het_block_reads_back_through_the_channel()
        {
            string path = Path.Combine(_rig.Folder, "bz.het");
            byte[] file = new byte[6 + Bzip2Block.Length + 6];
            file[0] = (byte)Bzip2Block.Length;
            file[1] = (byte)(Bzip2Block.Length >> 8);
            file[4] = 0xA2; // start + end of block, compression 2 (bzip2)
            Array.Copy(Bzip2Block, 0, file, 6, Bzip2Block.Length);
            int tm = 6 + Bzip2Block.Length;
            file[tm + 2] = (byte)Bzip2Block.Length;
            file[tm + 3] = (byte)(Bzip2Block.Length >> 8);
            file[tm + 4] = 0x40; // tape mark
            File.WriteAllBytes(path, file);

            using AwsTapeImage image = AwsTapeImage.Open(path, false);
            Assert.That(image.BlockLength(0), Is.EqualTo(1003));
            _rig.Drive.Load(image);
            _rig.Ccw(0x100, S370TapeCommand.Read, 0x2000, 0, 1003);
            ulong csw = _rig.Run(0x100);
            Assert.That(TapeTestRig.UnitStatus(csw), Is.EqualTo(TapeTestRig.CeDe));
            Assert.That(TapeTestRig.ChannelStatus(csw), Is.EqualTo(0), "exact length");
            Assert.That(_rig.Memory[0x2000], Is.EqualTo(0xC1));
            Assert.That(_rig.Memory[0x2000 + 999], Is.EqualTo(0xC1));
            Assert.That(_rig.Slice(0x2000 + 1000, 3), Is.EqualTo(new byte[] { 0xF1, 0xF2, 0xF3 }));
            _rig.Drive.Remove();
        }

        private void WriteBlocks(int n)
        {
            _rig.Bytes(0x1000, TapeTestRig.Fill(0, 100));
            for (int i = 0; i < n; i++)
            {
                _rig.Ccw(0x100, S370TapeCommand.Write, 0x1000, TapeTestRig.SLI, 100);
                Assert.That(TapeTestRig.UnitStatus(_rig.Run(0x100)), Is.EqualTo(TapeTestRig.CeDe));
            }
        }

        private void Rewind()
        {
            _rig.Ccw(0x7E00, S370TapeCommand.Rewind, 0, 0, 1);
            _rig.Run(0x7E00);
            _rig.WaitInterruption(tickNs: 100_000);
        }

        private void ForwardSpaceBlock()
        {
            _rig.Ccw(0x7E00, S370TapeCommand.ForwardSpaceBlock, 0, 0, 1);
            _rig.Run(0x7E00);
            _rig.WaitInterruption();
        }

        private void BackspaceBlock()
        {
            _rig.Ccw(0x7E00, S370TapeCommand.BackspaceBlock, 0, 0, 1);
            _rig.Run(0x7E00);
            _rig.WaitInterruption();
        }
    }
}
