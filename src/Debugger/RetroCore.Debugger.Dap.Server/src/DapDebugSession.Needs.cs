//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;

namespace RetroCore.Debugger.Dap.Server
{
    // What this session needs from the CPU before each instruction. The program attaches a session to
    // every machine at its start, so an attached session alone needs nothing; the CPU is told each time
    // a need comes or goes (CpuBase.DebuggerNeedsChanged).
    public sealed partial class DapDebugSession
    {
        private int _tcpClients;

        /// <summary>
        /// True while somebody may be debugging over this session: a client connected over TCP, a
        /// listener in this process (<see cref="EventEmitted"/>), or another transport. Those say
        /// nothing about clients coming and going, so they count from their start to their stop.
        /// </summary>
        public bool HasClient
        {
            get
            {
                if (_front != null) return _front.HasClient;
                lock (_transportsLock)
                {
                    int listeners = _tcpTransport != null && _transports.Contains(_tcpTransport) ? 1 : 0;
                    return _eventEmitted != null || _tcpClients > 0 || _transports.Count > listeners;
                }
            }
        }

        private void ClientsChanged()
        {
            _debugCpu?.DebuggerNeedsChanged();
            DapDebugSession[] behind = _behind;
            for (int i = 0; i < behind.Length; i++) behind[i]._debugCpu?.DebuggerNeedsChanged();
        }

        private void OnHasBreakpointsChanged()
        {
            _debugCpu?.DebuggerNeedsChanged();
        }
    }
}
