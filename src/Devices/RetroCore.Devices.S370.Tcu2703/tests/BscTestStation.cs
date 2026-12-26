//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Devices.S370.CommLines;

namespace RetroCore.Devices.S370.Tcu2703.Tests
{
    /// <summary>
    /// The far end of a binary synchronous test line: it records every bit the 2703 sends and
    /// sends the characters a test gives it, bit 7 of each byte (its low-order bit) first
    /// (GA27-2703-2 page 51), with its request to send on while it has bits to send.
    /// </summary>
    internal sealed class BscTestStation : ILineStation, ILineHangUp
    {
        private readonly Queue<bool> _toSend = new Queue<bool>();
        private readonly List<bool> _heard = new List<bool>();
        private LineWake? _wake;

        public bool Connected { get; set; } = true;

        public bool Carrier => _toSend.Count > 0;

        public long NextChange => long.MaxValue;

        /// <summary>Gets how often the 2703's request to send went on.</summary>
        public int RequestToSendCount { get; private set; }

        /// <summary>Gets a value indicating whether the 2703's request to send is on.</summary>
        public bool RequestToSend { get; private set; }

        public void AttachWake(LineWake wake) => _wake = wake;

        public void Advance(long time)
        {
        }

        public void LineCarrier(bool on, long time)
        {
            if (on && !RequestToSend) RequestToSendCount++;
            RequestToSend = on;
        }

        public void ReceiveBit(bool mark) => _heard.Add(mark);

        public bool SendBit() => _toSend.Count == 0 || _toSend.Dequeue();

        public void HangUp(long time) => Connected = false;

        /// <summary>Send characters to the 2703.</summary>
        public void Send(params byte[] characters)
        {
            for (int i = 0; i < characters.Length; i++)
            {
                for (int k = 0; k < 8; k++) _toSend.Enqueue(((characters[i] >> k) & 1) != 0);
            }

            _wake?.Invoke();
        }

        /// <summary>Send loose bits (to put the characters off a byte boundary).</summary>
        public void SendBits(params bool[] bits)
        {
            for (int i = 0; i < bits.Length; i++) _toSend.Enqueue(bits[i]);
            _wake?.Invoke();
        }

        /// <summary>The characters heard so far, eight bits each from the first bit; then forget them.</summary>
        public byte[] TakeHeard()
        {
            byte[] bytes = new byte[_heard.Count / 8];
            for (int i = 0; i < bytes.Length; i++)
            {
                int b = 0;
                for (int k = 0; k < 8; k++) b |= (_heard[(i * 8) + k] ? 1 : 0) << k;
                bytes[i] = (byte)b;
            }

            _heard.Clear();
            return bytes;
        }
    }
}
