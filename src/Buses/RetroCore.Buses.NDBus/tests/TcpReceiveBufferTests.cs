using NUnit.Framework;
using RetroCore.Buses.NDBus.HDLC;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace RetroCore.Buses.NDBus.Tests
{
    [TestFixture]
    [Category("ND100")]
    [Category("HDLC")]
    [Category("TcpReceiveBuffer")]
    public class TcpReceiveBufferTests
    {
        private TcpReceiveBuffer? _buffer;

        [SetUp]
        public void Setup()
        {
            _buffer = new TcpReceiveBuffer(1024); // Small buffer for testing
        }

        [TearDown]
        public void TearDown()
        {
            _buffer?.Dispose();
            _buffer = null;
        }

        [Test]
        public void Constructor_CreatesBufferWithSpecifiedCapacity()
        {
            // Arrange & Act
            var buffer = new TcpReceiveBuffer(2048);

            // Assert
            var stats = buffer.GetStatistics();
            Assert.That(stats.capacity, Is.EqualTo(2048));
            Assert.That(stats.used, Is.EqualTo(0));
            Assert.That(stats.free, Is.EqualTo(2048));

            buffer.Dispose();
        }

        [Test]
        public void Enqueue_SingleByte_StoresByteInBuffer()
        {
            // Arrange
            byte[] data = new byte[] { 0xAB };

            // Act
            int written = _buffer!.Enqueue(data, 1);

            // Assert
            Assert.That(written, Is.EqualTo(1));
            Assert.That(_buffer.Available, Is.EqualTo(1));
        }

        [Test]
        public void Enqueue_MultipleBytes_StoresAllBytes()
        {
            // Arrange
            byte[] data = new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05 };

            // Act
            int written = _buffer!.Enqueue(data, 5);

            // Assert
            Assert.That(written, Is.EqualTo(5));
            Assert.That(_buffer.Available, Is.EqualTo(5));
        }

        [Test]
        public void DequeueByte_AfterEnqueue_ReturnsCorrectByte()
        {
            // Arrange
            byte[] data = new byte[] { 0xAB };
            _buffer!.Enqueue(data, 1);

            // Act
            bool success = _buffer.DequeueByte(out byte result);

            // Assert
            Assert.That(success, Is.True);
            Assert.That(result, Is.EqualTo(0xAB));
            Assert.That(_buffer.Available, Is.EqualTo(0));
        }

        [Test]
        public void DequeueByte_EmptyBuffer_ReturnsFalse()
        {
            // Act
            bool success = _buffer!.DequeueByte(out byte result);

            // Assert
            Assert.That(success, Is.False);
            Assert.That(result, Is.EqualTo(0));
        }

        [Test]
        public void DequeueByte_MultipleBytes_ReturnsInFIFOOrder()
        {
            // Arrange
            byte[] data = new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05 };
            _buffer!.Enqueue(data, 5);

            // Act & Assert
            for (int i = 0; i < 5; i++)
            {
                bool success = _buffer.DequeueByte(out byte result);
                Assert.That(success, Is.True);
                Assert.That(result, Is.EqualTo((byte)(i + 1)));
            }

            Assert.That(_buffer.Available, Is.EqualTo(0));
        }

        [Test]
        public void Dequeue_MultipleBytes_ReturnsCorrectData()
        {
            // Arrange
            byte[] data = new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05 };
            _buffer!.Enqueue(data, 5);
            byte[] destination = new byte[5];

            // Act
            int read = _buffer.Dequeue(destination, 5);

            // Assert
            Assert.That(read, Is.EqualTo(5));
            for (int i = 0; i < 5; i++)
            {
                Assert.That(destination[i], Is.EqualTo((byte)(i + 1)));
            }
        }

        [Test]
        public void Dequeue_PartialRead_ReturnsAvailableBytes()
        {
            // Arrange
            byte[] data = new byte[] { 0x01, 0x02, 0x03 };
            _buffer!.Enqueue(data, 3);
            byte[] destination = new byte[10];

            // Act
            int read = _buffer.Dequeue(destination, 10);

            // Assert
            Assert.That(read, Is.EqualTo(3)); // Only 3 bytes available
        }

        [Test]
        public void RingBuffer_WrapAround_WorksCorrectly()
        {
            // Arrange - Fill buffer completely, then empty, then fill again
            byte[] fillData = new byte[1024];
            for (int i = 0; i < 1024; i++)
            {
                fillData[i] = 0xFF;
            }
            _buffer!.Enqueue(fillData, 1024);

            // Empty buffer
            byte[] drainData = new byte[1024];
            _buffer.Dequeue(drainData, 1024);

            // Fill with test pattern that will wrap around
            byte[] testData = new byte[100];
            for (int i = 0; i < 100; i++)
            {
                testData[i] = (byte)i;
            }

            // Act
            _buffer.Enqueue(testData, 100);

            // Assert
            for (int i = 0; i < 100; i++)
            {
                bool success = _buffer.DequeueByte(out byte result);
                Assert.That(success, Is.True);
                Assert.That(result, Is.EqualTo((byte)i));
            }
        }

        [Test]
        public void Enqueue_BufferFull_ReturnsPartialWrite()
        {
            // Arrange - Fill buffer to capacity
            byte[] fillData = new byte[1024];
            _buffer!.Enqueue(fillData, 1024);

            // Act - Try to write more
            byte[] extraData = new byte[10];
            int written = _buffer.Enqueue(extraData, 10);

            // Assert
            Assert.That(written, Is.EqualTo(0)); // Buffer full, nothing written
            Assert.That(_buffer.Available, Is.EqualTo(1024));
        }

        [Test]
        public void PeekByte_DoesNotRemoveFromBuffer()
        {
            // Arrange
            byte[] data = new byte[] { 0xAB, 0xCD };
            _buffer!.Enqueue(data, 2);

            // Act
            bool success1 = _buffer.PeekByte(out byte result1);
            bool success2 = _buffer.PeekByte(out byte result2);

            // Assert
            Assert.That(success1, Is.True);
            Assert.That(success2, Is.True);
            Assert.That(result1, Is.EqualTo(0xAB));
            Assert.That(result2, Is.EqualTo(0xAB)); // Same byte
            Assert.That(_buffer.Available, Is.EqualTo(2)); // Still 2 bytes
        }

        [Test]
        public void Clear_RemovesAllData()
        {
            // Arrange
            byte[] data = new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05 };
            _buffer!.Enqueue(data, 5);

            // Act
            _buffer.Clear();

            // Assert
            Assert.That(_buffer.Available, Is.EqualTo(0));
            bool success = _buffer.DequeueByte(out _);
            Assert.That(success, Is.False);
        }

        [Test]
        public void GetStatistics_ReturnsCorrectValues()
        {
            // Arrange
            byte[] data = new byte[512];
            _buffer!.Enqueue(data, 512);

            // Act
            var stats = _buffer.GetStatistics();

            // Assert
            Assert.That(stats.capacity, Is.EqualTo(1024));
            Assert.That(stats.used, Is.EqualTo(512));
            Assert.That(stats.free, Is.EqualTo(512));
            Assert.That(stats.utilizationPercent, Is.EqualTo(50));
        }

        [Test]
        public void ThreadSafety_ConcurrentEnqueueDequeue_NoDataLoss()
        {
            // Arrange
            const int itemsToWrite = 10000;
            const int itemsPerWrite = 10;
            int itemsWritten = 0;
            int itemsRead = 0;
            object lockObj = new object();

            // Act
            var writerTask = Task.Run(() =>
            {
                for (int i = 0; i < itemsToWrite / itemsPerWrite; i++)
                {
                    byte[] data = new byte[itemsPerWrite];
                    for (int j = 0; j < itemsPerWrite; j++)
                    {
                        data[j] = (byte)((i * itemsPerWrite + j) % 256);
                    }
                    int written = _buffer!.Enqueue(data, itemsPerWrite);
                    lock (lockObj)
                    {
                        itemsWritten += written;
                    }
                    Thread.Sleep(1); // Small delay to allow interleaving
                }
            });

            var readerTask = Task.Run(() =>
            {
                while (true)
                {
                    if (_buffer!.DequeueByte(out _))
                    {
                        lock (lockObj)
                        {
                            itemsRead++;
                            if (itemsRead >= itemsToWrite)
                                break;
                        }
                    }
                    else
                    {
                        Thread.Sleep(1); // Wait for data
                    }
                }
            });

            // Wait for completion
            Task.WaitAll(writerTask, readerTask);

            // Assert
            Assert.That(itemsRead, Is.EqualTo(itemsToWrite));
            Assert.That(itemsWritten, Is.EqualTo(itemsToWrite));
        }

        [Test]
        public void Dispose_AfterDispose_OperationsReturnSafely()
        {
            // Arrange
            _buffer!.Dispose();

            // Act & Assert - Should not throw
            int written = _buffer.Enqueue(new byte[] { 0xAB }, 1);
            Assert.That(written, Is.EqualTo(0));

            bool success = _buffer.DequeueByte(out _);
            Assert.That(success, Is.False);

            var stats = _buffer.GetStatistics();
            Assert.That(stats.used, Is.EqualTo(0));
        }

        [Test]
        public void Enqueue_NullData_ReturnsZero()
        {
            // Act
            int written = _buffer!.Enqueue(null!, 10);

            // Assert
            Assert.That(written, Is.EqualTo(0));
        }

        [Test]
        public void Enqueue_ZeroLength_ReturnsZero()
        {
            // Act
            int written = _buffer!.Enqueue(new byte[10], 0);

            // Assert
            Assert.That(written, Is.EqualTo(0));
        }

        [Test]
        public void FreeSpace_AfterWrites_ReturnsCorrectValue()
        {
            // Arrange
            byte[] data = new byte[256];
            _buffer!.Enqueue(data, 256);

            // Act
            int freeSpace = _buffer.FreeSpace;

            // Assert
            Assert.That(freeSpace, Is.EqualTo(1024 - 256));
        }

        [Test]
        public void Available_MultipleOperations_TracksCorrectly()
        {
            // Arrange & Act
            Assert.That(_buffer!.Available, Is.EqualTo(0));

            _buffer.Enqueue(new byte[100], 100);
            Assert.That(_buffer.Available, Is.EqualTo(100));

            byte[] temp = new byte[50];
            _buffer.Dequeue(temp, 50);
            Assert.That(_buffer.Available, Is.EqualTo(50));

            _buffer.Enqueue(new byte[200], 200);
            Assert.That(_buffer.Available, Is.EqualTo(250));

            _buffer.Clear();
            Assert.That(_buffer.Available, Is.EqualTo(0));
        }
    }
}
