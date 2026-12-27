//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.CPU.Microcode.ND5000UC;

namespace RetroCore.CPU.ND500.Servicer
{
    /// <summary>
    /// Ties ONE microword <see cref="CpuND5000UC"/> to ONE real
    /// <see cref="Nd500MicrocodeServicer"/> so a MON call made by code running on the microword
    /// CPU is answered by the REAL octobus mailbox transport instead of a hand-written stub.
    /// </summary>
    /// <remarks>
    /// <para><b>What this replaces</b></para>
    /// The swapper diagnostic used to answer MON 377B by poking two words
    /// (message control word + source address) straight into memory. That stub encodes an
    /// ASSUMPTION about the answer shape. This bridge instead builds the MOCALL stop record
    /// through <see cref="Nd500MicrocodeServicer.AnswerMonitorCallStop"/> - the same call the
    /// functional <c>Nd500CpuProcessBridge</c> makes - so the message the swapper sees is the
    /// one the octobus lane actually produces.
    /// </para>
    /// <para><b>Why it is a separate class from Nd500CpuProcessBridge</b></para>
    /// That bridge is typed on the functional <c>CpuND500</c> throughout (regs.stopMode,
    /// ReadVirtualMemory32, MapExistingPhysicalRegion). The microword CPU has none of those:
    /// it parks via <c>State.Stopped</c>, addresses memory through <see cref="IMicroMemory"/>,
    /// and its MMU lives in <c>MmsUnit</c>. Generalising the functional bridge over both CPU
    /// models is a larger refactor; this class is the same seam expressed for the microword CPU,
    /// and deliberately implements the SAME two interfaces so the shapes stay comparable.
    /// <para><b>Scope - read before assuming more works than does</b></para>
    /// Covered: the SAMSON start (23B/25B), the MON-call exit, and the 24B/26B restart
    /// write-back. Proven end to end by <c>Nd5000MonitorCallBridgeTests</c>: a posted 23B start
    /// runs the real swapper on the microword CPU and its MON 377B comes back as a real MOCALL
    /// record in the activation message.
    /// <para>
    /// NOT covered: the ND500 start (<see cref="OnStartProcess"/>), which is declined - that
    /// generation supplies a 21B register image and the microword CPU has no path for one.
    /// The caller still owns the tick loop and the MICFU 24 re-post.
    /// </para>
    /// </remarks>
    public sealed class Nd5000CpuProcessBridge : RetroCore.CPU.Microcode.ND5000UC.IMonitorCallSink, INd500ProcessHost
    {
        private readonly CpuND5000UC _cpu;
        private readonly IMicroMemory _mem;
        private readonly Nd500MicrocodeServicer _servicer;

        /// <summary>
        /// Full trail of the MON exchange: what the swapper asked and what came back. The
        /// swapper obtains its RIOM source pointer this way, so a missing or zero write-back is
        /// directly visible here rather than only as a downstream misbehaviour.
        /// </summary>
        public readonly List<string> MonCallLog = new List<string>();

        /// <summary>
        /// Cap on <see cref="MonCallLog"/>.
        /// </summary>
        /// <remarks>
        /// WAS 64, AND 64 IS A SILENT BLINDFOLD ON THIS LANE. In the octobus bring-up the swapper
        /// issues MON 377B page-in calls continuously, so the first 64 entries are all swapper and
        /// the USER DOMAIN'S OWN CALLS NEVER APPEAR. Measured in run293: cpu-stat makes exactly
        /// four MON calls (11B TIME, 114B TUSED, 143B RSIO, 422B GSWSP) and not one of them, nor
        /// any of their answers, reached this log - so "what did SINTRAN answer to GSWSP?" could
        /// not be asked at all. Same shape as the trap log that had to go from 64 to 4096: a cap
        /// sized for a unit test, reused on a full boot, returns a confident partial answer.
        /// </remarks>
        private const int MonCallLogMax = 8192;

        /// <summary>
        /// Names the MON calls that matter for a program's startup and output path.
        /// </summary>
        /// <param name="monNumber">The MON number (decimal, as carried in MCNO).</param>
        /// <returns>The SINTRAN symbol, or an empty string when the number is not in this list.</returns>
        /// <remarks>
        /// A bare number makes a MON trail unreadable, and the OUTPUT calls are the whole point of
        /// the exercise: 2B OUTBT (one byte), 32B MSG (a message string) and 504B DVOUTS (a byte
        /// buffer) are the three ways an ND-500 program reaches a terminal, so a trail that shows
        /// none of them is a program that never printed. Numbers taken from the trampoline decode
        /// in the CPU-STAT disassembly and from N500-SYMBOLS.
        /// </remarks>
        private static string MonName(ushort monNumber)
        {
            switch (monNumber)
            {
                case 0x000: return "LEAVE";
                case 0x001: return "INBT";
                case 0x002: return "OUTBT";      // <- single-character output
                case 0x009: return "TIME";
                case 0x018: return "GETRT";
                case 0x01A: return "MSG";        // <- message-string output
                case 0x021: return "ROBJE";
                case 0x023: return "CLOSE";
                case 0x028: return "OPEN";
                case 0x02C: return "MDLFI";
                case 0x032: return "RMAX";
                case 0x034: return "ERMSG";
                case 0x03B: return "SMAX";
                case 0x03E: return "SETBS";
                case 0x04C: return "TUSED";
                case 0x04F: return "RFILE";
                case 0x050: return "WFILE";
                case 0x052: return "RESRV";
                case 0x053: return "RELES";
                case 0x062: return "ERMON";
                case 0x063: return "RSIO";
                case 0x091: return "CRALF";
                case 0x0B2: return "CPUST";      // GetSystemInfo - what CPU-STAT reports
                case 0x10A: return "FSCNT";
                case 0x10B: return "FSCDNT";
                case 0x112: return "GSWSP";      // get scratch/swap space
                case 0x143: return "DVINST";
                case 0x144: return "DVOUTS";     // <- byte-buffer output
                case 0x0FF: return "PAGEIN";     // 377B, the swapper's own page-in
                default: return "";
            }
        }

        /// <summary>Number of MON calls routed to the servicer.</summary>
        public int Calls;

        /// <summary>Number of restarts the servicer delivered back through this bridge.</summary>
        public int Restarts;

        // ─────────────────────────────────────────────────────────────────────
        // THE MON ROUND-TRIP SPLIT - "did the call actually cross the octobus?"
        //
        // <see cref="Restarts"/> already counts answers, but it merges the two MICFU codes and
        // there is nothing to compare it against. THE PROJECT GOAL is real programs answered by
        // REAL SINTRAN on the ND-100; terminal output alone does not prove that, because our C#
        // SintranEmulation layer produces output that looks identical (2026-08-24, CPU-STAT).
        // So: split the answers by MICFU, and pair them with the count of calls the C# layer
        // answered directly (EmulatedMonPathMarker.Count). Output with zero round-trips means
        // the fake layer produced it - the run does NOT count.
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>24B 3MONCO restarts ACCEPTED from the ND-100 - real SINTRAN answered.</summary>
        public int MonitorCallRestarts;

        /// <summary>26B 3WMONCO (wait-variant) restarts ACCEPTED from the ND-100.</summary>
        public int WaitMonitorCallRestarts;

        /// <summary>Total answers that came back over the octobus. A real-SINTRAN harness asserts
        /// this is greater than zero before believing any console output.</summary>
        public int RealSintranMonRoundTrips => MonitorCallRestarts + WaitMonitorCallRestarts;

        /// <summary>One-line summary for a transcript, so a capture always records which MON path
        /// produced it rather than leaving the reader to guess.</summary>
        public string MonPathReport()
        {
            return $"[MON PATH] forwarded={Calls} " +
                   $"3MONCO={MonitorCallRestarts} 3WMONCO={WaitMonitorCallRestarts} " +
                   $"realRoundTrips={RealSintranMonRoundTrips} " +
                   $"answeredByCsharpEmulation={Sintran.EmulatedMonPathMarker.Count}";
        }

        /// <summary>
        /// Set when a restart callback has applied its write-back and the CPU may resume. The
        /// harness clears it when it re-posts the MICFU 24 and re-enters the IDLE poll.
        /// </summary>
        public bool RestartPending;

        /// <summary>
        /// Wires the CPU-to-servicer direction (<see cref="CpuND5000UC.MonitorCallSink"/>) and the
        /// servicer-to-CPU direction (<see cref="Nd500MicrocodeServicer.ProcessHost"/>).
        /// </summary>
        /// <param name="cpu">The microword CPU running the process.</param>
        /// <param name="mem">The shared mailbox/process memory both sides address.</param>
        /// <param name="servicer">The real octobus mailbox engine.</param>
        public Nd5000CpuProcessBridge(CpuND5000UC cpu, IMicroMemory mem, Nd500MicrocodeServicer servicer)
        {
            _cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));
            _mem = mem ?? throw new ArgumentNullException(nameof(mem));
            _servicer = servicer ?? throw new ArgumentNullException(nameof(servicer));
            cpu.MonitorCallSink = this;
            servicer.ProcessHost = this;

            // THE MICROCODE OWNS THE STOP'S EXIT AND EVERY RESTART (ND5000UC rung 10, 2026-09-09).
            // The seam only stands in for CALL_MON..CALL_MON9 (argument marshalling + the stop
            // record); the CPU then continues at LOCK_QUE -> CALL_END9 and the microcode answers,
            // rings, saves the context and idles. Its 3START/3MONCO/3TRACO/3WMONCO are left in the
            // mailbox for the IDLE poll, so nothing here parks and nothing here needs to un-park.
            // Measured reason in CpuND5000UC.NativeMonitorCallExit's remarks (run672).
            cpu.NativeMonitorCallExit = true;
            servicer.MicrocodeOwnsProcessActivations = true;
        }

        /// <summary>
        /// A segment-31 CALL (SINTRAN MON call) executed on the microword CPU. Reads the
        /// parameter VALUES at the operand addresses - the ND-500 passes ADDRESSES, and the
        /// MOCALL record carries both arrays - and hands the stop to the servicer.
        /// </summary>
        /// <param name="monNumber">MON call number.</param>
        /// <param name="argCount">Parameter count.</param>
        /// <param name="argAddresses">Effective addresses of the parameters.</param>
        /// <param name="returnAddress">Resume point (the L register; the microcode does P := L).</param>
        /// <returns><c>true</c> when the servicer took the stop and the CPU should park.</returns>
        public bool OnMonitorCall(ushort monNumber, uint argCount, uint[] argAddresses, uint returnAddress)
        {
            Calls++;

            if (argCount > 16)
            {
                argCount = 16;   // the microcode's slot limit [V CALL_MON argc check]
            }

            uint[] values = new uint[argCount];
            for (uint k = 0; k < argCount; k++)
            {
                uint addr = argAddresses != null && k < argAddresses.Length ? argAddresses[k] : 0;
                // Address 0 = unused slot: record 0 rather than faulting on it. The arg EA is a PROCESS
                // VIRTUAL data address (e.g. seg-1 0x08023D6C on the swapper) - it MUST be translated
                // through the process's DATA capability before touching the shared DeviceRAM, exactly as
                // the microcode reads each arg via SC2 := mem[SPEC,DACR] (translated). Reading it raw
                // indexed DeviceRAM out of bounds -> the Mpc 0o646 IndexOutOfRange. [MON-arg xlate 2026-08-20]
                values[k] = addr != 0 && _cpu.TryTranslateProcessData(addr, isWrite: false, out uint physRead)
                    ? _mem.Read(physRead, 4)
                    : 0;
            }

            if (MonCallLog.Count < MonCallLogMax)
            {
                StringBuilder sb = new StringBuilder();
                string name = MonName(monNumber);
                sb.Append($"MON {Convert.ToString(monNumber, 8)}B{(name.Length != 0 ? " " + name : "")}"
                    + $" argc={argCount} ret=0x{returnAddress:X8}");
                for (uint k = 0; k < argCount; k++)
                {
                    uint addr = argAddresses != null && k < argAddresses.Length ? argAddresses[k] : 0;
                    sb.Append($" | [{k}] @0x{addr:X8}=0x{values[k]:X8}");
                }
                // THE SEAM'S ENTRY STATE (2026-09-09). The native exit pushes CALL_END9 onto the
                // 4-deep microcode stack before entering LOCK_QUE; a seam reached with the stack
                // already three deep loses Stack4 and the flow ends in the DUMMY_1 return
                // trampoline (run673: start-swapper parked at Mpc 0o105). Print what the stack
                // held at every seam so depth is measured, not guessed.
                sb.Append($" | seam Mpc=0o{Convert.ToString(_cpu.State.Mpc, 8)}"
                    + $" stack=[0o{Convert.ToString(_cpu.State.Stack1, 8)},0o{Convert.ToString(_cpu.State.Stack2, 8)},"
                    + $"0o{Convert.ToString(_cpu.State.Stack3, 8)},0o{Convert.ToString(_cpu.State.Stack4, 8)}]"
                    + $" srf11=0x{_cpu.Regs.Srf[9]:X8} nativeExit={_cpu.NativeMonitorCallExit}");
                MonCallLog.Add(sb.ToString());
            }

            // ANSWER-IN-PLACE TARGET [2026-08-20]: in the microword lane the microcode's IDLE poll claims
            // the swapper's start message itself, so the servicer's ProcessChain never recorded it and its
            // ActiveProcessMessageAddress is 0 - AnswerMonitorCallStop would decline ("no active process
            // message"). The microcode answers its OWN message, whose address it keeps in srf[ADR_MESS]
            // (=0o2000). Point the servicer at that exact message (view offset -> host mailbox byte address)
            // so the MOCALL answer + N5STA:=ANSWER + doorbell land on the cell SINTRAN is waiting on.
            uint msgView = _cpu.ActiveMessageView;
            if (msgView != 0)
            {
                _servicer.SetActiveProcessMessageFromView(msgView);
            }

            // The servicer's contract takes a non-null address array; a MON call with no
            // parameters legitimately arrives with none, so normalise rather than fault.
            uint[] addresses = argAddresses ?? Array.Empty<uint>();
            // Record only when the CPU finishes the stop in the microcode (NativeMonitorCallExit);
            // the full in-place answer only for the legacy park path.
            bool taken = _cpu.NativeMonitorCallExit
                ? _servicer.WriteMonitorCallStopRecord(returnAddress, monNumber, argCount, addresses, values)
                : _servicer.AnswerMonitorCallStop(returnAddress, monNumber, argCount, addresses, values);
            if (!taken && MonCallLog.Count < MonCallLogMax)
            {
                MonCallLog.Add("  servicer DECLINED the stop (no active process message)");
            }

            // RUNG 19 (2026-09-10, env-gated proof knob): on a real MON stop the microcode leaves via
            // CALL_MON -> SET_IDLE, which marks "no current process" (SRF11 = Srf[9] gets its sign bit
            // set), so the IDLE ACTIVATE test (0o24724-25 COND,MSGN INVSEQ, which CALLs CNTXTSAVE only
            // when SRF11 is NON-negative) SKIPS the save and the next start loads SINTRAN's fresh block.
            // The seam parks WITHOUT that exit, so at the run step Srf[9] stays 0x1/0x2 (loaded), the
            // IDLE CNTXTSAVE clobbers SINTRAN's entry P with the stale parked P, the process restarts
            // stale, SINTRAN sees nothing and watchdog-polls 3RMICV (run=STALL). Setting the sign bit
            // here mirrors SET_IDLE. Env-gated OFF by default so the working start-swapper/place-domain
            // parks are untouched until a side-by-side run proves this clears run=STALL without regressing
            // them (same rollout pattern as RETROCORE_ND5000_START_NOPROC at the 3START unpark).
            if (taken && Environment.GetEnvironmentVariable("RETROCORE_ND5000_MONSTOP_NOPROC") == "1")
            {
                uint beforeSrf = _cpu.Regs.Srf[9];
                _cpu.Regs.Srf[9] = beforeSrf | 0x80000000u;
                if (MonCallLog.Count < MonCallLogMax)
                    MonCallLog.Add($"  MON-stop SET_IDLE: SRF11 (Srf[9]) 0x{beforeSrf:X8} -> 0x{_cpu.Regs.Srf[9]:X8} (sign = no current process) so IDLE ACTIVATE skips CNTXTSAVE and the restart keeps SINTRAN's block");
            }
            return taken;
        }

        /// <summary>
        /// Base of the microcode's MICFU dispatch table, <c>MSG_00</c>. CARVED from
        /// MICRO-5800-B30: the slot for MICFU <c>n</c> is at <c>MsgDispatchBase + n</c> and
        /// contains nothing but a jump to that function's handler.
        /// </summary>
        /// <remarks>
        /// Verified slot-by-slot against the label file:
        /// 0o15246 (22B) -> MSG_STARTP0 0o15660, 0o15247 (23B) -> MSG_START 0o15671,
        /// 0o15250 (24B) -> 0o15676, 0o15251 (25B) -> MSG_START 0o15671 (3TRACO shares the
        /// start path), 0o15252 (26B) -> 0o15703. 0o15224 + 0o22 = 0o15246 confirms the index.
        /// </remarks>
        public const int MsgDispatchBase = 0x1A94;   // = 6804 decimal = octal 015224

        /// <summary>
        /// Microcode IDLE poll entry (octal 024670) - the mailbox walk that claims a WAITING
        /// message and dispatches it through <c>MSG_00</c>.
        /// </summary>
        public const int IdleAddress = 0x29B8;   // octal 024670

        /// <summary>
        /// Hands a start-class MICFU to the microcode by releasing it into its own IDLE poll,
        /// which claims the still-WAITING message and dispatches it.
        /// </summary>
        /// <param name="msgByteAddress">The activation message byte address.</param>
        /// <param name="micfu">The raw MICFU code.</param>
        /// <returns><c>true</c> - the start is taken, so the servicer leaves the message WAITING
        /// and the process's next stop answers it.</returns>
        /// <remarks>
        /// <para><b>Why the poll and not the dispatch table directly</b></para>
        /// The carve (see <c>MsgDispatchCarveTests</c>) established that <c>MSG_00</c> at
        /// 0o15224 is indexed by MICFU, that MSG_START 0o15671 reaches NEWCNTXT 0o14660 and
        /// CNTXTLOAD 0o14742, and that the pre-dispatch words address the message through
        /// <c>AA=5</c> = <c>EA1</c>. From that it LOOKED as though setting EA1 and jumping to
        /// <c>MSG_00 + micfu</c> would be a sufficient entry.
        /// <para>
        /// MEASURED 2026-07-26: it is NOT. Entering that way runs, but CNTXTLOAD installs
        /// P = 0 and the CPU dies on "Opcode 0 at P=00000000". So the claim does strictly more
        /// than set EA1 - CNTXTLOAD takes the context address from DPA, and the DPA the
        /// prologue needs is not established by EA1 alone. Recorded here so the shortcut is not
        /// retried; the carved addresses above are all still correct, it is only the
        /// "EA1 is sufficient" inference that was wrong.
        /// </para>
        /// <para>
        /// Releasing into the IDLE poll is both correct and cheap: the servicer explicitly does
        /// NOT answer a start it hands off ("message stays WAITING, answer at stop"), so the
        /// message is still there for the microcode to claim, and this is the same entry the
        /// swapper bring-up diagnostic has been driving all along.
        /// </para>
        /// <para>
        /// <paramref name="micfu"/> is not used to pick an entry point for the same reason - the
        /// microcode reads it back out of the message itself.
        /// </para>
        /// </remarks>
        public bool OnStartProcess(uint msgByteAddress, ushort micfu)
        {
            // The ND500 (non-SAMSON) start has no context block; the servicer supplies a
            // register image instead, which the microword CPU has no path for. Decline rather
            // than start something half-configured.
            return false;
        }

        /// <summary>
        /// SAMSON start: releases the CPU into the microcode's own IDLE poll so the microcode
        /// performs the message claim, the dispatch and the context load itself.
        /// </summary>
        /// <param name="msgByteAddress">The activation message byte address.</param>
        /// <param name="micfu">
        /// The raw MICFU code (23B 3START or 25B 3TRACO). Not used to select an entry point -
        /// the microcode reads it back out of the message.
        /// </param>
        /// <param name="ctxNd500ByteAddress">
        /// The servicer's computed context-block address. Not used - the microcode's own
        /// GET_CNTXT arithmetic (B30 @0o13370) derives it from the message's X5CPU field, and
        /// feeding it ours would substitute the servicer's model for the hardware's.
        /// </param>
        /// <returns><c>true</c> - the start is taken, so the servicer leaves the message WAITING
        /// and the process's next stop answers it.</returns>
        /// <remarks>
        /// <para><b>Why the poll, and not the carved dispatch slot</b></para>
        /// The carve (see <c>MsgDispatchCarveTests</c>) establishes that <c>MSG_00</c> at
        /// 0o15224 is indexed by MICFU, that MSG_START 0o15671 reaches NEWCNTXT 0o14660 and
        /// CNTXTLOAD 0o14742, and that the pre-dispatch words address the message through
        /// <c>AA=5</c> = EA1. From that it looked as though jumping straight to
        /// <c>MSG_00 + micfu</c> with EA1 set would be a sufficient entry. It is NOT, and the
        /// two attempts are recorded here so neither is retried:
        /// <list type="number">
        /// <item><description>
        /// EA1 alone: CNTXTLOAD installs P = 0 and the CPU dies on
        /// "Opcode 0 at P=00000000".
        /// </description></item>
        /// <item><description>
        /// EA1 + DPA = context address: no better. The microword trace shows why - NEWCNTXT
        /// 0o14661 compares SRF[15] against SRF[9] (A_OP 159 / 153) and, both being zero on a
        /// cold entry, takes the "context already current" branch to 0o14662 -> NEWCNTXT2
        /// 0o14665, SKIPPING CNTXTLOAD entirely. Those SRF cells are established by the claim
        /// code, so entering past the claim cannot be made correct by supplying registers
        /// piecemeal.
        /// </description></item>
        /// </list>
        /// </para>
        /// <para><b>What the poll needs</b></para>
        /// Only that the message is claimable. The servicer sets <c>N5STA = 2</c> (WAITING,
        /// "in process") when it takes the message off the chain, and the microcode's IDLE poll
        /// only picks up a message at <c>N5STA = 1</c> - so without restoring it the CPU spins
        /// at 0o24710 forever. Restoring 1 reproduces the state that existed moments earlier and
        /// is consistent with the servicer's own contract for a delegated start ("message stays
        /// WAITING, answer at stop"); it performs no further processing on it.
        /// </para>
        /// <para>
        /// The carved addresses remain correct and are still asserted - it is only the
        /// "enter past the claim" inference that was wrong.
        /// </para>
        /// </remarks>
        public bool OnStartProcessND5000(uint msgByteAddress, ushort micfu, uint ctxNd500ByteAddress)
        {
            // Hand the message BACK to the pre-claim state so the microcode can claim it itself.
            // The servicer set N5STA = 2 (WAITING, "in process") when it took the message off the
            // chain, but it then declares the start delegated - "message stays WAITING, answer at
            // stop" - and performs no further processing. For the microword lane the claim is the
            // microcode's job, and its IDLE poll only picks up a message at N5STA = 1. Restoring
            // 1 reproduces the state that existed a moment earlier; it does not invent one.
            //
            // START FINGERPRINT (2026-09-08). MEASURED on the octobus ladder (run627 macro MON
            // trail vs run616 microword bridge log): after the explicit START-SWAPPER the macro
            // round's swapper makes a FRESH first call (FUNCV=0, SWPINFO=0 - its init ran); the
            // microword round's swapper does not (SWPINFO still 0x8E30, status already 2067B).
            // THIS is the microword round's 3START path, and it loads no context block: it unparks
            // the microcode at IDLE with the PARKED registers still in place and leaves the
            // context load to the microcode's own message walk. Log what the block holds and
            // where the CPU is at this instant, so "the microcode CNTXTLOADed the entry P" and
            // "the swapper resumed at its MON return with stale state" are told apart by data.
            if (MonCallLog.Count < MonCallLogMax)
            {
                uint bp = ctxNd500ByteAddress != 0 ? _mem.Read(ctxNd500ByteAddress + 0x00, 4) : 0;
                uint bl = ctxNd500ByteAddress != 0 ? _mem.Read(ctxNd500ByteAddress + 0x04, 4) : 0;
                uint bb = ctxNd500ByteAddress != 0 ? _mem.Read(ctxNd500ByteAddress + 0x08, 4) : 0;
                uint br = ctxNd500ByteAddress != 0 ? _mem.Read(ctxNd500ByteAddress + 0x0C, 4) : 0;
                MonCallLog.Add(
                    $"  3START taken (C# stand-in): msg=0x{msgByteAddress:X8} micfu={Convert.ToString(micfu, 8)}B"
                    + $" ctx=0x{ctxNd500ByteAddress:X8} block[P=0x{bp:X8} L=0x{bl:X8} B=0x{bb:X8} R=0x{br:X8}]"
                    + $" cpu-before[P=0x{_cpu.Regs.P:X8} L=0x{_cpu.Regs.L:X8} B=0x{_cpu.Regs.B:X8}"
                    + $" Mpc=0o{Convert.ToString(_cpu.State.Mpc, 8)} stopped={_cpu.State.Stopped}]"
                    + " -> unpark at IDLE, no context load here");
            }
            // THE CLOBBER, and the switch that stops it (2026-09-08). The B30 IDLE loop
            // (0o24724-25: `SC12 := SRF11; COND,MSGN INVSEQ=1 -> CALL CNTXTSAVE`) saves the
            // current process's registers into its context block BEFORE MSG_START's NEWCNTXT/
            // CNTXTLOAD, whenever SRF11 (Srf[0x40B]) says a process is loaded. On the real machine
            // a MON stop leaves through CALL_MON -> SET_IDLE, which marks "no current process", so
            // the next 3START loads the block SINTRAN just filled (P = the swapper entry 0x08000004,
            // run629 macro fingerprint). Our seam parks WITHOUT that exit, so SRF11 still says
            // "loaded": the IDLE saves the PARKED P (0x08008255) over SINTRAN's entry P, CNTXTLOAD
            // loads it back, and the swapper resumes mid-loop with a stale work order - measured:
            // its next call carries SWPINFO=0x8E30 and status 2067B instead of the macro round's
            // fresh FUNCV=0/SWPINFO=0. Every passing unit start (MailboxStartTests etc.) sets
            // Srf[0x40B] = 0xFFFFFFFF for exactly this reason.
            //
            // Env-gated for ONE build to serve two runs side by side: the proof run (switch off,
            // block-P watch shows the clobber and its Mpc) and the verification run (switch on).
            // RETROCORE_ND5000_START_NOPROC=1 -> mark "no current process" before the unpark.
            // WHICH CELL, MEASURED (run634 microword trace armed at this instant): the IDLE
            // ACTIVATE test is `0o24724 SC12 := SRF11; 0o24725 COND,MSGN INVSEQ -> CALL CNTXTSAVE`.
            // `A,SRF11` (mnemonic code 153, the table is OCTAL: SRF7, SRF10, SRF11...) resolves in
            // OperandRouter to the DIRECT cell `Srf[153-144] = Srf[9]` - NOT 0x409 and NOT the
            // 0x40B every unit start pokes (that is the RFA-indirect mailbox comm block 0o2013).
            // With the earlier 0x40B write the trace read SRF11 = 1 at 0o24724 and saved anyway.
            // The microcode's own "not loaded" marker, read back at NEWCNTXT after the switch
            // ran, is 0x80000001 = the SIGN BIT over the process number (SRF17 = X5CPU+1), so set
            // exactly that: keep the number, set the sign. 0o24725's MSGN then skips the save and
            // NEWCNTXT (0o14661, TYP,HW compare) takes its load-only branch to CNTXTLOAD.
            // DEFAULT ON since run635 verified it (2026-09-08): with the sign bit on Srf[9] the
            // trace shows 0o24725 skipping CNTXTSAVE, no parked-P write over the block, CNTXTLOAD
            // reading SINTRAN's entry 0x08000004, and the swapper's first MON 377B after
            // START-SWAPPER fresh (FUNCV=0 SWPINFO=0) exactly like the macro round; "Illegal
            // physical segment" 8 -> 0. RETROCORE_ND5000_START_NOPROC=0 restores the old behaviour.
            if (Environment.GetEnvironmentVariable("RETROCORE_ND5000_START_NOPROC") != "0")
            {
                uint before = _cpu.Regs.Srf[9];
                _cpu.Regs.Srf[9] = before | 0x80000000u;
                if (MonCallLog.Count < MonCallLogMax)
                    MonCallLog.Add($"  3START: SRF11 (direct Srf[9]) 0x{before:X8} -> 0x{_cpu.Regs.Srf[9]:X8} (sign = no current process) so ACTIVATE skips CNTXTSAVE and NEWCNTXT/CNTXTLOAD loads SINTRAN's block");
            }
            // ADDRESS VIEW (2026-09-08, run667): msgByteAddress is the servicer's MACHINE byte
            // address (0x00428E30 in the log line above); _mem is the ND-500 view, where the same
            // message is at 0x8E30 = machine - Nd500AddressBase (exactly the conversion the X5ACT
            // re-ring below does). Written unconverted, this restore landed on a stray cell 4 MB
            // into ND-500 memory and N5STA stayed at the servicer's 2 (WAITING): the microcode's
            // queue walk after `run`'s 3START read 2 at MSG_LINK1, skipped the message as already
            // claimed, and went back to IDLE - process 1 was never loaded.
            uint msgNd500 = msgByteAddress >= _servicer.Host.Nd500AddressBase
                ? msgByteAddress - _servicer.Host.Nd500AddressBase
                : msgByteAddress;
            uint staNd500 = msgNd500 + (uint)(N5MessageOffsets.N5STA * 2);
            uint staBefore = _mem.Read(staNd500, 2);
            _mem.Write(staNd500, 2, (uint)N5MessageStatus.ToNd500);
            if (MonCallLog.Count < MonCallLogMax)
                MonCallLog.Add($"  3START: N5STA @nd500 0x{staNd500:X8} 0x{staBefore:X4} -> 0x{(uint)N5MessageStatus.ToNd500:X4} (handed back to the pre-claim state for the microcode's own claim)");
            // THE DOORBELL (2026-09-08, run632 microword trace armed at this instant): after the
            // unpark the B30 IDLE loop spun 2476 times through IDLE_1 -> 0o24713/24714 (DPA := ext
            // block + X5ACT) -> 0o24720 (COND,MZRO) and never fell through to ACTIVATE, because the
            // cell it polls, X5ACT (ext block + 0x0A), had already been CONSUMED and re-armed by the
            // C# DrainDoorbells walk that brought us here. Resetting N5STA above makes the message
            // claimable; it does not ring the bell the microcode is listening for. On the real
            // machine the CPU sits in IDLE polling X5ACT itself, so SINTRAN's single X5ACT:=0 is
            // seen by the microcode. Until the seam's MON exit is made faithful (park -> IDLE
            // instead of Stopped=1), ring it here on the microcode's behalf.
            // DEFAULT ON since run633/635 verified it: the message is picked up at once and the
            // post-start ladder no longer stalls. RETROCORE_ND5000_START_RING=0 restores the old
            // behaviour (the microcode then waits for SINTRAN's next doorbell, minutes later).
            if (Environment.GetEnvironmentVariable("RETROCORE_ND5000_START_RING") != "0")
            {
                uint extNd500 = _servicer.Host.CpuExtensionBlockBase - _servicer.Host.Nd500AddressBase;
                uint x5act = extNd500 + 0x0Au;
                uint before = _mem.Read(x5act, 2);
                _mem.Write(x5act, 2, 0u);
                if (MonCallLog.Count < MonCallLogMax)
                    MonCallLog.Add($"  3START: X5ACT @nd500 0x{x5act:X8} 0x{before:X4} -> 0x0000 (re-rung for the microcode's IDLE poll)");
                    // X5SEM, the mailbox header semaphore that the microcode's ACTIVATE -> LOCK_QUE
                    // test-and-sets (header word 0; header = ext block - SAMSON_CPU*256 with
                    // SAMSON_CPU = 1 on this bed). run663/664 (2026-09-08): after `run`'s 3START
                    // every LOCK_COM1 attempt read 0xFFFF (held). Record its value at this instant
                    // so a held semaphore is dated to the unpark, not inferred from a later trace.
                    uint x5sem = extNd500 - 0x100u;
                    MonCallLog.Add($"  3START: X5SEM @nd500 0x{x5sem:X8} = 0x{_mem.Read(x5sem, 2):X4} at the unpark (0 = free, 0xFFFF = SINTRAN SLOCK / C# take, 0xFF00 = microcode)");
            }
            _cpu.State.Stopped = 0;
            _cpu.State.Mpc = (ushort)IdleAddress;
            return true;
        }

        /// <summary>
        /// 24B 3MONCO: apply SINTRAN's answer to the parked process - write-back pairs into
        /// process memory, FUNCV into X1, KFLIP into K - and flag the resume.
        /// </summary>
        /// <param name="msgByteAddress">The activation message address.</param>
        /// <param name="funcv">FUNCV value, delivered in X1.</param>
        /// <param name="kFlag">KFLIP value, delivered in the K flag.</param>
        /// <param name="writeBackAddresses">Addresses to write back into process memory.</param>
        /// <param name="writeBackValues">Values matching <paramref name="writeBackAddresses"/>.</param>
        /// <returns><c>true</c> when the parked CPU was armed to resume.</returns>
        /// <summary>
        /// Reads a run of bytes out of the running process's DATA space, through its MMU.
        /// </summary>
        /// <param name="logicalAddress">ND-500 data-space logical address of the first byte.</param>
        /// <param name="destination">Buffer to fill; must hold at least <paramref name="count"/> bytes.</param>
        /// <param name="count">Number of bytes to read.</param>
        /// <returns>True only if EVERY byte translated and was read.</returns>
        /// <remarks>
        /// <para><b>Why this had to exist on THIS bridge too</b></para>
        /// <see cref="INd500ProcessHost.TryReadDataBytes"/> is a default interface method that
        /// returns <c>false</c>, and only the classic 3022 bridge overrode it. So on the octobus
        /// lane the servicer's inline-buffer copy for MON 504B/511B/512B silently did nothing:
        /// the guard <c>if (ProcessHost.TryReadDataBytes(...))</c> was simply never true.
        /// <para>
        /// The consequence is the one the servicer's own comment predicts. SINTRAN never sends
        /// 3RMED (MICFU 10B) - a whole-run tally shows it absent - so it takes the INLINE arm,
        /// reads the message at ABUFA and prints whatever happened to be there. MEASURED here on
        /// 2026-09-03: cpu-stat issued 21 correct 504B calls (device 1, count 0x13 = exactly the
        /// 19 characters of "CPU number       : ", buffer bytes 0x43505520 = "CPU ") and the
        /// console printed structured garbage, because our engine plays the microcode's role on
        /// this lane and filling ABUFA is therefore our obligation.
        /// </para>
        /// <para><b>Per byte, deliberately</b></para>
        /// Same discipline as the classic bridge: a buffer is an arbitrary byte range that may
        /// straddle a page, so translating once for the whole range works until it does not. The
        /// translation used is the one this bridge ALREADY relies on to read monitor-call argument
        /// values - it is what produced the correct "CPU " in the log line above - so the read
        /// path is not a new mechanism, only a new caller.
        /// </para>
        /// </remarks>
        public bool TryReadDataBytes(uint logicalAddress, byte[] destination, int count)
        {
            if (destination == null || count <= 0 || count > destination.Length) return false;
            for (int i = 0; i < count; i++)
            {
                uint va = logicalAddress + (uint)i;
                if (!_cpu.TryTranslateProcessData(va, isWrite: false, out uint physical))
                {
                    // A PARTIAL BUFFER IS WORSE THAN NONE. The microcode copies all or nothing
                    // (010716/010717 skip the copy entirely on a zero or oversize count), and a
                    // half-filled ABUFA would print correct text followed by whatever was already
                    // in the message - which reads as a subtler bug than an empty one.
                    return false;
                }
                destination[i] = (byte)(_mem.Read(physical, 1) & 0xFF);
            }
            return true;
        }

        public bool OnMonitorCallRestart(uint msgByteAddress, uint funcv, bool kFlag,
            uint[] writeBackAddresses, uint[] writeBackValues)
        {
            if (_cpu.State.Stopped == 0)
            {
                return false;   // not parked: a crashed/running CPU must not silently "resume"
            }
            ApplyWriteBack(writeBackAddresses, writeBackValues);
            _cpu.Regs.Wrf[0] = funcv;      // FUNCV -> X1 [V 015721 D,X1]
            _cpu.Regs.K = kFlag ? 1 : 0;   // KFLIP -> K  [V 015727/015731]
            Restarts++;
            MonitorCallRestarts++;   // 24B answer came back over the octobus - see MonPathReport
            RestartPending = true;
            return true;
        }

        /// <summary>
        /// 26B 3WMONCO: the 24B restart plus the decoded block copy. ORDER MATTERS - the
        /// microcode runs the write-back at 015706 and the copy at 015707, so on an overlap the
        /// COPY value survives. That order is preserved here.
        /// </summary>
        /// <param name="msgByteAddress">The activation message address.</param>
        /// <param name="funcv">FUNCV value, delivered in X1.</param>
        /// <param name="kFlag">KFLIP value, delivered in the K flag.</param>
        /// <param name="writeBackAddresses">Addresses to write back into process memory.</param>
        /// <param name="writeBackValues">Values matching <paramref name="writeBackAddresses"/>.</param>
        /// <param name="copyDestAddress">Destination of the decoded block copy.</param>
        /// <param name="copyData">Bytes to copy, or <c>null</c> for none.</param>
        /// <returns><c>true</c> when the parked CPU was armed to resume.</returns>
        public bool OnWaitMonitorCallRestart(uint msgByteAddress, uint funcv, bool kFlag,
            uint[] writeBackAddresses, uint[] writeBackValues,
            uint copyDestAddress, byte[] copyData)
        {
            if (_cpu.State.Stopped == 0)
            {
                return false;
            }
            ApplyWriteBack(writeBackAddresses, writeBackValues);
            _cpu.Regs.Wrf[0] = funcv;
            _cpu.Regs.K = kFlag ? 1 : 0;
            if (copyData != null && copyDestAddress != 0)
            {
                for (int i = 0; i < copyData.Length; i++)
                {
                    _mem.Write(copyDestAddress + (uint)i, 1, copyData[i]);
                }
            }
            Restarts++;
            WaitMonitorCallRestarts++;  // 26B answer came back over the octobus - see MonPathReport
            RestartPending = true;
            return true;
        }

        /// <summary>
        /// The MSG_CONMC write-back loop: plain 32-bit writes at the mask-selected parameter
        /// addresses. Address 0 means "slot unused" and is skipped.
        /// </summary>
        /// <param name="addresses">Write-back addresses.</param>
        /// <param name="values">Write-back values.</param>
        private void ApplyWriteBack(uint[] addresses, uint[] values)
        {
            if (MonCallLog.Count < MonCallLogMax)
            {
                if (addresses == null || values == null)
                {
                    MonCallLog.Add("  RESTART write-back: NONE (addresses or values null)");
                }
                else
                {
                    StringBuilder sb = new StringBuilder("  RESTART write-back:");
                    int m = addresses.Length < values.Length ? addresses.Length : values.Length;
                    for (int k = 0; k < m; k++)
                    {
                        sb.Append($" @0x{addresses[k]:X8}:=0x{values[k]:X8}");
                    }
                    if (m == 0)
                    {
                        sb.Append(" (empty)");
                    }
                    // RUNG 2 (2026-09-08): stamp the fn-30B range-guard bound on every restart line,
                    // read through the process mapping - the twin of the macro bridge's stamp, so the
                    // value at the restart delivering fn 30B compares. CORRECTED the same day: the
                    // worker reads `h wconv $1000224124` = octal offset 0o224124 = 0x12854, so the
                    // bound is the HALFWORD at 0x08012854 (run642/643 stamped 0x08022124, a wrong
                    // conversion, which read 0 on both rounds and proved nothing).
                    if (_cpu.TryTranslateForInspection(0x08012854u, isInstruction: false, out uint boundPa))
                    {
                        sb.Append($" | id-bound.hw[0x08012854]=0x{_mem.Read(boundPa, 2):X4}@pa0x{boundPa:X6}");
                    }
                    else
                    {
                        sb.Append(" | id-bound.hw[0x08012854]=(untranslatable)");
                    }
                    MonCallLog.Add(sb.ToString());
                }
            }
            if (addresses == null || values == null)
            {
                return;
            }
            int n = addresses.Length < values.Length ? addresses.Length : values.Length;
            // LANDING RECORD (2026-09-08). The log line above prints the INTENDED write-back; a slot
            // whose translation faults is skipped below, silently, and the log still shows it as
            // written. That is an instrument lie: a skipped FN := fn leaves FN at 0 (the swapper's own
            // `stz` after the previous copy), so the swapper copies 0 into DISP and dispatches index
            // 0 - the shape of the 0x437 answer measured in run616 (store L = the idx-0 arm). Record
            // per slot where the write landed, or that it was skipped and why.
            StringBuilder landed = MonCallLog.Count < MonCallLogMax ? new StringBuilder("  RESTART landed:") : null;
            for (int k = 0; k < n; k++)
            {
                // Same as the arg VALUE read in OnMonitorCall: the write-back address is a PROCESS
                // VIRTUAL data EA that must be translated through the DATA capability before touching the
                // shared DeviceRAM (the microcode's 3MONCO write-back writes through the DAC). A raw write
                // would index out of bounds exactly like the arg read did. Skip a slot whose address is
                // unused (0) or whose translation faults. [MON-arg xlate 2026-08-20]
                if (addresses[k] == 0)
                {
                    continue;
                }
                if (_cpu.TryTranslateProcessData(addresses[k], isWrite: true, out uint physWrite))
                {
                    _mem.Write(physWrite, 4, values[k]);
                    landed?.Append($" @0x{addresses[k]:X8}->pa0x{physWrite:X6}");
                }
                else
                {
                    // Say WHICH gate refused it: if the same address translates as a READ, the
                    // data capability's write-permit bit (DC_WRP, MmsUnit.Translate) is what
                    // refused the write - the cell is mapped, we just declined to write it.
                    string why = _cpu.TryTranslateProcessData(addresses[k], isWrite: false, out uint physRead)
                        ? $"WRITE-PERMIT denied, reads at pa0x{physRead:X6}"
                        : "unmapped for read too";
                    landed?.Append($" @0x{addresses[k]:X8}->SKIPPED({why})");
                }
            }
            if (landed != null && n > 0)
            {
                MonCallLog.Add(landed.ToString());
            }
        }
    }
}
