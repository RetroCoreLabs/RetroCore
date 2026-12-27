//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using NUnit.Framework;
using RetroCore.Buses.IEC;
using RetroCore.Devices.IEC.Lle;
using RetroCore.Testing;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// The GEOS 1581 disk driver against the real-ROM 1581: GEOS sends its own program into
    /// the drive's RAM, starts it, and from then on talks to it with its own two-line
    /// transfer instead of the Commodore serial protocol. These tests do what the computer
    /// side of that driver does, step by step, and check what the drive answers.
    /// </summary>
    /// <remarks>
    /// <para><b>Where the facts come from.</b> The GEOS source file <c>drv/drv1581.s</c>
    /// (the reconstructed GEOS 2.0 source). Its labels are named in the comments here. The
    /// drive-side program itself (512 bytes, loaded at $0300) is NOT in this repository: the
    /// tests read it from the user's own GEOS 128 system disk
    /// (<c>Machines/C128/Disks/GEOS128/GEOS128.D64</c> under a data folder, found through
    /// <see cref="TestRoms.InstalledFolder"/>) and fail with the standard text that names
    /// the file when it is not there.</para>
    /// <para><b>The computer side</b> is written here in C# from the source's computer-side
    /// routines (<c>Hst_SendByte</c>, <c>Hst_RecvByte</c>, <c>GetSync</c>, <c>DUNK4</c>,
    /// <c>DUNK5</c>), with each line change and each line reading at the microsecond the
    /// 6502 instructions of the source put it, counting one microsecond per CPU cycle (a
    /// PAL machine's cycle is 1.015 microseconds; the difference is not modelled). The wait
    /// for a raster line outside the bad-line area (<c>Hst_SendByte_1</c>) is counted at
    /// its shortest. So what is proven is that the drive's program, running on the modelled
    /// 2 MHz CPU and CIA, reads and sets the lines inside the windows the real computer
    /// side gives it. That the C128's own CPU and CIA 2 produce those times is a matter for
    /// a machine-level test.</para>
    /// </remarks>
    [TestFixture]
    public class Lle1581GeosTurboTests
    {
        // ── Addresses in the drive, from the labels of drv/drv1581.s ──
        // The source names its labels after their addresses (E0402, E0430, E0457, E04B0,
        // E04BE, E04D1, E04E8 ...); the named entry points are counted from those.

        private const int DriveCodeAddress = 0x0300;   // DriveAddy
        private const int DriveCodeLength = 0x200;     // SendCODE: 16 pieces of $20 bytes
        private const int DrvSendByte = 0x031F;        // Drv_SendByte: send the sector, then the error byte
        private const int DrvSendByte1 = 0x032B;       // Drv_SendByte_1: send the error byte
        private const int DriveStart = 0x040F;         // DriveStart: what "M-E" starts
        private const int DrvLeave = 0x0457;           // E0457: back to the ROM
        private const int DrvWriteSec = 0x047C;        // Drv_WriteSec
        private const int DrvNewDisk = 0x049B;         // Drv_NewDisk
        private const int DrvExitTurbo = 0x04B9;       // Drv_ExitTurbo
        private const int DrvReadSec = 0x04CC;         // Drv_ReadSec

        // ── What the GEOS drive program needs from the ROM ──

        [Test]
        public void RomEntryPointsTheGeosDriveCodeCalls_AreJumpsInRom318045()
        {
            Lle1581TestHost host = new Lle1581TestHost();

            // drv1581.s calls $FF54 with a job code in A and the job number in X, and $FF6C
            // with X = 3. In the DOS source (vects.src) these are "jstrobe_controller: jmp
            // strobe_controller" and "jdumptrk: jmp dumptrk".
            Assert.That(host.Drive.Peek(0xFF54), Is.EqualTo(0x4C), "$FF54 is a JMP");
            Assert.That(host.Drive.Peek(0xFF6C), Is.EqualTo(0x4C), "$FF6C is a JMP");
            int strobe = host.Drive.Peek(0xFF55) | (host.Drive.Peek(0xFF56) << 8);
            int dump = host.Drive.Peek(0xFF6D) | (host.Drive.Peek(0xFF6E) << 8);
            Assert.That(strobe, Is.InRange(0x8000, 0xFEFF), "strobe_controller is in the ROM");
            Assert.That(dump, Is.InRange(0x8000, 0xFEFF), "dumptrk is in the ROM");
        }

        // ── Sending the program and starting it ──

        [Test]
        [Category(Lle1581TestHost.SlowCategory)]
        public void DriveCode_SentAsGeosSendsIt_IsInTheDriveRam_AndStartsOnMemoryExecute()
        {
            byte[] code = RequireGeosDriveCode();
            Lle1581TestHost host = new Lle1581TestHost();
            host.Drive.MountBytes(SyntheticD81.BuildEmpty("GEOSTEST", "GT"));
            host.WaitForIdle();
            GeosComputerSide geos = new GeosComputerSide(host);

            geos.SendCode(code);
            for (int i = 0; i < code.Length; i++)
            {
                Assert.That(host.Drive.Peek((uint)(DriveCodeAddress + i)), Is.EqualTo(code[i]), "drive RAM at $" + (DriveCodeAddress + i).ToString("X4"));
            }

            geos.EnterTurbo();

            Assert.That(host.Drive.ProgramCounter, Is.InRange(DriveCodeAddress, DriveCodeAddress + DriveCodeLength - 1),
                "the drive CPU runs the GEOS program in RAM");
            Assert.That(host.Bus.IsAsserted(IECLine.Atn), Is.False);
        }

        // ── Reading sectors through the GEOS program ──

        [Test]
        [Category(Lle1581TestHost.SlowCategory)]
        public void Turbo_NewDiskThenReadBlock_GivesTheBlocksOfTheImage()
        {
            byte[] code = RequireGeosDriveCode();
            byte[] image = SyntheticD81.BuildEmpty("GEOSTEST", "GT");
            int[] tracks = new int[] { 40, 1, 1, 80, 80 };
            int[] sectors = new int[] { 0, 0, 39, 20, 39 };
            for (int i = 1; i < tracks.Length; i++)
            {
                byte[] pattern = SyntheticD81.Pattern(256, 50 + i);
                System.Array.Copy(pattern, 0, image, D81PhysicalDisk.LogicalOffset(tracks[i], sectors[i]), 256);
            }

            Lle1581TestHost host = new Lle1581TestHost();
            host.Drive.MountBytes(image);
            host.WaitForIdle();
            GeosComputerSide geos = new GeosComputerSide(host);
            geos.SendCode(code);
            geos.EnterTurbo();

            int newDiskError = geos.NewDisk();
            Assert.That(newDiskError, Is.LessThanOrEqualTo(1), "NewDisk: the job result GEOS takes as no error is 0 or 1");

            for (int i = 0; i < tracks.Length; i++)
            {
                byte[] block = geos.ReadBlock(tracks[i], sectors[i], out int error);
                Assert.That(error, Is.LessThanOrEqualTo(1), "job result for track " + tracks[i] + " sector " + sectors[i]);
                byte[] expected = new byte[256];
                System.Array.Copy(image, D81PhysicalDisk.LogicalOffset(tracks[i], sectors[i]), expected, 0, 256);
                Assert.That(block, Is.EqualTo(expected), "track " + tracks[i] + " sector " + sectors[i]);
            }
        }

        // ── Writing a sector, leaving turbo ──

        [Test]
        [Category(Lle1581TestHost.SlowCategory)]
        public void Turbo_WriteBlockThenExitTurbo_TheBlockIsInTheImage_AndTheRomAnswersAgain()
        {
            byte[] code = RequireGeosDriveCode();
            byte[] image = SyntheticD81.BuildEmpty("GEOSTEST", "GT");
            byte[] before = (byte[])image.Clone();
            byte[] block = SyntheticD81.Pattern(256, 77);
            const int Track = 41;
            const int Sector = 25;
            int offset = D81PhysicalDisk.LogicalOffset(Track, Sector);

            Lle1581TestHost host = new Lle1581TestHost();
            host.Drive.MountBytes(image);
            host.WaitForIdle();
            GeosComputerSide geos = new GeosComputerSide(host);
            geos.SendCode(code);
            geos.EnterTurbo();
            Assert.That(geos.NewDisk(), Is.LessThanOrEqualTo(1));

            int writeError = geos.WriteBlock(Track, Sector, block);
            Assert.That(writeError, Is.LessThanOrEqualTo(1), "job result of the write");

            // Read it back through the GEOS program (from the ROM's track cache).
            byte[] readBack = geos.ReadBlock(Track, Sector, out int readError);
            Assert.That(readError, Is.LessThanOrEqualTo(1));
            Assert.That(readBack, Is.EqualTo(block));

            geos.ExitTurbo();

            // Back in the ROM: the status channel answers, and the block is on the disk.
            Assert.That(host.ReadStatus(), Is.EqualTo("00, OK,00,00"));
            Assert.That(host.Drive.SettleWrites(), Is.True);
            for (int i = 0; i < image.Length; i++)
            {
                byte expected = i >= offset && i < offset + 256 ? block[i - offset] : before[i];
                if (image[i] != expected)
                {
                    Assert.Fail("Image byte at offset " + i + " is $" + image[i].ToString("X2")
                        + ", expected $" + expected.ToString("X2") + " (block written at offset " + offset + ").");
                }
            }
        }

        // ── The GEOS drive program, from the user's GEOS 128 system disk ──

        /// <summary>
        /// Finds the 512 bytes GEOS sends to a 1581 on the user's GEOS 128 system disk. The
        /// program starts with its two 4-bit coding tables (computed here from the transfer
        /// rule, not stored) and, unlike the 1541 and 1571 programs with the same tables,
        /// works on the 1581's port at $4001.
        /// </summary>
        /// <returns>The 512 bytes for drive address $0300.</returns>
        private static byte[] RequireGeosDriveCode()
        {
            // Machines/C128/Disks/GEOS128 under a data folder; TestRoms.InstalledFolder fails
            // the test with the standard text when no data folder has the file.
            string folder = TestRoms.InstalledFolder(
                "GEOS 128 system disk",
                Path.Combine("Machines", "C128", "Disks", "GEOS128"),
                "GEOS128.D64");
            // Read into memory only, through a handle that cannot write: the user's disk
            // image is never mounted and never changed.
            byte[] disk;
            using (FileStream file = new FileStream(Path.Combine(folder, "GEOS128.D64"), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                disk = new byte[file.Length];
                file.ReadExactly(disk);
            }
            Assert.That(disk.Length, Is.GreaterThanOrEqualTo(174848), "GEOS128.D64 is a 35-track disk image");

            // DNibbleTab (15 bytes) then DNibbleTab2 (16 bytes): how a 4-bit value goes on
            // the two lines in two steps.
            byte[] tables = new byte[31];
            for (int i = 0; i < 15; i++)
            {
                tables[i] = (byte)(((~i & 1) << 3) | ((~i & 2) << 0) | ((~i & 4) << 0) | ((~i & 8) >> 3));
            }
            for (int i = 0; i < 16; i++)
            {
                tables[15 + i] = (byte)(((i & 1) << 7) | ((i & 2) << 4) | ((i & 4) << 4) | ((i & 8) << 1));
            }

            byte[] chain = new byte[4 * 254];
            for (int track = 1; track <= 35; track++)
            {
                for (int sector = 0; sector < D64SectorsOnTrack(track); sector++)
                {
                    int length = ReadD64Chain(disk, track, sector, chain);
                    for (int start = 0; start < 254 && start + DriveCodeLength <= length; start++)
                    {
                        if (!Matches(chain, start, tables))
                        {
                            continue;
                        }
                        // STA $4001 must be in it several times: the 1581's serial port.
                        int portWrites = 0;
                        for (int i = start; i < start + DriveCodeLength - 2; i++)
                        {
                            if (chain[i] == 0x8D && chain[i + 1] == 0x01 && chain[i + 2] == 0x40)
                            {
                                portWrites++;
                            }
                        }
                        if (portWrites < 4)
                        {
                            continue;
                        }
                        byte[] code = new byte[DriveCodeLength];
                        System.Array.Copy(chain, start, code, 0, DriveCodeLength);
                        CheckEntryPoints(code);
                        return code;
                    }
                }
            }
            Assert.Fail("The GEOS 1581 drive program was not found on " + Path.Combine(folder, "GEOS128.D64") + ".");
            return new byte[0];
        }

        // The first instruction at each entry point, as the source has it. A different GEOS
        // version with other addresses fails here, with the address named, rather than later.
        private static void CheckEntryPoints(byte[] code)
        {
            Assert.That(code[DrvSendByte - DriveCodeAddress], Is.EqualTo(0xA0), "Drv_SendByte starts with LDY #");
            Assert.That(code[DrvSendByte1 - DriveCodeAddress], Is.EqualTo(0xA9), "Drv_SendByte_1 starts with LDA #");
            Assert.That(code[DriveStart - DriveCodeAddress], Is.EqualTo(0x78), "DriveStart starts with SEI");
            Assert.That(code[DrvLeave - DriveCodeAddress], Is.EqualTo(0x20), "E0457 starts with JSR");
            Assert.That(code[DrvWriteSec - DriveCodeAddress], Is.EqualTo(0x20), "Drv_WriteSec starts with JSR");
            Assert.That(code[DrvNewDisk - DriveCodeAddress], Is.EqualTo(0x20), "Drv_NewDisk starts with JSR");
            Assert.That(code[DrvExitTurbo - DriveCodeAddress], Is.EqualTo(0xAD), "Drv_ExitTurbo starts with LDA abs");
            Assert.That(code[DrvReadSec - DriveCodeAddress], Is.EqualTo(0x20), "Drv_ReadSec starts with JSR");
        }

        private static bool Matches(byte[] data, int start, byte[] pattern)
        {
            for (int i = 0; i < pattern.Length; i++)
            {
                if (data[start + i] != pattern[i])
                {
                    return false;
                }
            }
            return true;
        }

        private static int D64SectorsOnTrack(int track)
        {
            return track <= 17 ? 21 : track <= 24 ? 19 : track <= 30 ? 18 : 17;
        }

        private static int D64Offset(int track, int sector)
        {
            int blocks = 0;
            for (int t = 1; t < track; t++)
            {
                blocks += D64SectorsOnTrack(t);
            }
            return (blocks + sector) * 256;
        }

        // The data bytes of up to four sectors that follow each other by their link bytes.
        private static int ReadD64Chain(byte[] disk, int track, int sector, byte[] into)
        {
            int length = 0;
            for (int n = 0; n < 4; n++)
            {
                int offset = D64Offset(track, sector);
                System.Array.Copy(disk, offset + 2, into, length, 254);
                length += 254;
                int nextTrack = disk[offset];
                int nextSector = disk[offset + 1];
                if (nextTrack < 1 || nextTrack > 35 || nextSector >= D64SectorsOnTrack(nextTrack))
                {
                    break;
                }
                track = nextTrack;
                sector = nextSector;
            }
            return length;
        }

        // ── The computer side of the GEOS driver ──

        /// <summary>
        /// What the computer does in <c>drv/drv1581.s</c>, on the test bus. CLOCK and DATA
        /// are worked as the C64/C128 serial port bits do it: a 1 in the output bit pulls
        /// the line low, the input bit reads 1 while the line is high.
        /// </summary>
        private sealed class GeosComputerSide
        {
            private readonly Lle1581TestHost _host;
            private readonly IecController _lines;

            // Longest wait for the drive, in microseconds (a seek over the whole disk and
            // the spin-up fit many times).
            private const long WaitLimitMicroseconds = 20_000_000;

            // Microseconds from the port read in GetSync that sees DATA high to the first
            // line change of the transfer: the cycles of the instructions in between, with
            // the raster wait at its shortest (LDA rasreg / SBC / BCC / AND / BEQ, 12).
            //  - Hst_SendByte before the count byte: branch 2, RTS 6, TYA PHA LDY 7, JSR 6,
            //    TAX AND STA SEC 9, raster 12, TXA LDX STX 9 = 51.
            //  - Hst_SendBt_00 before the bytes: branch 2, RTS 6, DEY LDA(),Y LDX STX 14,
            //    TAX AND STA SEC 9, raster 12, TXA LDX STX 9 = 52.
            //  - Hst_RecvByte: branch 2, RTS 6, STY SEC 5, raster 12, LDA STA 7 = 32.
            // The drive program needs this time: it lets go of DATA about 30 microseconds
            // before it starts to look for the first line change (measured here: with no
            // wait every byte arrived as 0).
            private const int AfterSyncBeforeCount = 51;
            private const int AfterSyncBeforeSend = 52;
            private const int AfterSyncBeforeReceive = 32;

            public GeosComputerSide(Lle1581TestHost host)
            {
                _host = host;
                _lines = host.Controller;
            }

            /// <summary>SendCODE: 16 "M-W" commands of 32 bytes each, from $0300 up.</summary>
            /// <param name="code">The 512 bytes.</param>
            public void SendCode(byte[] code)
            {
                byte[] piece = new byte[0x20];
                for (int n = 0; n < 16; n++)
                {
                    System.Array.Copy(code, n * 0x20, piece, 0, 0x20);
                    _host.SendCommand(Lle1581DiskTests.MemoryWrite(DriveCodeAddress + n * 0x20, piece));
                }
                // The ROM runs the last command from its idle loop, after the bus has gone quiet.
                _host.Run(20000);
            }

            /// <summary>
            /// EnterTurbo: "M-E" with the address of DriveStart, then CLOCK held low and a
            /// wait until the drive's program pulls DATA low (EntTur2).
            /// </summary>
            public void EnterTurbo()
            {
                _host.SendCommand(new byte[] { (byte)'M', (byte)'-', (byte)'E', DriveStart & 0xFF, DriveStart >> 8 });
                _host.Run(165);
                Set(clock: true, data: false);      // Hst_RecvByte_3: tmpDD00
                WaitData(low: true, "EnterTurbo: the drive program never pulled DATA low");
            }

            /// <summary>NewDisk: run Drv_NewDisk with track 0, then fetch the error byte.</summary>
            /// <returns>The job result byte.</returns>
            public int NewDisk()
            {
                InitForIO();
                RunDriveRoutine(DrvNewDisk, 0, 0);
                RunDriveRoutine(DrvSendByte1);      // GetDOSError
                return ReceiveError();
            }

            /// <summary>ReadBlock: Drv_ReadSec, Drv_SendByte, 256 bytes, the error byte.</summary>
            /// <param name="track">DOS track 1-80.</param>
            /// <param name="sector">DOS sector 0-39.</param>
            /// <param name="error">The job result byte.</param>
            /// <returns>The 256 bytes.</returns>
            public byte[] ReadBlock(int track, int sector, out int error)
            {
                InitForIO();
                RunDriveRoutine(DrvReadSec, track, sector);
                RunDriveRoutine(DrvSendByte);
                byte[] block = Receive(256);
                error = ReceiveError();
                return block;
            }

            /// <summary>WriteBlock: Drv_WriteSec, 256 bytes, the error byte.</summary>
            /// <param name="track">DOS track 1-80.</param>
            /// <param name="sector">DOS sector 0-39.</param>
            /// <param name="block">The 256 bytes.</param>
            /// <returns>The job result byte.</returns>
            public int WriteBlock(int track, int sector, byte[] block)
            {
                InitForIO();
                RunDriveRoutine(DrvWriteSec, track, sector);
                Send(block, 256);                   // Hst_SendBt_00 with Y = 0
                return ReceiveError();
            }

            /// <summary>
            /// SendExitTurbo: run Drv_ExitTurbo, then E0457 (back to the ROM), wait for the
            /// drive to let go of DATA, and close channel 15 as the source does ($EF).
            /// </summary>
            public void ExitTurbo()
            {
                InitForIO();
                RunDriveRoutine(DrvExitTurbo);
                RunDriveRoutine(DrvLeave);
                GetSync();
                _host.Close(15);
            }

            // InitForIO, which every disk call of the driver starts with: it waits for the
            // raster line to change $2C times (IniForIO0), 44 lines of about 64
            // microseconds. The drive program counts on that time: right after it has
            // pulled DATA low at its start it still needs about 30 microseconds before it
            // looks at CLOCK (measured here: without the wait it never saw CLOCK low).
            private void InitForIO()
            {
                _host.Run(44 * 64);
            }

            // DUNK4 with Y = 2: the address of a drive routine.
            private void RunDriveRoutine(int address)
            {
                SendWithCount(new byte[] { (byte)(address & 0xFF), (byte)(address >> 8) }, 2);
            }

            // DUNK4_1 with Y = 4: the address, then DTrkSec (track, sector).
            private void RunDriveRoutine(int address, int track, int sector)
            {
                SendWithCount(new byte[] { (byte)(address & 0xFF), (byte)(address >> 8), (byte)track, (byte)sector }, 4);
            }

            // DUNK5 after the drive's Drv_SendByte_1: one byte that says how many follow
            // (1), then the job result byte of job 3 (drive address $0005).
            private int ReceiveError()
            {
                byte[] count = Receive(1);
                byte[] error = Receive(count[0]);
                return error.Length > 0 ? error[0] : 0xFF;
            }

            // Hst_SendByte: the count as a byte by itself, then the bytes.
            private void SendWithCount(byte[] buffer, int count)
            {
                GetSync();
                _host.Run(AfterSyncBeforeCount);
                SendOne((byte)count, last: true);
                Send(buffer, count);
            }

            // Hst_SendBt_00: the bytes from index count-1 down to 0; 256 when count is 256.
            private void Send(byte[] buffer, int count)
            {
                GetSync();
                _host.Run(AfterSyncBeforeSend);
                for (int i = count - 1; i >= 0; i--)
                {
                    SendOne(buffer[i], last: i == 0);
                }
            }

            // Hst_SendByte_2: one byte as four line pairs. The microseconds between the
            // writes are the cycles of the instructions between the STA/STX cia2base lines:
            // both lines low at 0, bits 4 and 5 at 9, bits 6 and 7 at 22, bits 3 and 1 at
            // 33 (NibbleTab2), bits 2 and 0 at 43 (E9825), lines let go (or, after the last
            // byte, CLOCK low: Hst_RecvByte_3) at 60, the next byte at 90 at the soonest.
            private void SendOne(byte value, bool last)
            {
                Set(clock: true, data: true);
                _host.Run(9);
                Set(clock: (value & 0x10) != 0, data: (value & 0x20) != 0);
                _host.Run(13);
                Set(clock: (value & 0x40) != 0, data: (value & 0x80) != 0);
                _host.Run(11);
                Set(clock: (value & 0x08) != 0, data: (value & 0x02) != 0);
                _host.Run(10);
                Set(clock: (value & 0x04) != 0, data: (value & 0x01) != 0);
                _host.Run(17);
                Set(clock: last, data: false);
                _host.Run(30);
            }

            // Hst_RecvByte: bytes arrive for index count-1 down to 0. Per byte: both lines
            // low at 0 (TURBO_DD00_CPY), let go at 7, the port read at 16, 26, 38 and 50,
            // the next byte at 89; after the last byte CLOCK low at 75 (Hst_RecvByte_3).
            private byte[] Receive(int count)
            {
                byte[] buffer = new byte[count];
                GetSync();
                _host.Run(AfterSyncBeforeReceive);
                for (int i = count - 1; i >= 0; i--)
                {
                    Set(clock: true, data: true);
                    _host.Run(7);
                    Set(clock: false, data: false);
                    _host.Run(9);
                    int first = ReadPair();
                    _host.Run(10);
                    int second = ReadPair();
                    _host.Run(12);
                    int third = ReadPair();
                    _host.Run(12);
                    int fourth = ReadPair();

                    // The source's arithmetic: the first two readings index NibbleTab for
                    // the low four bits (each bit turned over), the last two are the high
                    // four bits as read.
                    int index = first | (second << 2);
                    int low = ((~index & 1) << 3) | (~index & 2) | (~index & 4) | ((~index & 8) >> 3);
                    int high = (fourth << 6) | (third << 4);
                    buffer[i] = (byte)(high | low);

                    if (i > 0)
                    {
                        _host.Run(39);
                    }
                    else
                    {
                        _host.Run(25);
                        Set(clock: true, data: false);
                    }
                }
                return buffer;
            }

            // The two input bits of the computer's port as a number: bit 1 = DATA is high,
            // bit 0 = CLOCK is high (port bits 7 and 6).
            private int ReadPair()
            {
                return (_lines.DataIn ? 0 : 2) | (_lines.ClockIn ? 0 : 1);
            }

            // GetSync: let go of both lines and wait until DATA is high (the drive is ready).
            private void GetSync()
            {
                Set(clock: false, data: false);
                WaitData(low: false, "GetSync: the drive program never let go of DATA");
            }

            private void Set(bool clock, bool data)
            {
                _lines.SetLines(atn: false, clk: clock, data: data);
            }

            private void WaitData(bool low, string failure)
            {
                for (long i = 0; i < WaitLimitMicroseconds; i++)
                {
                    if (_lines.DataIn == low)
                    {
                        return;
                    }
                    _host.Run(1);
                }
                Assert.Fail(failure + ". " + _host.Describe());
            }
        }
    }
}
