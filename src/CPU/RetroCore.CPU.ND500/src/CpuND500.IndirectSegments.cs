//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
#if SINTRAN_EMULATION
using RetroCore.CPU.ND500.Sintran;
#endif

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// Indirect Segment Handling for ND-500 CPU
    /// Implements cross-domain calls via indirect segment capabilities
    /// Reference: ND500_PCB_MMU_COMPLETE_REFERENCE.md lines 324-531
    /// </summary>
    public partial class CpuND500
    {
        #region Capability Format Constants

        // Note: DC_WRP, DC_PAC, DC_SHS, PC_OMC, etc. are defined in CpuND500.MMU.cs
        // We only define additional constants specific to indirect segment handling here

        // Direct Segment (bit 15 = 0)
        private const ushort PC_PSN_MASK = 0x1FFF;      // Physical Segment Number (13 bits)

        // Indirect Segment (bit 15 = 1)
        private const ushort PC_INDIRECT = 0x8000;      // Indirect segment flag (bit 15)
        private const ushort PC_DOM_MASK = 0x1FE0;      // Domain Number (bits 13-5, 9 bits)
        private const int PC_DOM_SHIFT = 5;
        private const ushort PC_SEG_MASK = 0x001F;      // Segment Number (bits 4-0, 5 bits)

        #endregion

        #region Indirect Segment Resolution

        /// <summary>
        /// Check if a capability is indirect (bit 15 = 1)
        /// </summary>
        /// <param name="capability">16-bit capability value</param>
        /// <returns>True if indirect segment</returns>
        private bool IsIndirectCapability(ushort capability)
        {
            return (capability & PC_INDIRECT) != 0;
        }

        /// <summary>
        /// Check if an indirect capability has PC_OMC flag set (Other Machine)
        /// Used for ND-100/ND-500 communication via segment 31
        /// Reference: ND500_PCB_MMU_COMPLETE_REFERENCE.md lines 419-531
        /// </summary>
        /// <param name="capability">16-bit indirect capability</param>
        /// <returns>True if PC_OMC flag is set</returns>
        private bool IsOtherMachineCapability(ushort capability)
        {
            return (capability & 0x4000) != 0;  // PC_OMC bit 14 (defined in MMU.cs)
        }

        /// <summary>
        /// Resolve indirect segment capability to target domain and segment
        /// Reference: ND500_PCB_MMU_COMPLETE_REFERENCE.md lines 324-415
        /// </summary>
        /// <param name="capability">16-bit indirect capability</param>
        /// <param name="targetDomain">Output: target domain number (0-511)</param>
        /// <param name="targetSegment">Output: target segment number (0-31)</param>
        /// <param name="isOtherMachine">Output: true if PC_OMC flag set</param>
        private void ResolveIndirectCapability(ushort capability, out uint targetDomain, out uint targetSegment, out bool isOtherMachine)
        {
            // Extract domain number (bits 13-5)
            targetDomain = (uint)((capability & PC_DOM_MASK) >> PC_DOM_SHIFT);

            // Extract segment number (bits 4-0)
            targetSegment = (uint)(capability & PC_SEG_MASK);

            // Check PC_OMC flag (bit 14)
            isOtherMachine = IsOtherMachineCapability(capability);
        }

        /// <summary>
        /// Read Start Address Vector from indirect segment
        /// The Start Address Vector is a table at offset 0 of the target segment
        /// containing entry point addresses for callable routines
        /// Reference: ND500_PCB_MMU_COMPLETE_REFERENCE.md lines 381-403
        /// </summary>
        /// <param name="domain">Target domain number</param>
        /// <param name="segment">Target segment number</param>
        /// <param name="vectorIndex">Index into vector table (from call instruction)</param>
        /// <returns>Entry point address for the routine</returns>
        private uint ReadStartAddressVector(uint domain, uint segment, uint vectorIndex)
        {
            // Save current domain context
            uint savedCAD = regs.CAD;
            uint savedCED = regs.CED;

            try
            {
                // Temporarily switch to target domain for vector table access
                regs.CAD = domain;
                regs.CED = domain;

                // The Start Address Vector lives at segment address zero of the TARGET segment.
                // Word 0 is the vector LENGTH, and routine N is word N+1 - so routine N is at
                // byte offset (N + 1) * 4, not N * 4.
                //
                // ND-05.009.4 (ND-500 Reference Manual), inter-domain call: "they are taken as
                // an index in the start address vector at segment address zero on the new
                // segment. The first word is the length of the vector, which is the number of
                // routines on the segment. If the index is less than this word, the indexed
                // element in the vector contains the address of the routine entry point.
                // Otherwise the call is illegal and causes an instruction sequence error trap
                // condition. The routines on the segment are numbered starting from zero."
                //
                // The 1988 NDIX kernel agrees: its locore ZERO block builds the syscall vector
                // as SAV[0] = 1 (one routine) followed by SAV[1] = _domain_call + 0x08000000.
                // Reading word 0 as the first routine returns the literal count 1 and calls
                // address 1.
                //
                // NOT DONE HERE: the manual's bounds check (index >= length -> instruction
                // sequence error). The C reference does not raise it either, so adding it on
                // one side only would create a new divergence.
                //
                // The entry is also read BIG-ENDIAN, like every other 32-bit quantity on the
                // ND-500. This used to assemble the four bytes little-endian, which is the
                // opposite of ReadVirtualMemory32 and of the sibling pointer read in
                // CpuND500.Fetch.cs, and byte-reversed every entry point it produced.
                uint virtualAddress = (segment << 27) | ((vectorIndex + 1) * 4);

                uint vectorEntry = ReadVirtualMemory32(virtualAddress);

                Logger.Dbg($"Indirect segment: domain {domain}, seg {segment}, vector[{vectorIndex}] = 0x{vectorEntry:X8}", Logger.LogLevel.Machine);

                return vectorEntry;
            }
            finally
            {
                // Restore domain context
                regs.CAD = savedCAD;
                regs.CED = savedCED;
            }
        }

        /// <summary>
        /// Handle indirect segment call
        /// Performs cross-domain call with context save and vector table lookup
        /// Reference: ND500_PCB_MMU_COMPLETE_REFERENCE.md lines 675-900
        /// </summary>
        /// <param name="capability">Indirect segment capability</param>
        /// <param name="vectorIndex">Index into Start Address Vector</param>
        /// <returns>Target address to jump to, or 0 if failed</returns>
        public uint HandleIndirectSegmentCall(ushort capability, uint vectorIndex)
        {
            // Resolve indirect capability
            ResolveIndirectCapability(capability, out uint targetDomain, out uint targetSegment, out bool isOtherMachine);

            Logger.Dbg($"Indirect call: current domain {regs.CAD} → target domain {targetDomain}, segment {targetSegment}, PC_OMC={isOtherMachine}", Logger.LogLevel.Machine);

            // Check for SINTRAN monitor calls (segment 31)
            // Segment 31 (37 octal) is reserved for SINTRAN monitor calls
            if (targetSegment == 31)
            {
                // What the monitor reads and writes for the program is not a data request of the instruction.
                SuspendDataChecks();

                // FORWARDED-vs-EMULATED PATH PROBE for the 412B FSCNT connect [2026-09-12].
                // [FSCNT-ENTRY] (top of the real-SINTRAN MOCALL record builder) never fired on the
                // "forwarded" lane, which contradicts the sink being attached - so record, right at
                // the seg-31 dispatch, which branch the convert's 412B actually takes: the real-
                // SINTRAN SINK (MonitorCallSink) or the C# SintranEmulation layer. If it's
                // EMULATION, real SINTRAN-100 never sees the connect and never sets up seg9's
                // growable index - THAT is the bug, and it's a wiring problem (sink not active for
                // this call), not a file-system one. Device-level log (was a bare Console.WriteLine
                // that filled the console on every editor start).
                if (vectorIndex == 0x10A)
                    Logger.Log($"[412B-PATH] MON 412B FSCNT seg31 -> "
                        + (MonitorCallSink != null ? "SINK (forward to real SINTRAN-100)" : "SintranEmulation (C#)")
                        + $"  CED={regs.CED} PS={regs.PS}", Logger.LogLevel.Device);
                // M1 REAL MON PATH (architecture §3.1 mode policy): when a
                // MonitorCallSink is attached, real SINTRAN on the ND-100
                // services the call through the mailbox (MOCALL stop record in
                // the process's own activation message -> N5STA:=3 -> level 12 /
                // octobus answer frame) and the emulated SINTRAN_EMULATION layer
                // below is DISABLED OUTRIGHT - it must never silently shadow the
                // real path per call.
                if (MonitorCallSink != null)
                {
                    // vectorIndex IS the MON number for segment 31
                    // (EQU 37B9 + n - byte offset directly, no multiplication)
                    ushort realMonNumber = (ushort)vectorIndex;

                    // MON-CALL / MESSAGE MONITOR (ND500_MONTRACE, inert otherwise) [Ronny
                    // 2026-09-13]: log this forwarded call's number + argument (addr=value)
                    // pairs = the message the ND-500 hands the ND-100. This is where the
                    // 100<->500 communication is watched, not the CPU.
                    MonTraceNoteCall(realMonNumber);

                    // PARK BEFORE THE SINK ANSWERS (bus-session R2 review flag
                    // R2-2): the microcode stops the process FIRST, then writes
                    // the stop record. Setting WAIT after the sink returned
                    // opened a race - the answer + level 12 are out before the
                    // park, so a fast 3MONCO restart could arrive, hit the
                    // bridge's "not WAIT-parked" guard, get declined into a
                    // placeholder answer, and hang the process forever.
                    BeginStop();   // and the restart waits until this instruction has ended
                    SetStopMode(StopMode | StopMode.WAIT);

                    if (MonitorCallSink.OnMonitorCall(realMonNumber, PendingCallArgCount, PendingCallArgAddresses, PendingCallReturnAddress))
                    {
                        // Taken to the ND-100: parked until a 3MONCO/3WMONCO
                        // restart resumes us (the restart may ALREADY have
                        // cleared WAIT - that is the race working correctly).
                        // The microcode does P := L before stopping [V
                        // pseudocode 3.8] - returning the CALLG return address
                        // gives the identical resume point.
                        Logger.Dbg($"MON {realMonNumber} (0{Convert.ToString(realMonNumber, 8)}) -> ND-100 via mailbox; CPU parks awaiting restart", Logger.LogLevel.Machine);
                        return PendingCallReturnAddress;
                    }

                    SetStopMode(StopMode & ~StopMode.WAIT); // not taken - undo the park

                    // Sink attached but call NOT taken (no active process
                    // message / bridge shutting down). The emulated layer stays
                    // disabled per the mode policy - halt honestly instead of
                    // guessing an answer.
                    StopCpuWithReason(StopMode.HALT, $"MON {realMonNumber}: sink attached but call not taken (no active process message?)", regs.PC);
                    return PendingCallReturnAddress;
                }
#if SINTRAN_EMULATION
                // NOTE: Pending I/O resume is now handled in ND500Machine.Run() override
                // This ensures proper architectural separation - machine layer handles I/O wait

                // vectorIndex IS the monitor call number for segment 31
                // From assembly analysis: MON number = byte offset directly (no multiplication)
                // e.g., OUTBYTE : EQU 37B9 + 2B results in MON 2 with offset 2
                int monNumber = (int)vectorIndex;

                Logger.Dbg($"SINTRAN MON {monNumber} (0{Convert.ToString(monNumber, 8)}) detected", Logger.LogLevel.Machine);

                try
                {
                    // Execute via SINTRAN emulation layer
                    MonitorCallResult result = SintranEmulation.ExecuteMonitorCall(
                        monNumber,
                        PendingCallArgCount,
                        PendingCallArgAddresses);

                    // Handle pending I/O (MON call yielded waiting for input)
                    if (result.Pending)
                    {
                        // Store return address in pending state for later
                        if (SintranEmulation.HasPendingIO)
                        {
                            SintranEmulation.SetPendingReturnAddress(PendingCallReturnAddress);
                        }

                        // Set WAIT state so Run() exits and ND500Machine.Run() can handle resume
                        // This allows proper architectural separation - machine layer handles I/O wait
                        SetStopMode(StopMode | StopMode.WAIT);
                        Logger.Dbg($"MON {monNumber} pending I/O - set WAIT, return to 0x{PendingCallReturnAddress:X8}", Logger.LogLevel.Machine);

                        // Return the return address (where to resume after I/O completes)
                        return PendingCallReturnAddress;
                    }

                    // Set K flag based on result (K=0 success, K=1 error)
                    regs.ST.K = result.KFlag;

                    // Handle output values if any
                    if (result.OutputValues != null)
                    {
                        int count = result.OutputValues.Length;
                        if (count > PendingCallArgCount) count = (int)PendingCallArgCount;
                        for (int i = 0; i < count; i++)
                        {
                            WriteVirtualMemory32(PendingCallArgAddresses[i], result.OutputValues[i]);
                        }
                    }

                    // Handle halt request (MON 0 - LEAVE)
                    if (result.Halt)
                    {
                        StopCpuWithReason(StopMode.HALT, result.HaltReason ?? "SINTRAN program exit", regs.PC);
                    }

                    // Return to caller - don't jump to entry point, return to PendingCallReturnAddress
                    return PendingCallReturnAddress;
                }
                catch (UndefinedMonitorCallException ex)
                {
                    // Undefined MON call - halt for debugging
                    StopCpuWithReason(StopMode.HALT, ex.Message, regs.PC);
                    return 0;
                }
                catch (NotImplementedMonitorCallException ex)
                {
                    // Not implemented - halt for debugging
                    StopCpuWithReason(StopMode.HALT, ex.Message, regs.PC);
                    return 0;
                }
#else
				Logger.Dbg("Segment 31 call - SINTRAN_EMULATION not enabled", Logger.LogLevel.Machine);
				// Fall through to normal handling when SINTRAN emulation is disabled
#endif
            }

            // Save context in TARGET domain's PCB (done by caller - PerformDomainSwitch)
            // This is critical: context is saved in the TARGET domain, not the source

            // Read Start Address Vector from target segment
            uint entryPoint = ReadStartAddressVector(targetDomain, targetSegment, vectorIndex);

            if (entryPoint == 0)
            {
                Logger.Dbg($"Invalid vector entry at domain {targetDomain}, seg {targetSegment}, index {vectorIndex}", Logger.LogLevel.Machine);
                // Trigger domain change error trap
                TrapIllegalOperand(regs.PC, $"Invalid indirect segment vector entry");
                return 0;
            }

            // Domain switch will be performed by caller
            // Return the entry point address
            return entryPoint;
        }

        /// <summary>
        /// Check if a segment access is indirect and needs special handling
        /// Called from TranslateVirtualAddress before normal PST lookup
        /// </summary>
        /// <param name="segmentNumber">Segment number (0-31)</param>
        /// <param name="isInstruction">True if instruction fetch</param>
        /// <returns>True if indirect segment (requires domain switch)</returns>
        private bool CheckIndirectSegment(uint segmentNumber, bool isInstruction)
        {
            // Only program capabilities (PC[]) can be indirect for instruction fetch
            // Data capabilities (DC[]) are always direct
            if (!isInstruction)
                return false;

            // Get program capability for this segment
            ushort capability = GetProgramCapability(regs.CED, segmentNumber);

            return IsIndirectCapability(capability);
        }

        /// <summary>
        /// Centralized function to check if a call target address is indirect and handle domain switching
        /// This is called by CALL, CALLG, and potentially other instructions that transfer control
        ///
        /// Reference: NDIX_USER_SYSCALL_MECHANISM.md - Complete system call path
        /// </summary>
        /// <param name="targetAddress">Virtual address being called</param>
        /// <param name="resolvedAddress">Output: actual entry point address to jump to</param>
        /// <returns>True if this was an indirect call (domain switching prepared), False if direct call</returns>
        public bool CheckAndHandleIndirectCall(uint targetAddress, out uint resolvedAddress)
        {
            return CheckAndHandleIndirectCall(targetAddress, out resolvedAddress, out _);
        }

        /// <summary>
        /// As <see cref="CheckAndHandleIndirectCall(uint, out uint)"/>, and tells the caller whether
        /// the call failed (a trap was raised, or the MON handler stopped the CPU).
        /// </summary>
        /// <remarks>
        /// The failure is its own output because a resolved address of zero is not a failure: a
        /// direct call to segment 0, offset 0 resolves to 0. Call and CALLG used "resolved == 0" as
        /// the failure signal, so a CALLG to address 0 returned without the entry-point check, and
        /// ND-05.009.4 13.7 ("it *must* refer to an entry point instruction. Otherwise an
        /// instruction-sequence error-trap condition occurs") was never applied to it.
        /// </remarks>
        /// <param name="targetAddress">Virtual address being called</param>
        /// <param name="resolvedAddress">Output: actual entry point address to jump to</param>
        /// <param name="failed">Output: true when the call failed and the caller must stop</param>
        /// <returns>True if this was an indirect call (domain switching prepared), False if direct call</returns>
        public bool CheckAndHandleIndirectCall(uint targetAddress, out uint resolvedAddress, out bool failed)
        {
            failed = false;
            // Extract segment number from address (bits 31-27)
            uint segmentNumber = (targetAddress >> 27) & 0x1F;
            uint offset = targetAddress & 0x07FFFFFF;

            // Check if this is an unloaded linked segment BEFORE capability lookup
            // Linked segments reference external SEG files that must be loaded
            if (IsUnloadedLinkedSegment(regs.CED, segmentNumber, out var linkedInfo))
            {
                // FATAL: Trying to access a linked segment that hasn't been loaded
                string segmentName = !string.IsNullOrEmpty(linkedInfo.ProgramFileName)
                    ? linkedInfo.ProgramFileName
                    : linkedInfo.DataFileName;

                TrapLinkedSegmentNotLoaded(regs.PC, segmentNumber, segmentName);
                resolvedAddress = 0;
                failed = true;
                return false;  // Will never reach here due to exception
            }

            // Get program capability for this segment in current domain
            ushort programCapability = GetProgramCapability(regs.CED, segmentNumber);

            // M1 FIX (validation discrepancy 3a, bus session 2026-07-17): a REAL
            // SINTRAN-loaded process (14B raw copies + 21B register image) never
            // seeds the C#-side PCBTable, so PC_INDIRECT is clear for it and a
            // CALLG into segment 31 (MON 377B etc.) would take the DIRECT path -
            // the MON sink would never fire and the swapper-alive chain breaks.
            // With a sink attached, segment 31 IS the monitor segment by
            // architecture (EQU 37B9 + n), so route it indirect unconditionally
            // via a synthetic seg-31 capability. Safer than seeding PCBTable:
            // the 21B image leaves CED arbitrary and PCBTable[CED] may be null.
            // OPEN [?] for the microcode LLM: does the real CALL microcode read
            // the indirect bit from the memory-resident PCB, or hardwire 37B?
            //
            // SYNC nd500x 5bbaff4 + e1e275d (2026-07-23): a CALLG *into* the
            // segment-31 SINTRAN window is a monitor call by architecture
            // REGARDLESS of what the program capability resolves to, and REGARDLESS
            // of the PC_INDIRECT bit. Two failure modes this closes:
            //   (1) [e1e275d] PC_INDIRECT clear -> the direct-return below would
            //       fall through to entry-point validation and trap "not an entry
            //       point" at the MON 600 fecall (CALLG 0xF8000180). Forcing the
            //       synthetic capability makes it indirect so it reaches MON.
            //   (2) [5bbaff4] PC_INDIRECT set but the capability is OMC/ND-100
            //       (mmusetup points seg 31 at domain0/segment1 + PC_OMC), so
            //       ResolveIndirectCapability would yield targetSegment=1 and the
            //       MON dispatch in HandleIndirectSegmentCall (gated on the
            //       resolved targetSegment==31) would be SKIPPED - the call then
            //       fell into the unimplemented domain-switch branch. Rewriting to
            //       the synthetic domain-0/segment-31 capability forces the resolved
            //       target back to 31 so MON dispatches.
            // Both are gated on a MON handler (MonitorCallSink) being attached,
            // matching RetroCore's "only service MON when a handler is present"
            // policy; the previous "&& PC_INDIRECT == 0" restriction (which only
            // covered case 1) is dropped so case 2 is also covered.
            if (segmentNumber == 31 && MonitorCallSink != null)
            {
                programCapability = (ushort)(PC_INDIRECT | 31); // domain 0, segment 31
            }

            // Check if this is an indirect segment (PC_IND flag = bit 15)
            if ((programCapability & PC_INDIRECT) == 0)
            {
                // DIRECT CALL - No domain switching needed
                resolvedAddress = targetAddress;
                return false;
            }

            // INDIRECT CALL - Domain switching required
            // Calculate vector index from offset
            // For normal indirect segments: each vector entry is 4 bytes, so divide by 4
            // For SINTRAN segment 31: MON number IS the byte offset directly (no division)
            uint vectorIndex;
            if (segmentNumber == 31)
            {
                // SINTRAN MON calls: offset IS the MON number
                // From assembly: OUTBYTE : EQU 37B9 + 2B results in offset 2 for MON 2
                vectorIndex = offset;
            }
            else
            {
                // Normal indirect segments: vector table with 4-byte entries
                vectorIndex = offset / 4;
            }

            Logger.Dbg($"Indirect call detected: segment {segmentNumber}, vector[{vectorIndex}], capability=0x{programCapability:X4}",
                       Logger.LogLevel.Machine);

            // Handle indirect segment call (reads vector table from target domain)
            uint entryPoint = HandleIndirectSegmentCall(programCapability, vectorIndex);

            if (entryPoint == 0)
            {
                // HandleIndirectSegmentCall already triggered trap
                resolvedAddress = 0;
                failed = true;
                return false; // Indicate failure
            }

            // Extract target domain and segment for logging
            uint targetDomain = (uint)((programCapability & PC_DOM_MASK) >> PC_DOM_SHIFT);
            uint targetSegment = (uint)(programCapability & PC_SEG_MASK);

            Logger.Dbg($"Indirect call resolved: domain {regs.CED} → domain {targetDomain}, entry=0x{entryPoint:X8}",
                       Logger.LogLevel.Machine);

            // Return the resolved entry point
            // Domain switch will be performed by ENTM instruction when it executes
            resolvedAddress = entryPoint;
            return true;
        }

        /// <summary>
        /// Get program capability (PC[segment]) for a domain
        /// Reads from PCBTable which is initialized by the loader
        /// </summary>
        /// <param name="domain">Domain number</param>
        /// <param name="segment">Segment number (0-31)</param>
        /// <returns>16-bit capability value</returns>
        public ushort GetProgramCapability(uint domain, uint segment)
        {
            if (PCBTable == null || domain >= MAXDOM || PCBTable[domain] == null || segment >= MAXSEG)
                return 0;

            return PCBTable[domain].ProgramCapabilities[segment];
        }

        /// <summary>
        /// Set program capability (PC[segment]) for a domain
        /// Used by loader and tests to configure segment capabilities
        /// </summary>
        /// <param name="domain">Domain number</param>
        /// <param name="segment">Segment number (0-31)</param>
        /// <param name="capability">16-bit capability value</param>
        public void SetProgramCapability(uint domain, uint segment, ushort capability)
        {
            if (PCBTable == null || domain >= MAXDOM || segment >= MAXSEG)
                return;

            if (PCBTable[domain] == null)
                PCBTable[domain] = new ProcessControlBlock();

            PCBTable[domain].ProgramCapabilities[segment] = capability;
        }

        /// <summary>
        /// Get data capability (DC[segment]) for a domain
        /// Reads from PCBTable which is initialized by the loader
        /// </summary>
        /// <param name="domain">Domain number</param>
        /// <param name="segment">Segment number (0-31)</param>
        /// <returns>16-bit capability value</returns>
        public ushort GetDataCapability(uint domain, uint segment)
        {
            if (PCBTable == null || domain >= MAXDOM || PCBTable[domain] == null || segment >= MAXSEG)
                return 0;

            return PCBTable[domain].DataCapabilities[segment];
        }

        /// <summary>
        /// Set data capability (DC[segment]) for a domain
        /// Used by loader and tests to configure segment capabilities
        /// </summary>
        /// <param name="domain">Domain number</param>
        /// <param name="segment">Segment number (0-31)</param>
        /// <param name="capability">16-bit capability value</param>
        public void SetDataCapability(uint domain, uint segment, ushort capability)
        {
            if (PCBTable == null || domain >= MAXDOM || segment >= MAXSEG)
                return;

            if (PCBTable[domain] == null)
                PCBTable[domain] = new ProcessControlBlock();

            // TRAIL THE CHANGE, NOT THE WRITE. A capability rewritten to the value it already
            // holds is not an event; a non-zero going to ZERO is the one that matters, because
            // AllocateBackedDataSegment refuses to rebuild a segment whose capability is still
            // installed. See CpuND500.DemandTrail.cs for why this is instrumented at all.
            ushort previous = PCBTable[domain].DataCapabilities[segment];
            if (previous != capability)
            {
                if (previous != 0 && capability == 0) DataCapabilitiesCleared++;
                NoteDemandEvent(segment,
                    $"DC[dom {domain} seg {segment}] 0x{previous:X4} -> 0x{capability:X4} at P=0x{regs.P:X8}");
            }

            PCBTable[domain].DataCapabilities[segment] = capability;
        }

        /// <summary>
        /// Read byte from physical memory (bypasses MMU)
        /// Used for PCB and PST access
        /// </summary>
        /// <param name="physicalAddress">Physical address</param>
        /// <returns>Byte value</returns>
        private byte ReadPhysicalMemory(uint physicalAddress)
        {
            if (Bus == null)
                return 0;

            return (byte)Bus.ReadMemory(physicalAddress, RetroCore.Abstractions.Memory.MemoryAccessType.Read);
        }

        #endregion
    }
}
