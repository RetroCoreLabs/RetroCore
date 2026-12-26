//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroIO.Protocols.Tn3270;

namespace RetroCore.Devices.S370.Display3270
{
    /// <summary>
    /// Records a 3274 builds for its TN3270 station from the screen model, shared by every kind of
    /// 3274 attachment: the local channel one (<see cref="Ibm3270Display"/>) and the SNA one on an
    /// SDLC line.
    /// </summary>
    public static class Ibm3270Records
    {
        /// <summary>
        /// Turn a Read Buffer reply (AID, two cursor address bytes, then the buffer from address 0)
        /// into an outbound write that puts the same buffer and cursor back: command, WCC, SBA 0,
        /// the buffer bytes, SBA to the cursor, IC.
        /// </summary>
        /// <param name="command">The TN3270 write command.</param>
        /// <param name="wcc">The WCC.</param>
        /// <param name="readBuffer">The Read Buffer reply.</param>
        /// <param name="bufferSize">The buffer size, which picks 12- or 14-bit addresses.</param>
        /// <returns>The write record.</returns>
        /// <exception cref="InvalidOperationException">The reply has fewer than three bytes.</exception>
        public static byte[] FullWrite(byte command, byte wcc, ReadOnlySpan<byte> readBuffer, int bufferSize)
        {
            if (readBuffer.Length < 3)
            {
                throw new InvalidOperationException("A Read Buffer reply has fewer than three bytes.");
            }

            ReadOnlySpan<byte> contents = readBuffer.Slice(3);
            byte[] record = new byte[2 + 3 + contents.Length + 3 + 1];
            int n = 0;
            record[n++] = command;
            record[n++] = wcc;
            record[n++] = Order3270.SetBufferAddress;
            BufferAddress.Encode(0, bufferSize, record.AsSpan(n, 2));
            n += 2;
            contents.CopyTo(record.AsSpan(n));
            n += contents.Length;
            record[n++] = Order3270.SetBufferAddress;
            record[n++] = readBuffer[1];
            record[n++] = readBuffer[2];
            record[n++] = Order3270.InsertCursor;
            return record;
        }
    }
}
