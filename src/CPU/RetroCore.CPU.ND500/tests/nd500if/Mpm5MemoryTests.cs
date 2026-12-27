//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Mpm5MemoryTests.cs
// PURPOSE: MPM (multiport memory) dual-port visibility tests.
//
// The MPM is ONE physical RAM with two ports:
//   Port A (ND-100): a window at a physical base in ND-100 space. The base is
//     CONFIGURABLE - constructor parameter sharedMemoryStart (default
//     0x00420000, 8MB) or ReconfigureSharedMemory() at runtime. On real
//     hardware DEFINE-MEMORY-CONFIGURATION programs the MPM BASE register
//     (carve 8.4: 2's complement of base - lower-limit, 64KW increments);
//     that register itself is Phase 2 (Mpm5Memory) work.
//     Access here via NDBusND500IF.Read/WriteSharedMemory* (offset-based).
//   Port B (ND-500): the same RAM from offset 0, reached when bit 31 is set
//     in a DATA address (0x80000000 + offset). Wired via AttachCpu ->
//     SetMpmMemory. Access here via SimulatedND500.Read/WriteMpm*.
//
// Both sides are big-endian (MSB at lowest address) - a write from either
// side must be readable from the other WITHOUT byte swapping.
// ============================================================================

using RetroCore.CPU.ND500;
using RetroCore.Buses.NDBus;
using RetroCore.Buses.NDBus.SharedMemory;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    [TestFixture]
    [Category("ND500")]
    [Category("ND500IF")]
    public class Mpm5MemoryTests
    {
        private NDSharedMemory sharedMemory;
        private SimulatedND500 simND500;
        private NDBusND500IF nd500IF;

        [SetUp]
        public void Setup()
        {
            sharedMemory = new NDSharedMemory(NDSharedMemory.TEST_SEG_SIZE, NDSharedMemory.TEST_SEG_SIZE);
            simND500 = new SimulatedND500(sharedMemory);
            nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500); // wires Port B (SetMpmMemory) to the same RAM
        }

        [TearDown]
        public void TearDown()
        {
            nd500IF = null;
            simND500 = null;
            sharedMemory = null;
        }

        // ─── ND-100 writes, ND-500 reads ───

        [Test]
        public void Nd100Write_VisibleFromNd500_Word()
        {
            // ND-100 (Port A) writes two 16-bit words at offset 0x100
            nd500IF.WriteSharedMemoryWord(0x100, 0x1234);
            nd500IF.WriteSharedMemoryWord(0x102, 0x5678);

            // ND-500 (Port B) reads the same bytes as one 32-bit big-endian word
            uint value = simND500.ReadMpmWord32(0x100);
            Assert.That(value, Is.EqualTo(0x12345678u),
                "ND-500 must see the two ND-100 words as one big-endian 32-bit value");
        }

        [Test]
        public void Nd100Write_VisibleFromNd500_ByteOrder()
        {
            // ND-100 word write is big-endian: MSB at the lower byte offset
            nd500IF.WriteSharedMemoryWord(0x200, 0xABCD);

            Assert.That(simND500.ReadMpmByte(0x200), Is.EqualTo(0xAB), "MSB at low address");
            Assert.That(simND500.ReadMpmByte(0x201), Is.EqualTo(0xCD), "LSB at high address");
        }

        [Test]
        public void Nd100DWordWrite_VisibleFromNd500()
        {
            nd500IF.WriteSharedMemoryDWord(0x300, 0xCAFEBABE);

            Assert.That(simND500.ReadMpmWord32(0x300), Is.EqualTo(0xCAFEBABEu),
                "32-bit round trip ND-100 -> ND-500 without byte swap");
        }

        // ─── ND-500 writes, ND-100 reads ───

        [Test]
        public void Nd500Write_VisibleFromNd100_Word()
        {
            // ND-500 (Port B) writes a 32-bit big-endian word
            simND500.WriteMpmWord32(0x400, 0xDEADBEEF);

            // ND-100 (Port A) reads it as two 16-bit words
            Assert.That(nd500IF.ReadSharedMemoryWord(0x400), Is.EqualTo(0xDEAD), "high word first");
            Assert.That(nd500IF.ReadSharedMemoryWord(0x402), Is.EqualTo(0xBEEF), "low word second");
        }

        [Test]
        public void Nd500ByteWrite_VisibleFromNd100()
        {
            simND500.WriteMpmByte(0x500, 0x11);
            simND500.WriteMpmByte(0x501, 0x22);

            Assert.That(nd500IF.ReadSharedMemoryWord(0x500), Is.EqualTo(0x1122),
                "ND-100 sees ND-500's byte writes assembled big-endian");
        }

        [Test]
        public void SameCell_LastWriterWins_EitherSide()
        {
            nd500IF.WriteSharedMemoryWord(0x600, 0x1111);
            simND500.WriteMpmWord32(0x600, 0x22223333);

            // ND-500 overwrote the cell - ND-100 must see the new value
            Assert.That(nd500IF.ReadSharedMemoryWord(0x600), Is.EqualTo(0x2222));
            Assert.That(nd500IF.ReadSharedMemoryWord(0x602), Is.EqualTo(0x3333));

            nd500IF.WriteSharedMemoryWord(0x600, 0x4444);
            Assert.That(simND500.ReadMpmWord32(0x600), Is.EqualTo(0x44443333u),
                "ND-100's word write must replace only its two bytes");
        }

        // ─── Configuration of the ND-100-side window ───

        [Test]
        public void Config_DefaultBaseAndSize()
        {
            Assert.That(nd500IF.SharedMemoryStart, Is.EqualTo(NDBusND500IF.DEFAULT_SHARED_MEMORY_START),
                "default ND-100 physical base is 0x00420000");
            Assert.That(nd500IF.SharedMemorySize, Is.EqualTo(NDBusND500IF.DEFAULT_SHARED_MEMORY_SIZE),
                "default size is 8MB");
        }

        [Test]
        public void Config_CustomBaseViaConstructor()
        {
            NDBusND500IF custom = new NDBusND500IF(thumbwheel: 1, sharedMemoryStart: 0x00500000, sharedMemorySize: 4 * 1024 * 1024);
            SimulatedND500 cpu = new SimulatedND500(new NDSharedMemory(NDSharedMemory.TEST_SEG_SIZE, NDSharedMemory.TEST_SEG_SIZE));
            custom.AttachCpu(cpu);

            Assert.That(custom.SharedMemoryStart, Is.EqualTo(0x00500000u));
            Assert.That(custom.SharedMemorySize, Is.EqualTo(4u * 1024 * 1024));

            // Dual-port still holds at the custom base
            custom.WriteSharedMemoryWord(0x10, 0xBEEF);
            Assert.That(cpu.ReadMpmByte(0x10), Is.EqualTo(0xBE));
            Assert.That(cpu.ReadMpmByte(0x11), Is.EqualTo(0xEF));
        }

        [Test]
        public void Config_Reconfigure_RewiresPortB()
        {
            // After ReconfigureSharedMemory the attached ND-500 must see the NEW RAM.
            // (Regression test: Port B used to keep pointing at the old RAM object.)
            nd500IF.ReconfigureSharedMemory(0x00600000, 2 * 1024 * 1024);

            nd500IF.WriteSharedMemoryWord(0x20, 0x7777);
            Assert.That(simND500.ReadMpmByte(0x20), Is.EqualTo(0x77),
                "ND-500 Port B must be re-wired to the reconfigured RAM");

            simND500.WriteMpmWord32(0x40, 0x55667788);
            Assert.That(nd500IF.ReadSharedMemoryWord(0x40), Is.EqualTo(0x5566),
                "and the reverse direction must hold too");
        }

        // ─── NEGATIVE: bounds ───

        [Test]
        public void OutOfBounds_Nd100Side_ReadsOpenBusWritesIgnored()
        {
            uint beyond = nd500IF.SharedMemorySize; // first invalid offset

            // Out-of-bounds Port A reads return the open-bus value 0xFFFF
            Assert.That(nd500IF.ReadSharedMemoryWord(beyond), Is.EqualTo(0xFFFF),
                "out-of-bounds Port A read returns 0xFFFF (open bus)");
            Assert.DoesNotThrow(() => nd500IF.WriteSharedMemoryWord(beyond, 0x1234),
                "out-of-bounds Port A write must be ignored, not throw");
        }

        [Test]
        public void OutOfBounds_Nd500Side_ReadsFFWritesIgnored()
        {
            uint beyond = nd500IF.SharedMemorySize;

            Assert.That(simND500.ReadMpmByte(beyond), Is.EqualTo(0xFF),
                "out-of-bounds Port B read returns 0xFF");
            Assert.DoesNotThrow(() => simND500.WriteMpmByte(beyond, 0xAA),
                "out-of-bounds Port B write must be ignored, not throw");
        }
    }
}
