//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Threading;

namespace RetroCore.Debugger.Dap.Protocol.Framing
{
    /// <summary>
    /// Closes a stream that another thread may be reading from.
    /// </summary>
    public static class StreamCloser
    {
        /// <summary>
        /// Closes <paramref name="stream"/> on a thread of its own and returns at once.
        /// </summary>
        /// <remarks>
        /// On Linux, closing a pipe waits while another thread is inside a read of it (measured with
        /// anonymous pipes), and that read ends only when the other side writes or closes. A debug
        /// session must be able to end although the other side does neither.
        /// </remarks>
        /// <param name="stream">
        /// The stream to close. Errors while closing are ignored: nothing is read from it any more.
        /// </param>
        public static void CloseWithoutWaiting(Stream stream)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            Thread closer = new Thread(() => Close(stream)) { IsBackground = true, Name = "DapStreamCloser" };
            closer.Start();
        }

        private static void Close(Stream stream)
        {
            try
            {
                stream.Close();
            }
            catch (IOException)
            {
                // The other side is gone already.
            }
        }
    }
}
