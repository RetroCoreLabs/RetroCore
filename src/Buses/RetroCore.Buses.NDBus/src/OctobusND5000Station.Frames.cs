//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#define DEBUG_DETAIL

using System;
using System.Collections.Generic;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    // The octobus side: frames that arrive from the bus.
    public partial class OctobusND5000Station
    {
        /// <summary>
        /// Handle an incoming octobus frame. The fabric has already rewritten
        /// bits 13-8 to the SOURCE station (receive format).
        ///
        /// Routing per ND-05.020.01 chapter 5.3.1:
        /// - Emergency (C=1, E=1): decoded here ("hardware or octobus driver")
        /// - Kick (C=1, K=1): direct to microprogram via AOB + ATRAP + OMESS
        /// - Multibyte SOMB/EOMB (C=1, M=1): OMD 0/3 -> ACCP itself, else microprogram
        /// - Ident (C=1, E=K=M=0): direct to microprogram via AOB + ATRAP + OMESS
        /// - Data (C=0): body byte of the multibyte message in progress
        /// </summary>
        public override ushort[]? HandleFrame(ushort frame, byte sourceStation)
        {
            // DIAGNOSTIC: surface every inbound frame before decoding so a harness can
            // trace exactly what the ND-100 (SINTRAN) sends to this ND-5000 station.
            FrameObserved?.Invoke(frame, sourceStation);

            bool isControl = (frame & (ushort)OctobusFrameBits.C_Control) != 0;
            bool isBroadcast = (frame & (ushort)OctobusFrameBits.B_Broadcast) != 0;
            bool isEmergency = (frame & (ushort)OctobusFrameBits.E_Emergency) != 0;
            bool isKick = (frame & (ushort)OctobusFrameBits.K_Kick) != 0;
            bool isMultibyte = (frame & (ushort)OctobusFrameBits.M_Multibyte) != 0;

            if (isControl && isEmergency)
            {
#if DEBUG_DETAIL
                Log($"Frame {Numeric.Num2Str(frame)} from {Numeric.Num2Str(sourceStation)}: EMERGENCY code {Numeric.Num2Str((ushort)(frame & 0xFF))}");
#endif
                HandleEmergency((byte)(frame & 0xFF));
                return null;
            }

            // A terminated (244B) ACCP still runs its 68000 comm loop at the top of the
            // communication loop (carve §5.3.9/§5.3.11): only the MICROPROGRAM is stopped.
            // It must still answer ACCP command-library messages - notably the ALIVE CHECK
            // (CMALI 037B) SINTRAN sends right after a terminate to confirm it succeeded
            // (no reply => "Impossible to terminate ACCP after timeout"). So while idle,
            // let OMD-0/3 ACCP multibyte commands (SOMB/EOMB + their open-message data
            // body) through to be answered; keep ignoring kicks / microprogram traffic.
            if (_accpIdle)
            {
                int idleOmd = frame & (ushort)OctobusFrameBits.CodeMask;
                bool accpMultibyte = isControl && isMultibyte
                    && (idleOmd == 0 || idleOmd == 3);
                bool accpBodyByte = !isControl && _accpMessage.IsOpen; // data of an open ACCP message
                if (!accpMultibyte && !accpBodyByte)
                {
#if DEBUG_DETAIL
                    Log($"Frame {Numeric.Num2Str(frame)} from {Numeric.Num2Str(sourceStation)}: IGNORED - ACCP is idle (terminated)");
#endif
                    return null;
                }
                // else fall through: answer the ACCP command (e.g. CMALI) even while idle
            }

            if (isControl && isKick && !isMultibyte)
            {
                HandleKick(frame, sourceStation, isBroadcast);
                return null;
            }

            if (isControl && isMultibyte)
            {
                HandleMultibyteFrame(frame, sourceStation);
                return null;
            }

            if (isControl)
            {
                // Ident message (C=1, E=K=M=0). Broadcast not allowed (page 336).
                if (isBroadcast)
                {
#if DEBUG_DETAIL
                    Log($"Frame {Numeric.Num2Str(frame)} from {Numeric.Num2Str(sourceStation)}: broadcast IDENT rejected (not allowed, page 336)");
#endif
                    return null;
                }

                // Idents activate a process in the destination (IDENT ENTRIES);
                // on the ND-5000 they are delivered to the microprogram via AOB.
#if DEBUG_DETAIL
                Log($"IDENT {Numeric.Num2Str((ushort)(frame & 0x1F))} from {Numeric.Num2Str(sourceStation)} -> AOB (microprogram)");
#endif
                LoadAob(frame, atrap: true, omess: true);
                return null;
            }

            // C=0: data byte. Either the body of an ACCP-internal multibyte message,
            // or microprogram-bound data (part of a multibyte message to OMD > 3).
            if (_accpMessage.IsOpen)
            {
#if DEBUG_DETAIL
                Log($"Data byte {Numeric.Num2Str((ushort)(frame & 0xFF))} from {Numeric.Num2Str(sourceStation)} -> ACCP message body ({_accpMessage.Count + 1} bytes)");
#endif
                _accpMessage.AddByte((byte)(frame & 0xFF));
                return null;
            }

#if DEBUG_DETAIL
            Log($"Data byte {Numeric.Num2Str((ushort)(frame & 0xFF))} from {Numeric.Num2Str(sourceStation)} -> AOB (microprogram)");
#endif
            LoadAob(frame, atrap: true, omess: true);
            return null;
        }

        /// <summary>
        /// Handle an emergency message (C=1, E=1). Emergencies bypass all queues
        /// and are decoded even when the ACCP is idle.
        /// </summary>
        /// <summary>
        /// Master-clear / reset the attached ND-5000 CPU and leave it in the
        /// microcode IDLE state (parked on WAIT) - NOT executing macrocode from
        /// PC=0. On real hardware a master-clear restarts the microcode at
        /// INIT_ND5000, which runs its init and then idles waiting for a mailbox
        /// activation; it never runs macro code from address 0.
        ///
        /// CpuND500.Reset() clears stopMode to NONE (runnable) and zeroes the
        /// registers, so we MUST re-park on WAIT afterwards, exactly as
        /// AttachRealCpu does at attach time. Without this, a boot-time master
        /// clear from SINTRAN's CH5CPUPRESENT presence scan (which sends emergency
        /// 241B to every ND-5000 station) launches the CPU run thread into garbage
        /// at PC=0 - observed as a runaway CPU (100% host core, never re-parking)
        /// during a full SINTRAN boot over the octobus.
        ///
        /// Called from the ND-100/fabric thread (like the pre-existing Reset call
        /// it replaces); the run thread was parked on _wake and only re-checks
        /// stopMode after a doorbell, so WAIT is already in place before it can run.
        /// </summary>
        private void ResetCpuToIdle()
        {
            if (_cpu == null)
                return;
            _cpu.Reset();
            // Re-park on WAIT = the microcode IDLE state. Guard CpuRegisters: a real
            // CpuND500 always exposes it, but lightweight test doubles (which have no
            // run thread and therefore cannot run away) may not - they need no re-park.
            var regs = _cpu.CpuRegisters;
            // The stop mode is on the CPU class in this repository. Every real ND-500 CPU is a
            // CpuBase; a test double that is not one gets no park, as one without registers got none.
            if (regs != null && _cpu is RetroCore.CPU.Base.CpuBase cpuBase)
                cpuBase.EnterStopMode(RetroCore.CPU.Base.StopMode.WAIT, cpuBase.LastStopReason);
        }

        private void HandleEmergency(byte code)
        {
            switch (code)
            {
                case EmergencyMasterClear:
                    // 241B: master clear - resets the ACCP and the ND-5000 CPU
#if DEBUG_DETAIL
                    Log("EMERGENCY 241B MASTER CLEAR - resetting station state and ND-5000 CPU");
#endif
                    ResetStation();
                    ResetCpuToIdle(); // reset AND re-park on IDLE (see ResetCpuToIdle)
                    MasterCleared?.Invoke();
                    break;

                case EmergencyContinueAccp:
                    // 242B: continue ACCP - sent by CH5CPUPRESENT right after
                    // master clear ("continue accp" frame) to let the ACCP run
                    // its self-test / startup sequence
#if DEBUG_DETAIL
                    Log("EMERGENCY 242B CONTINUE ACCP - leaving idle loop");
#endif
                    ContinueAccp();
                    break;

                case EmergencyTerminateAccp:
                    // 244B: terminate - ACCP program enters its idle loop; the terminate
                    // is hardware-decoded (no reply). It STOPS the microprogram, so a
                    // following CMALI alive-check must report "not running" (Messnak-7).
                    // Used by the ND-500 monitor on ACCP timeout (chapter 5.3.9).
#if DEBUG_DETAIL
                    Log("EMERGENCY 244B TERMINATE ACCP - entering idle loop");
#endif
                    // G10: capture WHAT LED HERE. 244B is sent on ACCP timeout, so the command
                    // that went unanswered is in this tail. Snapshot before anything else can
                    // add to the record.
                    {
                        int from = AccpCommandLog.Count > 12 ? AccpCommandLog.Count - 12 : 0;
                        AccpLogAt244B =
                            $"244B TERMINATE after {AccpCommandLog.Count} ACCP commands, "
                            + $"{AccpUnansweredCount} unanswered. Last {AccpCommandLog.Count - from}: "
                            + string.Join(" | ", AccpCommandLog.GetRange(from, AccpCommandLog.Count - from));
                    }
                    _accpIdle = true;
                    _microprogramRunning = false;
                    // Terminate stops the microprogram - park the microword tick loop to match
                    // (invariant: _microprogramRunning == false => the tick loop is parked). No-op
                    // on the functional path.
                    _microcodeAdapter?.ParkOnIdle();
                    break;

                default:
                    // Other emergency opcodes (R/H interpretation bits, Appendix 2
                    // section 2.6) are not modelled yet
#if DEBUG_DETAIL
                    Log($"EMERGENCY {Numeric.Num2Str(code)} - not modelled, ignored");
#endif
                    break;
            }
        }

        /// <summary>
        /// Takes one kick: to the microprogram, and to the part of the emulator that acts on its number.
        /// </summary>
        /// <param name="frame">The frame, with the sender's station number in it.</param>
        /// <param name="sourceStation">Station number of the sender.</param>
        /// <param name="isBroadcast">True when it was sent to all stations.</param>
        private void HandleKick(ushort frame, byte sourceStation, bool isBroadcast)
        {
            // Kick message. Broadcast is NOT allowed for kicks (page 336).
            if (isBroadcast)
            {
#if DEBUG_DETAIL
                Log($"Frame {Numeric.Num2Str(frame)} from {Numeric.Num2Str(sourceStation)}: broadcast KICK rejected (not allowed, page 336)");
#endif
                return;
            }

            int kickNumber = frame & 0x3F;

            // Count EVERY decoded kick, enabled or not - see KickCounts.
            KickCounts[kickNumber]++;

            // Kicks are written directly to the microprogram via AOB with
            // ATRAP + OMESS (chapter 5.3.1) - but only when kicks are enabled.
            if (_kicksEnabled)
            {
#if DEBUG_DETAIL
                Log($"KICK {kickNumber} from {Numeric.Num2Str(sourceStation)} -> AOB (ATRAP+OMESS)");
#endif
                // A PARKED microword CPU (the C# MON seam holds it with Stopped=1) does not
                // consume AOB, so every kick that arrives meanwhile would queue up and be
                // delivered as one burst at the unpark. Measured 2026-09-08 (ND5000UC
                // run666): 77 kick-1 words, every kick SINTRAN had sent during the run,
                // hit the microcode in the microwords after `run`'s 3START; each one nested
                // OCB_MES_K -> ACTIVATE -> LOCK_QUE -> LOCK_COM2 four pushes deep while
                // SINTRAN still held X5SEM, and the 4-deep microcode stack was destroyed.
                // Real hardware never parks, so it never sees such a burst. While parked,
                // the kick's meaning is served by the C# path (KickReceived -> DrainDoorbells,
                // the 3START stand-in re-rings X5ACT so the IDLE poll activates after the
                // unpark); only the AOB word is withheld.
                bool microwordParked = _microcodeAdapter != null && _microcodeAdapter.Cpu.State.Stopped != 0;
                if (microwordParked)
                {
                    KicksNotQueuedWhileParked++;
                }
                else
                {
                    LoadAob(frame, atrap: true, omess: true);
                }
                KickReceived?.Invoke(kickNumber);

                // O1: kick 1 (N100KICK) is the PREEMPT doorbell - it enters the
                // queue walk DIRECTLY, like OCB_MES_K -> ACTIVATE [V microcode
                // 016424-425: exact word 100501B short-circuits to ACTIVATE],
                // without touching the X5ACT flag. The idle-wakeup path is the
                // X5ACT poll (ServiceMailbox), NOT the kick [NPL-V ACT51/ACT52].
                //
                // R1b (was the O1 conversion site): with a threaded consumer
                // registered (MailboxDoorbell subscribed = the CPU thread's
                // waker), the kick only sets the pending flag and signals -
                // the walk itself runs on the CPU thread via DrainDoorbells()
                // (single-threaded-servicer contract, architecture §3.2).
                // Without a subscriber (inline/deterministic test mode) the
                // walk stays synchronous, exactly the O1 behavior.
                //
                // THE KICK TABLE. The microcode's OCB_DECODE -> OCB_MES_K computes
                // VECT := word & 0o77 and JMPRELs into OCB_DEC_K (016430), a 64-entry
                // table: 0 -> NOTREC; 1,2 -> ACTIVATE; 3 -> OCB_KICK03; 4,5 ->
                // OCB_KICK05; 6 -> OCB_KICK06; 7-63 -> OCB_KICK64 (UNLOCK_QUE +
                // NOTREC 204). See the gap register:
                // NDInsight\SINTRAN\ND5000\OCTOBUS-KICK-AND-MAILBOX-GAP-REGISTER-2026-07-30.md
                switch (kickNumber)
                {
                    case 1:
                    case 2:
                        // ACTIVATE. The microcode sends BOTH 1 and 2 here; only
                        // N100KICK=1 has a known NPL sender (ACT52, MP-P2-N500.NPL:3032),
                        // but the table is explicit so 2 must not fall through silently.
                        if (_mailboxHeaderBase != 0)
                        {
                            // A kick to a CPU that is executing takes its process off the
                            // CPU first (ACTIVATE 024723: CNTXTSAVE, OCB_CLNUP, then the
                            // walk), whoever sent it: the ND-100 (station 1), or another
                            // ND-5000 with WEXT, which is how SINTRAN's swapper reaches a
                            // second CPU. The host only notes the request here; the CPU's
                            // own thread acts on it between two instructions, so the sender
                            // never waits for this CPU. A CPU's kick to itself takes
                            // nothing off. Same rule as nd100x, where the WEXT case was
                            // measured 12-OCT-2026 (station 072B: 46 preempts, 46 resumes).
                            if (sourceStation != StationNumber)
                            {
                                _servicer.ProcessHost?.OnPreemptKick();
                            }
                            if (MailboxDoorbell != null)
                            {
                                System.Threading.Interlocked.Exchange(ref _kickDoorbellPending, 1);
                                MailboxDoorbell.Invoke();
                            }
                            else
                            {
                                WalkQueue();
                            }
                        }
                        break;

                    case 3:
                        // CLRKICK -> OCB_KICK03 (CS 0o25522), the cache-clear protocol.
                        ExecuteClearFunctions();
                        break;

                    case 6:
                        // IDLEKICK -> OCB_KICK06 (CS 0o25561), forced de-schedule.
                        GoIdle();
                        break;

                    default:
                        // 0 and 7-63 land on NOTREC in the real microcode, which REPORTS
                        // the unrecognised kick and releases the queue lock. Kicks 4/5
                        // (OCB_KICK05) and 6 (OCB_KICK06) are not implemented yet - gaps
                        // G5 and G2 - and OCB_KICK06 matters: SINTRAN's TER51
                        // (MP-P2-N500.NPL:2950) sends IDLEKICK=6 in a loop and only
                        // leaves when X5PRO reads -1, else it falls into TER52 ESPTIMOUT.
                        // Log UNCONDITIONALLY: swallowing these silently is exactly why
                        // the kick-3 gap survived unnoticed until stop-system was fixed.
                        Log($"KICK {kickNumber} from {Numeric.Num2Str(sourceStation)} " +
                            "NOT IMPLEMENTED (microcode would run " +
                            (kickNumber == 6 ? "OCB_KICK06 - SINTRAN TER51 will ESPTIMOUT"
                             : kickNumber == 4 || kickNumber == 5 ? "OCB_KICK05"
                             : "NOTREC 204") + ")");
                        break;
                }
            }
            else
            {
                KicksDroppedDisabled++;
            }
#if DEBUG_DETAIL
            if (!_kicksEnabled)
            {
                Log($"KICK {kickNumber} from {Numeric.Num2Str(sourceStation)} DROPPED - kicks not enabled");
            }
#endif
        }

        /// <summary>
        /// Takes the start or the end of a message of several bytes.
        /// </summary>
        /// <param name="frame">The frame, with the sender's station number in it.</param>
        /// <param name="sourceStation">Station number of the sender.</param>
        private void HandleMultibyteFrame(ushort frame, byte sourceStation)
        {
            // SOMB (S=1) or EOMB (S=0). OMD number is the 4-bit code field in
            // bits 3-0 - ND-05.017.01 §3.3.1 states CMD numbers run 0..15, which
            // is what pins this at a nibble rather than the 5-bit NumberMask.
            bool isStart = (frame & (ushort)OctobusFrameBits.S_StartStop) != 0;
            int omd = frame & (ushort)OctobusFrameBits.CodeMask;

            if (omd == 0 || omd == 3)
            {
                // Consumed by the ACCP itself (octobus test programs / ACCP library)
                if (isStart)
                {
#if DEBUG_DETAIL
                    Log($"SOMB from {Numeric.Num2Str(sourceStation)}, OMD {omd} - ACCP collecting multibyte message");
#endif
                    _accpMessage.Begin(sourceStation);
                }
                else if (_accpMessage.IsOpen)
                {
                    // EOMB: message complete
                    byte[] message = _accpMessage.Complete();
                    _lastAccpMessage = message;

#if DEBUG_DETAIL
                    Log($"EOMB, OMD {omd}: ACCP message complete, {message.Length} byte(s), cmd={Numeric.Num2Str(message.Length >= 3 ? message[2] : (ushort)0)}");
#endif
                    // OMD 3 = the ACCP command library: interpret the message.
                    // OMD 0 = the Octobus Test Protocol, answered by the ACCP
                    // firmware itself (ND-05.020.01 ~3930: "OMD 0 is reserved
                    // for octobus test programs"; the microprogram has no
                    // multibyte driver, manual ~4071 + B30 control store).
                    if (omd == 3)
                    {
                        // G10 instrumentation: record the command and whether it answered.
                        // A command that produces no reply is what makes SINTRAN time out and
                        // send 244B TERMINATE ACCP, which stops the microprogram for the rest
                        // of the run.
                        int repliesBefore = _accpReplyCount;
                        ExecuteAccpMultibyteCommand(message);
                        bool answered = _accpReplyCount > repliesBefore;
                        if (!answered)
                            AccpUnansweredCount++;
                        if (AccpCommandLog.Count < 256)
                        {
                            byte cmd = message.Length >= 3 ? message[2] : (byte)0;
                            AccpCommandLog.Add(
                                $"cmd={System.Convert.ToString(cmd, 8)}B len={message.Length} "
                                + (answered ? "answered" : "NO-REPLY"));
                        }
                    }
                    else
                        AnswerTestProtocolMessage(message, _accpMessage.Source);
                }
                return;
            }

            // OMD > 3 (and not 0): forwarded to the microprogram like all
            // other non-ACCP octobus traffic
#if DEBUG_DETAIL
            Log($"Multibyte {(isStart ? "SOMB" : "EOMB")} from {Numeric.Num2Str(sourceStation)}, OMD {omd} -> AOB (microprogram)");
#endif
            LoadAob(frame, atrap: true, omess: true);
        }
    }
}
