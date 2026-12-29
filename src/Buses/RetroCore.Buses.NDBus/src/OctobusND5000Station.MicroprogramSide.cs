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
    // The microprogram side: reading AOB, writing AIB, and the commands the microprogram gives.
    public partial class OctobusND5000Station
    {
        /// <summary>
        /// Adopt an attached microcode CPU's access-module registers as this station's
        /// AOB/AIB/flag state.
        /// </summary>
        /// <param name="access">
        /// The CPU's register file (<c>cpu.Regs.Access</c>).
        /// </param>
        /// <remarks>
        /// After this call the ACCP side (this station) WRITES the module and the
        /// microprogram READS it, which is the real direction of the hardware. The two
        /// events carry the other direction:
        ///  - <c>OnAobRead</c> - the microprogram consumed a word, so AOBF/ATRAP have
        ///    already been cleared by the module and the ACCP may refill from its queue.
        ///  - <c>OnAibWritten</c> - the microprogram handed a word to the ACCP.
        /// Anything already staged is pushed across immediately, so attaching after a
        /// word is queued does not lose it.
        /// <para>
        /// Public so the seam can be exercised with a bare
        /// <see cref="RetroCore.CPU.Microcode.ND5000UC.AccessModule"/> - it has no
        /// dependencies, so proving the wire does not require standing up a CpuND5000UC
        /// and a microcode image.
        /// </para>
        /// </remarks>
        public void AttachAccessModule(RetroCore.CPU.Microcode.ND5000UC.AccessModule access)
        {
            if (access == null)
            {
                throw new ArgumentNullException(nameof(access));
            }

            _access = access;
            PushAobToAccessModule();
            access.OnAobRead += OnMicrocodeReadAob;
            access.OnAibWritten += OnMicrocodeWroteAib;
        }

        /// <summary>
        /// Mirror the ACCP-side AOB state into the attached access module.
        /// </summary>
        /// <remarks>
        /// No-op when no microcode CPU is attached.
        /// <para>
        /// OMESS IS mirrored (2026-09-08): it is AFLAG bit 12, the access module's
        /// <c>OcbPending</c>. Until now this method said "OMESS has no access-module field
        /// ... stays station-local", so every octobus KICK reached the microcode with ATRAP
        /// (bit 5) only. SCAN_ACCP then took bit 5 -> TRAP_OCBA -> TRAP_ATRP: the kick word
        /// 0x8141 was treated as an asynchronous ACCP trap, answered NOTREC (0x87), and the
        /// next kick did the same - the CPU never reached the X5ACT poll or OCB_MES_K, so the
        /// user process SINTRAN started with `run` was never activated (ND5000UC run662 trace:
        /// AFLAG read 0x220 on every IDLE pass, the loop IDLE_1 -> SCAN_ACCP -> TRAP_OCBA ->
        /// ... -> UNLOCK_QUE forever). With bit 12 set SCAN_ACCP1 goes TRAP_OCBAK -> TRAP_OMESS
        /// -> OCB_MES_K, whose exact-match on 0o100501 short-circuits to ACTIVATE (the
        /// message-processing reference, "drive kicks through the dispatch").
        /// </para>
        /// </remarks>
        private void PushAobToAccessModule()
        {
            if (_access == null)
            {
                return;
            }

            _access.Aob = _aob;
            _access.AobFull = _aobf ? 1 : 0;
            _access.Atrap = _atrap ? 1 : 0;
            _access.OcbPending = _omess ? (byte)1 : (byte)0;
        }

        /// <summary>
        /// The microprogram read AOB through the access module (A,SPEC,AOB).
        /// </summary>
        /// <param name="value">
        /// The word the microprogram consumed. Unused here - the station only needs to
        /// know that the buffer freed.
        /// </param>
        /// <remarks>
        /// <see cref="RetroCore.CPU.Microcode.ND5000UC.AccessModule.ReadAob"/> has
        /// already cleared AOBF and ATRAP on its side, so this only syncs the station's
        /// mirror and lets the ACCP refill from its queue - the same top-up the boot-time
        /// two-word ASTS_BADAP reply depends on.
        /// </remarks>
        private void OnMicrocodeReadAob(uint value)
        {
            _aobf = false;
            _atrap = false;
            _omess = false;

            if (_aobQueue.Count > 0)
            {
                AobEntry next = _aobQueue.Dequeue();
                _aob = next.Value;
                _aobf = true;
                _atrap = next.Atrap;
                _omess = next.Omess;
                PushAobToAccessModule();
                AobLoaded?.Invoke();
                return;
            }

            // Nothing queued: the access module cleared AOBF and ATRAP itself in ReadAob, but
            // OMESS (OcbPending, AFLAG bit 12) is the station's to take down with the word it
            // belonged to - otherwise SCAN_ACCP1 would re-enter TRAP_OCBAK for a kick already
            // consumed.
            PushAobToAccessModule();
        }

        /// <summary>
        /// The microprogram wrote AIB through the access module (D,SPEC,AIB).
        /// </summary>
        /// <param name="value">
        /// The word handed to the ACCP.
        /// </param>
        /// <remarks>
        /// Routed into the ordinary <see cref="MicroWriteAib"/> path so direct octobus
        /// forwarding and ACCP command mode behave identically however the word arrived.
        /// AIBF is then cleared on the module whenever the ACCP consumed the word, which
        /// is the RAIBF the microcode's ACCP_WRITE spin is waiting for.
        /// </remarks>
        private void OnMicrocodeWroteAib(uint value)
        {
            MicroWriteAib((ushort)value);

            if (_access != null)
            {
                _access.AibFull = _aibf ? 1 : 0;
            }
        }

        /// <summary>
        /// Load a word into AOB. If AOB is still full the word is queued
        /// (models the ACCP firmware buffering messages in its RAM).
        /// </summary>
        private void LoadAob(ushort value, bool atrap, bool omess)
        {
            if (_aobf)
            {
                AobEntry entry;
                entry.Value = value;
                entry.Atrap = atrap;
                entry.Omess = omess;
                _aobQueue.Enqueue(entry);
#if DEBUG_DETAIL
                Log($"AOB busy - queued {Numeric.Num2Str(value)} (atrap={atrap}, omess={omess}), queue depth {_aobQueue.Count}");
#endif
                return;
            }

            _aob = value;
            _aobf = true;
            _atrap = atrap;
            _omess = omess;
            // Make it visible to the microprogram in the same step it becomes true here;
            // a staged word the microcode cannot see is the defect this wiring removes.
            // PROVEN NOT VACUOUS: commenting out this one call fails 4 of the 7 tests in
            // OctobusND5000AccessSeamTests.
            PushAobToAccessModule();
#if DEBUG_DETAIL
            Log($"AOB <= {Numeric.Num2Str(value)} (AOBF=1, ATRAP={(atrap ? 1 : 0)}, OMESS={(omess ? 1 : 0)})");
#endif
            AobLoaded?.Invoke();
        }

        /// <summary>
        /// Microprogram reads AOB (microcode: A,SPEC,AOB in ACCP_READ at CS 016371).
        /// AOBF and ATRAP are automatically reset by hardware on read
        /// (ND-05.020.01 page 108). The next queued word, if any, is then loaded.
        /// </summary>
        public ushort MicroReadAob()
        {
            ushort value = _aob;

            // Hardware auto-clears AOBF and ATRAP when the ND-5000 reads AOB
            _aobf = false;
            _atrap = false;
            _omess = false;

#if DEBUG_DETAIL
            Log($"Micro reads AOB => {Numeric.Num2Str(value)} (AOBF/ATRAP auto-cleared), {_aobQueue.Count} queued");
#endif

            // ACCP firmware refills AOB from its queue
            if (_aobQueue.Count > 0)
            {
                AobEntry next = _aobQueue.Dequeue();
                _aob = next.Value;
                _aobf = true;
                _atrap = next.Atrap;
                _omess = next.Omess;
                AobLoaded?.Invoke();
            }

            return value;
        }

        /// <summary>
        /// Microprogram sets/clears the ACCPTRAP bit in the modus register.
        /// With ACCPTRAP set, the next AIB word is an ACCP command instead of
        /// raw octobus data (chapter 5.3.7).
        /// </summary>
        public void MicroSetAccpTrap(bool value)
        {
            _accpTrap = value;
        }

        /// <summary>
        /// Microprogram writes a word to AIB (microcode: D,SPEC,AIB in ACCP_WRITE
        /// at CS 016402). Depending on state, the ACCP either forwards the word
        /// directly to the octobus or interprets it as a command:
        ///
        /// - Kicks enabled and ACCPTRAP clear: word goes STRAIGHT to the octobus,
        ///   no protocol handling by the ACCP (chapter 5.3.1). The word is a
        ///   16-bit software-format frame with the destination in bits 13-8.
        /// - Otherwise: word is an ACCP command (1-3), answered via AOB with
        ///   ATRAP NOT set ("ATRAP is not set when the microprogram asks for
        ///   data from the ACCP", chapter 5.3.1).
        /// </summary>
        public void MicroWriteAib(ushort value)
        {
            if (_accpIdle)
            {
                // Terminated ACCP consumes nothing; AIBF would stay set forever
                // (this is exactly the hang chapter 5.3.9 describes)
#if DEBUG_DETAIL
                Log($"Micro writes AIB {Numeric.Num2Str(value)} but ACCP is IDLE - AIBF stays set (5.3.9 hang)");
#endif
                _aib = value;
                _aibf = true;
                return;
            }

            _aib = value;
            _aibf = true;

            // When a microword CPU drives the access module, the microcode signals command-vs-data by
            // the ACCPTRAP modus bit (set via D,SPEC,MOD, exposed as AccessModule.AccpTrap). Track it
            // EXACTLY (both ways): a set keeps a microcode ACCP command in command mode (answered via
            // AOB) so it does not get forwarded to the octobus and hang in ACCP_WAITI; a CLEAR lets the
            // microcode forward a real octobus frame again.
            //
            // The old code (e7a29f867) was SET-ONLY - it never cleared _accpTrap. Root-caused
            // 2026-08-11: once the microcode raised ACCPTRAP for an early ACCP command it could NEVER
            // forward a frame again, so the microcode's GIVEINT answer-completion frame (the same
            // interrupt IServicerHost.AnswerWritten sends) was forced into command mode and never
            // reached the ND-100. SINTRAN activated once (X5ACT:=0), the microcode serviced + answered
            // but the completion never arrived, so SINTRAN waited forever and the microcode idled - the
            // "0o104 spin". The live modus bit is authoritative, so mirror it exactly.
            if (_access != null)
                _accpTrap = _access.AccpTrap;

            if (_kicksEnabled && !_accpTrap)
            {
                // Direct octobus forwarding
                MicroAibForwardCount++;
                if (MicroAibForwardCount <= 12 && _accpExchangeLog.Count < ACCP_EXCHANGE_LOG_CAP)
                    _accpExchangeLog.Add($"MICRO-AIB-FWD #{MicroAibForwardCount} value=0x{value:X4} (kicks on, ACCPTRAP clear -> octobus, NOT answered)");
#if DEBUG_DETAIL
                Log($"Micro writes AIB {Numeric.Num2Str(value)} - forwarded DIRECTLY to octobus (kicks enabled, ACCPTRAP clear)");
#endif
                if (Fabric != null)
                    Fabric.SendFrame(StationNumber, value);

                // ACCP has consumed the word (RAIBF)
                _aibf = false;
                return;
            }

            // ACCP command mode (chapter 5.3.7)
            MicroAibCommandCount++;
            if (MicroAibCommandCount <= 12 && _accpExchangeLog.Count < ACCP_EXCHANGE_LOG_CAP)
                _accpExchangeLog.Add($"MICRO-AIB-CMD #{MicroAibCommandCount} value=0x{value:X4} (command mode -> answered via AOB)");
#if DEBUG_DETAIL
            Log($"Micro writes AIB {Numeric.Num2Str(value)} - ACCP command mode (kicksEnabled={_kicksEnabled}, ACCPTRAP={_accpTrap})");
#endif
            ExecuteAccpMicroCommand(value);
            _aibf = false;
        }

        /// <summary>DIAGNOSTIC: microcode AIB writes routed to the octobus (kicks on + ACCPTRAP clear).</summary>
        public long MicroAibForwardCount;
        /// <summary>DIAGNOSTIC: microcode AIB writes answered as ACCP commands (ACCPTRAP set or kicks off).</summary>
        public long MicroAibCommandCount;

        /// <summary>
        /// Execute an ACCP command issued by the microprogram (commands 1-3).
        /// Replies are loaded into AOB WITHOUT ATRAP (synchronous answer).
        /// </summary>
        private void ExecuteAccpMicroCommand(ushort command)
        {
#if DEBUG_DETAIL
            Log($"ACCP micro-command {command}: {(AccpMicroCommand)command}");
#endif
            switch ((AccpMicroCommand)command)
            {
                case AccpMicroCommand.GetSystemParameters:
                    // Three 16-bit transfers (chapter 5.3.7 command 1)
                    LoadAob(SystemParameters[0], atrap: false, omess: false);
                    LoadAob(SystemParameters[1], atrap: false, omess: false);
                    LoadAob(SystemParameters[2], atrap: false, omess: false);
                    break;

                case AccpMicroCommand.GetStatus:
                    // ASTS then BADAP status (chapter 5.3.7 command 2)
                    LoadAob(AccpStatus, atrap: false, omess: false);
                    LoadAob(BadapStatus, atrap: false, omess: false);
                    break;

                case AccpMicroCommand.GetCpuTypeAndModel:
                    // CPU type bits 6-4, model bits 3-0 (chapter 5.3.7 command 3)
                    LoadAob(CpuTypeAndModel, atrap: false, omess: false);
                    break;

                default:
                    // Unknown command - real ACCP behaviour unverified; ignored
                    break;
            }
        }

        /// <summary>
        /// Build the microcode-visible ACCP flag word (microcode operand
        /// A,SPEC,AFLAG, decimal A-source 0151 octal).
        ///
        /// Bit 9 = AOBF ("AOB has data", the ACCP_READ/ACCP_WAITI spin) and bit 10
        /// = AIBF ("AIB still full", the ACCP_WRITE/ACCP_WAITO spin). Both were
        /// originally INFERRED from the wait-loop polarity; the 2026-08-04 sweep of
        /// the real MICRO-5800-B30 control store CONFIRMED them, so that caveat is
        /// gone.
        ///
        /// When a microcode CPU is attached this delegates to its
        /// <see cref="RetroCore.CPU.Microcode.ND5000UC.AccessModule.ReadAflag"/>,
        /// which is the register the microcode actually reads. That composer carries
        /// four more bits this method never could - 5 async trap (also ATRAP), 6
        /// other trap, 11 power-fail, 12 OCB pending - and those are precisely the
        /// bits SCAN_ACCP @0o16554 tests. A flag word that can only ever hold bits 9
        /// and 10 reads as zero for an idle ACCP, which is why OCB_CLNUP always took
        /// its early exit.
        ///
        /// The two-bit form below remains for the detached case (functional and unit
        /// -test paths with no CpuND5000UC), where there is no other register file.
        /// </summary>
        /// <returns>
        /// The microcode-visible AFLAG word.
        /// </returns>
        public ushort MicroReadAFlags()
        {
            if (_access != null)
            {
                return (ushort)_access.ReadAflag();
            }

            ushort flags = 0;
            if (_aobf)
                flags |= 1 << 9;
            if (_aibf)
                flags |= 1 << 10;
            return flags;
        }
    }
}
