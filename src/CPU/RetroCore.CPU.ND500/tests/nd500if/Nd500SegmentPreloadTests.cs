//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd500SegmentPreloadTests.cs
// PURPOSE: P3 interim content path - PSEG/DSEG images reach ND-500 memory
//          through the REAL 3022 via chunked 14B RESIWR (the SINTRAN swapper
//          content path), visible to the CPU's fetch path, and round-trip
//          back out via 13B RESIRD. PLACE transfers no bytes (SGLOA carve) -
//          THIS is how content actually arrives on an ND500 3022 system.
// ============================================================================

using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.Buses.NDBus;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    [TestFixture]
    [Category("ND500")]
    [Category("ND500IF")]
    [Category("Commands")]
    public class Nd500SegmentPreloadTests
    {
        private const uint MEMSIZE = 1 * 1024 * 1024;

        private const uint MSG_OFFSET = 0x1000;      // scratch message block
        private const uint STAGING_OFFSET = 0x4000;  // 14B source buffer (2KB)
        private const uint READBACK_OFFSET = 0x5000; // 13B destination buffer
        private const uint ND500_DEST = 0x8000;      // ND-500 byte address for the image

        private GenericMachineMemory mem;
        private SystemBusAdapter systemBus;
        private CpuND500 cpu;
        private NDBusND500IF nd500IF;

        [SetUp]
        public void Setup()
        {
            mem = new GenericMachineMemory(MEMSIZE);
            systemBus = new SystemBusAdapter(mem);
            cpu = new CpuND500(new Registers(), systemBus);
            nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(cpu); // one backing store: window = CPU memory (R1)
        }

        [TearDown]
        public void TearDown()
        {
            nd500IF = null;
            cpu = null;
            systemBus = null;
            mem = null;
        }

        /// <summary>Deterministic non-repeating test pattern (no zeros run).</summary>
        private static byte[] MakeImage(int length)
        {
            byte[] image = new byte[length];
            for (int i = 0; i < length; i++)
            {
                image[i] = (byte)(i * 7 + 3);
            }
            return image;
        }

        [Test]
        public void Preload_MultiChunkImage_VisibleToCpuFetchPath()
        {
            // 5000 bytes = 3 chunks (2048 + 2048 + 904) - exercises chunk
            // boundaries AND a tail that is not a multiple of the chunk size.
            byte[] pseg = MakeImage(5000);

            Nd500SegmentPreloader.Preload(nd500IF, MSG_OFFSET, STAGING_OFFSET, ND500_DEST, pseg);

            // The CPU's own fetch/data path must see the image - start, both
            // chunk boundaries, and the last byte:
            Assert.That(cpu.FetchVirtualMemory(ND500_DEST), Is.EqualTo(pseg[0]),
                "first byte via the INSTRUCTION FETCH path");
            Assert.That(cpu.ReadVirtualMemory(ND500_DEST + 2047), Is.EqualTo(pseg[2047]),
                "last byte of chunk 1");
            Assert.That(cpu.ReadVirtualMemory(ND500_DEST + 2048), Is.EqualTo(pseg[2048]),
                "first byte of chunk 2 (no off-by-one at the chunk seam)");
            Assert.That(cpu.ReadVirtualMemory(ND500_DEST + 4096), Is.EqualTo(pseg[4096]),
                "first byte of the tail chunk");
            Assert.That(cpu.ReadVirtualMemory(ND500_DEST + 4999), Is.EqualTo(pseg[4999]),
                "very last image byte");
        }

        [Test]
        public void Preload_ThenResidentRead13B_RoundTripsTheContent()
        {
            // DSEG-style data image, then read a slice back the way SINTRAN's
            // verify pass would: 13B RESIRD from the ND-500 address into an
            // ND-100 buffer, and compare word for word.
            byte[] dseg = MakeImage(256);
            Nd500SegmentPreloader.Preload(nd500IF, MSG_OFFSET, STAGING_OFFSET, ND500_DEST, dseg);

            uint readbackWordAddr = (nd500IF.SharedMemoryStart + READBACK_OFFSET) >> 1;
            uint msgWordAddr = (nd500IF.SharedMemoryStart + MSG_OFFSET) >> 1;

            // 13B message: source = ND-500 addr, dest = ND-100 word addr, 256 bytes
            nd500IF.WriteSharedMemoryWord(MSG_OFFSET + 0, 0xFFFF);
            nd500IF.WriteSharedMemoryWord(MSG_OFFSET + 2, 0xFFFF);
            nd500IF.WriteSharedMemoryWord(MSG_OFFSET + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
            nd500IF.WriteSharedMemoryWord(MSG_OFFSET + (uint)(N5MessageOffsets.MICFU * 2), (ushort)N5MicroFunction.ResidentRead);
            nd500IF.WriteSharedMemoryWord(MSG_OFFSET + (uint)(N5MessageOffsets.N500A * 2), (ushort)(ND500_DEST >> 16));
            nd500IF.WriteSharedMemoryWord(MSG_OFFSET + (uint)(N5MessageOffsets.N500A_LO * 2), (ushort)(ND500_DEST & 0xFFFF));
            nd500IF.WriteSharedMemoryWord(MSG_OFFSET + (uint)(N5MessageOffsets.STOPR * 2), (ushort)(readbackWordAddr >> 16));
            nd500IF.WriteSharedMemoryWord(MSG_OFFSET + (uint)(N5MessageOffsets.NUMPA * 2), (ushort)(readbackWordAddr & 0xFFFF));
            nd500IF.WriteSharedMemoryWord(MSG_OFFSET + (uint)(N5MessageOffsets.MCNO * 2), 256);

            nd500IF.Write(1, (ushort)((msgWordAddr >> 16) & 0xFF));
            nd500IF.Write(1, (ushort)(msgWordAddr & 0xFFFF));
            nd500IF.Write(5, 5);
            nd500IF.Write(7, 0);

            for (int i = 0; i < 256; i += 2)
            {
                ushort expected = (ushort)((dseg[i] << 8) | dseg[i + 1]);
                Assert.That(nd500IF.ReadSharedMemoryWord(READBACK_OFFSET + (uint)i), Is.EqualTo(expected),
                    $"read-back word at byte {i} must round-trip");
            }
        }
    }
}
