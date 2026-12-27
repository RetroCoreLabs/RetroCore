//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Buses.NDBus.Telnet;

namespace RetroCore.Machines.ND100.Tests.NDBusDevices
{
    /// <summary>
    /// A modem for HDLC card tests that need no network: it records what the card sends and the
    /// request-to-send signal the card drives, and lets the test put line bytes and modem signals
    /// in. Everything runs on the test's own thread.
    /// </summary>
    internal sealed class FakeHdlcModem : IModem
    {
        public event ReceivedDataDelegate? OnReceivedData;
        public event PinChangedDelegate? OnDataSetReady;
        public event PinChangedDelegate? OnRequestToSend;
        public event PinChangedDelegate? OnDataTerminalReady;
        public event PinChangedDelegate? OnRingIndicator;
        public event PinChangedDelegate? OnSignalDetector;
        public event PinChangedDelegate? OnClearToSend;
        public event PinChangedDelegate? OnConnected;

        public bool RingIndicator { get; private set; }
        public bool DataSetReady { get; private set; }
        public bool SignalDetector { get; private set; }
        public bool ClearToSend { get; private set; }
        public bool RequestToSend { get; private set; }
        public bool IsConnected { get; private set; }

        /// <summary>Every byte the card sent, in order.</summary>
        public List<byte> Sent { get; } = new List<byte>();

        public bool StartModem(bool isServer, string hostname, int port) => true;

        public void Stop()
        {
        }

        public void SendByte(byte value) => Sent.Add(value);

        public void SendBytes(byte[]? data)
        {
            if (data == null) return;
            Sent.AddRange(data);
        }

        public void SendBytes(ReadOnlySpan<byte> data)
        {
            for (int i = 0; i < data.Length; i++) Sent.Add(data[i]);
        }

        public void Tick()
        {
        }

        public void SetDTR(bool pinValue) => OnDataTerminalReady?.Invoke(pinValue);

        public void SetDSR(bool pinValue)
        {
            if (pinValue == DataSetReady) return;
            DataSetReady = pinValue;
            OnDataSetReady?.Invoke(pinValue);
        }

        public void SetCTS(bool pinValue)
        {
            if (pinValue == ClearToSend) return;
            ClearToSend = pinValue;
            OnClearToSend?.Invoke(pinValue);
        }

        public void SetRTS(bool pinValue)
        {
            RequestToSend = pinValue;
            OnRequestToSend?.Invoke(pinValue);
        }

        /// <summary>The line comes up (or goes down): connected and clear to send, as TelnetModem reports it.</summary>
        public void SetLineUp(bool up)
        {
            IsConnected = up;
            OnConnected?.Invoke(up);
        }

        /// <summary>The modem's carrier (signal detector) changes.</summary>
        public void SetSignalDetector(bool on)
        {
            if (on == SignalDetector) return;
            SignalDetector = on;
            OnSignalDetector?.Invoke(on);
        }

        /// <summary>Line bytes arrive from the far end.</summary>
        public void Receive(byte[] bytes) => OnReceivedData?.Invoke(bytes, bytes.Length);

        public void Dispose()
        {
        }
    }
}
