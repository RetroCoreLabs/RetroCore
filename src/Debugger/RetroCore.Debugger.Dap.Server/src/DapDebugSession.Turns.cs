//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Transport;
using RetroCore.Debugger.Dap.Server.Hosting;

namespace RetroCore.Debugger.Dap.Server
{
    // Requests and the running machine take turns, and what a request causes to be told goes out
    // after its answer. The Debug Adapter Protocol asks for that order twice: no event before the
    // answer to "initialize", and "stopped" after the answer to a step.
    public sealed partial class DapDebugSession
    {
        // Used while no host is set: two clients still do not run into each other.
        private readonly object _turnLock = new object();

        // The events of the request being answered, and the thread that answers it. Both are changed
        // only during a turn. Null while nothing is held back.
        private List<DapEvent>? _heldEvents;
        private int _holdingThread;

        // The machine has one host, also when several processors are debugged: what belongs to it is kept by the
        // session the client is connected to (Front), whichever processor it is about.
        private IDapMachineHost? _machineHost;

        // True after the debugger held the machine, until it let it run again.
        private bool _holdsMachine;

        /// <summary>
        /// The program that runs the machine. With none set, the caller makes sure the machine does
        /// not run during a request.
        /// </summary>
        public IDapMachineHost? MachineHost
        {
            get => Front._machineHost;
            set => Front._machineHost = value;
        }

        // Does the work while the machine stands between two slices.
        private void TakeTurn(DapMachineWork work)
        {
            IDapMachineHost? host = MachineHost;
            if (host != null)
            {
                host.RunBetweenSlices(work);
                return;
            }
            lock (Front._turnLock) work();
        }

        // Answers a request of a connected client: the answer first, then the events it caused, and
        // only then does the machine go on.
        private void Serve(DapRequest request, IDapResponseWriter writer)
        {
            TakeTurn(() =>
            {
                List<DapEvent> held = new List<DapEvent>();
                _holdingThread = Environment.CurrentManagedThreadId;
                _heldEvents = held;
                try
                {
                    writer.Write(SendRequest(request));
                }
                finally
                {
                    _heldEvents = null;
                }
                for (int i = 0; i < held.Count; i++) EmitEvent(held[i]);
            });
        }

        // Keeps an event back while its request is being answered. False when it can go out now.
        private bool HoldEvent(DapEvent evt)
        {
            List<DapEvent>? held = _heldEvents;
            if (held == null || _holdingThread != Environment.CurrentManagedThreadId) return false;
            held.Add(evt);
            return true;
        }

        // The host stops running the machine. Without this it would go on after a break point: the
        // CPU's stop ends one slice only.
        private void HoldMachine()
        {
            Front._holdsMachine = true;
            if (Front.PauseRequested != null) Front.PauseRequested.Invoke();
            else MachineHost?.SetRunning(false);
        }

        private void LetMachineRun()
        {
            Front._holdsMachine = false;
            if (Front.RunRequested != null) Front.RunRequested.Invoke();
            else MachineHost?.SetRunning(true);
        }

        // Somebody is there to run the machine after a request.
        private bool CanLetRun => Front.RunRequested != null || MachineHost != null;

        // Stops the CPU. The stop handler holds the machine; when the CPU stood already there is no
        // change of its state and the handler is not called.
        private void StopCpu(string reason)
        {
            bool stood = DebugCpu!.StopMode == StopMode.PAUSED;
            DebugCpu!.EnterStopMode(StopMode.PAUSED, reason);
            if (stood) HoldMachine();
        }
    }
}
