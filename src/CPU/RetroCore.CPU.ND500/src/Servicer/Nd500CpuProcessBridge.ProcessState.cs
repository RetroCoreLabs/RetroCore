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
    // What is kept for each process while another one is on the CPU.
    public sealed partial class Nd500CpuProcessBridge
    {
        /// <summary>Remember whose context the CPU now holds (call after any load).</summary>
        /// <remarks>
        /// Mirrored into the servicer, which needs it to answer a trap on the FAULTING PROCESS'S
        /// own message when its single ActiveProcessMessageAddress has already been cleared. The
        /// bridge is the only thing that knows which context is loaded, so it is the only thing
        /// that can tell the servicer.
        /// </remarks>
        internal void NoteLoadedProcess(ushort x5cpu)
        {
            // A START in this slot is a new program: the previous program's trap-enable snapshot
            // must not come back. With no snapshot the live values stay, as they always did.
            {
                TravelState t = Travel;
                lock (t.Lock)
                {
                    if (x5cpu + 1 < t.TrapEnables.Length)
                        t.TrapEnables[x5cpu + 1] = null;
                }
            }
            SwapPendingCallState(OwnedLoadedProcess(), x5cpu);
            // This is the START path: a process loaded from its block begins with no CALL in
            // flight, whatever the slot's previous program left behind.
            cpu.PendingCallReturnAddress = 0;
            cpu.PendingCallArgCount = 0;
            cpu.PendingCallAnchor = 0;
            _loadedX5Cpu = x5cpu;
            servicer.TrapProcessX5Cpu = x5cpu;
        }

        // THE CALL/ENTRY INTERLOCK IS PER PROCESS, AND THE CONTEXT BLOCK DOES NOT CARRY IT.
        //
        // CpuND500 keeps "a CALL is in flight" in four host-side fields (PendingCallReturnAddress,
        // PendingCallArgCount, PendingCallArgAddresses, PendingCallAnchor). A process that
        // page-faults on its callee's entry fetch parks with them LIVE (Call.cs aborts after
        // setting them). When another process is then loaded, ITS next page fault is redirected
        // to the first one's anchor (CpuND500.Trap.cs, the PendingCallAnchor rule) and it restarts
        // at the other program's CALL site. One user never sees this; two do. Found by the
        // 2026-09-19 two-process audit. Slot = X5CPU + 1, like the write-back tables.
        //
        // AND IT TRAVELS WITH THE PROCESS, NOT WITH THE CPU.
        //
        // SINTRAN queues the message of a process that is not bound to a CPU on the active CPU
        // with the shortest execution queue (RP-P2-N500.NPL 127404-127447). The swapper is not
        // bound: when CPU 1 is busy its next restart goes to CPU 2. MEASURED 12-OCT-2026, four
        // CPUs, four users started 5 s apart: station 071B took the swapper's 3MONCO
        // ("CONTEXT SWITCH X5CPU=2 -> 0") while station 070B still held the swapper as its
        // loaded process. Each bridge kept these tables for itself, and each trusted "the
        // process I have loaded is the one the message names, nothing to do" - so station 070B
        // later resumed the swapper from registers that were one or more stops old. The users
        // then hung, or got "Illegal physical segment".
        //
        // So the tables are one set per shared memory, and so is the record of which bridge
        // executed each process last (TravelState.Owner). A bridge that is not the last one to
        // have executed its loaded process holds a stale copy: it reloads from the context
        // block and from these tables, and it never saves that copy anywhere.
        private sealed class TravelState
        {
            public readonly object Lock = new object();
            public Nd500CpuProcessBridge[] Owner = new Nd500CpuProcessBridge[8];
            public uint[] PendingCallReturn = new uint[8];
            public uint[] PendingCallArgCount = new uint[8];
            public uint[] PendingCallAnchor = new uint[8];
            public uint[] PendingCallDomain = new uint[8];
            public uint[] PendingCallOldL = new uint[8];
            public uint[][] PendingCallArgs = new uint[8][];
            public uint[][] TrapEnables = new uint[8][];

            public void EnsureSlots(int need)
            {
                if (need <= PendingCallReturn.Length) return;
                int size = PendingCallReturn.Length;
                while (size < need) size *= 2;
                System.Array.Resize(ref Owner, size);
                System.Array.Resize(ref PendingCallReturn, size);
                System.Array.Resize(ref PendingCallArgCount, size);
                System.Array.Resize(ref PendingCallAnchor, size);
                System.Array.Resize(ref PendingCallDomain, size);
                System.Array.Resize(ref PendingCallOldL, size);
                System.Array.Resize(ref PendingCallArgs, size);
                System.Array.Resize(ref TrapEnables, size);
            }
        }

        /// <summary>One <see cref="TravelState"/> per shared memory, found by the memory object.</summary>
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, TravelState> s_travelByMemory
            = new System.Runtime.CompilerServices.ConditionalWeakTable<object, TravelState>();

        private TravelState _travel;
        private object _travelMemory;

        /// <summary>
        /// The tables for the memory this CPU is on. A CPU with no shared memory has a set of its
        /// own, which is what every bridge had before. Looked up again if the memory changed.
        /// </summary>
        private TravelState Travel
        {
            get
            {
                object memory = cpu.SharedMemoryIdentity;
                if (_travel == null || !ReferenceEquals(memory, _travelMemory))
                {
                    _travelMemory = memory;
                    _travel = memory == null ? new TravelState() : s_travelByMemory.GetValue(memory, _ => new TravelState());
                }
                return _travel;
            }
        }

        /// <summary>
        /// True when this bridge is the last one to have executed <paramref name="x5cpu"/>, or
        /// nobody has yet. False means another CPU has executed it since, and what this CPU
        /// holds of it is out of date.
        /// </summary>
        private bool OwnsProcess(int x5cpu)
        {
            if (x5cpu < 0) return true;
            TravelState t = Travel;
            lock (t.Lock)
            {
                if (x5cpu + 1 >= t.Owner.Length) return true;
                Nd500CpuProcessBridge owner = t.Owner[x5cpu + 1];
                return owner == null || ReferenceEquals(owner, this);
            }
        }

        /// <summary>The loaded process if this bridge may save it, else -1 (nothing loaded, or a stale copy).</summary>
        private int OwnedLoadedProcess() => OwnsProcess(_loadedX5Cpu) ? _loadedX5Cpu : -1;

        /// <summary>How many times this CPU found its loaded process had run on another CPU and reloaded it.</summary>
        public int StaleReloads { get; private set; }

        /// <summary>
        /// The "from" half of <see cref="SwapPendingCallState"/> alone: what the context block
        /// does not carry of the process that just stopped goes into the shared tables, so the
        /// CPU that gets its next message - which may be another one - finds it there.
        /// </summary>
        private void SaveTravelState(int x5cpu)
        {
            if (x5cpu >= 0)
                SwapPendingCallState(x5cpu, int.MinValue, saveOnly: true);
        }

        private void SwapPendingCallState(int fromX5Cpu, int toX5Cpu, bool saveOnly = false)
        {
            if (fromX5Cpu == toX5Cpu)
                return;
            TravelState travel = Travel;
            lock (travel.Lock)
            {
                travel.EnsureSlots((fromX5Cpu > toX5Cpu ? fromX5Cpu : toX5Cpu) + 2);
                SwapPendingCallStateLocked(travel, fromX5Cpu, toX5Cpu, saveOnly);
            }
        }

        private void SwapPendingCallStateLocked(TravelState travel, int fromX5Cpu, int toX5Cpu, bool saveOnly)
        {
            uint[] _pendingCallReturnByProcess = travel.PendingCallReturn;
            uint[] _pendingCallArgCountByProcess = travel.PendingCallArgCount;
            uint[] _pendingCallAnchorByProcess = travel.PendingCallAnchor;
            uint[][] _pendingCallArgsByProcess = travel.PendingCallArgs;
            uint[][] _trapEnablesByProcess = travel.TrapEnables;

            // THE TRAP-ENABLE REGISTERS TRAVEL THE SAME WAY. OTE1/2, CTE1/2, MTE1/2 and TEMM1/2
            // are not in the slots SaveProcessContextBlock writes, and the load deliberately does
            // not refill them from the PCB (that reset a running program's own `ote1:=` to
            // SINTRAN's static zeros - CpuND500.ProcessControl.cs, standoff 283). So they LEAKED
            // from one process into the next: InvokeTrapHandler zeroes OTE, and a process parked
            // inside its handler left OTE = 0 for whoever ran next. A process seen for the first
            // time has no snapshot and keeps the live values, which is what always happened.
            // (On the ND-500 they are in the process block and travel with it: CpuND500.ProcessTrapWords.cs.)
            if (fromX5Cpu >= 0 && !cpu.TrapEnablesAreInProcessBlock)
            {
                uint[] te = _trapEnablesByProcess[fromX5Cpu + 1];
                if (te == null)
                    _trapEnablesByProcess[fromX5Cpu + 1] = te = new uint[8];
                te[0] = cpu.regs.OTE1; te[1] = cpu.regs.OTE2;
                te[2] = cpu.regs.CTE1; te[3] = cpu.regs.CTE2;
                te[4] = cpu.regs.MTE1; te[5] = cpu.regs.MTE2;
                te[6] = cpu.regs.TEMM1; te[7] = cpu.regs.TEMM2;
            }
            if (!saveOnly && !cpu.TrapEnablesAreInProcessBlock)
            {
                uint[] te = toX5Cpu >= 0 ? _trapEnablesByProcess[toX5Cpu + 1] : null;
                if (te != null)
                {
                    cpu.regs.OTE1 = te[0]; cpu.regs.OTE2 = te[1];
                    cpu.regs.CTE1 = te[2]; cpu.regs.CTE2 = te[3];
                    cpu.regs.MTE1 = te[4]; cpu.regs.MTE2 = te[5];
                    cpu.regs.TEMM1 = te[6]; cpu.regs.TEMM2 = te[7];
                }
            }

            if (fromX5Cpu >= 0)
            {
                int s = fromX5Cpu + 1;
                uint argc = cpu.PendingCallArgCount;
                _pendingCallArgCountByProcess[s] = argc;
                _pendingCallAnchorByProcess[s] = cpu.PendingCallAnchor;
                _pendingCallReturnByProcess[s] = cpu.PendingCallReturnAddress;
                travel.PendingCallDomain[s] = cpu.PendingCallDomain;
                travel.PendingCallOldL[s] = cpu.PendingCallOldL;
                uint[] live = cpu.PendingCallArgAddresses;
                int n = live == null ? 0 : (argc < (uint)live.Length ? (int)argc : live.Length);
                uint[] kept = _pendingCallArgsByProcess[s];
                if (kept == null || kept.Length < n)
                    _pendingCallArgsByProcess[s] = kept = new uint[n < 16 ? 16 : n];
                for (int i = 0; i < n; i++)
                    kept[i] = live[i];
            }

            if (!saveOnly)
            {
                int d = toX5Cpu + 1;
                uint argc = _pendingCallArgCountByProcess[d];
                uint[] kept = _pendingCallArgsByProcess[d];
                uint[] live = cpu.PendingCallArgAddresses;
                for (int i = 0; kept != null && live != null && i < argc && i < kept.Length && i < live.Length; i++)
                    live[i] = kept[i];
                // Return address FIRST: its setter clears the anchor when given zero.
                cpu.PendingCallReturnAddress = _pendingCallReturnByProcess[d];
                cpu.PendingCallArgCount = argc;
                cpu.PendingCallAnchor = _pendingCallAnchorByProcess[d];
                cpu.PendingCallDomain = travel.PendingCallDomain[d];
                cpu.PendingCallOldL = travel.PendingCallOldL[d];
            }
        }

        /// <summary>
        /// CNTXTSAVE-ON-STOP. Write the live registers into the RUNNING process's own context
        /// block whenever it parks - a monitor-call stop or a trap stop.
        ///
        /// The switch at 011473B saves the outgoing process, which covers a process that is
        /// switched away from. It does NOT cover one that parked earlier and is switched back
        /// IN later: its block still holds whatever was last written there, which for the
        /// swapper is its original entry P from the very first start. Measured on cpu-stat -
        /// after the domain page-faults, a 3MONCO restart for the swapper switched to a block
        /// still holding P=0x08000004 (the swapper's ENTRY), so the swapper restarted from
        /// scratch instead of resuming its page-fault service. SINTRAN then saw nothing come
        /// back and fell into polling 3RMICV on the timeout block at 0x00424130.
        ///
        /// This is the gap the R2-6 note in OnStartProcessND5000 names ("more faithful than a
        /// reload until the save path lands") and calls R2-5. Saving at the park keeps every
        /// block current, so a later load resumes where the process actually was.
        /// </summary>
        /// <param name="why">Why the process parked - goes in the diagnostic line.</param>
        /// <param name="retryFaultingInstruction">
        /// True for a park on a RETRYABLE fault (page fault, protect violation): the process must
        /// resume ON the instruction that failed, so P1 - not regs.PC - is what goes in the context
        /// block's P slot. See SaveProcessContextBlock's overrideP for the measurement; in short,
        /// saving regs.PC made CPU-STAT skip the CALL at its own entry point, which left B=0 and
        /// turned into a bogus segment-0 protect violation two instructions later.
        /// False for a MON-call park, which resumes AFTER the CALLG and must keep regs.PC.
        /// </param>
        private void SaveLoadedProcessContextOnStop(string why, bool retryFaultingInstruction = false)
        {
            if (_loadedX5Cpu < 0)
            {
                // A SKIPPED SAVE MUST NOT BE SILENT.
                //
                // Measured, standoff 255/256: the first MON 377B arrives with _loadedX5Cpu = -1,
                // so this returns without saving and the CALLG return address 0x08008255 is lost.
                // The restart's CONTEXT SWITCH then loads P from the process context block, which
                // still holds the ENTRY POINT 0x08000004 - so the swapper re-runs its own
                // initialisation, zeroes SWPINFO at 0x080081B8, asks the identical MON 377B again,
                // and can never make progress.
                //
                // The bug is not here - this guard is correct, you cannot save a context you do
                // not know you hold. The bug is that nothing told the bridge process 0 was loaded.
                // But an invisible skip is what let it hide, so it gets a line.
                NoteMonCall($"  CONTEXT SAVE SKIPPED - no loaded process (_loadedX5Cpu=-1), "
                    + $"regs.PC=0x{cpu.regs.PC:X8} IS BEING DISCARDED ({why})");
                return;
            }
            // P1 is only meaningful when a trap actually latched it; fall back to regs.PC rather
            // than write a zero P, which would restart the process at address 0.
            uint? overrideP = retryFaultingInstruction && cpu.Registers.P1 != 0
                ? cpu.Registers.P1
                : (uint?)null;
            cpu.SaveProcessContextBlock(servicer.GetProcessContextAddress((ushort)_loadedX5Cpu), overrideP);
            // The program's own trap enables into its domain information table, where SINTRAN's
            // swapper reads bit 29 (PRT) after a page fault - see StoreOwnTrapEnablesInDIT.
            cpu.StoreOwnTrapEnablesInDIT();
            SaveTravelState(_loadedX5Cpu);   // the next message for it may go to another CPU
            NoteMonCall($"  CONTEXT SAVE X5CPU={_loadedX5Cpu} P=0x{overrideP ?? cpu.regs.PC:X8} "
                + $"(regs.PC=0x{cpu.regs.PC:X8} P1=0x{cpu.Registers.P1:X8} retry={retryFaultingInstruction}) ({why})");
        }

        /// <summary>
        /// THE CONTEXT SWITCH - microcode 011473B, on the prologue that 3START, 3TRACO, 3MONCO
        /// and 3WMONCO all enter (010207B/010210B):
        ///
        ///   011473  is AM#10 == AM#22 ?    loaded process vs wanted process
        ///   011474  if same -> POPRET      save AND load both skipped
        ///           else CALL 010330B      SAVE  to AM#10 &lt;&lt; 8
        ///   011477  CALL 010337B           LOAD from AM#22 &lt;&lt; 8
        ///   011500  AM#10 := AM#22
        ///
        /// So a monitor-call restart naming a DIFFERENT process switches context exactly like a
        /// start does. Without it, resuming such a restart runs whichever registers happen to be
        /// loaded: measured on cpu-stat, the domain page-faults and parks, SINTRAN sends a
        /// 3MONCO for the SWAPPER, and the domain re-executes from its own faulting PC.
        ///
        /// Returns false when the wanted process has no usable context block, so the caller can
        /// decline rather than resume something arbitrary.
        /// </summary>
        private bool SwitchToProcessIfNeeded(ushort wantedX5Cpu)
        {
            // What this CPU holds is only good if no other CPU has executed that process since
            // (see TravelState). A stale copy is reloaded when it is the wanted process, and is
            // never saved: the block and the tables already hold the newer state.
            int ownedLoaded = OwnedLoadedProcess();
            bool stale = _loadedX5Cpu >= 0 && ownedLoaded < 0;
            if (_loadedX5Cpu == wantedX5Cpu && !stale)
                return true; // 011474B true side: nothing to do

            if (stale)
            {
                StaleReloads++;
                string staleLine = $"{HostThreadName()}: X5CPU={_loadedX5Cpu} has executed on another CPU since this one "
                    + $"held it - its copy here is dropped, X5CPU={wantedX5Cpu} is loaded from its block (#{StaleReloads})";
                NoteMonCall("  " + staleLine);
                if (StaleReloads <= 8)
                    RetroCore.Common.Logger.Dbg("[ND-5000] " + staleLine);
            }
            if (ownedLoaded >= 0)
            {
                cpu.SaveProcessContextBlock(servicer.GetProcessContextAddress((ushort)ownedLoaded));
                // Before the load below re-declares the table base for the wanted process.
                cpu.StoreOwnTrapEnablesInDIT();
            }
            // (Loaded, and left stopped: every caller lets the CPU run when it is done.)
            if (!cpu.StartProcessFromContextBlock(servicer.GetProcessContextAddress(wantedX5Cpu), run: false))
            {
                NoteMonCall($"  CONTEXT SWITCH FAILED - X5CPU={_loadedX5Cpu} -> {wantedX5Cpu}, "
                    + "wanted block has no P");
                return false;
            }
            // Log the WHOLE identity of the context, not just P. MEASURED on LED-FORTRAN: a fault
            // arrived carrying the SWAPPER's registers (B=0x08024278 R=0x08024300) while its
            // capability came from the DOMAIN's process segment (PS=10, CED=0). Either that mix is
            // real and expected, or a switch is moving some state and not the rest - and P alone
            // cannot tell those apart. PS is the one that selects the capability table, so it is
            // the field that decides which domain's segments the running code can see.
            NoteMonCall($"  CONTEXT SWITCH X5CPU={_loadedX5Cpu} -> {wantedX5Cpu} "
                + $"(P=0x{cpu.regs.PC:X8} PS={cpu.Registers.PS} CED={cpu.Registers.CED} "
                + $"B=0x{cpu.regs.B:X8} R=0x{cpu.regs.R:X8} DITBASE=0x{cpu.regs.DITBASE:X8})");
            SwapPendingCallState(ownedLoaded, wantedX5Cpu);
            _loadedX5Cpu = wantedX5Cpu;
            servicer.TrapProcessX5Cpu = wantedX5Cpu; // keep the servicer's view in step - see NoteLoadedProcess
            return true;
        }

        /// <summary>See <see cref="INd500ProcessHost.TryLoadNamedProcess"/>.</summary>
        public bool TryLoadNamedProcess(ushort processNumber)
        {
            if (_loadedX5Cpu < 0 || (_loadedX5Cpu == processNumber && OwnsProcess(processNumber)))
                return true;
            if ((cpu.StopMode & StopMode.WAIT) == 0)
            {
                // The CPU thread is executing the other process; its registers cannot be swapped
                // from this thread. Say so loudly - the copy that follows uses the wrong mapping.
                NoteMonCall($"  NAMED-PROCESS COPY: message names X5CPU={processNumber} while X5CPU={_loadedX5Cpu} "
                    + "is RUNNING - cannot switch, the copy goes through the running process's mapping");
                return false;
            }
            // LOADED FOR ITS ADDRESS MAPPING ONLY - IT MUST NOT EXECUTE.
            //
            // The context load arms the CPU (StartProcessFromContextBlock ends with
            // stopMode = NONE, which is right for a start or a restart). Here the process is
            // parked, waiting for the answer to its monitor call, and SINTRAN only wants to
            // read or write its memory (DMEMRD/DMEMWR, which do NEWCNTXT first, 015336). Left
            // armed, the run thread executed it from its saved P with no answer applied.
            // MEASURED 12-OCT-2026: "CONTEXT SWITCH X5CPU=0 -> 1" with no RESTART after it,
            // then "MSG-RESCUE MON 144B: ActiveProcessMessageAddress was 0" 2256 instructions
            // later, and SINTRAN's "Fatal internal system error". It needs a second process
            // to happen, because with one user the loaded process is the named one.
            // (The load itself no longer arms the CPU, run: false. The stop mode
            // is still put back: it may hold more than WAIT.)
            StopMode parkedAs = cpu.StopMode;
            bool loaded = SwitchToProcessIfNeeded(processNumber);
            cpu.SetStopMode(parkedAs);
            return loaded;
        }

        /// <summary>See <see cref="INd500ProcessHost.IsLoadedProcess"/>.</summary>
        public bool IsLoadedProcess(ushort processNumber)
            => _loadedX5Cpu < 0 || (_loadedX5Cpu == processNumber && OwnsProcess(processNumber));
    }
}
