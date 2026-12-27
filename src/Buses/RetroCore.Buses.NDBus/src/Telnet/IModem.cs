//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Buses.NDBus.Telnet
{
    // Forward delegate types from TelnetModem for consistency
    public delegate void ReceivedDataDelegate(byte[] data, int length);
    public delegate void PinChangedDelegate(bool pinValue);

    /// <summary>
    /// Interface for modem implementations supporting HDLC communication
    /// Provides methods for data transmission, pin signal control, and connection management
    /// </summary>
    public interface IModem
    {
        // Events for data reception and pin signal changes
        event ReceivedDataDelegate? OnReceivedData;
        event PinChangedDelegate? OnDataSetReady;
        event PinChangedDelegate? OnRequestToSend;
        event PinChangedDelegate? OnDataTerminalReady;
        event PinChangedDelegate? OnRingIndicator;
        event PinChangedDelegate? OnSignalDetector;
        event PinChangedDelegate? OnClearToSend;

        // Pin signal properties (read-only for external consumers)
        bool RingIndicator { get; }
        bool DataSetReady { get; }
        bool SignalDetector { get; }
        bool ClearToSend { get; }
        bool RequestToSend { get; }


        // Are we connected to the anything
        bool IsConnected { get; }
        event PinChangedDelegate? OnConnected;

        // Connection management
        bool StartModem(bool isServer, string hostname, int port);
        void Stop();

        // Data transmission
        void SendByte(byte value);
        void SendBytes(byte[]? data);
        void SendBytes(ReadOnlySpan<byte> data);

        // Timing
        void Tick();

        // Pin signal control (writable methods)
        void SetDTR(bool pinValue);
        void SetDSR(bool pinValue);
        void SetCTS(bool pinValue);
        void SetRTS(bool pinValue);


        // Cleanup
        void Dispose();
    }
}
