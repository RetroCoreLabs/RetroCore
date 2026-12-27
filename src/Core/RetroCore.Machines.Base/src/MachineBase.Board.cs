//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Machines;
using RetroCore.CPU.Base;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Puts the clocks and interrupt lines of the fluent chain to work.
    /// </summary>
    public abstract partial class MachineBase
    {
        /// <summary>
        /// Starts the clocks and connects the interrupt lines that the machine's fluent chain gives with
        /// <c>.Clocks(...)</c> and <c>.Interrupts()</c>. Call it once, in the constructor, when all parts exist.
        /// </summary>
        /// <remarks>
        /// It replaces <see cref="EnableDeviceScheduler"/>, one <see cref="RegisterDeviceByFrequency"/> per
        /// part, and one event handler per interrupt output. A machine that does not call it is not changed.
        /// </remarks>
        /// <exception cref="InvalidOperationException">
        /// The chain gives no clocks, or the machine has a scheduler already: starting another one would
        /// drop every part registered so far.
        /// </exception>
        protected void ConnectBoard()
        {
            BoardWiring? wiring = Bus.Wiring;
            if (wiring == null || wiring.Clocked.Count == 0)
            {
                throw new InvalidOperationException(GetType().Name + " has no clocks. Write them in the fluent chain: .Clocks(hz).Chip(part, name).");
            }
            if (DeviceScheduler != null)
            {
                throw new InvalidOperationException(GetType().Name + " has a scheduler already. Use ConnectBoard() or EnableDeviceScheduler(), not both.");
            }

            EnableDeviceScheduler(wiring.ClockHz);
            for (int i = 0; i < wiring.Clocked.Count; i++)
            {
                ClockedPart part = wiring.Clocked[i];
                RegisterDeviceByFrequency(part.Device, part.FrequencyHz, part.Name);
            }

            SharedInterruptLine irq = new SharedInterruptLine(Cpu, IrqType.IRQ);
            for (int i = 0; i < wiring.Irq.Count; i++)
            {
                irq.Connect(wiring.Irq[i]);
            }
            SharedInterruptLine nmi = new SharedInterruptLine(Cpu, IrqType.NMI);
            for (int i = 0; i < wiring.Nmi.Count; i++)
            {
                nmi.Connect(wiring.Nmi[i]);
            }
        }
    }
}
