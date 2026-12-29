//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500.Servicer
{
    public sealed partial class Nd500MicrocodeServicer
    {
        /// <summary>Which message belongs to which process, and the message of the process that runs now.</summary>
        private sealed class ProcessMessages
        {
            private readonly Nd500MessageReader _reader;
            private readonly MessageTrail _trail;

            /// <summary>Creates an empty table.</summary>
            /// <param name="reader">Reads the process number out of a message.</param>
            /// <param name="trail">Gets a line each time the active message changes.</param>
            public ProcessMessages(Nd500MessageReader reader, MessageTrail trail)
            {
                _reader = reader;
                _trail = trail;
            }

            /// <summary>
            /// The running process's activation message (answer-in-place target), or
            /// 0 when no process is active. Set when a ProcessHost takes a start;
            /// cleared by AnswerProcessStop. One message per process (MESSBUFF [X]).
            /// </summary>
            public uint ActiveProcessMessageAddress { get; private set; }

            /// <summary>
            /// Repoint the single "which message is the running process's" field, recording WHO
            /// moved it. From PLACE-DOMAIN onward two processes are live - the swapper at msgByte
            /// 0x0D30 and the domain at 0x0E30 - and a trap answered on the wrong one tells SINTRAN
            /// the wrong process faulted. Measured: the domain's second page fault landed on the
            /// SWAPPER's message, which is exactly why the console says "The Swapper stopped".
            /// MEASURED sequence (MICFU values below are HEX, as this log prints them - 0x13 is
            /// 23B 3START and 0x14 is 24B 3MONCO, NOT 13B/14B RESIRD/RESIWR):
            ///
            ///   #169 MICFU=0013 X5CPU=1  3START of the DOMAIN
            ///   #170 ACTIVE-MSG 0 -> 0x00420E30 (start-taken)
            ///   #171 TRAP-STOP -> 0x00420E30            correct, the domain's own message
            ///   #172 ACTIVE-MSG 0x00420E30 -> 0 (cleared by the answer)
            ///   #173 MICFU=0014 X5CPU=0  3MONCO restart for the SWAPPER
            ///   #174 ACTIVE-MSG 0 -> 0x00420D30 (restart-tail)
            ///   ...  the domain faults again and is reported on 0x00420D30
            ///
            /// Every step there is legitimate on its own. The defect is the SINGLE field: the
            /// swapper's restart rightly claims it, and the domain's next fault then has nowhere
            /// correct to go. Selecting by the faulting process rather than by "whoever moved this
            /// last" is the fix; this trail is what makes the wrong choice visible.
            /// </summary>
            public void SetActiveProcessMessage(uint value, string source)
            {
                if (ActiveProcessMessageAddress != value)
                {
                    _trail.NoteMessage($"  ACTIVE-MSG 0x{ActiveProcessMessageAddress:X8} -> 0x{value:X8} ({source})");
                }
                ActiveProcessMessageAddress = value;

                // ...and record it PER PROCESS, keyed on the message's own X5CPU field.
                //
                // WHY HERE AND NOT AT THE 3START SITE ONLY (fixed 2026-08-25). A process's current
                // message moves whenever its CONTEXT does, and EVERY caller that moves it arrives
                // here: 3START takes a new activation message; a 3MONCO/3TRACO restart makes the
                // restart message the process's new answer-in-place target (MSG_CON10, see
                // TakeRestartTail); AnnounceSwapperAlive posts on the swapper's own message; and the
                // microword lane points us straight at srf[ADR_MESS] via SetActiveProcessMessageFromView.
                // Recording only at 3START pinned a process to the message it was FIRST started on for
                // ever, so the next stop after a restart was answered on a stale message - the restart
                // message itself then sat WAITING and was never answered.
                // Caught by Nd500CpuM2RestartTests.Restart_ThenNextMonStop_AnswersTheRestartMessage.
                //
                // value == 0 is the "cleared by the answer" case (SetActiveProcessMessage(0, "cleared")).
                // It must NOT erase the binding: surviving that clear is the entire point of the map.
                if (value != 0)
                {
                    RememberProcessMessage(_reader.ReadMessageX5Cpu(value), value);
                }
            }

            /// <summary>
            /// The activation message each process was started on, indexed by X5CPU.
            /// <para>
            /// WHY THIS EXISTS. <see cref="ActiveProcessMessageAddress"/> is a SINGLE pointer, and it
            /// is CLEARED the moment any message is answered ("cleared", in AnswerMessage). That models
            /// one message in flight, but the machine has ONE MESSAGE PER PROCESS - the microcode
            /// answers a process's OWN activation message in place (MESSBUFF), which is exactly why
            /// DECOMESS accepts 3MONCO/3TRACO/3START/3WMONCO and dispatches on STOPR.
            /// </para>
            /// <para>
            /// MEASURED 2026-08-24, CPU-STAT under real SINTRAN, two faults at one PC one byte apart:
            ///   addr=0x08001800 faultSeq=74 took=True    &lt;- posted, answered, pointer CLEARED
            ///   addr=0x08001801 faultSeq=75 took=False   &lt;- nothing left to post on
            /// and because PGF is classified Fatal, that refusal CRASHED the CPU
            /// ("FATAL TRAP: PGF ... The Swapper stopped") rather than re-parking. The process had a
            /// perfectly good message; the servicer had simply forgotten which one was its.
            /// </para>
            /// Small fixed array rather than a dictionary: X5CPU is a handful of processes and this is
            /// touched on every trap. Index 0 is valid (the swapper is process 0), so 0 means "none".
            /// </summary>
            private readonly uint[] _processMessageByX5Cpu = new uint[MaxProcesses];

            /// <summary>How many process slots <see cref="_processMessageByX5Cpu"/> covers.</summary>
            private const int MaxProcesses = 64;

            /// <summary>
            /// Which process is currently loaded on the CPU, or -1 when none is. Set by the bridge,
            /// which owns that knowledge (it performs the context switch). Used only to pick the right
            /// message when a trap arrives after <see cref="ActiveProcessMessageAddress"/> was cleared.
            /// </summary>
            public int TrapProcessX5Cpu { get; set; } = -1;

            /// <summary>Records the activation message a process was started on.</summary>
            /// <param name="x5cpu">Process number from the message.</param>
            /// <param name="msgByteAddress">The message it was started on.</param>
            private void RememberProcessMessage(ushort x5cpu, uint msgByteAddress)
            {
                if (x5cpu < MaxProcesses)
                    _processMessageByX5Cpu[x5cpu] = msgByteAddress;
            }

            /// <summary>
            /// The activation message a process was started on, or 0 when it has never been started.
            /// </summary>
            /// <param name="x5cpu">Process number.</param>
            /// <returns>Message byte address, or 0.</returns>
            public uint GetProcessMessageAddress(ushort x5cpu)
                => x5cpu < MaxProcesses ? _processMessageByX5Cpu[x5cpu] : 0u;

            /// <summary>
            /// Could a stop be answered right now - i.e. is there ANY message to answer it on?
            /// </summary>
            /// <remarks>
            /// ASKS THE SAME QUESTION <see cref="ResolveMessageForRunningProcess"/> ANSWERS, in the
            /// same preference order, without logging or side effects. It exists so a CALLER can
            /// decide whether to take a call without duplicating the selection rule and drifting
            /// away from it.
            ///
            /// WHY IT WAS NEEDED. Nd500CpuProcessBridge.OnMonitorCall used to guard on
            /// <see cref="ActiveProcessMessageAddress"/> alone and decline the call when it was 0.
            /// But that field is CLEARED BY EVERY ANSWER - a running process legitimately has it at
            /// zero - so the guard rejected calls the answer path immediately below it would have
            /// resolved perfectly well from the per-process map. The CPU then halted with
            /// "sink attached but call not taken".
            ///
            /// MEASURED on the ND-5000 lane 2026-08-27: six halts in one corpus run, on MON 2
            /// (OutByte), 26 (32B) and 75 (113B) - so PROGRAMS HALTED WHEN THEY TRIED TO PRINT.
            /// CODE-COVERAGE appearing to produce no output was this: released from an InByte park,
            /// resumed, and its first act - MON 2 to print its welcome - was declined.
            /// </remarks>
            public bool CanAnswerStopOnSomeMessage
                => (TrapProcessX5Cpu >= 0 && GetProcessMessageAddress((ushort)TrapProcessX5Cpu) != 0)
                   || ActiveProcessMessageAddress != 0;

            /// <summary>
            /// WHICH MESSAGE A STOP IS ANSWERED ON. The hardware rule, restated:
            /// <b>a stop is answered on the RUNNING process's own message.</b>
            /// <para>
            /// The microcode has one message per process (MESSBUFF) and answers the running process's
            /// OWN activation message in place - which is exactly why DECOMESS accepts
            /// 3MONCO/3TRACO/3START/3WMONCO and dispatches on STOPR. Its "current message" pointer
            /// (<c>srf[ADR_MESS]</c>) is part of the PROCESS CONTEXT and moves only when the context
            /// does. <see cref="ActiveProcessMessageAddress"/> - a single field claimed by whichever
            /// process was started or restarted LAST, and cleared on every answer - has no counterpart
            /// in hardware. It is the emulation's invention and it was the defect.
            /// </para>
            /// <para>
            /// MEASURED 2026-08-25 (CPU-STAT under real SINTRAN), and independently reproduced by the
            /// ND-500-CPU lane. All 124 of the swapper's MON 377B calls were made while process 0 was
            /// loaded, yet only 78 were answered on process 0's message:
            /// <code>
            ///   answered on 0x420D30 (process 0's own), loaded=0 : 78  -> ALL K=0 success
            ///   answered on 0x420E30 (process 1's),     loaded=0 : 46  -> ALL K=1 FUNCV=0x20B
            /// </code>
            /// MON 377B is N5SWAP, the swapper's PRIVATE call. Posted on process 1's message, SINTRAN
            /// sees a non-swapper process issuing it and answers 1013B "illegal monitor call number" -
            /// which is CORRECT. The pointer trail names the mechanism exactly: 46 x
            /// <c>ACTIVE-MSG 0 -> 0x420E30 (start-taken)</c>, i.e. a start of the DOMAIN claimed the
            /// global while the SWAPPER was the process actually stopping.
            /// </para>
            /// <para>
            /// PRECEDENCE IS THE WHOLE FIX. The pre-existing fallback tried
            /// <c>GetProcessMessageAddress</c> only when the global was ZERO - written for a different
            /// symptom (a CLEARED pointer after a double fault). Our defect is a WRONG pointer,
            /// non-zero throughout, so that branch never ran. Asking the process FIRST, and the global
            /// only when the process identity is genuinely unknown, fixes both at once.
            /// </para>
            /// <para>
            /// This special-cases nothing - not MON 377B, not the swapper, not the domain - and
            /// degrades safely: a process with no remembered message (e.g. the microword lane, which
            /// establishes its message via <see cref="SetActiveProcessMessageFromView"/> and does not
            /// record per-process, or a unit test that never started one) falls back to exactly the
            /// previous behaviour.
            /// </para>
            /// </summary>
            /// <param name="why">Call site, for the trail when the two sources disagree.</param>
            /// <returns>The message to answer on, or 0 when neither source knows one.</returns>
            public uint ResolveMessageForRunningProcess(string why)
            {
                uint owned = TrapProcessX5Cpu >= 0 ? GetProcessMessageAddress((ushort)TrapProcessX5Cpu) : 0u;
                if (owned == 0)
                {
                    // Identity unknown (never started through the path that records it, e.g. the
                    // microword lane) - previous behaviour. Say so: silently degrading to the global
                    // is how a "fix" that never actually selected anything would look from outside.
                    if (ActiveProcessMessageAddress != 0)
                    {
                        _trail.NoteMessage($"  MSG-SELECT {why}: process {TrapProcessX5Cpu} has no recorded "
                            + $"message - falling back to ActiveProcessMessageAddress 0x{ActiveProcessMessageAddress:X8}");
                    }
                    return ActiveProcessMessageAddress;
                }

                // Record every divergence. This IS the bug being corrected, so it must stay visible:
                // if it ever stops appearing, either the defect is gone or the trail has been lost,
                // and those two must not look the same.
                if (owned != ActiveProcessMessageAddress && ActiveProcessMessageAddress != 0)
                {
                    _trail.NoteMessage($"  MSG-SELECT {why}: process {TrapProcessX5Cpu} owns 0x{owned:X8}, "
                        + $"ActiveProcessMessageAddress was 0x{ActiveProcessMessageAddress:X8} - using the process's own");
                }
                return owned;
            }

            /// <summary>
            /// DIAGNOSTIC: every process that has a remembered activation message, plus which process
            /// the bridge says is currently loaded.
            /// <para>
            /// WHY THIS EXISTS (2026-08-25). The measured defect is that a stop is answered on
            /// <see cref="ActiveProcessMessageAddress"/> - a SINGLE pointer set by whichever process was
            /// started/restarted LAST - so the swapper's private MON 377B (N5SWAP) gets written into
            /// CPU-STAT's message and SINTRAN rightly answers 1013B "illegal monitor call number".
            /// Measured: 78 x 377B on the swapper's own message 0x420D30 ALL succeeded; 46 x 377B on
            /// CPU-STAT's 0x420E30 ALL failed, both from the SAME caller (ret=0x08008255).
            /// </para>
            /// <para>
            /// The intended fix is to answer on the RUNNING process's own message. That fix can only
            /// work if this map is actually populated - it is written ONLY at "start-taken"
            /// (<see cref="RememberProcessMessage"/>), so a process that reached the CPU by any other
            /// route has no entry and the fix would silently do nothing. Printing the map is what tells
            /// those two apart, instead of reading a null result as "the fix did not help".
            /// </para>
            /// </summary>
            public string ProcessMessageMapReport()
            {
                var sb = new System.Text.StringBuilder("PROCESS-MESSAGE MAP: ");
                int found = 0;
                for (int i = 0; i < MaxProcesses; i++)
                {
                    if (_processMessageByX5Cpu[i] == 0) continue; // 0 = never started, index 0 IS valid
                    if (found++ > 0) sb.Append(' ');
                    sb.Append($"X5CPU={i}->0x{_processMessageByX5Cpu[i]:X8}");
                }
                if (found == 0) sb.Append("(EMPTY - nothing was ever recorded)");
                sb.Append($" | loaded process (TrapProcessX5Cpu) = {TrapProcessX5Cpu}");
                sb.Append($" | ActiveProcessMessageAddress = 0x{ActiveProcessMessageAddress:X8}");
                return sb.ToString();
            }
        }
    }
}
