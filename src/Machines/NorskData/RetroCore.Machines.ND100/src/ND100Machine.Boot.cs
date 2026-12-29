//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Cpu;
using RetroCore.Buses.NDBus;
using RetroCore.CPU.Base;
using RetroCore.CPU.ND100;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.ND100
{
    // Boot from one of the drives.
    public partial class ND100Machine
    {
        /// <summary>Bit 13 of the load code: the load is a block from a disk, not a byte stream.</summary>
        private const int LoadCodeMassStorage = 1 << 13;

        /// <summary>The load microcode keeps 11 bits of the card's I/O address.</summary>
        private const uint LoadCodeAddressMask = 0x7FF;

        /// <summary>
        /// Makes the machine ready to start from a drive. The next run does the load and starts
        /// the program.
        /// </summary>
        /// <remarks>
        /// <para>The first drive of an SMD or Winchester disk card goes the way of the real LOAD
        /// button: the load switch is set to the card's address and LOAD is pressed.</para>
        /// <para>So does the first drive of a DMA floppy card, with the load code for a byte
        /// stream: the CPU reads the bootstrap from the card one byte at a time.</para>
        /// <para>The LOAD button cannot reach the other drives: it reads drive 0 of a card, and
        /// its microcode cuts the I/O address to 11 bits, which the SCSI cards' addresses do not
        /// fit in. For those, and for the older floppy card, the boot block is put in memory
        /// by <see cref="LoadBootStrapperFromDevice"/>.</para>
        /// </remarks>
        /// <param name="drive">The drive, by its ND name: BD0, HD0, FD0, SI0 and so on.</param>
        /// <param name="problem">Why it was not possible, or an empty text.</param>
        /// <returns><see langword="false"/> when nothing was done.</returns>
        public bool BootFromDrive(string drive, out string problem)
        {
            problem = string.Empty;

            // Started: a program is running. A new ND-100 is in the run state too, but has run no
            // instruction; after a reset or a stop the CPU is with the operator's console, where
            // the LOAD button works.
            if (NDcpu.regs.runState == Registers.STATE.RUN && NDcpu.TotalInstructionsExecuted != 0)
            {
                problem = "the ND-100 is already started (reset it first, or make it with machine.create, which does not start it)";
                return false;
            }

            (string controllerId, byte unit) = ResolveBootDevice(drive);
            if (controllerId == null)
            {
                problem = "no card in the machine has a drive '" + drive + "' (put the card in with device.add first)";
                return false;
            }

            if (unit != 0)
            {
                problem = "the ND-100 always starts from drive 0 of a card, and '" + drive + "' is drive " + unit.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return false;
            }

            if (!StorageManager.IsMounted(controllerId, unit))
            {
                problem = "no file is attached to '" + drive + "' (attach one with device.attach first)";
                return false;
            }

            object card = GetController(controllerId);
            if (card is NDBusDeviceBase disk && disk.IOBase <= LoadCodeAddressMask
                && (card is NDBusDiscControllerSMD || card is NDBusDiscControllerWinchester))
            {
                NDcpu.PressLoad((ushort)(LoadCodeMassStorage | disk.IOBase));
            }
            else if (card is NDBusFloppyDMA floppy && floppy.IOBase <= LoadCodeAddressMask)
            {
                NDcpu.PressLoad((ushort)floppy.IOBase);
            }
            else
            {
                int start = LoadBootStrapperFromDevice(drive);
                if (start < 0)
                {
                    problem = "no boot strap could be loaded from '" + drive + "'";
                    return false;
                }

                NDcpu.CpuRegisters.PC = (uint)start;
            }

            // A halt goes off, in the CPU (it marks one as CRASHED, see RunLoop in
            // ND100Machine.OldRun.cs) and in the machine: a host does not run a machine that is
            // marked as halted.
            if (NDcpu.regs.runState == Registers.STATE.HALT) NDcpu.regs.runState = Registers.STATE.RUN;
            StopMode kept = NDcpu.StopMode & ~(StopMode.CRASHED | StopMode.HALT);
            if (kept == StopMode.NONE) NDcpu.ClearStopMode();
            else if (kept != NDcpu.StopMode) NDcpu.EnterStopMode(kept, NDcpu.LastStopReason);
            if (RunState == MachineRunState.Halted) EnterStopped();
            return true;
        }
    }
}
