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
    [Category("Mailbox")]
    [Category("RingBuffer")]
    public class TestND500_Mailbox
    {
        private NDSharedMemory sharedMemory;
        private Mailbox mailbox;

        [SetUp]
        public void Setup()
        {
            sharedMemory = new NDSharedMemory(NDSharedMemory.TEST_SEG_SIZE, NDSharedMemory.TEST_SEG_SIZE);
            mailbox = new Mailbox(sharedMemory, NDSharedMemory.TERMINAL_INPUT_BUFFER, 1000);
        }

        [TearDown]
        public void TearDown()
        {
            mailbox = null;
            sharedMemory = null;
        }

        // ═══════════════════════════════════════════════════════
        // INITIALIZATION TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_Mailbox_Initialization()
        {
            // Verify mailbox initializes correctly
            Assert.That(mailbox.Head, Is.EqualTo(0), "Head should start at 0");
            Assert.That(mailbox.Free, Is.EqualTo(0), "Free should start at 0");
            Assert.That(mailbox.Max, Is.EqualTo(1000), "Max should be 1000");
            Assert.That(mailbox.Semaphore, Is.EqualTo(0), "Semaphore should be 0");
            Assert.That(mailbox.Status, Is.EqualTo(0), "Status should be 0");
            Assert.That(mailbox.Control, Is.EqualTo(0), "Control should be 0");
        }

        [Test]
        public void Test_Mailbox_InitiallyEmpty()
        {
            // Mailbox should be empty at start
            Assert.That(mailbox.IsEmpty, Is.True, "Mailbox should be empty");
            Assert.That(mailbox.IsFull, Is.False, "Mailbox should not be full");
            Assert.That(mailbox.Available, Is.EqualTo(0), "No characters available");
            Assert.That(mailbox.FreeSpace, Is.EqualTo(999), "Free space should be 999 (reserves 1 slot)");
        }

        // ═══════════════════════════════════════════════════════
        // BASIC READ/WRITE TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_Mailbox_WriteReadSingleChar()
        {
            // Write a single character
            bool success = mailbox.Write((ushort)'A');

            Assert.That(success, Is.True, "Write should succeed");
            Assert.That(mailbox.IsEmpty, Is.False, "Mailbox should not be empty");
            Assert.That(mailbox.Available, Is.EqualTo(1), "One character available");

            // Read the character
            int c = mailbox.Read();

            Assert.That(c, Is.EqualTo((ushort)'A'), "Should read correct character");
            Assert.That(mailbox.IsEmpty, Is.True, "Mailbox should be empty again");
        }

        [Test]
        public void Test_Mailbox_WriteReadMultiple()
        {
            // Write multiple characters
            mailbox.Write((ushort)'H');
            mailbox.Write((ushort)'e');
            mailbox.Write((ushort)'l');
            mailbox.Write((ushort)'l');
            mailbox.Write((ushort)'o');

            Assert.That(mailbox.Available, Is.EqualTo(5), "Five characters available");

            // Read them back
            Assert.That(mailbox.Read(), Is.EqualTo((ushort)'H'), "Read 'H'");
            Assert.That(mailbox.Read(), Is.EqualTo((ushort)'e'), "Read 'e'");
            Assert.That(mailbox.Read(), Is.EqualTo((ushort)'l'), "Read 'l'");
            Assert.That(mailbox.Read(), Is.EqualTo((ushort)'l'), "Read 'l'");
            Assert.That(mailbox.Read(), Is.EqualTo((ushort)'o'), "Read 'o'");

            Assert.That(mailbox.IsEmpty, Is.True, "Mailbox should be empty");
        }

        [Test]
        public void Test_Mailbox_ReadFromEmpty()
        {
            // Reading from empty mailbox should return -1
            int c = mailbox.Read();

            Assert.That(c, Is.EqualTo(-1), "Reading from empty mailbox should return -1");
        }

        // ═══════════════════════════════════════════════════════
        // BUFFER FULL TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_Mailbox_FillToCapacity()
        {
            // Fill buffer to capacity (999 chars - reserves 1 slot)
            for (int i = 0; i < 999; i++)
            {
                bool success = mailbox.Write((ushort)('A' + (i % 26)));
                Assert.That(success, Is.True, $"Write {i} should succeed");
            }

            Assert.That(mailbox.IsFull, Is.True, "Mailbox should be full");
            Assert.That(mailbox.FreeSpace, Is.EqualTo(0), "No free space");
            Assert.That(mailbox.Available, Is.EqualTo(999), "999 characters available");
        }

        [Test]
        public void Test_Mailbox_WriteToFull()
        {
            // Fill buffer
            for (int i = 0; i < 999; i++)
            {
                mailbox.Write((ushort)'X');
            }

            // Try to write one more (should fail)
            bool success = mailbox.Write((ushort)'Y');

            Assert.That(success, Is.False, "Writing to full mailbox should fail");
            Assert.That(mailbox.Status & Mailbox.STATUS_OVERRUN, Is.Not.EqualTo(0), "Overrun flag should be set");
        }

        [Test]
        public void Test_Mailbox_FreeSpaceAfterRead()
        {
            // Fill buffer
            for (int i = 0; i < 999; i++)
            {
                mailbox.Write((ushort)'A');
            }

            Assert.That(mailbox.IsFull, Is.True, "Should be full");

            // Read one character
            mailbox.Read();

            Assert.That(mailbox.IsFull, Is.False, "Should not be full anymore");
            Assert.That(mailbox.FreeSpace, Is.EqualTo(1), "One free space");

            // Should be able to write again
            bool success = mailbox.Write((ushort)'B');
            Assert.That(success, Is.True, "Write should succeed after reading");
        }

        // ═══════════════════════════════════════════════════════
        // WRAPAROUND TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_Mailbox_Wraparound()
        {
            // Write and read to advance indices
            for (int i = 0; i < 500; i++)
            {
                mailbox.Write((ushort)'A');
            }
            for (int i = 0; i < 500; i++)
            {
                mailbox.Read();
            }

            // Now head=500, free=500

            // Write more to fill buffer and wrap around
            for (int i = 0; i < 999; i++)
            {
                mailbox.Write((ushort)('0' + (i % 10)));
            }

            // Indices should have wrapped
            Assert.That(mailbox.Free, Is.EqualTo(499), "Free should wrap around");
            Assert.That(mailbox.Head, Is.EqualTo(500), "Head at 500");
            Assert.That(mailbox.Available, Is.EqualTo(999), "999 characters available");

            // Read all and verify order
            for (int i = 0; i < 999; i++)
            {
                int expected = '0' + (i % 10);
                int actual = mailbox.Read();
                Assert.That(actual, Is.EqualTo(expected), $"Character {i} should be correct");
            }
        }

        [Test]
        public void Test_Mailbox_MultipleWraparounds()
        {
            // Simulate continuous producer/consumer with multiple wraparounds
            int totalWritten = 0;
            int totalRead = 0;

            for (int cycle = 0; cycle < 5; cycle++)
            {
                // Write 800 characters
                for (int i = 0; i < 800; i++)
                {
                    if (mailbox.Write((ushort)('A' + (totalWritten % 26))))
                    {
                        totalWritten++;
                    }
                }

                // Read 600 characters
                for (int i = 0; i < 600; i++)
                {
                    int c = mailbox.Read();
                    Assert.That(c, Is.Not.EqualTo(-1), $"Cycle {cycle} read {i} should succeed");
                    totalRead++;
                }
            }

            // Verify final state
            int remaining = totalWritten - totalRead;
            Assert.That(mailbox.Available, Is.EqualTo(remaining), "Available count should match");
        }

        // ═══════════════════════════════════════════════════════
        // PEEK TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_Mailbox_PeekWithoutConsuming()
        {
            // Write characters
            mailbox.Write((ushort)'X');
            mailbox.Write((ushort)'Y');
            mailbox.Write((ushort)'Z');

            // Peek at first character (doesn't consume)
            int peek1 = mailbox.Peek();
            Assert.That(peek1, Is.EqualTo((ushort)'X'), "Peek should return first character");
            Assert.That(mailbox.Available, Is.EqualTo(3), "Available should not change");

            // Peek again - should still be 'X'
            int peek2 = mailbox.Peek();
            Assert.That(peek2, Is.EqualTo((ushort)'X'), "Peek should return same character");

            // Now read - should consume 'X'
            int read1 = mailbox.Read();
            Assert.That(read1, Is.EqualTo((ushort)'X'), "Read should consume 'X'");
            Assert.That(mailbox.Available, Is.EqualTo(2), "Available should decrease");

            // Peek now shows 'Y'
            int peek3 = mailbox.Peek();
            Assert.That(peek3, Is.EqualTo((ushort)'Y'), "Peek should show next character");
        }

        [Test]
        public void Test_Mailbox_PeekEmpty()
        {
            // Peek empty mailbox should return -1
            int peek = mailbox.Peek();

            Assert.That(peek, Is.EqualTo(-1), "Peek on empty mailbox should return -1");
        }

        // ═══════════════════════════════════════════════════════
        // STATUS FLAGS TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_Mailbox_StatusFlags()
        {
            // Set and read status flags
            mailbox.Status = 0x1234;

            Assert.That(mailbox.Status, Is.EqualTo(0x1234), "Status should be settable");
        }

        [Test]
        public void Test_Mailbox_OverrunFlagSet()
        {
            // Fill buffer and try to overflow
            for (int i = 0; i < 999; i++)
            {
                mailbox.Write((ushort)'A');
            }

            // Clear status
            mailbox.Status = 0;

            // Try to write to full buffer
            mailbox.Write((ushort)'B');

            // Overrun flag should be set
            Assert.That((mailbox.Status & Mailbox.STATUS_OVERRUN) != 0, Is.True, "Overrun flag should be set");
        }

        [Test]
        public void Test_Mailbox_ControlRegister()
        {
            // Test control register read/write
            mailbox.Control = 0xABCD;

            Assert.That(mailbox.Control, Is.EqualTo(0xABCD), "Control register should be settable");
        }

        [Test]
        public void Test_Mailbox_SemaphoreRegister()
        {
            // Test semaphore register read/write
            mailbox.Semaphore = 1;

            Assert.That(mailbox.Semaphore, Is.EqualTo(1), "Semaphore should be settable");

            mailbox.Semaphore = 0;
            Assert.That(mailbox.Semaphore, Is.EqualTo(0), "Semaphore should be clearable");
        }

        // ═══════════════════════════════════════════════════════
        // RESET TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_Mailbox_Reset()
        {
            // Write some data and set flags
            mailbox.Write((ushort)'A');
            mailbox.Write((ushort)'B');
            mailbox.Write((ushort)'C');
            mailbox.Status = 0xFF;
            mailbox.Control = 0xFF;
            mailbox.Semaphore = 1;

            // Reset
            mailbox.Reset();

            // Verify everything is cleared
            Assert.That(mailbox.Head, Is.EqualTo(0), "Head should be 0");
            Assert.That(mailbox.Free, Is.EqualTo(0), "Free should be 0");
            Assert.That(mailbox.Status, Is.EqualTo(0), "Status should be 0");
            Assert.That(mailbox.Control, Is.EqualTo(0), "Control should be 0");
            Assert.That(mailbox.Semaphore, Is.EqualTo(0), "Semaphore should be 0");
            Assert.That(mailbox.IsEmpty, Is.True, "Mailbox should be empty");
        }

        // ═══════════════════════════════════════════════════════
        // PRODUCER/CONSUMER SIMULATION
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_Mailbox_ProducerConsumerPattern()
        {
            // Simulate ND-100 (producer) and ND-500 (consumer)

            // Producer writes message
            string message = "Hello from ND-100!";
            for (int i = 0; i < message.Length; i++)
            {
                bool success = mailbox.Write((ushort)message[i]);
                Assert.That(success, Is.True, $"Producer write {i} should succeed");
            }

            // Consumer reads message
            string received = "";
            while (!mailbox.IsEmpty)
            {
                int c = mailbox.Read();
                if (c >= 0)
                {
                    received += (char)c;
                }
            }

            Assert.That(received, Is.EqualTo(message), "Consumer should receive exact message");
        }

        [Test]
        public void Test_Mailbox_InterleavedProducerConsumer()
        {
            // Simulate interleaved producer/consumer
            int producerCount = 0;
            int consumerCount = 0;

            for (int round = 0; round < 100; round++)
            {
                // Producer writes 10 characters
                for (int i = 0; i < 10; i++)
                {
                    if (mailbox.Write((ushort)('0' + (producerCount % 10))))
                    {
                        producerCount++;
                    }
                }

                // Consumer reads 5 characters
                for (int i = 0; i < 5; i++)
                {
                    if (mailbox.Read() >= 0)
                    {
                        consumerCount++;
                    }
                }
            }

            // Verify counts
            int remaining = producerCount - consumerCount;
            Assert.That(mailbox.Available, Is.EqualTo(remaining), "Available should match expected");
        }

        // ═══════════════════════════════════════════════════════
        // STRESS TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_Mailbox_Stress_10000Characters()
        {
            // Write and read 10,000 characters
            int total = 10000;
            int written = 0;
            int read = 0;

            while (written < total)
            {
                // Write up to 100 characters
                for (int i = 0; i < 100 && written < total; i++)
                {
                    if (mailbox.Write((ushort)('A' + (written % 26))))
                    {
                        written++;
                    }
                    else
                    {
                        break; // Buffer full
                    }
                }

                // Read up to 50 characters
                for (int i = 0; i < 50 && read < written; i++)
                {
                    int c = mailbox.Read();
                    if (c >= 0)
                    {
                        int expected = 'A' + (read % 26);
                        Assert.That(c, Is.EqualTo(expected), $"Character {read} should match");
                        read++;
                    }
                    else
                    {
                        break; // Buffer empty
                    }
                }
            }

            // Read remaining
            while (!mailbox.IsEmpty)
            {
                int c = mailbox.Read();
                if (c >= 0)
                {
                    int expected = 'A' + (read % 26);
                    Assert.That(c, Is.EqualTo(expected), $"Character {read} should match");
                    read++;
                }
            }

            Assert.That(read, Is.EqualTo(total), "Should read all characters");
        }

        [Test]
        public void Test_Mailbox_CustomSize()
        {
            // Test mailbox with custom size
            var smallMailbox = new Mailbox(sharedMemory, NDSharedMemory.TERMINAL_OUTPUT_BUFFER, 100);

            Assert.That(smallMailbox.Max, Is.EqualTo(100), "Max should be 100");
            Assert.That(smallMailbox.FreeSpace, Is.EqualTo(99), "Free space should be 99");

            // Fill to capacity
            for (int i = 0; i < 99; i++)
            {
                bool success = smallMailbox.Write((ushort)'X');
                Assert.That(success, Is.True, $"Write {i} should succeed");
            }

            Assert.That(smallMailbox.IsFull, Is.True, "Should be full");
        }

        // ═══════════════════════════════════════════════════════
        // GETSTRING STATUS TESTS
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Test_Mailbox_GetStatus()
        {
            // Write some data
            mailbox.Write((ushort)'A');
            mailbox.Write((ushort)'B');
            mailbox.Write((ushort)'C');

            string status = mailbox.GetStatus();

            Assert.That(status, Is.Not.Null, "Status string should not be null");
            Assert.That(status.Contains("Available"), Is.True, "Status should contain 'Available'");
            Assert.That(status.Contains("FreeSpace"), Is.True, "Status should contain 'FreeSpace'");
        }
    }
}
