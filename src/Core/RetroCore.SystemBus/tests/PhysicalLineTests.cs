//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Memory;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// A cache line read or written in one call is the same as its eight words one by one: the same memory, and the same
    /// for the recorder and for the listeners.
    /// </summary>
    [TestFixture]
    public class PhysicalLineTests
    {
        private const int Space = 1;
        private const uint Ram = 0x1000;
        private const uint Rom = 0x2000;

        private readonly RuleNotes _notes = new RuleNotes();

        /// <summary>
        /// Reads begin with the doubleword that is asked for and go round the line.
        /// </summary>
        /// <param name="bigEndian">
        /// The byte order of the bus.
        /// </param>
        /// <param name="start">
        /// The first address of the memory.
        /// </param>
        /// <param name="asked">
        /// The place in the line that is asked for.
        /// </param>
        [Test]
        public void ALineRead_IsTheEightWords([Values] bool bigEndian, [Values(Ram, Rom)] uint start, [Values(0u, 4u, 8u, 20u, 28u)] uint asked)
        {
            SystemBus bus = NewBus(bigEndian);
            uint line = start + 0x40;
            uint[] words = new uint[8];
            for (uint i = 0; i < 8; i++)
            {
                uint at = ((asked & 0x18) + (i * 4)) & 0x1F;
                words[at / 4] = bus.ReadPhysical32(line + at, Space);
            }
            string[] wordByWord = Heard();

            uint[] inOne = new uint[8];
            Assert.That(bus.TryReadPhysicalLine(line + asked, Space, inOne), Is.True);
            Assert.That(inOne, Is.EqualTo(words));
            Assert.That(Heard(), Is.EqualTo(wordByWord));
        }

        /// <summary>
        /// Writes go out from the first word to the last.
        /// </summary>
        /// <param name="bigEndian">
        /// The byte order of the bus.
        /// </param>
        [Test]
        public void ALineWrite_IsTheEightWords([Values] bool bigEndian)
        {
            SystemBus one = NewBus(bigEndian);
            SystemBus eight = NewBus(bigEndian);
            uint[] words = { 0x01020304, 0x11121314, 0x21222324, 0x31323334, 0x41424344, 0x51525354, 0x61626364, 0x71727374 };
            for (uint i = 0; i < 8; i++) eight.WritePhysical32(Ram + 0x40 + (i * 4), Space, words[i]);
            string[] wordByWord = Heard();
            Assert.That(one.TryWritePhysicalLine(Ram + 0x40, Space, words), Is.True);
            Assert.That(Heard(), Is.EqualTo(wordByWord));
            for (uint at = Ram; at < Ram + 0x1000; at += 4) Assert.That(one.PeekPhysical32(at, Space), Is.EqualTo(eight.PeekPhysical32(at, Space)));
        }

        /// <summary>
        /// What is not one range of memory is left to the caller, and nobody hears of it.
        /// </summary>
        [Test]
        public void ALineThatIsNotInOneMemory_IsLeftToTheCaller()
        {
            SystemBus bus = NewBus(bigEndian: true);
            bus.InstallSpaceFastMemory(Space, 0x4000, 0x400F, new byte[0x10], false, "half a line");
            bus.InstallSpaceFastMemory(Space, 0x4010, 0x4FFF, new byte[0xFF0], false, "the rest");
            bus.InstallSpaceFastMemory(Space, 0x6000, 0x6FFF, new byte[0x100], false, "mirrored");
            uint[] words = new uint[8];
            foreach (uint line in new[] { 0x4000u, 0x6000u, 0x8000u })
            {
                Assert.That(bus.TryReadPhysicalLine(line, Space, words), Is.False);
                Assert.That(bus.TryWritePhysicalLine(line, Space, words), Is.False);
            }
            Assert.That(bus.TryWritePhysicalLine(Rom, Space, words), Is.False);
            Assert.That(Heard(), Is.Empty);
        }

        private SystemBus NewBus(bool bigEndian)
        {
            SystemBus bus = new SystemBus();
            bus.ConfigureMemorySpaces("zero", "one");
            bus.SetEndian(bigEndian ? Endian.BigEndian : Endian.LittleEndian);
            byte[] ram = new byte[0x1000];
            byte[] rom = new byte[0x1000];
            for (int i = 0; i < ram.Length; i++)
            {
                ram[i] = (byte)(i * 7);
                rom[i] = (byte)((i * 5) + 1);
            }
            bus.InstallSpaceFastMemory(Space, Ram, Ram + 0xFFF, ram, false, "ram");
            bus.InstallSpaceFastMemory(Space, Rom, Rom + 0xFFF, rom, true, "rom");
            bus.MemoryStreamer = _notes;
            bus.MemoryAccessed += _notes.OnAccessed;
            return bus;
        }

        private string[] Heard()
        {
            string[] heard = _notes.Lines.ToArray();
            _notes.Lines.Clear();
            return heard;
        }
    }
}
