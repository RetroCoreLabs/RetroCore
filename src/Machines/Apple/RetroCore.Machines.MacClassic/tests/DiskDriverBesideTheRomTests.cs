//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using NUnit.Framework;

namespace RetroCore.Machines.MacClassic.Tests
{
    /// <summary>
    /// The same Device Manager calls to <c>.Sony</c> on a Macintosh Plus twice: to the driver in the ROM
    /// as Apple shipped it, on the emulated floppy chip, and to the driver that works through the host.
    /// Both must give a program the same answers.
    /// </summary>
    [TestFixture]
    public class DiskDriverBesideTheRomTests
    {
        // Plain RAM, above the system heap of a ROM that waits for a disk.
        private const uint Program = 0x30000;
        private const uint ParameterBlock = 0x30100;
        private const uint TagBuffer = 0x30200;
        private const uint Buffer = 0x31000;
        private const uint ProgramEnd = Program + 0x10;

        // Trap words of the Device Manager (Inside Macintosh II-178 to II-186).
        private const ushort Read = 0xA002, Write = 0xA003, Control = 0xA004, Status = 0xA005;

        // Parameter block (Inside Macintosh II-181).
        private const uint IoResult = 16, IoVRefNum = 22, IoRefNum = 24, CsCode = 26, CsParam = 28, IoBuffer = 32, IoReqCount = 36, IoActCount = 40, IoPosMode = 44, IoPosOffset = 46;

        // UTableBase, the unit table (Inside Macintosh II-192); .Sony is reference number -5, unit 4.
        private const uint UTableBase = 0x11C;

        // The Macintosh Plus with a disk whose every byte is known in drive 1, and a program at the wheel.
        private static MacClassicMachine Start(MacFloppyMode mode, byte[] disk, bool isProtected = false)
        {
            byte[]? rom = MacClassicBootTests.FindStockRom();
            if (rom == null) Assert.Ignore("Stock 128 KB Mac Plus ROM not found, so its disk driver cannot be run.");
            MacClassicMachine machine = new MacClassicMachine("Plus", mode);
            Assert.That(machine.LoadRom(rom!), Is.True);
            machine.Reset();
            for (int i = 0; i < 30; i++) machine.Run(1_000_000);

            // From here on the ROM's start-up code does not run, so it does not touch the disk.
            WriteWord(machine, ProgramEnd, 0x60FE);
            machine.Cpu68000.State.PC = ProgramEnd;
            machine.Cpu68000.State.SupervisorFlag = 1;
            if (disk.Length > 0)
            {
                using MemoryStream image = new MemoryStream(disk);
                Assert.That(machine.Storage.Mount("floppy", 0, image, "test.img", isProtected), Is.True);
            }
            machine.Run(3_000_000);   // the ROM's driver sees the disk from its own interrupt task
            return machine;
        }

        private static byte[] PatternDisk(int kilobytes)
        {
            byte[] disk = new byte[kilobytes * 1024];
            for (int i = 0; i < disk.Length; i++) disk[i] = (byte)(i * 7 + (i >> 9) * 3);
            return disk;
        }

        // Clears the parameter block and fills in what every call has.
        private static void Prepare(MacClassicMachine machine, int drive = 1)
        {
            for (uint i = 0; i < 0x80; i++) machine.Bus.WriteMemory(ParameterBlock + i, 0);
            WriteWord(machine, ParameterBlock + IoRefNum, 0xFFFB);
            WriteWord(machine, ParameterBlock + IoVRefNum, (uint)drive);
        }

        private static short Transfer(MacClassicMachine machine, ushort trap, int drive, uint count, uint offset, ushort mode = 1)
        {
            Prepare(machine, drive);
            WriteLong(machine, ParameterBlock + IoBuffer, Buffer);
            WriteLong(machine, ParameterBlock + IoReqCount, count);
            WriteWord(machine, ParameterBlock + IoPosMode, mode);
            WriteLong(machine, ParameterBlock + IoPosOffset, offset);
            return Call(machine, trap);
        }

        private static short Call(MacClassicMachine machine, ushort trap, int drive, ushort code, uint parameter = 0)
        {
            Prepare(machine, drive);
            WriteWord(machine, ParameterBlock + CsCode, code);
            WriteLong(machine, ParameterBlock + CsParam, parameter);
            return Call(machine, trap);
        }

        // move #$2000,sr / lea pb,a0 / trap / nop / nop / bra.s *
        private static short Call(MacClassicMachine machine, ushort trap)
        {
            WriteWord(machine, Program, 0x46FC);
            WriteWord(machine, Program + 2, 0x2000);
            WriteWord(machine, Program + 4, 0x41F9);
            WriteLong(machine, Program + 6, ParameterBlock);
            WriteWord(machine, Program + 10, trap);
            WriteWord(machine, Program + 12, 0x4E71);
            WriteWord(machine, Program + 14, 0x4E71);
            WriteWord(machine, ProgramEnd, 0x60FE);
            machine.Cpu68000.State.PC = Program;
            // Short slices: the disk turns on after the call, and the next call may need to know where it is.
            for (int i = 0; i < 20_000 && machine.Cpu68000.State.PC != ProgramEnd; i++) machine.Run(10_000);
            // An interrupt may be running at the moment the slice ends.
            for (int i = 0; i < 100_000 && machine.Cpu68000.State.PC != ProgramEnd; i++) machine.Run(1);
            Assert.That(machine.Cpu68000.State.PC, Is.EqualTo(ProgramEnd), "the call came back");
            Assert.That((short)machine.Cpu68000.State.D0, Is.EqualTo((short)ReadWord(machine, ParameterBlock + IoResult)), "D0 is ioResult");
            return (short)machine.Cpu68000.State.D0;
        }

        // Writes blocks 10 and 11 with the tags $10-$1B and $1C-$27; the tag buffer is set already.
        private static short WriteTwoBlocksWithTags(MacClassicMachine machine)
        {
            // The ROM's driver writes the first wanted sector that comes under the head, and low memory keeps
            // the tags of the sector written last (measured). Block 0 is read first, so that the head stands
            // behind sector 0 and block 10 comes before block 11.
            Assert.That(Transfer(machine, Read, 1, 512, 0), Is.Zero);
            for (uint i = 0; i < 24; i++) machine.Bus.WriteMemory(TagBuffer + i, (byte)(0x10 + i));
            return Transfer(machine, Write, 1, 1024, 5120);
        }

        private static uint DeviceControlEntry(MacClassicMachine machine)
        {
            uint handle = ReadLong(machine, ReadLong(machine, UTableBase) + 4 * 4);
            return ReadLong(machine, handle) & 0x00FF_FFFF;
        }

        private static string Bytes(MacClassicMachine machine, uint address, int count)
        {
            StringBuilder text = new StringBuilder();
            for (uint i = 0; i < count; i++) text.Append(machine.Bus.ReadMemory(address + i).ToString("X2"));
            return text.ToString();
        }

        private static uint ReadWord(MacClassicMachine machine, uint address) => ((uint)machine.Bus.ReadMemory(address) << 8) | machine.Bus.ReadMemory(address + 1);

        private static uint ReadLong(MacClassicMachine machine, uint address) => (ReadWord(machine, address) << 16) | ReadWord(machine, address + 2);

        private static void WriteWord(MacClassicMachine machine, uint address, uint value)
        {
            machine.Bus.WriteMemory(address, (byte)(value >> 8));
            machine.Bus.WriteMemory(address + 1, (byte)value);
        }

        private static void WriteLong(MacClassicMachine machine, uint address, uint value)
        {
            WriteWord(machine, address, value >> 16);
            WriteWord(machine, address + 2, value & 0xFFFF);
        }

        // One line for each call: what a program can see of its answer.
        private static string Answers(MacFloppyMode mode, int kilobytes, bool isProtected)
        {
            MacClassicMachine m = Start(mode, PatternDisk(kilobytes), isProtected);
            uint size = (uint)(kilobytes * 1024);
            StringBuilder log = new StringBuilder();
            void Moved(string what, short result)
            {
                log.AppendLine($"{what}: {result} count={ReadLong(m, ParameterBlock + IoActCount)} offset={ReadLong(m, ParameterBlock + IoPosOffset)} position={ReadLong(m, DeviceControlEntry(m) + 16)} data={Bytes(m, Buffer, 4)} DskErr={(short)ReadWord(m, 0x142)}");
            }
            void Answered(string what, short result) => log.AppendLine($"{what}: {result}");
            void Fill(uint address, int count, byte value)
            {
                for (uint i = 0; i < count; i++) m.Bus.WriteMemory(address + i, value);
            }

            Answered("status, no such drive", Call(m, Status, 9, 8));
            Moved("read two blocks", Transfer(m, Read, 1, 1024, 512));
            log.AppendLine("  " + DriveStatus(m));
            Moved("read at the mark", Transfer(m, Read, 1, 512, 0, 0));
            Moved("read from the mark", Transfer(m, Read, 1, 512, 512, 3));
            Moved("read-verify, the same", Transfer(m, Read, 1, 512, 2560, 1 + 64));
            m.Bus.WriteMemory(Buffer + 100, (byte)~m.Bus.ReadMemory(Buffer + 100));
            Moved("read-verify, not the same", Transfer(m, Read, 1, 512, 2560, 1 + 64));
            Moved("read nothing", Transfer(m, Read, 1, 0, 512));
            Moved("read part of a block", Transfer(m, Read, 1, 100, 0));
            Moved("read from inside a block", Transfer(m, Read, 1, 512, 100));
            Moved("read over the end", Transfer(m, Read, 1, 1024, size - 512));
            Moved("read past the end", Transfer(m, Read, 1, 512, size));
            Moved("write over the end", Transfer(m, Write, 1, 1024, size - 512));
            Moved("read the last block", Transfer(m, Read, 1, 512, size - 512));
            log.AppendLine("  " + DriveStatus(m));
            Moved("read, no disk", Transfer(m, Read, 2, 512, 0));
            Moved("write, no disk", Transfer(m, Write, 2, 512, 0));
            Moved("read, no such drive", Transfer(m, Read, 9, 512, 0));
            Fill(Buffer, 512, 0xA5);
            Moved("write", Transfer(m, Write, 1, 512, 5120));
            Fill(Buffer, 512, 0);
            Moved("read it back", Transfer(m, Read, 1, 512, 5120));
            Answered("verify the disk", Call(m, Control, 1, 5));
            Answered("track cache", Call(m, Control, 1, 9, 0x0001_0000));
            Answered("drive icon", Call(m, Control, 1, 21));
            Answered("media icon", Call(m, Control, 1, 22));
            Answered("unknown control call", Call(m, Control, 1, 99));
            Answered("unknown status call", Call(m, Status, 1, 99));
            Answered("set the tag buffer", Call(m, Control, 1, 8, TagBuffer));
            Moved("write with tags", WriteTwoBlocksWithTags(m));
            log.AppendLine("  file tags " + Bytes(m, 0x2FC, 12));
            Answered("no tag buffer", Call(m, Control, 1, 8));
            Answered("eject, no such drive", Call(m, Control, 9, 7));
            Answered("eject, no disk", Call(m, Control, 2, 7));
            Answered("eject", Call(m, Control, 1, 7));
            log.AppendLine("  still mounted: " + m.Storage.IsMounted("floppy", 0));
            m.Run(8_000_000);
            Moved("read after the eject", Transfer(m, Read, 1, 512, 0));
            Answered("eject again", Call(m, Control, 1, 7));
            return log.ToString();
        }

        // The fields of a drive status record a program looks at. The write-protect byte is $FF from the
        // ROM and $80 here: only its bit 7 has a meaning (Inside Macintosh II-215).
        private static string DriveStatus(MacClassicMachine m)
        {
            Assert.That(Call(m, Status, 1, 8), Is.Zero);
            uint record = ParameterBlock + CsParam;
            return $"track {ReadWord(m, record)}, protected {m.Bus.ReadMemory(record + 2) >> 7}, disk in place {m.Bus.ReadMemory(record + 3)}, installed {m.Bus.ReadMemory(record + 4)}, sides {Bytes(m, record + 5, 1)}, queue type {Bytes(m, record + 10, 2)}, drive {Bytes(m, record + 12, 2)}, driver {Bytes(m, record + 14, 2)}, two-sided format {Bytes(m, record + 18, 1)}";
        }

        /// <summary>
        /// A disk is announced from the vertical retrace interrupt (Inside Macintosh II-212), also while no
        /// program calls SystemTask: the "Please insert the disk" box of the System does not call it.
        /// </summary>
        /// <param name="mode">The floppy path.</param>
        [TestCase(MacFloppyMode.EmulatedChip)]
        [TestCase(MacFloppyMode.PatchedRom)]
        public void ADiskPutIn_IsAnnounced_WhileTheProgramDoesNothing(MacFloppyMode mode)
        {
            // The ROM has no event queue while it waits for a start-up disk (measured), so a small routine
            // takes the place of _PostEvent (trap $A02F; the table of these traps starts at $400) and
            // writes down the event in A0, the message in D0 and how often it was called.
            const uint PostEventEntry = 0x400 + 0x2F * 4, Recorder = 0x30300, Event = 0x30400, Message = 0x30404, Calls = 0x30408;
            const uint DiskInserted = 7;
            MacClassicMachine machine = Start(mode, Array.Empty<byte>());
            ushort[] recorder =
            {
                0x23C8, 0x0003, 0x0400,     // move.l a0,Event
                0x23C0, 0x0003, 0x0404,     // move.l d0,Message
                0x52B9, 0x0003, 0x0408,     // addq.l #1,Calls
                0x7000,                     // moveq #0,d0
                0x4E75,                     // rts
            };
            for (int i = 0; i < recorder.Length; i++) WriteWord(machine, Recorder + (uint)i * 2, recorder[i]);
            WriteLong(machine, Calls, 0);
            WriteLong(machine, PostEventEntry, Recorder);
            machine.Run(3_000_000);
            Assert.That(ReadLong(machine, Calls), Is.Zero, "no disk, no event");

            using MemoryStream image = new MemoryStream(PatternDisk(800));
            Assert.That(machine.Storage.Mount("floppy", 0, image, "test.img", readOnly: false), Is.True);
            machine.Run(6_000_000);

            Assert.That(ReadLong(machine, Calls), Is.EqualTo(1), "one event for one disk");
            Assert.That(ReadWord(machine, Event + 2), Is.EqualTo(DiskInserted));
            Assert.That(ReadLong(machine, Message), Is.EqualTo(1), "the drive");
        }

        /// <summary>
        /// VIA port A bit 7 is the serial chip's request line: "can signal that the SCC has received a
        /// character" during a disk access (Inside Macintosh III-39). The ROM's disk driver takes a byte
        /// and puts it on the stack each time it finds the line low while it waits for a sector; with
        /// nothing received the line has to be high, or the stack grows into the heap.
        /// </summary>
        [Test]
        public void SerialRequestLine_IsHigh_WhenNothingWasReceived()
        {
            const uint VBufA = 0xEFFFFE;
            MacClassicMachine machine = Start(MacFloppyMode.EmulatedChip, Array.Empty<byte>());
            Assert.That(machine.Bus.ReadMemory(VBufA) & 0x80, Is.EqualTo(0x80));
        }

        /// <summary>
        /// Both drivers leave one Time Manager task that never runs: System 6.0.7 takes the first task of
        /// the list for the driver's, and disposes of it.
        /// </summary>
        /// <param name="mode">The floppy path.</param>
        [TestCase(MacFloppyMode.EmulatedChip)]
        [TestCase(MacFloppyMode.PatchedRom)]
        public void Open_LeavesATimerTaskThatNeverRuns(MacFloppyMode mode)
        {
            MacClassicMachine machine = Start(mode, Array.Empty<byte>());
            // $B30 leads to the Time Manager's variables; its queue header is 8 bytes in, so qHead is at 10
            // (measured on the Plus and SE ROMs, whose _InsTime puts tasks there).
            uint task = ReadLong(machine, ReadLong(machine, 0xB30) + 10);
            Assert.That(task, Is.Not.Zero, "a task is there");
            Assert.That(ReadLong(machine, task), Is.Zero, "it is the only one");
            Assert.That(ReadLong(machine, task + 10), Is.Zero, "its time is not running");
        }

        /// <summary>
        /// The file tags the ROM's driver leaves are those of the last block, wherever the disk stands when
        /// the comparison with the host's driver comes to this write.
        /// </summary>
        /// <param name="kilobytes">Size of the disk.</param>
        [TestCase(800)]
        [TestCase(400)]
        public void WriteWithTags_LeavesTheTagsOfTheLastBlock_WhereverTheDiskStands(int kilobytes)
        {
            // 16 steps of about 10 ms are more than one turn of track 0 (152 ms).
            const int Steps = 16, StepClocks = 80_000;
            MacClassicMachine machine = Start(MacFloppyMode.EmulatedChip, PatternDisk(kilobytes));
            Assert.That(Call(machine, Control, 1, 8, TagBuffer), Is.Zero);
            StringBuilder tags = new StringBuilder(), expected = new StringBuilder();
            for (int step = 0; step < Steps; step++)
            {
                Assert.That(Transfer(machine, Read, 1, 512, 0), Is.Zero);
                machine.Run(step * StepClocks);
                Assert.That(WriteTwoBlocksWithTags(machine), Is.Zero);
                tags.AppendLine($"{step}: {Bytes(machine, 0x2FC, 12)}");
                expected.AppendLine($"{step}: 1C1D1E1F2021222324252627");
            }
            Assert.That(tags.ToString(), Is.EqualTo(expected.ToString()));
        }

        /// <summary>
        /// The ROM's driver formats a disk, writes every block and reads it: each one is in its own place in
        /// the image, for all speed zones and both sides.
        /// </summary>
        /// <param name="kilobytes">Size of the disk.</param>
        [TestCase(800)]
        [TestCase(400)]
        public void FormattedAndWritten_EveryBlockIsInItsPlaceInTheImage(int kilobytes)
        {
            const int Blocks = 40, FormatDisk = 6;
            byte[] pattern = PatternDisk(kilobytes);
            MacClassicMachine machine = Start(MacFloppyMode.EmulatedChip, pattern);
            byte[] Image() => machine.StorageManager.ReadBlock(machine.Swim.ControllerId, 0, 0, pattern.Length);
            Assert.That(Call(machine, Control, 1, FormatDisk, kilobytes == 800 ? 0x0002_0000u : 0x0001_0000u), Is.Zero, "format");
            Assert.That(Image().AsSpan().SequenceEqual(pattern), Is.False, "the old contents are gone");

            for (int at = 0; at < pattern.Length; at += Blocks * 512)
            {
                for (int i = 0; i < Blocks * 512; i++) machine.Bus.WriteMemory(Buffer + (uint)i, pattern[at + i]);
                Assert.That(Transfer(machine, Write, 1, Blocks * 512, (uint)at), Is.Zero, $"write at {at}");
            }
            Assert.That(Image().AsSpan().SequenceEqual(pattern), Is.True, "the whole image");

            for (int at = 0; at < pattern.Length; at += Blocks * 512)
            {
                Assert.That(Transfer(machine, Read, 1, Blocks * 512, (uint)at), Is.Zero, $"read at {at}");
                for (int i = 0; i < Blocks * 512; i++)
                {
                    if (machine.Bus.ReadMemory(Buffer + (uint)i) != pattern[at + i]) Assert.Fail($"byte {at + i} read back");
                }
            }
        }

        /// <summary>
        /// A program that calls the Disk Driver gets the same results, counts, positions and data from
        /// both drivers.
        /// </summary>
        /// <param name="kilobytes">Size of the disk.</param>
        /// <param name="isProtected">Whether it is write-protected.</param>
        [TestCase(800, false)]
        [TestCase(400, false)]
        [TestCase(800, true)]
        public void EveryCall_AnswersAsTheDriverInTheRomDoes(int kilobytes, bool isProtected)
        {
            string rom = Answers(MacFloppyMode.EmulatedChip, kilobytes, isProtected);
            TestContext.Out.WriteLine(rom);
            Assert.That(Answers(MacFloppyMode.PatchedRom, kilobytes, isProtected), Is.EqualTo(rom));
        }
    }
}
