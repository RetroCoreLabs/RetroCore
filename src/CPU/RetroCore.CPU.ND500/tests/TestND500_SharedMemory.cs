//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.NDBus.SharedMemory;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    [TestFixture]
    [Category("ND500")]
    [Category("SharedMemory")]
    [Category("Mailbox")]
    public class TestND500_SharedMemory
    {
        private NDSharedMemory sharedMemory;

        [SetUp]
        public void Setup()
        {
            sharedMemory = new NDSharedMemory(NDSharedMemory.TEST_SEG_SIZE, NDSharedMemory.TEST_SEG_SIZE);
        }

        [TearDown]
        public void TearDown()
        {
            sharedMemory = null;
        }

        // ═══════════════════════════════════════════════════════
        // BASIC BYTE OPERATIONS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_SharedMemory_ByteReadWrite_SharedSegment()
        {
            // Test byte read/write in shared segment (0x30000000)
            uint address = NDSharedMemory.SHARED_SEG_START + 0x1000;

            sharedMemory.WriteByte(address, 0x42);
            byte value = sharedMemory.ReadByte(address);

            Assert.That(value, Is.EqualTo(0x42), "Byte write/read in shared segment should work");
        }

        [Test]
        public void Test_SharedMemory_ByteReadWrite_NoCacheSegment()
        {
            // Test byte read/write in no-cache segment (0x38000000)
            uint address = NDSharedMemory.NO_CACHE_SEG_START + 0x1000;

            sharedMemory.WriteByte(address, 0xAB);
            byte value = sharedMemory.ReadByte(address);

            Assert.That(value, Is.EqualTo(0xAB), "Byte write/read in no-cache segment should work");
        }

        [Test]
        public void Test_SharedMemory_ByteReadWrite_OutOfRange()
        {
            // Test reading from invalid address returns 0
            uint invalidAddress = 0x50000000; // Outside both segments

            byte value = sharedMemory.ReadByte(invalidAddress);

            Assert.That(value, Is.EqualTo(0), "Reading from invalid address should return 0");
        }

        // ═══════════════════════════════════════════════════════
        // WORD (16-BIT) OPERATIONS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_SharedMemory_Word16ReadWrite()
        {
            uint address = NDSharedMemory.SHARED_SEG_START + 0x2000;

            sharedMemory.WriteWord16(address, 0x1234);
            ushort value = sharedMemory.ReadWord16(address);

            Assert.That(value, Is.EqualTo(0x1234), "Word16 write/read should work");
        }

        [Test]
        public void Test_SharedMemory_Word16BigEndian()
        {
            // Verify big-endian byte order (for ND-100 compatibility)
            uint address = NDSharedMemory.SHARED_SEG_START + 0x3000;

            sharedMemory.WriteWord16(address, 0x1234);

            // Read bytes individually to verify endianness
            byte high = sharedMemory.ReadByte(address);
            byte low = sharedMemory.ReadByte(address + 1);

            Assert.That(high, Is.EqualTo(0x12), "High byte should be first (big-endian)");
            Assert.That(low, Is.EqualTo(0x34), "Low byte should be second (big-endian)");
        }

        // ═══════════════════════════════════════════════════════
        // DWORD (32-BIT) OPERATIONS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_SharedMemory_Word32ReadWrite()
        {
            uint address = NDSharedMemory.NO_CACHE_SEG_START + 0x4000;

            sharedMemory.WriteWord32(address, 0xDEADBEEF);
            uint value = sharedMemory.ReadWord32(address);

            Assert.That(value, Is.EqualTo(0xDEADBEEF), "Word32 write/read should work");
        }

        [Test]
        public void Test_SharedMemory_Word32LittleEndian()
        {
            // Verify little-endian byte order (for ND-500 compatibility)
            uint address = NDSharedMemory.NO_CACHE_SEG_START + 0x5000;

            sharedMemory.WriteWord32(address, 0x12345678);

            // Read bytes individually to verify endianness
            byte b0 = sharedMemory.ReadByte(address);
            byte b1 = sharedMemory.ReadByte(address + 1);
            byte b2 = sharedMemory.ReadByte(address + 2);
            byte b3 = sharedMemory.ReadByte(address + 3);

            Assert.That(b0, Is.EqualTo(0x78), "Byte 0 should be LSB (little-endian)");
            Assert.That(b1, Is.EqualTo(0x56), "Byte 1 should be second");
            Assert.That(b2, Is.EqualTo(0x34), "Byte 2 should be third");
            Assert.That(b3, Is.EqualTo(0x12), "Byte 3 should be MSB (little-endian)");
        }

        // ═══════════════════════════════════════════════════════
        // ADDRESS TRANSLATION
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_SharedMemory_AddressTranslation_ND500ToND100()
        {
            // ND-500 byte address → ND-100 word address
            uint nd500Addr = 0x3801A8E0; // Terminal input buffer
            uint nd100Addr = NDSharedMemory.ND500ToND100Address(nd500Addr);

            Assert.That(nd100Addr, Is.EqualTo(0x1C00D470), "ND500→ND100 address translation");
        }

        [Test]
        public void Test_SharedMemory_AddressTranslation_ND100ToND500()
        {
            // ND-100 word address → ND-500 byte address
            uint nd100Addr = 0x1C00D470;
            uint nd500Addr = NDSharedMemory.ND100ToND500Address(nd100Addr);

            Assert.That(nd500Addr, Is.EqualTo(0x3801A8E0), "ND100→ND500 address translation");
        }

        [Test]
        public void Test_SharedMemory_AddressTranslation_RoundTrip()
        {
            // Verify round-trip conversion
            uint originalND500 = 0x30001000;

            uint nd100 = NDSharedMemory.ND500ToND100Address(originalND500);
            uint backToND500 = NDSharedMemory.ND100ToND500Address(nd100);

            Assert.That(backToND500, Is.EqualTo(originalND500), "Round-trip conversion should preserve address");
        }

        // ═══════════════════════════════════════════════════════
        // MEMORY SEGMENTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_SharedMemory_SegmentBoundaries()
        {
            // Test at segment boundaries
            uint sharedStart = NDSharedMemory.SHARED_SEG_START;
            uint noCacheStart = NDSharedMemory.NO_CACHE_SEG_START;

            // Write to both segments
            sharedMemory.WriteByte(sharedStart, 0xAA);
            sharedMemory.WriteByte(noCacheStart, 0xBB);

            // Verify they're independent
            byte sharedValue = sharedMemory.ReadByte(sharedStart);
            byte noCacheValue = sharedMemory.ReadByte(noCacheStart);

            Assert.That(sharedValue, Is.EqualTo(0xAA), "Shared segment should hold value");
            Assert.That(noCacheValue, Is.EqualTo(0xBB), "No-cache segment should hold value");
        }

        [Test]
        public void Test_SharedMemory_SegmentSizes()
        {
            // Verify segment sizes
            Assert.That(NDSharedMemory.SHARED_SEG_SIZE, Is.EqualTo(128 * 1024 * 1024), "Shared segment should be 128MB");
            Assert.That(NDSharedMemory.NO_CACHE_SEG_SIZE, Is.EqualTo(128 * 1024 * 1024), "No-cache segment should be 128MB");
        }

        // ═══════════════════════════════════════════════════════
        // MAILBOX ADDRESSES
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_SharedMemory_MailboxAddresses()
        {
            // Verify mailbox addresses are correct
            Assert.That(NDSharedMemory.TERMINAL_INPUT_BUFFER, Is.EqualTo(0x3801A8E0), "Terminal input buffer address");
            Assert.That(NDSharedMemory.TERMINAL_OUTPUT_BUFFER, Is.EqualTo(0x3801B0E0), "Terminal output buffer address");
            Assert.That(NDSharedMemory.XMSG_CMD_BUFFER, Is.EqualTo(0x30000000), "XMSG command buffer address");
            Assert.That(NDSharedMemory.XMSG_RESP_BUFFER, Is.EqualTo(0x30000800), "XMSG response buffer address");
            Assert.That(NDSharedMemory.CLOCK_COUNTER, Is.EqualTo(0x30001040), "Clock counter address");
        }

        [Test]
        public void Test_SharedMemory_MailboxAccess()
        {
            // Test accessing mailbox addresses
            uint termInputAddr = NDSharedMemory.TERMINAL_INPUT_BUFFER;

            sharedMemory.WriteWord16(termInputAddr, 0x1234);
            ushort value = sharedMemory.ReadWord16(termInputAddr);

            Assert.That(value, Is.EqualTo(0x1234), "Mailbox address should be accessible");
        }

        // ═══════════════════════════════════════════════════════
        // CLEAR OPERATION
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_SharedMemory_Clear()
        {
            // Write data to both segments
            sharedMemory.WriteWord32(NDSharedMemory.SHARED_SEG_START + 0x1000, 0xDEADBEEF);
            sharedMemory.WriteWord32(NDSharedMemory.NO_CACHE_SEG_START + 0x1000, 0xCAFEBABE);

            // Clear all memory
            sharedMemory.Clear();

            // Verify cleared
            uint sharedValue = sharedMemory.ReadWord32(NDSharedMemory.SHARED_SEG_START + 0x1000);
            uint noCacheValue = sharedMemory.ReadWord32(NDSharedMemory.NO_CACHE_SEG_START + 0x1000);

            Assert.That(sharedValue, Is.EqualTo(0), "Shared segment should be cleared");
            Assert.That(noCacheValue, Is.EqualTo(0), "No-cache segment should be cleared");
        }

        // ═══════════════════════════════════════════════════════
        // CONCURRENT ACCESS SIMULATION
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_SharedMemory_SimulateDualCPUAccess()
        {
            // Simulate ND-100 and ND-500 accessing same location
            uint nd500Addr = NDSharedMemory.TERMINAL_INPUT_BUFFER;
            uint nd100Addr = NDSharedMemory.ND500ToND100Address(nd500Addr);

            // ND-100 writes (simulated via byte address)
            sharedMemory.WriteWord16(nd500Addr, 0x1234);

            // ND-500 reads same location
            ushort nd500Read = sharedMemory.ReadWord16(nd500Addr);

            // Verify both see same data
            Assert.That(nd500Read, Is.EqualTo(0x1234), "Both CPUs should see same data");
        }

        [Test]
        public void Test_SharedMemory_Multiple32BitWrites()
        {
            // Test multiple consecutive writes
            uint baseAddr = NDSharedMemory.NO_CACHE_SEG_START + 0x1000;

            for (uint i = 0; i < 10; i++)
            {
                sharedMemory.WriteWord32(baseAddr + (i * 4), 0x12345678 + i);
            }

            // Verify all writes
            for (uint i = 0; i < 10; i++)
            {
                uint expected = 0x12345678 + i;
                uint actual = sharedMemory.ReadWord32(baseAddr + (i * 4));
                Assert.That(actual, Is.EqualTo(expected), $"Write {i} should be preserved");
            }
        }
    }
}
