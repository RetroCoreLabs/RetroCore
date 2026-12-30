//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using NUnit.Framework;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// Tests for reading <c>.woz</c> bit-stream disks: the file reader, the turning disk, and the
    /// Disk II card running the real 341-0028 P6 sequencer PROM.
    /// </summary>
    /// <remarks>
    /// The P6 PROM is Apple's and is not in the repository. The tests that need it read it from
    /// the Apple II ROMs folder (as <c>3410028A.bin</c>) and FAIL with a plain message when it is
    /// not there, so a missing chip is never mistaken for a pass. The WOZ files are built here, in
    /// the layout of the WOZ 2 and WOZ 1 references (applesaucefdc.com).
    /// </remarks>
    [TestFixture]
    public class DiskIIWozTests
    {
        private const int CpuClockHz = 1022727;

        // Card soft switches, relative to $C0E0 for slot 6.
        private const byte MotorOff = 8, MotorOn = 9, Drive1 = 10, DataShift = 12, ReadMode = 14;

        // A sync byte is written as FF and two 0 bits, so the sequencer falls into step with it.
        private const int SyncBits = 10;

        // The sector layout DiskIIGcr.EncodeTrack writes: 40 sync, a 14-byte address field,
        // 8 sync, a 349-byte data field.
        private const int SectorNibbles = 411;

        [Test]
        public void Parse_Woz2_ReadsTheMapTheTracksAndTheBitTiming()
        {
            byte[] bits = { 0xD5, 0xAA, 0x96, 0x80 };
            byte[] file = BuildWoz2(new[] { bits }, new[] { 25 }, MapOneTrack(), 28, writeProtected: true, withCrc: true);

            WozImage image = WozImage.Parse(file);

            Assert.That(image.Version, Is.EqualTo(2));
            Assert.That(image.WriteProtected, Is.True);
            Assert.That(image.BitTiming, Is.EqualTo(28));
            Assert.That(image.Creator, Is.EqualTo("RetroCore test"));
            Assert.That(image.TrackCount, Is.EqualTo(1));
            Assert.That(image.TrackAt(0), Is.EqualTo(0));
            Assert.That(image.TrackAt(1), Is.EqualTo(0), "quarter track 1 is mapped to the same track");
            Assert.That(image.TrackAt(2), Is.EqualTo(-1), "an unmapped quarter track has no track");
            Assert.That(image.BitCount(0), Is.EqualTo(25));
            // D5 = 1101 0101, high bit first.
            int[] expected = { 1, 1, 0, 1, 0, 1, 0, 1 };
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.That(image.Bit(0, i), Is.EqualTo(expected[i]), "bit " + i);
            }
            Assert.That(image.Bit(0, 24), Is.EqualTo(1), "the 25th bit is the top bit of 0x80");
        }

        [Test]
        public void Parse_Woz1_ReadsTheFixedSizeTrackRecords()
        {
            byte[] bits = { 0xFF, 0x3F, 0xCF };
            byte[] file = BuildWoz1(bits, 20);

            WozImage image = WozImage.Parse(file);

            Assert.That(image.Version, Is.EqualTo(1));
            Assert.That(image.BitTiming, Is.EqualTo(WozImage.DefaultBitTiming));
            Assert.That(image.BitCount(0), Is.EqualTo(20));
            Assert.That(image.Bit(0, 8), Is.EqualTo(0));
            Assert.That(image.Bit(0, 10), Is.EqualTo(1));
        }

        [Test]
        public void Parse_ADamagedFile_IsRefusedByItsCrc()
        {
            byte[] file = BuildWoz2(new[] { new byte[] { 0xFF } }, new[] { 8 }, MapOneTrack(), 32, writeProtected: false, withCrc: true);
            file[file.Length - 1] ^= 0x01;

            InvalidDataException e = Assert.Throws<InvalidDataException>(() => WozImage.Parse(file))!;
            Assert.That(e.Message, Does.Contain("CRC"));
        }

        [Test]
        public void Parse_A35InchDisk_IsRefused()
        {
            byte[] file = BuildWoz2(new[] { new byte[] { 0xFF } }, new[] { 8 }, MapOneTrack(), 32, writeProtected: false, withCrc: false);
            file[12 + 8 + 1] = 2;   // INFO disk type: 2 = 3.5"

            InvalidDataException e = Assert.Throws<InvalidDataException>(() => WozImage.Parse(file))!;
            Assert.That(e.Message, Does.Contain("3.5"));
        }

        [Test]
        public void Parse_FluxTracks_AreRefusedInPlainWords()
        {
            byte[] file = BuildWoz2(new[] { new byte[] { 0xFF } }, new[] { 8 }, MapOneTrack(), 32, writeProtected: false, withCrc: false);
            file[12 + 8] = 3;                       // INFO version 3
            file[12 + 8 + 46] = 1;                  // FLUX block: not 0, so flux tracks are present

            InvalidDataException e = Assert.Throws<InvalidDataException>(() => WozImage.Parse(file))!;
            Assert.That(e.Message, Does.Contain("flux"));
        }

        [Test]
        public void Parse_NotAWozFile_IsRefused()
        {
            Assert.That(WozImage.LooksLikeWoz(new byte[DiskIIGcr.DiskImageSize]), Is.False);
            Assert.Throws<InvalidDataException>(() => WozImage.Parse(new byte[64]));
        }

        [Test]
        public void Drive_MovingTheHead_KeepsThePlaceInProportion()
        {
            byte[][] tracks = { new byte[1000], new byte[2000] };
            byte[] map = new byte[WozImage.QuarterTracks];
            map.AsSpan().Fill(WozImage.NoTrack);
            map[0] = 0;
            map[4] = 1;
            WozImage image = WozImage.Parse(BuildWoz2(tracks, new[] { 8000, 16000 }, map, 32, false, false));
            DiskIIWozDrive drive = new DiskIIWozDrive(image, CpuClockHz);

            // 4 µs cells at 2 x 1 022 727 clocks a second: 8.18 clocks a cell, so 8182 clocks
            // turn the disk 1000 cells (the remainder is below one cell).
            for (int i = 0; i < 8182; i++)
            {
                drive.Clock();
            }
            Assert.That(drive.BitPosition, Is.EqualTo(1000));

            drive.MoveHead(4);
            Assert.That(drive.Track, Is.EqualTo(1));
            Assert.That(drive.BitPosition, Is.EqualTo(2000), "twice as long a track, so twice the bit");

            drive.MoveHead(2);
            Assert.That(drive.Track, Is.EqualTo(-1));
            Assert.That(drive.BitPosition, Is.EqualTo(2000 * DiskIIWozDrive.EmptyTrackBits / 16000));
        }

        /// <summary>
        /// A sector image's track, with the head coming down in the middle of a data byte, is read
        /// in step within one turn: every address field of the track is found and checks out.
        /// </summary>
        /// <remarks>
        /// That is the job of the sync bytes being 10 bit cells (FF and two zeros): the extra zeros
        /// drag the sequencer back onto the byte boundaries, wherever it started. The track is
        /// rotated so it starts 2000 + k cells in, which is inside sector 0's data field, for 16
        /// values of k.
        /// </remarks>
        [Test]
        public void SectorImageTrack_HeadDownMidByte_FallsIntoStepWithinOneTurn()
        {
            byte[] p6 = RealSequencerRom();
            byte[] bits = DiskIIGcr.EncodeTrackBits(FakeDisk().AsSpan(0, DiskIIGcr.TrackImageSize), 0, 254, DiskIIGcr.Dos33Interleave, out int bitCount);
            for (int k = 0; k < 16; k++)
            {
                int start = 2000 + k;
                byte[] rotated = new byte[bits.Length];
                for (int i = 0; i < bitCount; i++)
                {
                    int from = (start + i) % bitCount;
                    if ((bits[from >> 3] & (0x80 >> (from & 7))) != 0)
                    {
                        rotated[i >> 3] |= (byte)(0x80 >> (i & 7));
                    }
                }
                WozImage image = WozImage.Parse(BuildWoz2(new[] { rotated }, new[] { bitCount }, MapOneTrack(), WozImage.DefaultBitTiming, writeProtected: true, withCrc: true));
                long cycles = 0;
                DiskIICard card = new DiskIICard(new byte[256], p6, () => cycles, CpuClockHz);
                card.MountWoz(image);
                card.ReadIo(Drive1, 0);
                card.ReadIo(ReadMode, 0);
                card.ReadIo(MotorOn, 0);

                // One turn is 200 ms; poll every 7 cycles for that long.
                long end = CpuClockHz / 5;
                byte[] stream = new byte[8000];
                int count = 0;
                bool wasReady = false;
                while (cycles < end && count < stream.Length)
                {
                    cycles += 7;
                    byte value = card.ReadIo(DataShift, 0);
                    bool ready = (value & 0x80) != 0;
                    if (ready && !wasReady)
                    {
                        stream[count++] = value;
                    }
                    wasReady = ready;
                }

                bool[] found = new bool[DiskIIGcr.SectorsPerTrack];
                int foundCount = 0;
                for (int i = 0; i + 11 < count; i++)
                {
                    if (stream[i] != 0xD5 || stream[i + 1] != 0xAA || stream[i + 2] != 0x96)
                    {
                        continue;
                    }
                    byte volume = DiskIIGcr.Decode44(stream[i + 3], stream[i + 4]);
                    byte track = DiskIIGcr.Decode44(stream[i + 5], stream[i + 6]);
                    byte sector = DiskIIGcr.Decode44(stream[i + 7], stream[i + 8]);
                    byte check = DiskIIGcr.Decode44(stream[i + 9], stream[i + 10]);
                    if ((volume ^ track ^ sector) == check && track == 0 && sector < 16 && !found[sector])
                    {
                        found[sector] = true;
                        foundCount++;
                    }
                }
                Assert.That(foundCount, Is.EqualTo(DiskIIGcr.SectorsPerTrack), "head down at cell " + start + ": address fields found in one turn");
            }
        }

        [Test]
        public void Card_WithTheRealSequencer_ReadsTheSectorsBackFromWozBits()
        {
            byte[] p6 = RealSequencerRom();
            byte[] disk = FakeDisk();
            WozImage image = WozImage.Parse(DiskToWoz(disk));
            long cycles = 0;
            DiskIICard card = new DiskIICard(new byte[256], p6, () => cycles, CpuClockHz);
            card.MountWoz(image);
            card.ReadIo(Drive1, 0);
            card.ReadIo(ReadMode, 0);
            card.ReadIo(MotorOn, 0);

            // Poll the data register every 7 cycles, as LDA $C0EC,X / BPL does, and keep each byte
            // the moment its top bit comes up.
            byte[] stream = new byte[20000];
            int count = 0;
            bool wasReady = false;
            while (count < stream.Length)
            {
                cycles += 7;
                byte value = card.ReadIo(DataShift, 0);
                bool ready = (value & 0x80) != 0;
                if (ready && !wasReady)
                {
                    stream[count++] = value;
                }
                wasReady = ready;
            }

            // Every sector of track 0 must be there, with the right address field and data.
            Span<byte> sector = stackalloc byte[DiskIIGcr.SectorSize];
            bool[] found = new bool[DiskIIGcr.SectorsPerTrack];
            int foundCount = 0;
            for (int i = 0; i + 14 + 8 + 349 < count; i++)
            {
                if (stream[i] != 0xD5 || stream[i + 1] != 0xAA || stream[i + 2] != 0x96)
                {
                    continue;
                }
                byte track = DiskIIGcr.Decode44(stream[i + 5], stream[i + 6]);
                byte physical = DiskIIGcr.Decode44(stream[i + 7], stream[i + 8]);
                Assert.That(track, Is.EqualTo(0));
                int d = i + 14;
                while (stream[d] != 0xD5)
                {
                    d++;
                }
                Assert.That(stream[d + 1], Is.EqualTo(0xAA));
                Assert.That(stream[d + 2], Is.EqualTo(0xAD));
                Assert.That(DiskIIGcr.TryDecodeSector(stream.AsSpan(d + 3, 343), sector), Is.True, "sector " + physical + " data decodes");
                int logical = DiskIIGcr.Dos33Interleave[physical];
                for (int b = 0; b < DiskIIGcr.SectorSize; b++)
                {
                    Assert.That(sector[b], Is.EqualTo(disk[logical * 256 + b]), "sector " + physical + " byte " + b);
                }
                if (!found[physical])
                {
                    found[physical] = true;
                    foundCount++;
                }
            }
            Assert.That(foundCount, Is.EqualTo(DiskIIGcr.SectorsPerTrack), "every sector of track 0 is read back");
        }

        [Test]
        public void Card_WithTheMotorOff_TheDiskStopsAfterOneSecond()
        {
            byte[] p6 = RealSequencerRom();
            WozImage image = WozImage.Parse(DiskToWoz(FakeDisk()));
            long cycles = 0;
            DiskIICard card = new DiskIICard(new byte[256], p6, () => cycles, CpuClockHz);
            card.MountWoz(image);
            card.ReadIo(Drive1, 0);
            card.ReadIo(ReadMode, 0);
            card.ReadIo(MotorOn, 0);
            cycles += 1000;
            card.ReadIo(MotorOff, 0);

            cycles += CpuClockHz / 2;
            card.ReadIo(DataShift, 0);
            int halfSecond = card.WozDrive!.BitPosition;
            cycles += CpuClockHz;
            card.ReadIo(DataShift, 0);
            int later = card.WozDrive.BitPosition;
            cycles += CpuClockHz;
            card.ReadIo(DataShift, 0);

            Assert.That(card.MotorOn, Is.False, "the switch is off at once");
            Assert.That(later, Is.Not.EqualTo(halfSecond), "the disk turns on until one second after the switch");
            Assert.That(card.WozDrive.BitPosition, Is.EqualTo(later), "and then it stands still");
        }

        [Test]
        public void Card_AStillDisk_GivesTheSameSequencerStateLongGapOrShort()
        {
            byte[] p6 = RealSequencerRom();
            WozImage image = WozImage.Parse(DiskToWoz(FakeDisk()));
            long slowCycles = 0, fastCycles = 0;
            DiskIICard everyCycle = new DiskIICard(new byte[256], p6, () => slowCycles, CpuClockHz);
            DiskIICard oneGap = new DiskIICard(new byte[256], p6, () => fastCycles, CpuClockHz);
            everyCycle.MountWoz(image);
            oneGap.MountWoz(image);
            // Motor off: the sequencer runs with no read pulse. Q7 high and Q6 low is write mode,
            // where the state machine keeps stepping round its states, so a wrong number of clocks
            // shows up in the state (sense write protect would settle at $FF and hide it).
            const byte WriteMode = 15;
            everyCycle.ReadIo(WriteMode, 0);
            oneGap.ReadIo(WriteMode, 0);

            const long Gap = 123457;
            for (long i = 0; i < Gap; i++)
            {
                slowCycles++;
                everyCycle.ReadIo(0, 0);   // phase 0 off: changes nothing but runs the sequencer
            }
            fastCycles += Gap;
            oneGap.ReadIo(0, 0);

            Assert.That(oneGap.Sequencer!.State, Is.EqualTo(everyCycle.Sequencer!.State));
            Assert.That(oneGap.Sequencer.Register, Is.EqualTo(everyCycle.Sequencer.Register));
            int stateNow = everyCycle.Sequencer.State;
            slowCycles++;
            everyCycle.ReadIo(0, 0);
            Assert.That(everyCycle.Sequencer.State, Is.Not.EqualTo(stateNow), "write mode keeps the state moving, so the check above means something");
        }

        /// <summary>
        /// The whole read path with real parts only: the real DOS 3.3 System Master, turned into a
        /// WOZ bit stream, boots through the real P5 boot ROM, the real P6 sequencer and DOS's own
        /// disk code to the greeting and the Applesoft prompt.
        /// </summary>
        [Test]
        public void RealDos33_AsAWozDisk_BootsThroughTheRealSequencer()
        {
            string disks = RetroCorePaths.GetDeclaredMediaPath(typeof(AppleIIPlusMachine), MachineMediaType.Disks);
            string path = Path.Combine(disks, "Apple_DOS_v3.3_1980_Apple.do");
            Assert.That(File.Exists(path), Is.True, "The DOS 3.3 System Master disk must be at " + path + " for this test.");
            RealSequencerRom();

            AppleIIPlusMachine machine = new AppleIIPlusMachine();
            machine.Cpu.TurboMode = true;
            bool mounted = machine.LoadWoz(DiskToWoz(File.ReadAllBytes(path)));
            Assert.That(mounted, Is.True, "the WOZ disk mounts (needs 341-0027 and 341-0028 in the ROMs folder)");

            const int Cap = 60_000_000;
            const int Batch = 1_000_000;
            string screen = string.Empty;
            for (int done = 0; done < Cap; done += Batch)
            {
                for (int i = 0; i < Batch; i++)
                {
                    machine.Run(1);
                }
                screen = ReadTextPage1(machine);
                if (screen.Contains("DOS VERSION 3.3") && screen.Contains("]"))
                {
                    break;
                }
            }

            // Where it stopped, for a failure: still in the boot ROM ($C6xx), in DOS's disk code or elsewhere.
            DiskIICard card = (DiskIICard)machine.Slots.CardInSlot(6)!;
            string where = "PC=$" + machine.MOS6502.Registers.State.PC.ToString("X4") + ", half track " + card.HalfTrack
                + ", motor " + (card.MotorOn ? "on" : "off") + ", sequencer state " + card.Sequencer!.State
                + ", register $" + card.Sequencer.Register.ToString("X2") + "\n";
            Assert.That(screen, Does.Contain("DOS VERSION 3.3"), "the greeting never came up: " + where + screen);
            Assert.That(screen, Does.Contain("]"), "DOS never handed over to Applesoft: " + where + screen);
        }

        /// <summary>
        /// A real WOZ disk made by Applesauce boots: the head leaves track 0 and the program turns the
        /// hi-res screen on, with the CPU out of the boot ROM.
        /// </summary>
        /// <remarks>
        /// Run by name with the disk as a run setting, for example
        /// <c>dotnet test --filter RealWoz_Boots -- TestRunParameters.Parameter(name="wozDisk", value="path")</c>.
        /// Checked 2026-11-01 with three Woz-a-day disks from the Internet Archive (Hard Hat Mack,
        /// Crossfire, Donkey Kong; WOZ 1, Applesauce v1.0.1 and v1.0.2).
        /// </remarks>
        [Test]
        [Explicit("Needs a real .woz disk, given as the wozDisk run setting.")]
        public void RealWoz_Boots_IntoHiResGraphics()
        {
            string? path = TestContext.Parameters["wozDisk"];
            Assert.That(path, Is.Not.Null.And.Not.Empty, "Give the disk as the wozDisk run setting.");
            Assert.That(File.Exists(path), Is.True, "No file at " + path);
            RealSequencerRom();

            AppleIIPlusMachine machine = new AppleIIPlusMachine();
            machine.Cpu.TurboMode = true;
            Assert.That(machine.LoadWoz(File.ReadAllBytes(path!)), Is.True, "the WOZ disk mounts");
            DiskIICard card = (DiskIICard)machine.Slots.CardInSlot(6)!;

            const int Cap = 60_000_000;
            const int Batch = 100_000;
            int highestHalfTrack = 0;
            bool graphics = false;
            int done = 0;
            for (; done < Cap && !graphics; done += Batch)
            {
                for (int i = 0; i < Batch; i++)
                {
                    machine.Run(1);
                    if (card.HalfTrack > highestHalfTrack)
                    {
                        highestHalfTrack = card.HalfTrack;
                    }
                }
                uint pc = machine.MOS6502.Registers.State.PC;
                graphics = !machine.SoftSwitches.TextMode && machine.SoftSwitches.HiRes && (pc < 0xC600 || pc > 0xC6FF)
                    && LitHiResBytes(machine) >= 1024;
            }
            TestContext.Out.WriteLine(Path.GetFileName(path) + ": " + done + " instructions, highest half track " + highestHalfTrack
                + ", PC=$" + machine.MOS6502.Registers.State.PC.ToString("X4") + ", lit hi-res bytes " + LitHiResBytes(machine));

            Assert.That(highestHalfTrack, Is.GreaterThan(0), "the head never left track 0");
            Assert.That(graphics, Is.True, "the program never showed a hi-res picture (hi-res on and at least 1024 lit bytes)");
        }

        // The real 341-0028 P6 PROM from the Apple II ROMs folder; fails the test when it is not there.
        internal static byte[] RealSequencerRom()
        {
            string roms = RetroCorePaths.GetMachineRomsRoot(typeof(AppleIIPlusMachine));
            string path = Path.Combine(roms, "3410028A.bin");
            Assert.That(File.Exists(path), Is.True, "The Disk II sequencer PROM (341-0028, 256 bytes) must be at " + path + " for this test.");
            byte[] rom = File.ReadAllBytes(path);
            Assert.That(rom.Length, Is.EqualTo(DiskIISequencer.RomSize));
            return rom;
        }

        private static byte[] FakeDisk()
        {
            byte[] d = new byte[DiskIIGcr.DiskImageSize];
            for (int i = 0; i < d.Length; i++)
            {
                d[i] = (byte)(i * 7 + (i >> 8));
            }
            return d;
        }

        private static byte[] MapOneTrack()
        {
            byte[] map = new byte[WozImage.QuarterTracks];
            map.AsSpan().Fill(WozImage.NoTrack);
            map[0] = 0;
            map[1] = 0;
            return map;
        }

        // A DOS-order sector image as a WOZ 2 disk: each track is DiskIIGcr's nibbles, written the
        // way a drive writes them, sync bytes 10 bits long and every other byte 8; each track on
        // quarter tracks 4t - 1 to 4t + 1, as the WOZ reference maps a whole track.
        internal static byte[] DiskToWoz(byte[] disk, bool writeProtected = true)
        {
            byte[][] tracks = new byte[DiskIIGcr.Tracks][];
            int[] bitCounts = new int[DiskIIGcr.Tracks];
            byte[] map = new byte[WozImage.QuarterTracks];
            map.AsSpan().Fill(WozImage.NoTrack);
            for (int t = 0; t < DiskIIGcr.Tracks; t++)
            {
                byte[] nibbles = DiskIIGcr.EncodeTrack(disk.AsSpan(t * DiskIIGcr.TrackImageSize, DiskIIGcr.TrackImageSize), t, 254, DiskIIGcr.Dos33Interleave);
                byte[] bits = new byte[(nibbles.Length * SyncBits + 7) / 8];
                int at = 0;
                for (int i = 0; i < nibbles.Length; i++)
                {
                    int inSector = i % SectorNibbles;
                    bool sync = inSector < 40 || (inSector >= 54 && inSector < 62);
                    for (int b = 7; b >= 0; b--)
                    {
                        if (((nibbles[i] >> b) & 1) != 0)
                        {
                            bits[at >> 3] |= (byte)(0x80 >> (at & 7));
                        }
                        at++;
                    }
                    if (sync)
                    {
                        at += SyncBits - 8;
                    }
                }
                tracks[t] = bits;
                bitCounts[t] = at;
                for (int q = 4 * t - 1; q <= 4 * t + 1; q++)
                {
                    if (q >= 0)
                    {
                        map[q] = (byte)t;
                    }
                }
            }
            return BuildWoz2(tracks, bitCounts, map, WozImage.DefaultBitTiming, writeProtected, withCrc: true);
        }

        // A WOZ 2 file: header, INFO (60 bytes), TMAP (160), TRKS (160 entries of 8, then the
        // track data in 512-byte blocks from block 3).
        private static byte[] BuildWoz2(byte[][] tracks, int[] bitCounts, byte[] map, int bitTiming, bool writeProtected, bool withCrc)
        {
            int dataBlocks = 0;
            for (int t = 0; t < tracks.Length; t++)
            {
                dataBlocks += (tracks[t].Length + 511) / 512;
            }
            byte[] file = new byte[1536 + dataBlocks * 512];
            Encoding.ASCII.GetBytes("WOZ2").CopyTo(file, 0);
            file[4] = 0xFF; file[5] = 0x0A; file[6] = 0x0D; file[7] = 0x0A;

            int info = 12;
            WriteChunk(file, info, "INFO", 60);
            file[info + 8] = 2;                         // INFO version
            file[info + 9] = 1;                         // 5.25"
            file[info + 10] = (byte)(writeProtected ? 1 : 0);
            Encoding.ASCII.GetBytes("RetroCore test".PadRight(32)).CopyTo(file, info + 13);
            file[info + 8 + 37] = 1;                    // sides
            file[info + 8 + 39] = (byte)bitTiming;

            int tmap = info + 8 + 60;
            WriteChunk(file, tmap, "TMAP", WozImage.QuarterTracks);
            map.CopyTo(file, tmap + 8);

            int trks = tmap + 8 + WozImage.QuarterTracks;
            WriteChunk(file, trks, "TRKS", file.Length - trks - 8);
            int block = 3;
            for (int t = 0; t < tracks.Length; t++)
            {
                int blocks = (tracks[t].Length + 511) / 512;
                int entry = trks + 8 + t * 8;
                BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(entry), (ushort)block);
                BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(entry + 2), (ushort)blocks);
                BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(entry + 4), (uint)bitCounts[t]);
                tracks[t].CopyTo(file, block * 512);
                block += blocks;
            }
            if (withCrc)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(8), WozImage.Crc32(file.AsSpan(12)));
            }
            return file;
        }

        // A WOZ 1 file with one track: its 6656-byte record holds the bits, the bytes used at
        // 6646 and the bit count at 6648.
        private static byte[] BuildWoz1(byte[] bits, int bitCount)
        {
            const int Record = 6656;
            byte[] file = new byte[12 + 8 + 60 + 8 + WozImage.QuarterTracks + 8 + Record];
            Encoding.ASCII.GetBytes("WOZ1").CopyTo(file, 0);
            file[4] = 0xFF; file[5] = 0x0A; file[6] = 0x0D; file[7] = 0x0A;
            int info = 12;
            WriteChunk(file, info, "INFO", 60);
            file[info + 8] = 1;
            file[info + 9] = 1;
            int tmap = info + 8 + 60;
            WriteChunk(file, tmap, "TMAP", WozImage.QuarterTracks);
            byte[] map = MapOneTrack();
            map.CopyTo(file, tmap + 8);
            int trks = tmap + 8 + WozImage.QuarterTracks;
            WriteChunk(file, trks, "TRKS", Record);
            bits.CopyTo(file, trks + 8);
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(trks + 8 + 6646), (ushort)bits.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(trks + 8 + 6648), (ushort)bitCount);
            return file;
        }

        private static void WriteChunk(byte[] file, int at, string id, int size)
        {
            Encoding.ASCII.GetBytes(id).CopyTo(file, at);
            BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(at + 4), (uint)size);
        }

        // The bytes of the hi-res page on show ($2000 or $4000, 8 KB) with any dot lit.
        private static int LitHiResBytes(AppleIIMachine machine)
        {
            uint start = machine.SoftSwitches.Page2 ? 0x4000u : 0x2000u;
            int lit = 0;
            for (uint a = 0; a < 0x2000; a++)
            {
                if ((machine.Bus.ReadMemory(start + a) & 0x7F) != 0)
                {
                    lit++;
                }
            }
            return lit;
        }

        // Text page 1 ($0400-$07FF) as 24 lines, in the Apple II's interleaved row order.
        private static string ReadTextPage1(AppleIIMachine machine)
        {
            StringBuilder all = new StringBuilder(24 * 41);
            for (int row = 0; row < 24; row++)
            {
                int rowOffset = ((row & 0x07) << 7) + ((row >> 3) * 40);
                for (int col = 0; col < 40; col++)
                {
                    byte b = machine.Bus.ReadMemory((uint)(0x0400 + rowOffset + col));
                    byte a = (byte)(b & 0x7F);
                    if (a < 0x20)
                    {
                        a = (byte)(a + 0x40);
                    }
                    all.Append((char)a);
                }
                all.Append('\n');
            }
            return all.ToString();
        }
    }
}
