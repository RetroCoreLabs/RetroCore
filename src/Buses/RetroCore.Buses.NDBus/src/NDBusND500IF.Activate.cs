//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Threading;
using RetroCore.CPU.ND500.Servicer;

namespace RetroCore.Buses.NDBus
{
    // An activate that finds the ND-500 running a program, and the rest of the queue after a stop.
    //
    // What the ND-500's microprogram does (control store CONT-STORE-10611):
    //  - The activate line is a cause for its trap routine (011065-011066). A running program is
    //    held there and the microprogram reads the queue from the address in MAR, as from idle
    //    (007570, 011413). A message for another process saves the running one and loads the other
    //    (011473-011477). When the walk reaches the message of the program that was held, which
    //    still has status "waiting", the program goes on where it was (011370-011401).
    //  - When a program stops, its message is answered and the walk goes on with the message
    //    that its link names (010537-010543, 011405-011413).
    //
    // SINTRAN depends on both. XACT500 (MP-P2-N500.NPL) activates with the first message in the
    // queue that has status 1 or 2, and does not look whether another process is running.
    //
    // The ND-500 runs on a thread of its own here. The activate is written down, the processor is
    // asked to stop between two instructions, and its own thread then reads the queue.
    public partial class NDBusND500IF
    {
        /// <summary>
        /// Where the processor's thread is to read the queue from: emulator byte address, 0 = nothing waits.
        /// </summary>
        private int _walkFrom;

        /// <summary>
        /// Set when the waiting walk comes from an activate, and not from the link of an answered message.
        /// </summary>
        private volatile bool _walkIsActivate;

        /// <summary>
        /// How many activates found the ND-500 running a program.
        /// </summary>
        public int ActivatesWhileRunning { get; private set; }

        /// <summary>
        /// Hands an activate over to the processor's thread when it is running a program.
        /// </summary>
        /// <returns>
        /// False when nothing runs: the queue is then read at once.
        /// </returns>
        private bool InterruptRunningProgram()
        {
            Nd500CpuProcessBridge? bridge = _realCpuBridge;
            if (mar == 0 || bridge == null || !bridge.IsExecuting)
            {
                return false;
            }

            ActivatesWhileRunning++;
            _walkIsActivate = true;
            Volatile.Write(ref _walkFrom, (int)((mar & 0xFFFFFF) << 1));
            SetStatusBits(StatusRegisterBits.ND500Busy);
            Trace3022($"  ACTIVATE while a program runs: held, queue read from 0x{(mar & 0xFFFFFF) << 1:X6}");

            // The program may stop by itself just now. The processor's thread then finds the walk when it is parked.
            bridge.OnPreemptKick();
            return true;
        }

        /// <summary>
        /// True when the message that MAR points at has not been taken.
        /// </summary>
        private bool MessageStillWaits()
        {
            if (mar == 0)
            {
                return false;
            }
            ushort status = ReadNd100Word(((mar & 0xFFFFFF) << 1) + (uint)(N5MessageOffsets.N5STA * 2));
            return (status & 0x1FFF) == (ushort)N5MessageStatus.ToNd500;
        }

        /// <summary>
        /// The processor's own thread, parked: reads the queue when an activate or an answered message asks for it.
        /// </summary>
        private void ServeWaitingActivate()
        {
            uint from = (uint)Interlocked.Exchange(ref _walkFrom, 0);
            if (from == 0)
            {
                return;
            }

            bool activate = _walkIsActivate;
            _walkIsActivate = false;
            bool answered = servicer.ProcessChain(from);   // each answer signals its own completion, see AnswerWritten
            if (_realCpuBridge != null && _realCpuBridge.IsExecuting)
            {
                SetStatusBits(StatusRegisterBits.ND500Busy);
            }
            else if (activate && !answered)
            {
                SetOperationComplete();   // the end of the queue: busy off, finished on (011421-011425)
            }
        }

        /// <inheritdoc/>
        void IServicerHost.ProcessStopped(uint linkValue)
        {
            if (linkValue == 0xFFFFFFFF || linkValue == 0 || _realCpuBridge == null)
            {
                return;
            }

            // An activate that came in the meantime reads the queue from its beginning, so it goes first.
            Interlocked.CompareExchange(ref _walkFrom, (int)((linkValue & 0xFFFFFF) << 1), 0);
        }

        /// <summary>
        /// Master clear: nothing waits any more.
        /// </summary>
        private void ForgetWaitingActivate()
        {
            Volatile.Write(ref _walkFrom, 0);
            _walkIsActivate = false;
        }
    }
}
