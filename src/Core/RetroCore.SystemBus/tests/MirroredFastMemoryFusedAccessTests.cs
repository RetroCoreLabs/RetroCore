//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Memory;
using RetroCore.Abstractions.Bus;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// Regression guard for the mirror-straddle OOB in the fused 16/32-bit
    /// fast paths on <see cref="MemorySpace"/>. When a mirrored fast-memory
    /// region (data.Length &lt; window size, so the install path sets
    /// AddressMask = data.Length - 1) is hit by a 16-bit access whose
    /// in-window offset lands on the LAST byte of the underlying data
    /// array, the second byte must wrap to <c>data[0]</c> -- not run off
    /// the end of the array.
    /// </summary>
    /// <remarks>
    /// The legacy code computed both byte offsets as <c>offset</c> and
    /// <c>offset + 1</c> where <c>offset</c> had already been masked. At
    /// the mirror boundary <c>offset = AddressMask</c>, so
    /// <c>offset + 1 = data.Length</c> -- IndexOutOfRangeException. The
    /// fix masks both byte offsets independently so the second byte
    /// behaves identically to a second <see cref="MemorySpace.Read"/>
    /// call (which also masks independently).
    /// </remarks>
    [TestFixture]
    public class MirroredFastMemoryFusedAccessTests
    {
        /// <summary>Build a 2 KB RAM image with two recognisable sentinels at the boundary so we can detect wrap behaviour.</summary>
        private static byte[] BuildSentinelImage()
        {
            byte[] data = new byte[0x800];
            data[0x000] = 0xCC; // wraps into here on a straddle read
            data[0x7FF] = 0xAA; // last valid byte
            return data;
        }

        [Test]
        public void Read16_AtMirrorBoundary_WrapsSecondByteInsteadOfThrowing()
        {
            // 2 KB image in a 4 KB window -- AddressMask = 0x7FF.
            // Read16 at window-relative offset 0x7FF straddles the mirror:
            // high byte = data[0x7FF] = 0xAA, low byte should wrap to data[0] = 0xCC.
            byte[] data = BuildSentinelImage();
            MemorySpace ms = new MemorySpace(0, "Test");
            ms.InstallFastMemory(startAddr: 0x0000, endAddr: 0x0FFF, data: data, isReadOnly: false, name: "MirroredRam");

            ushort le = ms.Read16(0x07FF, bigEndian: false);
            ushort be = ms.Read16(0x07FF, bigEndian: true);

            Assert.That(le, Is.EqualTo((ushort)0xCCAA),
                "Little-endian: low byte at 0x07FF (data[0x7FF]=0xAA) goes into bits 0-7, high byte from straddle wrap to data[0]=0xCC goes into bits 8-15.");
            Assert.That(be, Is.EqualTo((ushort)0xAACC),
                "Big-endian: high byte first (data[0x7FF]=0xAA), then wrap to data[0]=0xCC.");
        }

        [Test]
        public void Write16_AtMirrorBoundary_WrapsSecondByteInsteadOfThrowing()
        {
            // Write 0x1234 little-endian at the straddle address. The low
            // byte (0x34) lands at data[0x7FF]; the high byte (0x12) wraps
            // to data[0x000]. Without the mask-both-offsets fix this
            // throws IndexOutOfRangeException.
            byte[] data = new byte[0x800];
            MemorySpace ms = new MemorySpace(0, "Test");
            ms.InstallFastMemory(startAddr: 0x0000, endAddr: 0x0FFF, data: data, isReadOnly: false, name: "MirroredRam");

            ms.Write16(0x07FF, 0x1234, bigEndian: false);

            Assert.That(data[0x7FF], Is.EqualTo((byte)0x34), "Low byte of 0x1234 stored at the last byte of the mirrored array.");
            Assert.That(data[0x000], Is.EqualTo((byte)0x12), "High byte wraps to data[0].");
        }

        [Test]
        public void Read16_NonMirroredFastMemory_StillWorks()
        {
            // Sanity: when AddressMask = 0xFFFFFFFF (no mirroring), the
            // fix must not break the common case. 4 KB RAM in a 4 KB
            // window, 16-bit read at the last well-formed address.
            byte[] data = new byte[0x1000];
            data[0x000] = 0x11;
            data[0xFFE] = 0x33;
            data[0xFFF] = 0x44;
            MemorySpace ms = new MemorySpace(0, "Test");
            ms.InstallFastMemory(startAddr: 0x0000, endAddr: 0x0FFF, data: data, isReadOnly: false, name: "FlatRam");

            ushort le = ms.Read16(0x0FFE, bigEndian: false);

            Assert.That(le, Is.EqualTo((ushort)0x4433),
                "Little-endian read of [0xFFE]=0x33 (low) and [0xFFF]=0x44 (high) = 0x4433.");
        }

        // A word and a long are the bytes at the same addresses, wherever they lie in repeating memory: whole inside one
        // repeat, over the seam, and past the end of the range. 0x600 is a size the mask does not fit.
        [TestCase(0x800, true)]
        [TestCase(0x800, false)]
        [TestCase(0x600, true)]
        [TestCase(0x1000, true)]
        public void OnTheBus_AWideReadIsTheBytesAtTheSameAddresses(int size, bool bigEndian)
        {
            SystemBus bus = Repeating(size, bigEndian, false);
            for (uint address = 0; address < 0x1002; address++)
            {
                uint b0 = bus.ReadMemory(address);
                uint b1 = bus.ReadMemory(address + 1);
                uint b2 = bus.ReadMemory(address + 2);
                uint b3 = bus.ReadMemory(address + 3);
                Assert.That(bus.ReadMemory16(address), Is.EqualTo(bigEndian ? (b0 << 8) | b1 : (b1 << 8) | b0), "word at " + address);
                Assert.That(bus.ReadMemory32(address),
                    Is.EqualTo(bigEndian ? (b0 << 24) | (b1 << 16) | (b2 << 8) | b3 : (b3 << 24) | (b2 << 16) | (b1 << 8) | b0), "long at " + address);
            }
        }

        [TestCase(0x800, false)]
        [TestCase(0x600, false)]
        [TestCase(0x800, true)]
        public void OnTheBus_AWideWriteIsFourByteWrites(int size, bool isReadOnly)
        {
            SystemBus wide = Repeating(size, true, isReadOnly);
            SystemBus bytes = Repeating(size, true, isReadOnly);
            for (uint address = 0x5F0; address < 0x810; address += 3)
            {
                uint value = 0x9E3779B9u * (address + 1);
                wide.WriteMemory32(address, value);
                wide.WriteMemory16(address + 0x700, (ushort)value);
                for (int i = 0; i < 4; i++) bytes.WriteMemory(address + (uint)i, (byte)(value >> (24 - (8 * i))));
                bytes.WriteMemory(address + 0x700, (byte)(value >> 8));
                bytes.WriteMemory(address + 0x701, (byte)value);
            }
            for (uint address = 0; address < 0x1000; address++)
                Assert.That(wide.ReadMemory(address), Is.EqualTo(bytes.ReadMemory(address)), "address " + address);
        }

        // A watchpoint sees every byte, also when it is set while the program runs.
        [Test]
        public void OnTheBus_AWatcherSeesTheBytesOfAWideRead_WhileItListens()
        {
            SystemBus bus = Repeating(0x800, true, false);
            List<uint> seen = new List<uint>();
            MemoryAccessedHandler watcher = (address, space, value, isWrite, source, type) => seen.Add(address);
            _ = bus.ReadMemory32(0x900);
            bus.MemoryAccessed += watcher;
            _ = bus.ReadMemory32(0x900);
            bus.MemoryAccessed -= watcher;
            _ = bus.ReadMemory32(0x900);
            Assert.That(seen, Is.EqualTo(new List<uint> { 0x900, 0x901, 0x902, 0x903 }));
        }

        private static SystemBus Repeating(int size, bool bigEndian, bool isReadOnly)
        {
            byte[] data = new byte[size];
            for (int i = 0; i < size; i++) data[i] = (byte)((i * 37) ^ (i >> 8));
            SystemBus bus = new SystemBus();
            bus.SetEndian(bigEndian ? Endian.BigEndian : Endian.LittleEndian);
            bus.InstallFastMemory(0x0000, 0x0FFF, data, isReadOnly, "Repeating");
            return bus;
        }
    }
}
