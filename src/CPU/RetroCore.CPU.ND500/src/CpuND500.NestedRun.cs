//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    public partial class CpuND500
    {
        /// <summary>
        /// A snapshot of everything a NESTED program run would otherwise destroy.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Mirrors nd500x's nd500_mmu_state_save/_restore plus
        /// nd500_segment_alloc_state_save/_restore and the shell's RAM + CPU backup, which
        /// together make a nested 317B UECOM run transparent to its caller.
        /// </para>
        /// <para>
        /// Saving guest RAM and the CPU registers is NOT enough on its own. The physical segment
        /// table and the 256 per-domain capability tables live OUTSIDE guest RAM as C# objects, so
        /// a RAM snapshot does not cover them - and a nested DOM load overwrites PST entries and
        /// capabilities the CALLER's domain still references. Measured on the C side: in
        /// CAT-CAT5-B's domain, VA 0x08022B8C mapped to PA 0x00042B8C before the nested child and
        /// to PA 0x00052B8C (zeros) after, so heap variables, the THA vector and LL/HL all read as
        /// zero, producing a double stack-overflow whose second raise landed on a handler-context
        /// THA with no entry 27.
        /// </para>
        /// </remarks>
        public sealed class NestedRunState
        {
            /// <summary>Deep copy of the per-domain capability tables.</summary>
            internal ProcessControlBlock[] Pcb;

            /// <summary>Copy of the emulator-built physical segment table.</summary>
            /// <remarks>
            /// Only meaningful when PSTP == 0. With PSTP set the MMU reads SINTRAN's REAL PST out
            /// of guest memory, which the RAM snapshot already covers.
            /// </remarks>
            internal PhysicalSegmentTableEntry[] Pst;

            /// <summary>Physical page allocator free list.</summary>
            internal List<uint> FreePageFrames;

            /// <summary>Next page frame the allocator would hand out.</summary>
            internal uint NextFreePFN;

            /// <summary>Which domains are allocated.</summary>
            internal bool[] DomainsInUse;

            /// <summary>Guest physical memory.</summary>
            internal byte[] Memory;

            /// <summary>Size of the captured memory image, in bytes.</summary>
            internal uint MemorySize;

            /// <summary>The caller's stop mode. It was part of the register set in the old code; here it is on the CPU class, so it is kept beside the registers.</summary>
            internal RetroCore.CPU.Base.StopMode StopMode;

            /// <summary>The caller's CPU registers.</summary>
            /// <remarks>
            /// A shallow copy is right here: every field that matters is a value type. The
            /// fetched-instruction reference is deliberately not restored - the CPU re-fetches
            /// from the restored PC.
            /// </remarks>
            internal Registers Registers;
        }

        /// <summary>
        /// Capture the state a nested program run must not disturb.
        /// </summary>
        /// <returns>A snapshot to hand back to <see cref="RestoreStateAfterNestedRun"/>.</returns>
        /// <remarks>
        /// Deliberately NOT cheap - it copies the whole physical memory image. That is acceptable
        /// because a nested run happens once per 317B UECOM call, never in a hot path, and the
        /// alternative (guessing which pages the child will touch) is exactly the sort of
        /// cleverness that produced the crash this exists to prevent.
        /// </remarks>
        public NestedRunState SaveStateForNestedRun()
        {
            var state = new NestedRunState();

            // Per-domain capability tables: a DEEP copy, since each PCB owns two arrays.
            state.Pcb = new ProcessControlBlock[MAXDOM];
            for (int i = 0; i < MAXDOM; i++)
            {
                state.Pcb[i] = ClonePcb(PCBTable[i]);
            }

            // Emulator-built PST (a struct array, so a plain clone is a full copy).
            if (PST != null)
            {
                state.Pst = (PhysicalSegmentTableEntry[])PST.Clone();
            }

            // Physical page allocator.
            state.FreePageFrames = new List<uint>(freePageFrames);
            state.NextFreePFN = nextFreePFN;
            state.DomainsInUse = (bool[])domainsInUse.Clone();

            // CPU registers. A shallow copy: the fields that matter are value types, and the
            // fetched-instruction reference is irrelevant because the CPU re-fetches from the
            // restored PC.
            state.Registers = (Registers)regs.MemberwiseCloneForNestedRun();
            state.StopMode = StopMode;

            // Guest physical memory.
            state.MemorySize = totalPhysicalMemorySize;
            state.Memory = new byte[state.MemorySize];
            for (uint a = 0; a < state.MemorySize; a++)
            {
                state.Memory[a] = Bus.ReadMemory(a);
            }

            Logger.Log($"ND-500: nested-run state saved ({state.MemorySize / 1024}KB RAM, {MAXDOM} PCBs, {state.FreePageFrames.Count} free pages)", Logger.LogLevel.Debug);

            return state;
        }

        /// <summary>
        /// Put back everything <see cref="SaveStateForNestedRun"/> captured.
        /// </summary>
        /// <param name="state">The snapshot; ignored when null.</param>
        public void RestoreStateAfterNestedRun(NestedRunState state)
        {
            if (state == null) return;

            for (int i = 0; i < MAXDOM; i++)
            {
                PCBTable[i] = state.Pcb[i];
            }

            if (state.Pst != null && PST != null)
            {
                for (int i = 0; i < PST.Length && i < state.Pst.Length; i++)
                {
                    PST[i] = state.Pst[i];
                }
            }

            freePageFrames.Clear();
            for (int i = 0; i < state.FreePageFrames.Count; i++)
            {
                freePageFrames.Add(state.FreePageFrames[i]);
            }
            nextFreePFN = state.NextFreePFN;

            for (int i = 0; i < domainsInUse.Length && i < state.DomainsInUse.Length; i++)
            {
                domainsInUse[i] = state.DomainsInUse[i];
            }

            for (uint a = 0; a < state.MemorySize; a++)
            {
                Bus.WriteMemory(a, state.Memory[a]);
            }

            if (state.Registers != null)
            {
                regs.RestoreFromNestedRun(state.Registers);
                SetStopMode(state.StopMode);
            }

            Logger.Log($"ND-500: nested-run state restored ({state.MemorySize / 1024}KB RAM)", Logger.LogLevel.Debug);
        }

        /// <summary>Deep-copy one process control block.</summary>
        /// <param name="source">PCB to copy; a null yields a fresh empty PCB.</param>
        /// <returns>An independent copy.</returns>
        private static ProcessControlBlock ClonePcb(ProcessControlBlock source)
        {
            var copy = new ProcessControlBlock();
            if (source == null) return copy;

            // The two capability arrays are what a nested DOM load overwrites, so they must be
            // copied rather than shared.
            for (int i = 0; i < MAXSEG; i++)
            {
                copy.ProgramCapabilities[i] = source.ProgramCapabilities[i];
                copy.DataCapabilities[i] = source.DataCapabilities[i];
            }

            copy.CallingDomain = source.CallingDomain;
            copy.AlternativeDomain = source.AlternativeDomain;
            copy.CallingP = source.CallingP;
            copy.CallingB = source.CallingB;

            copy.TrappedDomain = source.TrappedDomain;
            copy.TrapAlternativeDomain = source.TrapAlternativeDomain;
            copy.StatusRegister = source.StatusRegister;

            copy.OwnTrapEnable = source.OwnTrapEnable;
            copy.ChildTrapEnable = source.ChildTrapEnable;
            copy.MotherTrapEnable = source.MotherTrapEnable;
            copy.TrapEnableModMask = source.TrapEnableModMask;

            copy.TrapHandlerAddress = source.TrapHandlerAddress;
            copy.MotherDomain = source.MotherDomain;
            copy.InsideTrapHandler = source.InsideTrapHandler;
            copy.TopOfStack = source.TopOfStack;
            copy.LowerLimit = source.LowerLimit;
            copy.HigherLimit = source.HigherLimit;
            copy.PrivilegedInstructionsAllowed = source.PrivilegedInstructionsAllowed;

            copy.CurrentAlternativeDomain = source.CurrentAlternativeDomain;
            copy.CurrentExecutingDomain = source.CurrentExecutingDomain;

            copy.SavedOTE1 = source.SavedOTE1;
            copy.SavedOTE2 = source.SavedOTE2;
            copy.KeptST1 = source.KeptST1;
            copy.KeptST2 = source.KeptST2;

            copy.SavedContext = source.SavedContext;   // treated as immutable for the snapshot
            copy.HandlingDomain = source.HandlingDomain;
            copy.OriginalDomain = source.OriginalDomain;

            copy.PendingTrapNumber = source.PendingTrapNumber;
            copy.PendingTrapBit = source.PendingTrapBit;
            copy.TrappingPC = source.TrappingPC;
            copy.ResumePC = source.ResumePC;

            return copy;
        }
    }
}
