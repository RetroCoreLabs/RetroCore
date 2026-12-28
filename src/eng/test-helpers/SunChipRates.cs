//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Shared by the SPARC Sun machine tests. A test project takes it in with a Compile line in its project file.

#nullable enable

using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Intel.Floppy;
using RetroCore.Chips.Sun;
using RetroCore.Chips.Sun.Ethernet;
using RetroCore.Chips.Sun.SCSI;
using RetroCore.Chips.Zilog.SCC.Z8530;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using RetroCore.Machines.Base;

namespace RetroCore.Testing
{
    /// <summary>
    /// Measures what the timed chips of a Sun do against the processor's own clock count, through
    /// <see cref="MachineBase.Run"/>.
    /// </summary>
    /// <remarks>
    /// The processor's count is the yardstick, not the scheduler's: a run loop that gives the chips
    /// another number of clocks than the processor took then shows as a wrong rate.
    /// </remarks>
    internal static class SunChipRates
    {
        /// <summary>Instructions between two looks at a chip.</summary>
        private const int Slice = 16;

        /// <summary>Clocks between two transmit polls of the Am7990 at 10 MHz: 1.6 ms (Technical Manual, CSR0 bit 3).</summary>
        public const double NetworkPollsPerSecond = 625.0;

        /// <summary>
        /// Finds the chip of one type on a machine's bus.
        /// </summary>
        /// <typeparam name="T">
        /// The chip's class.
        /// </typeparam>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="other">
        /// A chip of the same class that is not the one looked for.
        /// </param>
        /// <returns>
        /// The chip, or <see langword="null"/> when the machine has none.
        /// </returns>
        public static T? Find<T>(MachineBase machine, T? other = null) where T : class
        {
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            T? chip = FindIn<T>(bus.GetMemoryDevices(), other);
            IReadOnlyList<SystemBus.MemorySpace>? spaces = bus.MemorySpaces;
            for (int i = 0; chip == null && spaces != null && i < spaces.Count; i++)
            {
                chip = FindIn<T>(spaces[i].SlowMapper.GetDevices(), other);
            }

            if (chip != null) return chip;

            IReadOnlyList<IChip> chips = bus.GetRegisteredDevices();
            for (int i = 0; i < chips.Count; i++)
            {
                if (chips[i] is T found && !ReferenceEquals(found, other)) return found;
            }

            return null;
        }

        /// <summary>
        /// Runs a machine for a part of a second of its processor's time.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="seconds">
        /// How long.
        /// </param>
        public static void RunSeconds(MachineBase machine, double seconds)
        {
            long end = machine.Cpu.TotalCycles + (long)(machine.CpuClockHz * seconds);
            while (machine.Cpu.TotalCycles < end) machine.Run(Slice);
        }

        /// <summary>
        /// Counts the zero counts of a serial chip's channel A baud rate generator in a tenth of a second.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="scc">
        /// The serial chip.
        /// </param>
        /// <param name="chipBase">
        /// The chip's first address: A2 picks channel A, A1 clear is the control port.
        /// </param>
        /// <returns>
        /// The number of zero counts. The generator is set to 4,916 clocks, so a chip clocked at
        /// 4.9152 MHz gives 100.
        /// </returns>
        public static int SerialZeroCounts(MachineBase machine, Z8530SCC scc, uint chipBase)
        {
            const ushort TimeConstant = 4916 - 2;       // a zero count every constant + 2 clocks
            uint control = chipBase + 4;
            WriteSccRegister(scc, control, 12, TimeConstant & 0xFF);
            WriteSccRegister(scc, control, 13, TimeConstant >> 8);
            WriteSccRegister(scc, control, 14, 0x01);   // generator on
            WriteSccRegister(scc, control, 15, 0x02);   // zero count interrupt
            WriteSccRegister(scc, control, 1, 0x01);    // external and status interrupts
            WriteSccRegister(scc, control, 9, 0x08);    // master interrupt enable

            int zeroCounts = 0;
            long end = machine.Cpu.TotalCycles + (long)(machine.CpuClockHz / 10);
            while (machine.Cpu.TotalCycles < end)
            {
                machine.Run(Slice);
                if (!scc.HasPendingInterrupt) continue;
                zeroCounts++;
                scc.WriteByte(control, 0x10);           // reset external and status interrupts
            }

            return zeroCounts;
        }

        /// <summary>
        /// Counts how often the network chip looks at its transmit ring in one second.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="lance">
        /// The network chip.
        /// </param>
        /// <param name="chipBase">
        /// The chip's first address.
        /// </param>
        /// <returns>
        /// The number of polls; see <see cref="NetworkPollsPerSecond"/>.
        /// </returns>
        public static int NetworkPolls(MachineBase machine, SunLance lance, uint chipBase)
        {
            int polls = 0;
            lance.Chip.DmaIn = address =>
            {
                if (address == 0x2002) polls++;                     // the ring's first descriptor
                return address == 0x1000 + (10 * 2) ? (ushort)0x2000  // transmit ring address, low word
                    : (ushort)0;
            };
            lance.Chip.DmaOut = (address, data) => { };
            WriteLanceRegister(lance, chipBase, 1, 0x1000);         // initialization block at 0x1000
            WriteLanceRegister(lance, chipBase, 2, 0);
            WriteLanceRegister(lance, chipBase, 0, 0x0003);         // initialize and start
            RunSeconds(machine, 0.01);
            int start = polls;
            RunSeconds(machine, 1.0);
            return polls - start;
        }

        /// <summary>
        /// Times the selection of an empty SCSI target.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="esp">
        /// The SCSI chip with its DMA engine.
        /// </param>
        /// <param name="clocks">
        /// The chip clocks the selection should take: 8192 for each step of the time-out register,
        /// times the clock conversion factor. The time-out register is 40 and the factor 8.
        /// The chip's own steps before and after come on top: 8,164 clocks here.
        /// </param>
        /// <returns>
        /// The seconds of machine time until the chip's interrupt; 1 when none came.
        /// </returns>
        public static double SelectionTimeout(MachineBase machine, SunESPBoard esp, out long clocks)
        {
            const byte Timeout = 40;
            const int Factor = 8;
            clocks = 8192L * Timeout * Factor;
            esp.WriteEspRegister(9, 0);             // factor 8 is written as 0
            esp.WriteEspRegister(5, Timeout);
            esp.WriteEspRegister(4, 5);             // target 5
            for (int i = 0; i < 6; i++) esp.WriteEspRegister(2, 0);
            long start = machine.Cpu.TotalCycles;
            long limit = (long)machine.CpuClockHz;
            esp.WriteEspRegister(3, 0x41);          // select, no DMA
            while (esp.Esp.DebugRegisters.istatus == 0 && machine.Cpu.TotalCycles - start < limit) machine.Run(1);
            return (machine.Cpu.TotalCycles - start) / machine.CpuClockHz;
        }

        /// <summary>
        /// Counts the packets the mouse sends in one second while it is moved all the time.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="mouse">
        /// The mouse.
        /// </param>
        /// <returns>
        /// The number of packets. 1200 baud, 10 bits a byte and 5 bytes a packet make 24.
        /// </returns>
        public static int MousePackets(MachineBase machine, SunSerialMouse mouse)
        {
            int packets = 0;
            long end = machine.Cpu.TotalCycles + (long)machine.CpuClockHz;
            mouse.AccumulateDeltas(1, 0);
            while (machine.Cpu.TotalCycles < end)
            {
                machine.Run(Slice);
                if (mouse.HasPendingState) continue;
                packets++;
                mouse.AccumulateDeltas(1, 0);
            }

            return packets;
        }

        /// <summary>
        /// Counts the pictures a display makes in one second.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="display">
        /// The display chip.
        /// </param>
        /// <returns>
        /// The number of pictures.
        /// </returns>
        public static long Pictures(MachineBase machine, IDisplayChip display)
        {
            long before = display.GetDisplayStatistics().FrameCount;
            RunSeconds(machine, 1.0);
            return display.GetDisplayStatistics().FrameCount - before;
        }

        /// <summary>
        /// Times the floppy controller's first polling loop after it leaves the reset state.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="controller">
        /// The controller, held in reset or not yet reset.
        /// </param>
        /// <param name="register">
        /// The address of the register whose write ends the reset.
        /// </param>
        /// <param name="value">
        /// The value to write there.
        /// </param>
        /// <returns>
        /// The seconds of machine time until the controller's interrupt; 1 when none came.
        /// </returns>
        public static double FloppyPollingLoop(MachineBase machine, FloppyControllerCore controller, uint register, byte value)
        {
            long start = machine.Cpu.TotalCycles;
            long limit = (long)machine.CpuClockHz;
            controller.WriteByte(register, value);
            while (!controller.InterruptRequested && machine.Cpu.TotalCycles - start < limit) machine.Run(1);
            return (machine.Cpu.TotalCycles - start) / machine.CpuClockHz;
        }

        private static T? FindIn<T>(IReadOnlyList<IMemoryDevice> devices, T? other) where T : class
        {
            for (int i = 0; i < devices.Count; i++)
            {
                if (devices[i] is T found && !ReferenceEquals(found, other)) return found;
            }

            return null;
        }

        private static void WriteLanceRegister(SunLance lance, uint chipBase, byte register, ushort value)
        {
            lance.Write(chipBase + 2, 0);
            lance.Write(chipBase + 3, register);
            lance.Write(chipBase + 0, (byte)(value >> 8));
            lance.Write(chipBase + 1, (byte)value);
        }

        private static void WriteSccRegister(Z8530SCC scc, uint control, byte register, byte value)
        {
            // Registers 8 and up need the "point high" command, 1 in bits 5-3 of register 0.
            scc.WriteByte(control, (byte)((register & 7) | (register >= 8 ? 0x08 : 0)));
            scc.WriteByte(control, value);
        }

        /// <summary>
        /// A debugger with one breakpoint.
        /// </summary>
        internal sealed class OneBreakpoint : IDebuggerHost
        {
            private readonly uint _address;

            public OneBreakpoint(uint address)
            {
                _address = address;
            }

            /// <inheritdoc/>
            public bool HasBreakpoints => true;

            /// <inheritdoc/>
            public bool ShouldBreak(uint pc) => pc == _address;

            /// <inheritdoc/>
            public void OnInstructionExecuted(uint pc, InstructionFlags flags)
            {
            }
        }
    }
}
