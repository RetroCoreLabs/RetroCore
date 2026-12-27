using NUnit.Framework;
using RetroCore.Machines.ND100.Tests.Mocks;
using RetroCore.Buses.NDBus.Network;
using System;
using System.Threading;

namespace RetroCore.Buses.NDBus.Tests
{
    [TestFixture]
    [Category("ND100")]
    [Category("HDLC")]
    [Category("MockInfrastructure")]
    public class MockInfrastructureTests
    {
        private MemoryChannel? _channel;
        private MockModem? _modemA;
        private MockModem? _modemB;

        [SetUp]
        public void Setup()
        {
            _channel = new MemoryChannel(8192); // 8KB buffer for testing
            _modemA = new MockModem(_channel, isSideA: true);
            _modemB = new MockModem(_channel, isSideA: false);
        }

        [TearDown]
        public void TearDown()
        {
            _modemA?.Dispose();
            _modemB?.Dispose();
            _channel?.Dispose();
        }

        [Test]
        public void MemoryChannel_BasicCommunication_Works()
        {
            // Arrange
            byte[] testData = new byte[] { 0x7E, 0x01, 0x02, 0x03, 0x7E };
            byte[] receiveBuffer = new byte[10];

            // Act
            int written = _channel!.WriteAtoB(testData, testData.Length);
            int read = _channel.ReadOnB(receiveBuffer, 10);

            // Assert
            Assert.That(written, Is.EqualTo(5));
            Assert.That(read, Is.EqualTo(5));
            for (int i = 0; i < 5; i++)
            {
                Assert.That(receiveBuffer[i], Is.EqualTo(testData[i]));
            }
        }

        [Test]
        public void MemoryChannel_BidirectionalCommunication_Works()
        {
            // Arrange
            byte[] dataAtoB = new byte[] { 0xAA, 0xBB };
            byte[] dataBtoA = new byte[] { 0xCC, 0xDD, 0xEE };
            byte[] bufferA = new byte[10];
            byte[] bufferB = new byte[10];

            // Act
            _channel!.WriteAtoB(dataAtoB, 2);
            _channel.WriteBtoA(dataBtoA, 3);

            int readOnB = _channel.ReadOnB(bufferB, 10);
            int readOnA = _channel.ReadOnA(bufferA, 10);

            // Assert
            Assert.That(readOnB, Is.EqualTo(2));
            Assert.That(bufferB[0], Is.EqualTo(0xAA));
            Assert.That(bufferB[1], Is.EqualTo(0xBB));

            Assert.That(readOnA, Is.EqualTo(3));
            Assert.That(bufferA[0], Is.EqualTo(0xCC));
            Assert.That(bufferA[1], Is.EqualTo(0xDD));
            Assert.That(bufferA[2], Is.EqualTo(0xEE));
        }

        [Test]
        public void MockModem_SendByte_TransmitsToOtherSide()
        {
            // Arrange
            byte receivedByte = 0;
            int receiveCount = 0;

            _modemB!.OnReceivedData += (data, length) =>
            {
                receivedByte = data[0];
                receiveCount++;
            };

            // Act
            _modemA!.SendByte(0x42);
            _modemB.Tick(); // Process incoming data

            // Assert
            Assert.That(receiveCount, Is.EqualTo(1));
            Assert.That(receivedByte, Is.EqualTo(0x42));
        }

        [Test]
        public void MockModem_SendBytes_TransmitsCompleteArray()
        {
            // Arrange
            byte[] sentData = new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05 };
            byte[]? receivedData = null;
            int receivedLength = 0;

            _modemB!.OnReceivedData += (data, length) =>
            {
                receivedData = new byte[length];
                Array.Copy(data, receivedData, length);
                receivedLength = length;
            };

            // Act
            _modemA!.SendBytes(sentData);
            _modemB.Tick(); // Process incoming data

            // Assert
            Assert.That(receivedLength, Is.EqualTo(5));
            Assert.That(receivedData, Is.Not.Null);
            for (int i = 0; i < 5; i++)
            {
                Assert.That(receivedData![i], Is.EqualTo(sentData[i]));
            }
        }

        [Test]
        public void MockModem_BidirectionalCommunication_Works()
        {
            // Arrange
            byte[] dataFromA = new byte[] { 0xAA, 0xBB };
            byte[] dataFromB = new byte[] { 0xCC, 0xDD, 0xEE };
            byte[]? receivedOnA = null;
            byte[]? receivedOnB = null;

            _modemA!.OnReceivedData += (data, length) =>
            {
                receivedOnA = new byte[length];
                Array.Copy(data, receivedOnA, length);
            };

            _modemB!.OnReceivedData += (data, length) =>
            {
                receivedOnB = new byte[length];
                Array.Copy(data, receivedOnB, length);
            };

            // Act
            _modemA.SendBytes(dataFromA);
            _modemB.SendBytes(dataFromB);

            _modemA.Tick(); // A receives from B
            _modemB.Tick(); // B receives from A

            // Assert
            Assert.That(receivedOnB, Is.Not.Null);
            Assert.That(receivedOnB!.Length, Is.EqualTo(2));
            Assert.That(receivedOnB[0], Is.EqualTo(0xAA));
            Assert.That(receivedOnB[1], Is.EqualTo(0xBB));

            Assert.That(receivedOnA, Is.Not.Null);
            Assert.That(receivedOnA!.Length, Is.EqualTo(3));
            Assert.That(receivedOnA[0], Is.EqualTo(0xCC));
            Assert.That(receivedOnA[1], Is.EqualTo(0xDD));
            Assert.That(receivedOnA[2], Is.EqualTo(0xEE));
        }

        [Test]
        public void MockModem_HDLCFrame_TransmitsCorrectly()
        {
            // Arrange
            HDLCFrame frameToSend = new HDLCFrame();
            byte[] frameData = new byte[] { 0xFF, 0x03, 0x01, 0x02, 0x03 }; // Address + Control + Data
            frameToSend.CreateFrame(frameData, (ushort)frameData.Length);

            byte[]? receivedFrame = null;
            int receiveCount = 0;

            _modemB!.OnReceivedData += (data, length) =>
            {
                receivedFrame = new byte[length];
                Array.Copy(data, receivedFrame, length);
                receiveCount++;
            };

            // Act
            byte[]? frameBytes = frameToSend.ToByteStuffedArray();
            Assert.That(frameBytes, Is.Not.Null);
            _modemA!.SendBytes(frameBytes!);
            _modemB.Tick(); // Process incoming data

            // Assert
            Assert.That(receiveCount, Is.EqualTo(1));
            Assert.That(receivedFrame, Is.Not.Null);

            // Verify received frame can be parsed
            HDLCFrame receivedHdlcFrame = new HDLCFrame();
            for (int i = 0; i < receivedFrame!.Length; i++)
            {
                receivedHdlcFrame.AddByte(receivedFrame[i]);
            }

            Assert.That(receivedHdlcFrame.ReceiveState, Is.EqualTo(HDLCFrame.HDLCReceiveState.HDLC_STATE_FRAME_COMPLETE));
            Assert.That(receivedHdlcFrame.FCSValid, Is.True);
        }

        [Test]
        public void MockModem_PinSignals_TriggerEvents()
        {
            // Arrange
            bool dtrReceived = false;
            bool dsrReceived = false;
            bool ctsReceived = false;
            bool rtsReceived = false;

            _modemA!.OnDataTerminalReady += (value) => dtrReceived = value;
            _modemA.OnDataSetReady += (value) => dsrReceived = value;
            _modemA.OnClearToSend += (value) => ctsReceived = value;
            _modemA.OnRequestToSend += (value) => rtsReceived = value;

            // Act - Set pins to false first, then true to trigger events
            // (DSR starts as true in constructor, so we need to change it)
            _modemA.SetDTR(false);
            _modemA.SetDSR(false);  // Change from true to false
            _modemA.SetCTS(false);
            _modemA.SetRTS(false);
            
            // Now set them to true to trigger the events
            _modemA.SetDTR(true);
            _modemA.SetDSR(true);
            _modemA.SetCTS(true);
            _modemA.SetRTS(true);

            // Assert
            Assert.That(dtrReceived, Is.True);
            Assert.That(dsrReceived, Is.True);
            Assert.That(ctsReceived, Is.True);
            Assert.That(rtsReceived, Is.True);
        }

        [Test]
        public void MockModem_MultipleTicks_ProcessesAllData()
        {
            // Arrange
            int tickCount = 0;
            int totalBytesReceived = 0;

            _modemB!.OnReceivedData += (data, length) =>
            {
                totalBytesReceived += length;
            };

            // Act - Send 100 bytes in chunks
            for (int i = 0; i < 10; i++)
            {
                byte[] chunk = new byte[10];
                for (int j = 0; j < 10; j++)
                {
                    chunk[j] = (byte)(i * 10 + j);
                }
                _modemA!.SendBytes(chunk);
            }

            // Process with multiple ticks
            for (int i = 0; i < 20; i++)
            {
                _modemB.Tick();
                tickCount++;
            }

            // Assert
            Assert.That(totalBytesReceived, Is.EqualTo(100));
            Assert.That(tickCount, Is.EqualTo(20));
        }

        [Test]
        public void MockModem_IsConnected_ReturnsTrue()
        {
            // Assert
            Assert.That(_modemA!.IsConnected, Is.True);
            Assert.That(_modemB!.IsConnected, Is.True);
        }

        [Test]
        public void MockModem_DefaultPinStates_SetCorrectly()
        {
            // Assert - MockModem auto-sets DSR and SignalDetector like TelnetModemV2
            Assert.That(_modemA!.DataSetReady, Is.True);
            Assert.That(_modemA.SignalDetector, Is.True);
            Assert.That(_modemB!.DataSetReady, Is.True);
            Assert.That(_modemB.SignalDetector, Is.True);
        }

        [Test]
        public void MemoryChannel_HighThroughput_NoDataLoss()
        {
            // Arrange
            const int totalBytes = 10000;
            int bytesSent = 0;
            int bytesReceived = 0;

            _modemB!.OnReceivedData += (data, length) =>
            {
                bytesReceived += length;
            };

            // Act - Send 10,000 bytes
            for (int i = 0; i < 100; i++)
            {
                byte[] chunk = new byte[100];
                for (int j = 0; j < 100; j++)
                {
                    chunk[j] = (byte)((i + j) % 256);
                }
                _modemA!.SendBytes(chunk);
                bytesSent += 100;

                // Tick every 10 sends
                if (i % 10 == 0)
                {
                    _modemB.Tick();
                }
            }

            // Final ticks to drain buffer
            for (int i = 0; i < 10; i++)
            {
                _modemB.Tick();
                Thread.Sleep(1);
            }

            // Assert
            Assert.That(bytesSent, Is.EqualTo(totalBytes));
            Assert.That(bytesReceived, Is.EqualTo(totalBytes));
        }
    }
}
