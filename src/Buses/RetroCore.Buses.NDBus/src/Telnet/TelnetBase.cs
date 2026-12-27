//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Threading.Tasks;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus.Telnet
{
    public abstract class TelnetBase : IDisposable
    {
        // Common event delegate and event for received data
        public delegate void ReceivedData(byte[] data, int length);
        public event ReceivedData? OnReceivedData;

        // Common connection state properties
        public abstract bool IsConnected { get; }

        // Common send methods
        public abstract bool SendBytes(byte[] data);
        public abstract Task<bool> SendBytesAsync(byte[] data);

        // Backward compatibility methods
        public virtual bool SendByte(byte data)
        {
            return SendBytes(new byte[] { data });
        }

        public virtual void SendData(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            var bytes = System.Text.Encoding.ASCII.GetBytes(text);
            SendBytes(bytes);
        }

        public virtual void SendData(char c)
        {
            SendByte((byte)c);
        }

        public virtual void SendData(byte b)
        {
            SendByte(b);
        }

        public virtual void SendData(byte[] data)
        {
            if (data != null && data.Length > 0)
                SendBytes(data);
        }

        public virtual void SendData(ReadOnlySpan<byte> data)
        {
            if (!data.IsEmpty)
                SendBytes(data.ToArray());
        }

        // Async convenience methods
        public virtual async Task<bool> SendByteAsync(byte data)
        {
            return await SendBytesAsync(new byte[] { data });
        }

        public virtual async Task<bool> SendDataAsync(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            var bytes = System.Text.Encoding.ASCII.GetBytes(text);
            return await SendBytesAsync(bytes);
        }

        public virtual async Task<bool> SendDataAsync(byte[] data)
        {
            if (data == null || data.Length == 0) return false;
            return await SendBytesAsync(data);
        }

        // Common event firing with proper exception isolation
        // NOTE: every call goes through its own Task.Run, and two of those may run in either
        // order. Do not use it for a byte stream, where the order matters: use
        // FireOnReceivedDataEventImmediate (TelnetServerV2 and TelnetClientV2 do, since 2026-12-23).
        protected void FireOnReceivedDataEvent(byte[] data, int length)
        {
            if (OnReceivedData == null || length <= 0) return;

            // Create a copy of the data for the event to prevent buffer corruption
            byte[] eventData = new byte[length];
            Array.Copy(data, 0, eventData, 0, length);

            // Fire event on task thread pool to avoid blocking I/O
            Task.Run(() =>
            {
                try
                {
                    OnReceivedData.Invoke(eventData, length);
                }
                catch (Exception eventEx)
                {
                    Logger.Log($"OnReceivedData event handler exception: {eventEx.Message}", Logger.LogLevel.Error);
                }
            });
        }

        // Protected helper for immediate event firing (for high-performance scenarios)
        protected void FireOnReceivedDataEventImmediate(byte[] data, int length)
        {
            if (OnReceivedData == null || length <= 0) return;

            try
            {
                OnReceivedData.Invoke(data, length);
            }
            catch (Exception eventEx)
            {
                Logger.Log($"OnReceivedData event handler exception: {eventEx.Message}", Logger.LogLevel.Error);
            }
        }

        // Abstract dispose - must be implemented by derived classes
        public abstract void Dispose();

        // Common virtual tick for backward compatibility (Phase 1 classes)
        public virtual void Tick()
        {
            // Default implementation does nothing
            // Phase 1 classes can override this
            // Phase 2 classes (V2) don't need this
        }

        // Common virtual clock tick for backward compatibility (Phase 1 classes)
        public virtual void ClockTick()
        {
            // Default implementation does nothing
            // Phase 1 classes can override this
            // Phase 2 classes (V2) don't need this
        }
    }
}
