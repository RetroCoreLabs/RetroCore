//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// What an expansion slot gives the card in it besides its own addresses: the clock, the interrupt line, a
    /// place in the sound of the machine, and the bus itself for a card that takes it from the 6502. Source: Apple IIe Technical Reference Manual, table 7-4.
    /// </summary>
    public sealed class AppleIISlot
    {
        private readonly MachineBase _machine;
        private readonly SoundMixer _mixer;
        private readonly Func<long> _clock;
        private readonly Action _busChanged;
        private readonly InterruptPin _irq = new InterruptPin();

        /// <summary>Makes a slot.</summary>
        /// <param name="number">Its number, 1 to 7.</param>
        /// <param name="machine">The machine, which has the clock.</param>
        /// <param name="mixer">The sound of the machine.</param>
        /// <param name="clock">Gives the time in CPU clocks; it only goes up.</param>
        /// <param name="busChanged">Called when the card takes the bus or gives it back.</param>
        internal AppleIISlot(int number, MachineBase machine, SoundMixer mixer, Func<long> clock, Action busChanged)
        {
            Number = number;
            _machine = machine;
            _mixer = mixer;
            _clock = clock;
            _busChanged = busChanged;
        }

        /// <summary>The number of the slot, 1 to 7.</summary>
        public int Number { get; }

        /// <summary>The time in CPU clocks. It goes on over a reset and over power off.</summary>
        public long Clock => _clock();

        /// <summary>The slot's end of the IRQ line that all slots share.</summary>
        internal IInterruptSource IrqLine => _irq;

        /// <summary>Pulls the IRQ line or lets it go.</summary>
        /// <param name="asserted">True to ask for an interrupt.</param>
        public void SetIrq(bool asserted) => _irq.Set(asserted);

        /// <summary>The bus of the machine, for a card that has taken it.</summary>
        public ISystemBus Bus => _machine.Bus;

        /// <summary>The processor of the card that has the bus; null while the card leaves it to the 6502.</summary>
        internal IAppleIIProcessor? BusMaster { get; private set; }

        /// <summary>
        /// Pulls the DMA line: from the next instruction on the 6502 stands still and the processor of the card runs.
        /// </summary>
        /// <param name="processor">The processor that runs instead of the 6502.</param>
        public void TakeBus(IAppleIIProcessor processor)
        {
            BusMaster = processor;
            _busChanged();
        }

        /// <summary>Lets the DMA line go: the 6502 goes on where it stood.</summary>
        public void GiveBusBack()
        {
            BusMaster = null;
            _busChanged();
        }

        /// <summary>Gives a chip on the card its clock.</summary>
        /// <param name="chip">The chip.</param>
        /// <param name="frequencyHz">Its clock.</param>
        /// <param name="name">Its name in the list of chips.</param>
        public void Schedule(ISchedulableDevice chip, double frequencyHz, string name)
            => _machine.RegisterDeviceByFrequency(chip, frequencyHz, name);

        /// <summary>Takes the clock of a chip away again.</summary>
        /// <param name="chip">The chip.</param>
        public void Unschedule(ISchedulableDevice chip) => _machine.DeviceScheduler!.UnregisterDevice(chip);

        /// <summary>Lets a sound chip on the card be heard.</summary>
        /// <param name="chip">The chip.</param>
        public void AddSound(ISoundChip chip) => _mixer.AddChip(chip);

        /// <summary>Takes a sound chip out of the sound again.</summary>
        /// <param name="chip">The chip.</param>
        public void RemoveSound(ISoundChip chip) => _mixer.RemoveChip(chip);
    }
}
