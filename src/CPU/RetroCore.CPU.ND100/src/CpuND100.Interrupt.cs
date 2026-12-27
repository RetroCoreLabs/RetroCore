//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

/*
The ND-100 interrupt system is designed to simplify programming and to allow high efficiency multiprogramming.
This is achieved by use of a complete set of registers and status indicators for each program level.

There are 16 program levels in ND-100 and therefore 16 sets of registers and status indicators.
Each set consists of A, D, T, L, X and B registers, program counter and each of the status indicators O, Q, Z, C, M, K, PTM and TG.

There are also 9 registers that are only accessible from microprogram.

The context switching from one program level to another is completely automatic and requires only 5.0 us; including the saving and unsaving of all registers and indicators.

The arrangement of the 16 program levels is as follows:
	15 Extremely fast user interrupts
	14 internal interrupts
	13 Real-time clock
	12 Input devices
	11 Mass storage devices
	10 Output devices
	 9 —
	 8 - 
	 7 -  Direct tasks - For program which do not require operating system help
	 6 - 
	 5 -
	 4 I/O Monitor calls
	 3 SINTRAN Il Monitor
	 2 Direct Task
	 1 Real-time and Background
	 0 idle Loop

The priority increases, program level 15 having the highest priority, program level 0, the lowest.

All program levels may be activated by software. In addition, the levels 10, 11, 12 and 13 may be activated by 512 external 1/0 interrupts.

An IDENT instruction is used to identify the interrupting device. Program level 14 is used by the internal interrupt system,
which monitors error conditions or traps in the CPU. Program level 15 may only have one I/Q interrupt source.

Program level 15 is not used by standard ND equipment or software, but is available for users who need an immediate access to the CPU.

A change from a lower to a higher program level is caused by an interrupt request.
A change from a higher program level to a lower takes place when the program on the higher program level gives up its priority.

For both internal hardware status interrupts and external interrupts there is an automatic priority identification mechanism which provides fast interrupt source detection.


The External Interrupt System
=============================

The program level to run is controlled from the two 16 bit registers:
* PIE Priority Interrupt Enable
* PID Priority Interrupt Detect

Each bit in the two registers is associated with the corresponding program level.

The PIE register is controlled by program only. The PID register is controlled both by program and hardware interrupts.
At any time, the highest program level which has its corresponding bits set in both PIE and PID is running.

The actual mechanism for this is as follows:

	The current program level is PIL (0 - 15). The 4 bit PIL register controls which register set (context block) to use.

	The PIL number is constantly compared to a 4 bit code, PK. PK always contains the number of the highest program level
	which has its corresponding bits set in both PIE and PID. Whenever PK is unlike PIL, an automatic change of context
	block will take place through a short microprogram sequence.


The CPU will not ask for the next machine instruction but enter a microprogram that will change the program level to the PK.
However, before the level change takes place, the program counter will be saved. The level change can be illustrated as follows:

1. The interrupt system is temporarily blocked to prevent false interrupts.
2. The program counter (CP) is copied to the saved program counter (P) on the current level,
3. The PIL (program level) register is copied into the PVL (previous program level) register.
4, The PK (new level priority code) register is copied into the PIL (program level) register. (The CPU has, at this moment, changed level.)
5. The P (saved program counter) on the new level is copied to the CP {current program counter).
6. A fetch is issued, i.e., the first machine instruction on the new level is asked for.

This complete sequence requires only 5.0 us from the completion of the instruction currently working when the interrupt took place,
until the first instruction is started on the new level with its new set of registers and status.

External interrupts may set PID bits 15, 13, 12, 11, 10, and internal hardware status may set PID bit 14, because all internal interrupts are connected to this level.
*/

namespace RetroCore.CPU.ND100
{


    public partial class CpuND100 : CpuBase
    {
        /// <summary>
        /// Call this immediately after writing Z value		
        /// </summary>
        internal void CheckForInterruptSTS_Z()
        {
            return;

            if (regs.currentRegisters.STS.Z)
                InternalInterruptLvl14(InternalInterrupt.ERROR_FLAG);
        }




        /// <summary>
        /// Update PK register and compare to PIL register. If there is a difference, do a context switch (ie change the Program Level) and return true
        /// But first check if there has been any changes in IID/IIE that may trigger an PID bit 14.
        /// </summary>
        /// <returns>Returns TRUE if there is a context switch</returns>
        public bool CheckForLevelSwitch()
        {

            if (regs.checkit)
            {
                regs.checkit = false;

                // If IID or IIE has changed, it may trigger PID bit 14
                RecalcInternalInterruptBits();


                if (regs.IONI == false) return false;

                byte PK = regs.PK;

                if (PK != regs.PIL)
                {
                    return ExecuteLevelShift(PK);
                }
            }

            return false;

        }

        /// <summary>
        /// Check if we have an internal interrupt detected (IID) and a match in the Internal Interrupt Enable (IIE)
        /// Recalculate IIC if not locked.
        /// </summary>
        public void RecalcInternalInterruptBits()
        {
            // Special treatment of the STS.Z flag			
            if (regs.currentRegisters.STS.Z)
            {
                regs.IID |= (1 << 5);
                Logger.Log("Z was set, now IID bit 7 (ERROR) is set", Logger.LogLevel.CPU);
            }



            // If this new IID is enabled in IIE, flag Interrupt 14 as DETECTED in the PID register
            if ((regs.IID & regs.IIE) != 0)
            {
                regs.checkit = true;

                // Set PID bit 14 to trigger LVL change to 14
                regs.PID |= (1 << 14);

                // Calculate IIC (in a real ND it will read the system status from the PIC chip)
                regs.RecalculateIIC();
            }
        }

        /// <summary>
        /// Level shift with debug-breakpoint check
        /// </summary>
        /// <param name="PK"></param>
        /// <returns></returns>
        public bool ExecuteLevelShift(byte PK)
        {
            if (
                    (IsBreakpoint(regs.PIL, BreakpointType.LevelShift)) ||
                    (IsBreakpoint(PK, BreakpointType.LevelShift))
                    )
            {
                Logger.Dbg($"Virtual 'Level shift' {regs.PIL}->{PK} breakpoint at {Numeric.Num2Str(regs.PC)}", Logger.LogLevel.CPU);
                EnterStopMode(RetroCore.CPU.Base.StopMode.PAUSED, "Level shift breakpoint");

            }

            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                Logger.Log($"Switching Program level from [{regs.PIL}] to [{PK}] MM:{regs.PONI} INT:{regs.IONI}  PID:{regs.PID:X2} PIE:{regs.PIE} PC[{regs.PIL}]:{Numeric.Num2Str(regs.PC)} NewPC[{PK}]:{Numeric.Num2Str(regs.generalRegisters[PK].P)}", Logger.LogLevel.CPU); // TotalInstructions:{regs.TotalInstructionsExecuted}", Logger.LogLevel.CPU);

            return regs.SetProgramlevel(PK);
        }


        /// <summary>
        /// Called from the ND Bus system to update bits for external interrupts
        /// (Update "External interrupt" PID register)
        /// </summary>
        /// <param name="newExternalBits"></param>
        public void ExternalInterruptUpdate(ushort newExternalBits)
        {

            // Make sure the new bits ONLY has info on bits 10-13
            newExternalBits &= 0x3C00;

            // Log if level 12 is being set (Ethernet II interrupt)
#if DEBUG_DETAIL
			if ((newExternalBits & 0x1000) != 0)
			{
				Logger.Log($"ND100 ExternalInterruptUpdate: Level 12 interrupt received! PID before=0x{regs.PID:X4}, PIE=0x{regs.PIE:X4}", Logger.LogLevel.Device);
			}
#endif

            // Update with new bits
            regs.PID |= newExternalBits;

            // Force check for levelshift
            regs.checkit = true;
        }

        [Flags]
        public enum InternalInterrupt
        {
            /// <summary>
            /// MC
            /// </summary>
            MONITOR_CALL = 1 << 1,

            /// <summary>
            /// MPV
            /// </summary>
            MEMORY_PROTECTION_VIOLATION = 1 << 2,

            /// <summary>
            /// PF
            /// </summary>
            PAGE_FAULT = 1 << 3,

            /// <summary>
            /// II
            /// </summary>
            ILLEGAL_INSTRUCTION = 1 << 4,

            /// <summary>
            /// Z
            /// </summary>
            ERROR_FLAG = 1 << 5,

            /// <summary>
            /// PI
            /// </summary>
            PRIVILEGED_INSTRUCTION = 1 << 6,

            /// <summary>
            /// IOX
            /// </summary>
            IOX_ERROR = 1 << 7,

            /// <summary>
            /// PTY
            /// </summary>
            MEMORY_PARITY_ERROR = 1 << 8,

            /// <summary>
            /// MOR
            /// </summary>
            MEMORY_OUT_OF_RANGE = 1 << 9,

            /// <summary>
            /// POW
            /// </summary>
            POWER_FAIL = 1 << 10

        }

        /// <summary>
        /// Called internally by the CPU when we have an INTERNAL interrupt
        /// </summary>
        /// <param name="sublevel"></param>
        /// <param name="vectorAddress"></param>
        /// <param name="memoryAddress"></param>
        /// <param name="source"></param>
        /// <exception cref="CPUException"></exception>
        public void InternalInterruptLvl14(InternalInterrupt ii, uint vectorAddress = 0, uint memoryAddress = 0, string source = "")
        {
            uint sublevel = (uint)ii;

            // Set IID (Internal Interrupt Detect) bit according to sublevel				
            regs.IID |= sublevel;

            RecalcInternalInterruptBits();

            // MPV, PF and II will interrupt the microprogram, ie within a machine instruction. (not waiting fot the instruction to finish, its a TRAP)
            // PI, IOX, MOR, NC, Z, PTY and POW will not give an internal interrupt until the current machine instruction has completed
            //			for (int bit = 10; bit > 0; bit--)
            for (int bit = 10; bit > 0; bit--)
            {

                if ((regs.IID & (1 << bit)) != 0)
                {
                    switch (bit)
                    {
                        case 2: // MPV
                            throw new CPUException("Memory Protect violation", vectorAddress, memoryAddress, source);
                        case 3: // PF
                            throw new CPUException("Page Fault", vectorAddress, memoryAddress, source);
                        case 4: // II
                            throw new CPUException("Illegal instruction", vectorAddress, memoryAddress, source);
                        default:
                            if (regs.mmsType == MMSType.MMS2)
                            {
                                //throw new CPUException($"Interrupt {bit}", vectorAddress, memoryAddress, source);
                            }
                            break;
                    }
                }
            }
        }
    }
}
