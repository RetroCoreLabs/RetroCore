//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Threading;

namespace RetroCore.Hosting.Machines.Console
{
    /// <summary>
    /// Reads the host terminal's keys on a background thread and hands them to a
    /// <see cref="TextConsoleSession"/>.
    /// </summary>
    /// <remarks>
    /// An interactive terminal is read key by key with nothing echoed, and Ctrl+C is a key (the
    /// machine gets 0x03) instead of stopping the program. When the input is a pipe or a file
    /// (a script, a container with no terminal), it is read character by character; a CR or LF
    /// becomes Enter. At the end of piped input the reader stops; the program keeps running.
    /// </remarks>
    public static class TextConsoleKeys
    {
        // ── Fields ──

        private static Thread? s_thread;
        private static volatile bool s_stop;

        // ── Public methods ──

        /// <summary>
        /// Starts the reader thread.
        /// </summary>
        /// <param name="session">
        /// The session the keys go to.
        /// </param>
        /// <param name="wake">
        /// Set after each key, so the main loop handles it at once.
        /// </param>
        public static void Start(TextConsoleSession session, AutoResetEvent wake)
        {
            if (session == null) throw new ArgumentNullException(nameof(session));
            if (wake == null) throw new ArgumentNullException(nameof(wake));
            s_stop = false;
            bool interactive = !System.Console.IsInputRedirected;
            if (interactive) System.Console.TreatControlCAsInput = true;
            s_thread = new Thread(() => Read(session, wake, interactive))
            {
                IsBackground = true,
                Name = "text console keys",
            };
            s_thread.Start();
        }

        /// <summary>
        /// Asks the reader to stop. The thread is a background thread, so a read still waiting for a
        /// key does not keep the program alive.
        /// </summary>
        public static void Stop()
        {
            s_stop = true;
        }

        // ── Private methods ──

        private static void Read(TextConsoleSession session, AutoResetEvent wake, bool interactive)
        {
            while (!s_stop)
            {
                ConsoleKeyInfo key;
                if (interactive)
                {
                    key = System.Console.ReadKey(intercept: true);
                }
                else
                {
                    int c = System.Console.In.Read();
                    if (c < 0) return;   // end of the piped input
                    char ch = (char)c;
                    if (ch == '\n') ch = '\r';
                    key = new ConsoleKeyInfo(ch, ch == '\r' ? ConsoleKey.Enter : 0, false, false, false);
                }
                session.KeyPressed(key);
                wake.Set();
            }
        }
    }
}
