// CpuND500.MonTrace.cs
//
// MON-CALL / MESSAGE / SHARED-MEMORY MONITOR for the FORWARDED lane [Ronny 2026-09-13].
//
// Ronny's instruction, verbatim intent: "monitor MON calls and messages and shared memory
// read and write during MON calls." The CONVERT-DOM NO-SUCH-PAGE fault is NOT a CPU fault -
// both CPU lanes (functional CpuND500 and the microcode oracle CpuND500UC) behave identically.
// The fault is in the ND-100 <-> ND-500 communication, or the swapper acting on a wrong
// message: seg9/psn14's descriptor STATE nibble is left unstamped by the connect worker, so
// the swapper's grow-gate correctly DECLINES the grow. To see WHY the message is wrong we watch
// the actual MON-call traffic:
//
//   1. THE MESSAGE OUT: at every forwarded MON call (segment 31, MonitorCallSink attached), log
//      the MON number and every argument as an (address, value) pair. For MON 377B (N5SWAP) the
//      arguments carry the selector (LALLOPAGE=4, SWPFA=fatal, ...) and the parameter block, so
//      this is exactly the swapper message the ND-500 hands the ND-100. Diff a WORKING connect's
//      MON message against the FAILING psn14 one - the differing field is the bad message.
//
//   2. SHARED-MEMORY READ/WRITE DURING THE CALL: while a forwarded MON call is the current call
//      (from its dispatch until the next MON dispatch, which spans the ND-500's read-back of the
//      answer), tag the ND-500-side physical reads and writes so the answer the ND-500 reads back
//      is visible alongside the message it sent.
//
// This is a READ-ONLY tracer, env-gated on ND500_MONTRACE so it is completely inert for every
// other test and session (RULE: instruments are read-only tracers). It NEVER changes behaviour.

using System.Collections.Generic;
using System.Text;

namespace RetroCore.CPU.ND500
{
    public partial class CpuND500
    {
        // Presence of the env var arms the monitor (any value). Read once.
        private readonly bool _monTrace =
            System.Environment.GetEnvironmentVariable("ND500_MONTRACE") != null;

        // The forwarded MON number currently in flight (0 = none). Set at dispatch, replaced at
        // the next dispatch. Reads/writes while this is non-zero are tagged to this call.
        private int _monActive;

        // Ring-capped log so a whole boot cannot blow memory; the interesting calls are the
        // convert-connect ones, well within this cap for a single convert run.
        private const int MonTraceMax = 4000;
        private readonly List<string> _monTraceLog = new List<string>();

        /// <summary>Log one forwarded MON call and its full argument message, then make it the
        /// current call so subsequent shared-memory accesses are tagged to it. Called at the
        /// segment-31 forwarded dispatch, BEFORE the sink is asked to take the call.</summary>
        internal void MonTraceNoteCall(int monNumber)
        {
            if (!_monTrace) return;

            // Close the previous call's window and open this one.
            _monActive = monNumber;

            if (_monTraceLog.Count >= MonTraceMax) return;

            var sb = new StringBuilder();
            sb.Append($"MONCALL {monNumber} (0{System.Convert.ToString(monNumber, 8)}B) ");
            sb.Append($"@clk{Nd500EventClock.Peek()} P=0x{regs.PC:X8} ");
            sb.Append($"CED=0x{regs.CED:X8} args={PendingCallArgCount}: [");

            uint n = PendingCallArgCount;
            if (n > (uint)PendingCallArgAddresses.Length) n = (uint)PendingCallArgAddresses.Length;
            for (uint i = 0; i < n; i++)
            {
                if (i > 0) sb.Append(", ");
                uint a = PendingCallArgAddresses[i];
                // Read the argument VALUE the same way the CPU does (virtual read), so this is the
                // exact cell the swapper/SINTRAN sees - not an independent translation.
                uint v;
                try { v = ReadVirtualMemory32(a); }
                catch { sb.Append($"0x{a:X8}=?"); continue; }
                sb.Append($"0x{a:X8}=0x{v:X8}");
            }
            sb.Append(']');
            _monTraceLog.Add(sb.ToString());
        }

        /// <summary>Tag one ND-500-side physical read/write to shared memory while a forwarded MON
        /// call is in flight. Cheap no-op when disarmed or when no call is active (the common case),
        /// so it is safe to call from the hot physical read/write paths.</summary>
        internal void MonTraceNoteMem(bool write, uint physicalAddress, uint value, int width)
        {
            if (!_monTrace || _monActive == 0) return;
            if (_monTraceLog.Count >= MonTraceMax) return;
            _monTraceLog.Add(
                $"  during MON{_monActive} [{(write ? "wr" : "rd")}{width}] "
                + $"phys 0x{physicalAddress:X8} {(write ? ":=" : "==")} 0x{value:X8} "
                + $"@clk{Nd500EventClock.Peek()} P=0x{regs.PC:X8}");
        }

        /// <summary>The whole MON-call/message/shared-memory trail, or a "not armed / nothing"
        /// line. Dump this from a test TearDown to diff a working connect against the failing one.</summary>
        public string MonTraceReport()
        {
            if (!_monTrace) return "MONTRACE: not armed (set ND500_MONTRACE to enable)";
            if (_monTraceLog.Count == 0) return "MONTRACE: armed but no forwarded MON calls seen";

            var sb = new StringBuilder();
            sb.Append($"MONTRACE: {_monTraceLog.Count} lines (cap {MonTraceMax})");
            for (int i = 0; i < _monTraceLog.Count; i++)
            {
                sb.Append('\n');
                sb.Append(_monTraceLog[i]);
            }
            return sb.ToString();
        }
    }
}
