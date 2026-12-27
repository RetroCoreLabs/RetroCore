using System;
using RetroCore.Buses.NDBus.Telnet;

namespace RetroCore.Machines.ND100.Tests.Mocks
{
    /// <summary>
    /// Mock modem implementation for testing HDLC adapters without TCP.
    /// Uses MemoryChannel for fast in-memory communication.
    /// </summary>
    public class MockModem : IModem
    {
        private readonly MemoryChannel _channel;
        private readonly bool _isSideA;
        private bool _disposed = false;
        private byte[] _receiveBuffer;

        // DIAGNOSTIC: Track send/receive counts
        public int SendByteCount { get; private set; } = 0;
        public int SendBytesCallCount { get; private set; } = 0;
        public int ReceiveByteCount { get; private set; } = 0;
        public int ReceiveEventFireCount { get; private set; } = 0;
        public int OnReceivedDataSubscriberCount => OnReceivedData?.GetInvocationList().Length ?? 0;

        // Events - match IModem interface exactly
        public event ReceivedDataDelegate? OnReceivedData;
        public event PinChangedDelegate? OnDataSetReady;
        public event PinChangedDelegate? OnRequestToSend;
        public event PinChangedDelegate? OnDataTerminalReady;
        public event PinChangedDelegate? OnRingIndicator;
        public event PinChangedDelegate? OnSignalDetector;
        public event PinChangedDelegate? OnClearToSend;
        public event PinChangedDelegate? OnConnected;

        // Pin states
        public bool RingIndicator { get; private set; } = false;
        public bool DataSetReady { get; private set; } = false;
        public bool SignalDetector { get; private set; } = false;
        public bool ClearToSend { get; internal set; } = false;
        public bool RequestToSend { get; internal set; } = false;
        private bool DataTerminalReady { get; set; } = false;

        // Connection state (always connected in memory channel)
        public bool IsConnected => !_disposed;

        /// <summary>
        /// Create a mock modem connected to a memory channel
        /// </summary>
        /// <param name="channel">Shared memory channel</param>
        /// <param name="isSideA">True for side A, false for side B</param>
        public MockModem(MemoryChannel channel, bool isSideA)
        {
            _channel = channel ?? throw new ArgumentNullException(nameof(channel));
            _isSideA = isSideA;
            _receiveBuffer = new byte[8192]; // Buffer for receiving data

            // Auto-set default modem states (like TelnetModemV2)
            SetDSR(true);  // Modem is always ready
            SetSI(true);   // Always have carrier signal in memory channel
        }

        public bool StartModem(bool isServer, string hostname, int port)
        {
            // Memory channel doesn't need server/client setup
            // Already "connected" on construction
            return true;
        }

        public void Tick()
        {
            // Check for incoming data from the other side
            if (_disposed) return;

            int available = _isSideA ? _channel.AvailableOnA : _channel.AvailableOnB;
            if (available > 0)
            {
                int bytesToRead = Math.Min(available, _receiveBuffer.Length);
                int bytesRead = _isSideA
                    ? _channel.ReadOnA(_receiveBuffer, bytesToRead)
                    : _channel.ReadOnB(_receiveBuffer, bytesToRead);

                if (bytesRead > 0)
                {
                    ReceiveByteCount += bytesRead;
                    // Trigger data received event
                    if (OnReceivedData != null)
                    {
                        ReceiveEventFireCount++;
                        OnReceivedData.Invoke(_receiveBuffer, bytesRead);
                    }
                }
            }
        }

        public void SendByte(byte value)
        {
            if (_disposed) return;

            byte[] data = new byte[] { value };
            if (_isSideA)
                _channel.WriteAtoB(data, 1);
            else
                _channel.WriteBtoA(data, 1);
        }

        public void SendBytes(byte[]? data)
        {
            if (_disposed || data == null || data.Length == 0) return;

            SendBytesCallCount++;
            SendByteCount += data.Length;

            if (_isSideA)
                _channel.WriteAtoB(data, data.Length);
            else
                _channel.WriteBtoA(data, data.Length);
        }

        public void SendBytes(ReadOnlySpan<byte> data)
        {
            if (_disposed || data.IsEmpty) return;

            // Convert span to array for channel write
            byte[] array = data.ToArray();
            SendBytes(array);
        }

        // Pin control methods
        public void SetDTR(bool pinValue)
        {
            if (pinValue != DataTerminalReady)
            {
                DataTerminalReady = pinValue;
                OnDataTerminalReady?.Invoke(pinValue);
            }
        }

        public void SetDSR(bool pinValue)
        {
            if (pinValue != DataSetReady)
            {
                DataSetReady = pinValue;
                OnDataSetReady?.Invoke(pinValue);
            }
        }

        public void SetCTS(bool pinValue)
        {
            if (pinValue != ClearToSend)
            {
                ClearToSend = pinValue;
                OnClearToSend?.Invoke(pinValue);
            }
        }

        public void SetRTS(bool pinValue)
        {
            if (pinValue != RequestToSend)
            {
                RequestToSend = pinValue;
                OnRequestToSend?.Invoke(pinValue);
            }
        }

        private void SetRI(bool pinValue)
        {
            if (pinValue != RingIndicator)
            {
                RingIndicator = pinValue;
                OnRingIndicator?.Invoke(pinValue);
            }
        }

        private void SetSI(bool pinValue)
        {
            if (pinValue != SignalDetector)
            {
                SignalDetector = pinValue;
                OnSignalDetector?.Invoke(pinValue);
            }
        }

        public void Stop()
        {
            // Nothing to stop in memory channel
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            // Note: We don't dispose the channel here because it's shared
            // The channel should be disposed by whoever created it
        }
    }
}
