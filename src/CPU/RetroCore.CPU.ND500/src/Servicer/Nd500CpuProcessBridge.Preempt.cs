//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;

namespace RetroCore.CPU.ND500.Servicer
{
    // The kick that takes a running process off the CPU, and the messages that wait for the CPU.
    public sealed partial class Nd500CpuProcessBridge
    {
        // -- X5PRO and the preempting kick --------------------------------------------------
        //
        // X5PRO is the mailbox cell that names the process this CPU is executing; -1 = none.
        // SINTRAN adds CPU time to that process every 20 ms (MP-P2-N500.NPL 500H2) and, when a
        // message arrives for a CPU that is executing a process of lower priority, sends
        // kick 1 instead of ringing the doorbell (ACT52, 145520).
        //
        // The microprogram's answer to that kick is ACTIVATE (MICRO-5800-B30 024723):
        // CNTXTSAVE the loaded process, OCB_CLNUP - the message in progress goes from WAITING
        // back to MSGN500 - and walk the queue. The process is neither answered nor resumed;
        // it runs again when the walk reaches its message.
        //
        // ONE DIFFERENCE, ON PURPOSE. The microprogram would execute the requeued message's
        // function again. Here the process is marked preempted and is resumed from the saved
        // registers WITHOUT applying the message's answer a second time: FUNCV, K and the
        // write-backs were applied when the process was first resumed, and it has executed
        // since. Ported from nd100x mfbus_bridge.c (mfbus_preempt_for_kick), where it was
        // measured under SINTRAN III VSX/500 L on 12-OCT-2026: seven kicks, seven resumes.

        /// <summary>Processes a kick took off the CPU, slot = X5CPU + 1.</summary>
        private readonly bool[] _preemptedByProcess = new bool[65];

        /// <summary>How many times a kick took a process off this CPU.</summary>
        public int Preempts { get; private set; }

        /// <summary>How many preempted processes were resumed through their own message.</summary>
        public int PreemptResumes { get; private set; }

        // -- a message for a CPU that is executing another process WAITS -------------------
        //
        // The microprogram takes one message at a time (ND-05.017.01 Appendix A.7): while it
        // executes a process it is not in its message loop at all. Here one queue walk can
        // start a process and then reach a second message for a different process in the same
        // pass. Declining that message made the servicer answer it, and SINTRAN then believed
        // a process had been restarted that never was - the two-user hang, and what happened
        // to every preempted process whose requeued message was reached after the process the
        // kick was sent for had been started. MEASURED 12-OCT-2026: one preempt, no resume,
        // the second terminal hung in PLACE-DOMAIN.
        //
        // Such a message is kept, left WAITING and unanswered, and put back in the queue the
        // next time the CPU is parked. Same rule as nd100x mfbus_defer_message.

        /// <summary>Messages waiting for the CPU to stop executing another process.</summary>
        private readonly System.Collections.Generic.List<uint> _deferredMessages = new System.Collections.Generic.List<uint>();

        /// <summary>How many times a message had to wait for a busy CPU.</summary>
        public int DeferredMessages { get; private set; }

        /// <summary>
        /// True when the CPU's own thread is executing a process other than the one this
        /// message names; the message is then kept for later and must be reported as taken.
        /// </summary>
        private bool DeferIfCpuBusyWithAnotherProcess(uint msgByteAddress)
        {
            if (!cpu.RunThreadActive || cpu.StopMode != StopMode.NONE || _loadedX5Cpu < 0)
                return false;
            if (servicer.Messages.ReadMessageX5Cpu(msgByteAddress) == _loadedX5Cpu)
                return false;
            if (!_deferredMessages.Contains(msgByteAddress))
                _deferredMessages.Add(msgByteAddress);
            DeferredMessages++;
            NoteMonCall($"  MESSAGE 0x{msgByteAddress:X8} for X5CPU={servicer.Messages.ReadMessageX5Cpu(msgByteAddress)} "
                + $"WAITS - the CPU is executing X5CPU={_loadedX5Cpu} ({_deferredMessages.Count} waiting)");
            return true;
        }

        /// <summary>The CPU's own thread, parked: put the waiting messages back in the queue.</summary>
        private void ReleaseDeferredMessages()
        {
            if (_deferredMessages.Count == 0)
                return;
            for (int i = 0; i < _deferredMessages.Count; i++)
                servicer.RequeueWaitingMessage(_deferredMessages[i]);
            NoteMonCall($"  {_deferredMessages.Count} waiting message(s) put back in the queue - the CPU has stopped");
            _deferredMessages.Clear();
            servicer.RequestQueueWalk();
        }

        /// <summary>The loaded process is about to execute: X5PRO := its number.</summary>
        private void NoteExecuting()
        {
            if (_loadedX5Cpu >= 0)
            {
                TravelState t = Travel;
                lock (t.Lock)
                {
                    t.EnsureSlots(_loadedX5Cpu + 2);
                    t.Owner[_loadedX5Cpu + 1] = this;   // this CPU executes it now: every other copy is stale
                }
            }
            servicer.WriteCurrentProcess(_loadedX5Cpu);
            if (!_firstExecutionLogged && _loadedX5Cpu > 0)
            {
                // Once per CPU, and it names the host thread that does it ("ND5000-CPU-st57"
                // for station 071B): the one line in a headless run's log that shows THIS
                // station executes a user process, which WHO in the monitor cannot show.
                // Process 0 is the swapper, which every CPU runs, so it is not counted.
                _firstExecutionLogged = true;
                RetroCore.Common.Logger.Dbg($"[ND-5000] {HostThreadName()} executes its first user process, X5CPU={_loadedX5Cpu}");
            }
        }

        private bool _firstExecutionLogged;

        /// <summary>The host thread this runs on, for log lines that must say which CPU acted.</summary>
        private static string HostThreadName()
        {
            string name = System.Threading.Thread.CurrentThread.Name;
            return string.IsNullOrEmpty(name) ? "thread " + System.Environment.CurrentManagedThreadId : name;
        }

        /// <summary>Set when a walk ended early; the queue is walked again when the CPU parks.</summary>
        private volatile bool _walkAgainAtPark;

        /// <summary>
        /// True while the processor's own thread executes a process.
        /// </summary>
        public bool IsExecuting => cpu.RunThreadActive && cpu.StopMode == StopMode.NONE && _loadedX5Cpu >= 0;

        /// <inheritdoc/>
        public bool WalkMustStopCpuIsExecuting()
        {
            // Only with the CPU's own run thread: without one nothing executes between two
            // messages and the walk is the only thing that happens (the single-thread tests).
            if (!cpu.RunThreadActive || cpu.StopMode != StopMode.NONE || _loadedX5Cpu < 0)
                return false;
            _walkAgainAtPark = true;
            return true;
        }

        /// <inheritdoc/>
        public void OnPreemptKick()
        {
            // Frame-delivery thread: ask only. A CPU that is parked has nothing to take off.
            if (cpu.StopMode == StopMode.NONE && _loadedX5Cpu >= 0)
            {
                cpu.PreemptRequested = true;
                cpu.WakeRunThread();
            }
        }

        /// <summary>The CPU's own thread, between two instructions.</summary>
        private void PreemptLoadedProcess()
        {
            if (cpu.StopMode != StopMode.NONE || _loadedX5Cpu < 0)
                return;   // it stopped by itself in the meantime

            int process = _loadedX5Cpu;
            SaveLoadedProcessContextOnStop("kick 1 preempt");        // CNTXTSAVE
            if (process + 1 < _preemptedByProcess.Length)
                _preemptedByProcess[process + 1] = true;
            cpu.SetStopMode(cpu.StopMode | StopMode.WAIT);
            servicer.WriteCurrentProcess(-1);

            uint msg = servicer.GetProcessMessageAddress((ushort)process);
            bool requeued = servicer.RequeueWaitingMessage(msg);     // OCB_CLNUP
            Preempts++;
            string preemptLine = $"{HostThreadName()}: KICK PREEMPTS X5CPU={process} at P=0x{cpu.regs.PC:X8}: context saved, "
                + $"X5PRO:=-1, message 0x{msg:X8} "
                + (requeued ? "N5STA 2 -> 1, back in the queue" : "NOT requeued - it was not WAITING")
                + $" (preempt #{Preempts})";
            NoteMonCall("  " + preemptLine);
            RetroCore.Common.Logger.Dbg("[ND-5000] " + preemptLine);
        }

        /// <summary>
        /// A start-class or restart message for a process a kick took off the CPU: resume it
        /// from the saved registers, whatever the message's function, and apply no answer.
        /// </summary>
        /// <returns>True when the message was for a preempted process and it now runs.</returns>
        private bool TryResumePreempted(uint msgByteAddress)
        {
            ushort process = servicer.Messages.ReadMessageX5Cpu(msgByteAddress);
            if (process + 1 >= _preemptedByProcess.Length || !_preemptedByProcess[process + 1])
                return false;
            if ((cpu.StopMode & StopMode.WAIT) == 0)
                return false;   // the CPU is executing another process: this message waits
            if (!SwitchToProcessIfNeeded(process))
                return false;

            _preemptedByProcess[process + 1] = false;
            PreemptResumes++;
            string resumeLine = $"{HostThreadName()}: RESUME PREEMPTED X5CPU={process} at P=0x{cpu.regs.PC:X8} "
                + $"(msg=0x{msgByteAddress:X8}) - no answer applied (resume #{PreemptResumes})";
            NoteMonCall("  " + resumeLine);
            RetroCore.Common.Logger.Dbg("[ND-5000] " + resumeLine);
            cpu.ArmActivationTrapCheck();
            NoteExecuting();
            cpu.SetStopMode(cpu.StopMode & ~StopMode.WAIT);
            if (cpu.RunThreadActive)
                cpu.WakeRunThread();
            return true;
        }
    }
}
