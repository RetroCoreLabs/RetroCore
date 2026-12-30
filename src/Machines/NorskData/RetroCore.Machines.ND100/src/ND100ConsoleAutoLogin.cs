//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Threading;

namespace RetroCore.Machines.ND100
{
    /// <summary>Types a text at the ND-100's operator console.</summary>
    /// <param name="text">The text, one character per key.</param>
    public delegate void ND100ConsoleTypeHandler(string text);

    /// <summary>Takes one line of what the console login has to tell.</summary>
    /// <param name="line">The line.</param>
    public delegate void ND100ConsoleMessageHandler(string line);

    /// <summary>
    /// The login at the operator console when SINTRAN comes up: logs in and runs
    /// <c>SET-AVAILABLE</c>, on a thread of its own while the machine boots.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this exists</b></para>
    /// On SINTRAN III the operator console (terminal 1) is the ONLY terminal that is not gated
    /// by SET-UNAVAILABLE. A pack that boots unavailable answers every telnet terminal with
    /// "SYSTEM UNAVAILABLE" until somebody types SET-AVAILABLE at the console.
    ///
    /// <para><b>Every step waits on the screen</b></para>
    /// SINTRAN discards anything typed at a terminal that is not at its command prompt, so the
    /// order is fixed: ESC, wait for ENTER, then the user name with TWO carriage returns as one
    /// send (the second is the empty password - splitting it bounces back to a fresh ENTER
    /// prompt), wait for the prompt, then SET-AVAILABLE.
    ///
    /// <para><b>The two pauses</b></para>
    /// After "SINTRAN III RUNNING" the boot messages are let finish before the ESC is typed,
    /// otherwise the ESC lands in the middle of them and the ENTER prompt never appears. After
    /// SET-AVAILABLE the command is given time to print, so that the line that says the login
    /// worked does not land in the middle of its text. Both are pauses in host time, as in the
    /// program this came from.
    ///
    /// <para><b>What it tells</b></para>
    /// One line when it worked. The end of what the console printed is shown only when the login
    /// failed, to see why; after a good login it stands on the console already.
    /// </remarks>
    public sealed class ND100ConsoleAutoLogin
    {
        /// <summary>How long the boot messages get to finish, in milliseconds of host time.</summary>
        public const int DefaultSettleMs = 3000;

        /// <summary>How long SET-AVAILABLE gets to print, in milliseconds of host time.</summary>
        public const int DefaultAfterCommandMs = 2000;

        /// <summary>How long to wait for "SINTRAN III RUNNING", in milliseconds of host time.</summary>
        public const int DefaultRunningTimeoutMs = 600000;

        /// <summary>How long to wait for a prompt, in milliseconds of host time.</summary>
        public const int DefaultPromptTimeoutMs = 60000;

        private readonly ND100ConsoleRecorder _recorder;
        private readonly ND100ConsoleTypeHandler _type;
        private readonly ND100ConsoleMessageHandler _tell;

        /// <summary>Makes a login for one console.</summary>
        /// <param name="recorder">What the console printed.</param>
        /// <param name="type">Types at the console.</param>
        /// <param name="tell">Takes the lines the login has to tell.</param>
        public ND100ConsoleAutoLogin(ND100ConsoleRecorder recorder, ND100ConsoleTypeHandler type, ND100ConsoleMessageHandler tell)
        {
            _recorder = recorder ?? throw new ArgumentNullException(nameof(recorder));
            _type = type ?? throw new ArgumentNullException(nameof(type));
            _tell = tell ?? throw new ArgumentNullException(nameof(tell));
        }

        /// <summary>Pause after "SINTRAN III RUNNING", in milliseconds of host time.</summary>
        public int SettleMs { get; set; } = DefaultSettleMs;

        /// <summary>Pause after SET-AVAILABLE, in milliseconds of host time.</summary>
        public int AfterCommandMs { get; set; } = DefaultAfterCommandMs;

        /// <summary>Longest wait for "SINTRAN III RUNNING", in milliseconds of host time.</summary>
        public int RunningTimeoutMs { get; set; } = DefaultRunningTimeoutMs;

        /// <summary>Longest wait for the ENTER prompt and for the command prompt, in milliseconds of host time.</summary>
        public int PromptTimeoutMs { get; set; } = DefaultPromptTimeoutMs;

        /// <summary>Starts the login on a background thread and comes back at once.</summary>
        /// <param name="user">The SINTRAN user to log in as. The password is taken to be empty.</param>
        /// <returns>The thread the login runs on.</returns>
        public Thread Start(string user)
        {
            ArgumentNullException.ThrowIfNull(user);
            _tell("nd100.console.autologin: armed for user " + user + "; will log in and run SET-AVAILABLE once SINTRAN is up.");
            Thread thread = new Thread(() => Run(user));
            thread.IsBackground = true;
            thread.Name = "console-autologin";
            thread.Start();
            return thread;
        }

        private void Run(string user)
        {
            if (!_recorder.WaitForText("SINTRAN III RUNNING", RunningTimeoutMs))
            {
                _tell("nd100.console.autologin: SINTRAN never reported RUNNING - giving up.");
                return;
            }

            // Let the boot messages finish before typing, otherwise the ESC lands in the
            // middle of them and the ENTER prompt never appears.
            if (SettleMs > 0) Thread.Sleep(SettleMs);
            _type("\x1B");
            if (!_recorder.WaitForText("ENTER", PromptTimeoutMs))
            {
                _tell("nd100.console.autologin: no ENTER prompt after ESC - console input is not reaching SINTRAN.");
                _tell("console tail: " + _recorder.Tail(200).Replace("\r", "<CR>", StringComparison.Ordinal));
                return;
            }

            _type(user + "\r\r");
            if (!_recorder.WaitForText("@", PromptTimeoutMs))
            {
                _tell("nd100.console.autologin: no command prompt after logging in as " + user + ".");
                _tell("console tail: " + _recorder.Tail(200).Replace("\r", "<CR>", StringComparison.Ordinal));
                return;
            }

            _type("SET-AVAILABLE\r");
            if (AfterCommandMs > 0) Thread.Sleep(AfterCommandMs);
            _tell("nd100.console.autologin: logged in as " + user + ", SET-AVAILABLE sent.");
        }
    }
}
