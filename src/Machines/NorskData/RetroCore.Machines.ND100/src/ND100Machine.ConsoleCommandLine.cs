//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines.Console;
using RetroCore.CPU.Base;
using RetroCore.Buses.NDBus.OldFramework.Machine;

namespace RetroCore.Machines.ND100
{
    // Ctrl-E on the operator console's TCP line: ConsoleBreakLine sees the key and collects what is
    // typed after it; the host (ConsoleCommandLineServer) reads the commands here and runs them.
    public partial class ND100Machine : IConsoleCommandLine
    {
        private const string CtrlEStop = "Ctrl-E on the TCP console";

        /// <inheritdoc/>
        public event ConsoleCommandLineOpened? OnCommandLineOpened;

        /// <inheritdoc/>
        public bool TryReadCommand(out string? command)
        {
            command = null;
            ConsoleBreakLine? line = ConnectionManager.ConsoleBreak;
            if (line == null) return true; // the line itself is gone: the same as a caller who hung up

            if (line.TryReadLine(out command)) return true;
            ConnectionManager.PollNetwork();
            return line.TryReadLine(out command);
        }

        /// <inheritdoc/>
        public void WriteToCaller(string text)
        {
            ConnectionManager.ConsoleBreak?.Write(text.Replace("\r", string.Empty).Replace("\n", "\r\n"));
        }

        /// <inheritdoc/>
        public void EndStop()
        {
            if (_userBreakRequested && NDcpu.StopMode == StopMode.PAUSED && NDcpu.LastStopReason == CtrlEStop)
            {
                NDcpu.ClearStopMode();
            }
            _userBreakRequested = false;
        }

        /// <inheritdoc/>
        public void CloseCommandLine()
        {
            ConnectionManager.ConsoleBreak?.LeaveCommandMode();
        }

        private void OpenCommandLine()
        {
            ConnectionManager.ConsoleBreak?.TakeBreak();
            OnCommandLineOpened?.Invoke();
        }
    }
}
