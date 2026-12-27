//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;

namespace RetroCore.CPU.ND100
{
    /// <summary>
    /// ND-100 specific call stack tracker
    /// Handles link register calling convention (JPL/LINK)
    /// </summary>
    public class CpuND100CallStackTracker : CallStackTracker
    {
        private readonly CpuND100 _cpuND100;

        public CpuND100CallStackTracker(CpuND100 cpu) : base(cpu, CallingConvention.LinkRegister)
        {
            _cpuND100 = cpu;
        }

        protected override bool IsCallInstruction(string? instruction, uint currentPC)
        {
            if (string.IsNullOrEmpty(instruction)) return false;

            // ND-100 call instructions
            return instruction.StartsWith("JPL") ||   // Jump and Link
                   instruction.StartsWith("CALL");    // If any CALL variants exist
        }

        protected override bool IsReturnInstruction(string? instruction, uint currentPC)
        {
            if (string.IsNullOrEmpty(instruction)) return false;

            // For ND-100, returns are typically jumps back to the L register
            // This requires checking if we're jumping to the link register value
            return IsJumpToLinkRegister(currentPC) ||
                   instruction.StartsWith("RET");     // If any explicit RET exists
        }

        protected override bool IsJumpToLinkRegister(uint currentPC)
        {
            try
            {
                // Check if current instruction is jumping to the L register value
                if (_cpuND100.regs.fetched?.EffectiveAddress == _cpuND100.regs.currentRegisters.L)
                {
                    // This is likely a return via jumping to L register
                    return true;
                }

                // Also check for explicit JMP L register instructions
                var instruction = _cpuND100.regs.fetched?.Instruction?.OpCodeName;
                if (instruction?.StartsWith("JMP") == true &&
                    _cpuND100.regs.fetched?.EffectiveAddress == _cpuND100.regs.currentRegisters.L)
                {
                    return true;
                }

                return false;
            }
            catch
            {
                return false; // Fallback on any error
            }
        }

        protected override uint GetCallTargetAddress(uint currentPC, string? instruction)
        {
            try
            {
                // For ND-100, the target address is the effective address of the JPL instruction
                if (_cpuND100.regs.fetched?.EffectiveAddress != null)
                {
                    return (uint)_cpuND100.regs.fetched.EffectiveAddress;
                }

                return currentPC; // Fallback
            }
            catch
            {
                return currentPC; // Fallback on any parsing error
            }
        }

        protected override uint GetReturnAddress(uint currentPC)
        {
            // For ND-100, the return address is stored in the L register
            // which is the PC value after the JPL instruction
            return _cpuND100.regs.currentRegisters.P; // P register contains the next instruction address
        }

        protected override uint? GetStackPointer()
        {
            // ND-100 can have stack operations but doesn't use hardware stack pointer for calls
            // However, if there's a software stack, it might use a register
            // This would need to be CPU-specific implementation
            return null;
        }

        protected override uint? GetLinkRegister()
        {
            // ND-100 uses the L register as the link register
            return _cpuND100.regs.currentRegisters.L;
        }
    }
}
