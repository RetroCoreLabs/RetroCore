//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.NativeCode.Tests
{
    /// <summary>
    /// What the code of <see cref="X64InstructionNotes"/> does to the ring.
    /// </summary>
    [TestFixture]
    public class X64InstructionNotesTests
    {
        [Test]
        public unsafe void RecordsGoRoundTheRing_OneIsNotRepeated_AndTheNewestIsChanged()
        {
            if (!ExecutableMemory.IsSupported) Assert.Fail("generated code runs only on x86-64 Windows and Linux; this host is neither");
            using ExecutableMemory memory = new ExecutableMemory(4096);
            // Four records and the number of the newest.
            long[] ring = GC.AllocateArray<long>(5, pinned: true);
            fixed (long* first = ring)
            {
                X64InstructionNotes notes = new X64InstructionNotes((nint)first, 32, 3);
                X64Assembler a = new X64Assembler();
                for (ulong record = 1; record <= 5; record++) notes.Write(a, record << 60 | record);
                notes.Write(a, 5ul << 60 | 5);
                notes.Write(a, 5ul << 60 | 5, unlessNewest: true);
                notes.Write(a, 7, unlessNewest: true);
                notes.Change(a, -(1L << 32));
                a.ret();
                ((delegate* unmanaged<void>)memory.Write(a.Assemble()))();
            }
            Assert.That(ring[4], Is.EqualTo(3), "the number of the newest record");
            Assert.That(ring[0], Is.EqualTo(4L << 60 | 4));
            Assert.That(ring[1], Is.EqualTo(5L << 60 | 5));
            Assert.That(ring[2], Is.EqualTo(5L << 60 | 5));
            Assert.That(ring[3], Is.EqualTo(7 - (1L << 32)));
        }
    }
}
