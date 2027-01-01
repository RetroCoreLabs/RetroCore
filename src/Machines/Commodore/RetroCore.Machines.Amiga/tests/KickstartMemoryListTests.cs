//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Path: Machines/Commodore/RetroCore.Machines.Amiga/tests/KickstartMemoryListTests.cs

using System;
using System.Buffers.Binary;
using NUnit.Framework;
using RetroCore.Machines.Amiga.Board;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// Chip memory above 2 MB goes into the list of free memory as a block that is given back. The structures are
    /// in exec/execbase.h, exec/nodes.h and exec/memory.h.
    /// </summary>
    [TestFixture]
    public class KickstartMemoryListTests
    {
        private const uint ExecBase = 0x1000;
        private const uint ListEnd = ExecBase + 326;
        private const uint Header = 0x400;
        private const uint Lower = 0x420;
        private const uint TwoMegabytes = 0x200000;

        private static uint Get(byte[] ram, uint at) => BinaryPrimitives.ReadUInt32BigEndian(ram.AsSpan((int)at));

        private static void Set(byte[] ram, uint at, uint value) => BinaryPrimitives.WriteUInt32BigEndian(ram.AsSpan((int)at), value);

        // Pairs of address and size, in the order of the chain.
        private static byte[] Memory(int megabytes, params uint[] pieces)
        {
            byte[] ram = new byte[megabytes * 1024 * 1024];
            Set(ram, 4, ExecBase);
            Set(ram, ExecBase + 322, Header);
            Set(ram, Header, ListEnd);
            // Attributes: public and chip memory.
            Set(ram, Header + 14, 0x00030000);
            Set(ram, Header + 20, Lower);
            Set(ram, Header + 24, TwoMegabytes);
            uint link = Header + 16;
            uint free = 0;
            for (int i = 0; i < pieces.Length; i += 2)
            {
                Set(ram, link, pieces[i]);
                Set(ram, pieces[i] + 4, pieces[i + 1]);
                free += pieces[i + 1];
                link = pieces[i];
            }
            Set(ram, link, 0);
            Set(ram, Header + 28, free);
            return ram;
        }

        private static void AssertLeftAlone(byte[] ram)
        {
            byte[] before = (byte[])ram.Clone();
            Assert.That(KickstartMemoryList.AddChipMemory(ram), Is.False);
            Assert.That(ram.AsSpan().SequenceEqual(before), Is.True, "nothing was written");
        }

        /// <summary>
        /// A free piece that ends at 2 MB and the new memory are one piece.
        /// </summary>
        [TestCase(4)]
        [TestCase(8)]
        public void NewMemory_JoinsTheLastPiece_WhenItReachesTheEnd(int megabytes)
        {
            byte[] ram = Memory(megabytes, 0x3000, 0x100, 0x1FF000, 0x1000);
            Assert.That(KickstartMemoryList.AddChipMemory(ram), Is.True);
            uint added = (uint)ram.Length - TwoMegabytes;
            Assert.That(Get(ram, Header + 24), Is.EqualTo((uint)ram.Length), "mh_Upper");
            Assert.That(Get(ram, Header + 28), Is.EqualTo(0x1100 + added), "mh_Free");
            Assert.That(Get(ram, 0x1FF000), Is.Zero, "still the last piece");
            Assert.That(Get(ram, 0x1FF004), Is.EqualTo(0x1000 + added));
            Assert.That(Get(ram, 0x3000), Is.EqualTo(0x1FF000u));
            Assert.That(Get(ram, 0x3004), Is.EqualTo(0x100u));
        }

        /// <summary>
        /// Memory in use up to 2 MB: the new memory is a piece of its own at the end of the chain.
        /// </summary>
        [Test]
        public void NewMemory_IsANewPiece_WhenTheEndIsInUse()
        {
            byte[] ram = Memory(8, 0x3000, 0x100, 0x100000, 0x1000);
            Set(ram, TwoMegabytes, 0xFFFFFFFF);
            Assert.That(KickstartMemoryList.AddChipMemory(ram), Is.True);
            Assert.That(Get(ram, 0x100000), Is.EqualTo(TwoMegabytes));
            Assert.That(Get(ram, 0x100004), Is.EqualTo(0x1000u));
            Assert.That(Get(ram, TwoMegabytes), Is.Zero);
            Assert.That(Get(ram, TwoMegabytes + 4), Is.EqualTo(0x600000u));
            Assert.That(Get(ram, Header + 28), Is.EqualTo(0x601100u));
        }

        /// <summary>
        /// With no free memory at all the new piece hangs on the entry itself.
        /// </summary>
        [Test]
        public void NewMemory_IsTheFirstPiece_WhenAllIsInUse()
        {
            byte[] ram = Memory(4);
            Assert.That(KickstartMemoryList.AddChipMemory(ram), Is.True);
            Assert.That(Get(ram, Header + 16), Is.EqualTo(TwoMegabytes));
            Assert.That(Get(ram, TwoMegabytes + 4), Is.EqualTo(0x200000u));
        }

        /// <summary>
        /// Fast memory stands before chip memory in the list, as its priority is higher.
        /// </summary>
        [Test]
        public void ChipMemory_IsFoundBehindAnotherEntry()
        {
            byte[] ram = Memory(4, 0x3000, 0x100);
            Set(ram, ExecBase + 322, 0x800);
            Set(ram, 0x800, Header);
            Set(ram, 0x800 + 14, 0x00050000);
            Assert.That(KickstartMemoryList.AddChipMemory(ram), Is.True);
            Assert.That(Get(ram, Header + 24), Is.EqualTo(0x400000u));
            Assert.That(Get(ram, 0x800 + 24), Is.Zero, "the other entry");
        }

        /// <summary>
        /// The second time there is nothing to add, and 2 MB is what Kickstart finds itself.
        /// </summary>
        [Test]
        public void NothingToAdd_ChangesNothing()
        {
            byte[] ram = Memory(4, 0x3000, 0x100);
            Assert.That(KickstartMemoryList.AddChipMemory(ram), Is.True);
            AssertLeftAlone(ram);
            AssertLeftAlone(Memory(2, 0x3000, 0x100));
            AssertLeftAlone(new byte[0x80000]);
        }

        /// <summary>
        /// One long word of the list is broken: where it is, and what stands there.
        /// </summary>
        [TestCase(4u, 0u, TestName = "No ExecBase")]
        [TestCase(4u, 0x1001u, TestName = "ExecBase at an odd address")]
        [TestCase(4u, 0xFFFFFFFEu, TestName = "ExecBase outside the memory")]
        [TestCase(4u, 0x3FFFF0u, TestName = "ExecBase too near the end")]
        [TestCase(ExecBase + 322, ListEnd, TestName = "Empty list")]
        [TestCase(ExecBase + 322, 0xC00000u, TestName = "Entry outside the memory")]
        [TestCase(Header, Header, TestName = "List in a circle, no chip memory")]
        [TestCase(Header + 16, 0x3004u, TestName = "Piece not at a multiple of 8")]
        [TestCase(Header + 16, 0x100u, TestName = "Piece below the entry")]
        [TestCase(Header + 16, 0x200000u, TestName = "Piece above the entry")]
        [TestCase(Header + 24, 0x1FF000u, TestName = "Entry ends below 2 MB")]
        [TestCase(Header + 24, 0x200004u, TestName = "End not at a multiple of 8")]
        [TestCase(Header + 28, 0x101u, TestName = "Free bytes do not add up")]
        [TestCase(0x3000u, 0x3000u, TestName = "Pieces in a circle")]
        [TestCase(0x3000u, 0x3080u, TestName = "Pieces over each other")]
        [TestCase(0x3004u, 0u, TestName = "Piece of no size")]
        [TestCase(0x3004u, 0x104u, TestName = "Size not a multiple of 8")]
        [TestCase(0x3004u, 0xFFFFFFF8u, TestName = "Piece past the end")]
        public void BrokenList_IsLeftAlone(uint at, uint value)
        {
            byte[] ram = Memory(4, 0x3000, 0x100);
            Set(ram, at, value);
            if (at == Header) Set(ram, Header + 14, 0x00050000);
            // The sum is right, so that the size itself must be looked at.
            if (at == 0x3004) Set(ram, Header + 28, value);
            if (value == 0x3080)
            {
                Set(ram, 0x3084, 0x100);
                Set(ram, Header + 28, 0x200);
            }
            if (value == ListEnd)
            {
                // What lies behind the end of the list looks like an entry, but is none.
                Set(ram, ListEnd + 14, 0x00030000);
                Set(ram, ListEnd + 24, TwoMegabytes);
            }
            AssertLeftAlone(ram);
        }
    }
}
