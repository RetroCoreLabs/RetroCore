//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// What an expansion slot gives the card in it besides the bus: the clock, the interrupt line and a place in
    /// the sound of the machine. Source: Apple IIe Technical Reference Manual, table 7-4.
    /// </summary>
    public sealed class AppleIISlot
    {
        private readonly MachineBase _machine;
        private readonly SoundMixer _mixer;
        private readonly Func<long> _clock;
        private readonly InterruptPin _irq = new InterruptPin();

        /// <summary>Makes a slot.</summary>
        /// <param name="number">Its number, 1 to 7.</param>
        /// <param name="machine">The machine, which has the clock.</param>
        /// <param name="mixer">The sound of the machine.</param>
        /// <param name="clock">Gives the time in CPU clocks; it only goes up.</param>
        internal AppleIISlot(int number, MachineBase machine, SoundMixer mixer, Func<long> clock)
        {
            Number = number;
            _machine = machine;
            _mixer = mixer;
            _clock = clock;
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
