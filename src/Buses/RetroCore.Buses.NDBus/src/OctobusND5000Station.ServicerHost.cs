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
    // What the message servicer needs from the octobus station (IServicerHost).
    public partial class OctobusND5000Station
    {
        /// <summary>
        /// Read one 16-bit ND-100 word (big-endian, full physical byte address) from
        /// the shared MPM RAM - the same byte pair the ND-100 window exposes.
        /// </summary>
        public ushort ReadNd100Word(uint byteAddress)
        {
            // Window bounds guard (octobus O1 review flag O1-2): the station has
            // no DMA fallback like the 3022 - an out-of-window address (e.g. a
            // 13B/14B destination outside the MPM) must not silently wrap through
            // the RAM address mask. The guard + big-endian access live in MpmWindow.
            return _mpm.ReadWord(byteAddress);
        }

        /// <summary>Write one 16-bit ND-100 word (big-endian) into the shared MPM RAM.</summary>
        public void WriteNd100Word(uint byteAddress, ushort value)
        {
            if (!_mpm.TryWriteWord(byteAddress, value))
            {
#if DEBUG_DETAIL
                if (_mpm.IsConfigured)
                    Log($"MAILBOX write OUTSIDE the MPM window dropped: 0x{byteAddress:X8} (window 0x{_mpm.Start:X8}+0x{_mpm.Size:X})");
#endif
            }
        }

        // ND-500 address 0 = the MPM window start (13B/14B RESIRD/RESIWR mapping,
        // same convention as the 3022 host).
        uint IServicerHost.Nd500AddressBase => _mpm.Start;

        // Octobus: X5BEX / LINK are WINDOW-RELATIVE ND-500 D-space BYTE offsets (same space as
        // START_MESS). phys = mpmStart + offset. [V 2026-07-21: X5BEX=0xBE30 -> node @0x42BE30]
        uint IServicerHost.ResolveMailboxLink(uint linkValue) => _mpm.Start + (linkValue & 0xFFFFFF);

        // Inverse: emulator byte address -> the window-relative byte offset stored in the mailbox
        // (X5FIF answer-ring slot), matching the X5BEX convention SINTRAN uses. [V 2026-07-21]
        uint IServicerHost.ToMailboxLink(uint messageByteAddress) => (messageByteAddress - _mpm.Start) & 0xFFFFFF;

        uint IServicerHost.MailboxHeaderBase => _mailboxHeaderBase;

        uint IServicerHost.CpuExtensionBlockBase => _extBlockBase;

        // On-demand fallback for the servicer's 3START path: the register-block base lives in the
        // patched control-store cell OFFSET (0o20), the same cell GET_CNTXT (0o13372) and
        // CNTXTLOAD (0o14746) jump to. LoadMmsPointersFromControlStore caches it at STAMIC0, but
        // if the cell is read too early (or that path did not run) the servicer asks here and
        // gets the live value instead of its 0x800 placeholder. Returns false while no store is
        // attached or the cell is still the unpatched zero.
        bool IServicerHost.TryGetContextBlockAreaBase(out uint byteBase)
        {
            byteBase = HaveControlStore ? ReadControlStoreLarg(0x10) : 0u;   // 0o20 OFFSET
            if (byteBase != 0 && LoadedContextBlockBase == 0)
            {
                LoadedContextBlockBase = byteBase;
            }
            return byteBase != 0;
        }

        // X5SEM test-and-set under the MPM window's SyncRoot (the atomicity domain
        // - see the F-oct-2 TSET audit item). Delegated to the shared MpmWindow so
        // the ND-100 CPU core and any other station lock the SAME domain.
        bool IServicerHost.TryTakeSemaphore(uint byteAddress) => _mpm.TryTakeSemaphore(byteAddress);

        /// <summary>
        /// This CPU's number as SINTRAN patched it into the control store (SAMSON_CPU): the
        /// index of its mailbox extension block. 0 until both addresses are known.
        /// </summary>
        int IServicerHost.MailboxCpuNumber
            => (_extBlockBase != 0 && _mailboxHeaderBase != 0 && _extBlockBase > _mailboxHeaderBase)
                ? (int)((_extBlockBase - _mailboxHeaderBase) / 256)
                : 0;

        void IServicerHost.ReleaseSemaphore(uint byteAddress) => _mpm.ReleaseSemaphore(byteAddress);

        /// <summary>
        /// The servicer wrote the answer (N5STA + ring insert already done under
        /// X5SEM inside the servicer): send the GIVEINT interrupt word to the
        /// ND-100 - ((LSYSPAR word 1 &amp; 037400) &gt;&gt; 3) | 100001 [V GIVEINT1
        /// 025440-41, carve-confirmed arithmetic: 5OMDNO=10B gives the observed
        /// 100401B]. The frame lands in the ND-100 card's receive FIFO and raises
        /// the level-13 input ident (40B) - the XN500 drain doorbell.
        /// </summary>
        /// <summary>
        /// Calls into <see cref="IServicerHost.AnswerWritten"/> - one per monitor-call answer.
        /// </summary>
        /// <remarks>
        /// A1/A2 measured 2026-09-04 (run330): every forwarded monitor call costs SINTRAN a FIXED
        /// 16.243M ND-100 instructions (52 of 65 calls identical to five significant figures), and
        /// the ND-100 octobus card counted ZERO inbound interrupts across the whole `run` step -
        /// against 1599 during `place-domain`, which completes normally. A fixed cost is a timeout
        /// expiring, not work, so the suspicion is that the completion signal never arrives.
        /// These four counters separate the three ways that can happen, which are indistinguishable
        /// from outside: never called, called and suppressed by the guard below, or called and sent
        /// but not delivered.
        /// </remarks>
        public long AnswerWrittenCalls;

        /// <summary>Answers suppressed by the guard because the mailbox base was never learned.</summary>
        public long AnswerWrittenNoMailbox;

        /// <summary>Answers suppressed by the guard because no fabric is attached.</summary>
        public long AnswerWrittenNoFabric;

        /// <summary>Answers that actually handed a GIVEINT frame to the fabric.</summary>
        public long AnswerWrittenFramesSent;

        /// <summary>
        /// The last GIVEINT frame word composed, so a meaningless one is visible rather than silent.
        /// </summary>
        /// <remarks>
        /// The word is built from <c>LSysparWord1</c>. If SINTRAN never sent CMSYSPAR - or we never
        /// latched it - the composed word degenerates to <c>0x8001</c>, and per the octobus rules an
        /// unrecognised frame is SILENTLY SWALLOWED at the far end: the receiver reads it out and
        /// dispatches nowhere, and neither end reports anything. That failure is invisible unless
        /// the word itself is printed, which is why this is kept.
        /// </remarks>
        public ushort AnswerWrittenLastFrame;

        void IServicerHost.AnswerWritten(uint messageByteAddress)
        {
            AnswerWrittenCalls++;

            // COUNT THE TWO SUPPRESSION REASONS SEPARATELY. Returning silently here means the
            // ND-100 is never told its answer is ready, and it then discovers the answer only by
            // timing out - which is exactly the fixed per-call cost A1 measured. A bare `return`
            // makes that indistinguishable from "the answer path was never reached at all".
            if (_mailboxHeaderBase == 0)
            {
                AnswerWrittenNoMailbox++;
                return;
            }
            if (Fabric == null)
            {
                AnswerWrittenNoFabric++;
                return;
            }

            // THE MICROCODE'S OWN ARITHMETIC - do not "correct" it.
            // GIVEINT1 @025440-025441, RAW words (MICRO-5800-B30.DATA, 2026-09-09):
            //     025440  20 00 00 09 dd 31 50 00 | 00 00 00 00 2b 21 3f 00   SC12 := SARG(0x3F00) AND SC10
            //     025441  70 00 00 09 dd 51 50 00 | 00 00 00 00 1d 02 80 01   SC12 := SARG(0x8001) OR SC12 -> ACCP_WRITE
            // There is NO shift: the listing's "IX/8" on 025440 is the SCAL/MARG bit overlap on a
            // word that has no address arithmetic (ND5000-MICROCODE-COMPLETE-REFERENCE 2026-08-24
            // §"the overlap that causes the wrong readings"), and the ladder's microword CPU running
            // these two words produced exactly (SYSPAR & 0x3F00) | 0x8001 (run672/run675 traces).
            // The ">> 3" this line carried from 2026-08 to 2026-09-09 compensated for LSYSPAR word 1
            // being parsed one byte late (0x0800 instead of 0x0108, see the CMSYSPAR handler): with
            // the ident byte in place the plain expression yields 100401B = 0x8101 = station 1, the
            // value observed on the live machine.
            ushort interruptWord = (ushort)((LSysparWord1 & 0x3F00) | 0x8001);

            // ── EXPERIMENT ONLY, OFF BY DEFAULT ──────────────────────────────────────────────
            // RETROCORE_ND5000_GIVEINT_STATION=<n> forces the destination station field (bits 13-8)
            // of the GIVEINT word.
            //
            // THIS IS NOT A FIX AND MUST NOT BECOME ONE. Measured 2026-09-04 (run332): our
            // LSysparWord1 carries 5OMDNO=3, so this expression yields 0x8061, whose destination
            // field is 0 - and OctobusFabric.SendFrame drops destination 0 as an illegal station,
            // silently. 737 answers sent, 0 delivered, and SINTRAN then discovers each answer only
            // by timing out: a fixed 16.243M ND-100 instructions, ~13.6 s, on EVERY monitor call.
            //
            // The open question is why SINTRAN allocated 5OMDNO=3 when the microcode's divide-by-8
            // needs 8 or more for station 1 (CONOMD's body is not in the carved NPL tree). Until
            // that is answered, forcing the station here only tells us whether the station-0
            // diagnosis is RIGHT - it does not address the cause, and shipping it would bury a
            // wrong OMD under a hardcoded destination.
            //
            // Read the result as a discriminator, nothing more:
            //   cost collapses  -> the diagnosis holds, go fix the OMD;
            //   cost unchanged  -> the station-0 theory is wrong and days are saved.
            string forceStation = System.Environment.GetEnvironmentVariable("RETROCORE_ND5000_GIVEINT_STATION");
            if (!string.IsNullOrEmpty(forceStation)
                && byte.TryParse(forceStation, out byte stn) && stn <= 0x3F)
            {
                interruptWord = (ushort)((interruptWord & ~0x3F00) | (stn << 8));
            }

            // ── EXPERIMENT ONLY, OFF BY DEFAULT ──────────────────────────────────────────────
            // RETROCORE_ND5000_FORCE_OMD=<n> recomputes the whole GIVEINT word from OMD n,
            // through the microcode's own arithmetic, instead of the captured LSysparWord1.
            //
            // WHY THIS EXPERIMENT EXISTS (2026-09-06, PLAN.md A0). Decoding the word against the
            // octobus frame layout (C=15, station=13-8, E=7, K=6, M=5, S=4, code=3-0):
            //   OMD 8 -> 0x8101 = C + station 1 + E/K/M/S all clear + code 1
            //            = a clean IDENT-1 frame - the class CON5IDENT binds to the ND-500
            //              driver's datafield and level. The fast consume path.
            //   OMD 3 -> 0x8061 = station 0 (dropped); station-forced 0x8161 sets K AND M -
            //            a malformed kick, which SINTRAN rightly ignores (run333: 663 delivered,
            //            zero consumed).
            // So the contract is 5OMDNO = 8*station, SINTRAN's CONOMD allocated 3 on our config
            // (first-free from a global 16-entry table; what claims 0-7 on real iron is not in
            // the carved corpus), and every answer waits out one watchdog period (8.1215M
            // instrs) instead. Forcing OMD 8 here is the run333-style DISCRIMINATOR for that
            // chain: cost collapses -> chain proven, go make the allocation land at 8
            // legitimately; cost unchanged -> the ident-decode reading is wrong too, stop.
            // THIS IS NOT A FIX AND MUST NOT BECOME ONE - it papers over SINTRAN's real 5OMDNO.
            string forceOmd = System.Environment.GetEnvironmentVariable("RETROCORE_ND5000_FORCE_OMD");
            if (!string.IsNullOrEmpty(forceOmd)
                && byte.TryParse(forceOmd, out byte omdOverride) && omdOverride <= 0x3F)
            {
                // 2026-09-09: the microcode's arithmetic has no shift (see above); this experiment
                // now forces the STATION byte of word 1 through the same plain expression. Its
                // "5OMDNO = 8*station" reading above was the same mistake as the old ">> 3".
                interruptWord = (ushort)((((ushort)(omdOverride << 8)) & 0x3F00) | 0x8001);
            }

            AnswerWrittenLastFrame = interruptWord;
            AnswerWrittenFramesSent++;
#if DEBUG_DETAIL
            Log($"MAILBOX answer @word 0x{messageByteAddress >> 1:X6}: GIVEINT frame {Numeric.Num2Str(interruptWord)} -> ND-100");
#endif
            Fabric.SendFrame(StationNumber, interruptWord);
        }

        void IServicerHost.ServicerLog(string message) => Log(message);
    }
}
