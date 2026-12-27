//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Abstractions.Machines
{
    /// <summary>
    /// A part that runs on a clock, as written in a machine's fluent chain.
    /// </summary>
    public readonly struct ClockedPart
    {
        /// <summary>Initializes a new instance of the <see cref="ClockedPart"/> struct.</summary>
        /// <param name="device">The part the scheduler calls.</param>
        /// <param name="name">Its name on the board, for the scheduler list and messages.</param>
        /// <param name="frequencyHz">How many clocks it gets in one emulated second.</param>
        public ClockedPart(ISchedulableDevice device, string name, double frequencyHz)
        {
            Device = device;
            Name = name;
            FrequencyHz = frequencyHz;
        }

        /// <summary>Gets the part the scheduler calls.</summary>
        public ISchedulableDevice Device { get; }

        /// <summary>Gets its name on the board.</summary>
        public string Name { get; }

        /// <summary>Gets how many clocks it gets in one emulated second.</summary>
        public double FrequencyHz { get; }
    }

    /// <summary>
    /// The clocks and interrupt lines of a machine, as its fluent chain gives them
    /// (<c>MachineBuilder.Clocks</c> and <c>MachineBuilder.Interrupts</c>).
    /// </summary>
    /// <remarks>
    /// The chain is written before there is a processor or a scheduler, so it only keeps the list. The
    /// machine puts it to work with one call, <c>MachineBase.ConnectBoard()</c>. A mistake that would leave
    /// a part standing still, or running at the wrong speed, stops here with an error that names the part.
    /// </remarks>
    public sealed class BoardWiring
    {
        private readonly List<ClockedPart> _clocked = new List<ClockedPart>();
        private readonly List<IInterruptSource> _irq = new List<IInterruptSource>();
        private readonly List<IInterruptSource> _nmi = new List<IInterruptSource>();
        private bool _lastGiven;

        /// <summary>Gets the clock of the board in Hz, or 0 when the chain gives no clocks.</summary>
        public double ClockHz { get; private set; }

        /// <summary>Gets the parts that run on a clock, in the order they are called within one clock.</summary>
        public IReadOnlyList<ClockedPart> Clocked => _clocked;

        /// <summary>Gets the parts on the shared IRQ line.</summary>
        public IReadOnlyList<IInterruptSource> Irq => _irq;

        /// <summary>Gets the parts on the shared NMI line.</summary>
        public IReadOnlyList<IInterruptSource> Nmi => _nmi;

        /// <summary>Sets the clock of the board. A board has one.</summary>
        /// <param name="clockHz">The clock in Hz.</param>
        /// <exception cref="ArgumentOutOfRangeException">The clock is not above 0.</exception>
        /// <exception cref="InvalidOperationException">The chain already gave another clock.</exception>
        public void SetClock(double clockHz)
        {
            if (!(clockHz > 0))
            {
                throw new ArgumentOutOfRangeException(nameof(clockHz), "The clock of the board must be above 0 Hz.");
            }
            if (ClockHz > 0 && ClockHz != clockHz)
            {
                throw new InvalidOperationException("The board already has a clock of " + ClockHz + " Hz; it cannot also have "
                    + clockHz + " Hz. Give a part with another rate its own rate: .Chip(part, name, hz).");
            }
            ClockHz = clockHz;
        }

        /// <summary>Adds a part that runs on a clock.</summary>
        /// <param name="device">The part.</param>
        /// <param name="name">Its name on the board.</param>
        /// <param name="frequencyHz">How many clocks it gets in one emulated second.</param>
        /// <param name="last">Whether the part must be called after all others in the same clock.</param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// The rate is 0 or less, or above the clock of the board: the scheduler can call a part once per clock at most.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// The part is in the list already, so it would run twice, or a part is added after the last one.
        /// </exception>
        public void AddClocked(ISchedulableDevice device, string name, double frequencyHz, bool last)
        {
            if (device == null)
            {
                throw new ArgumentNullException(nameof(device));
            }
            if (!(frequencyHz > 0) || frequencyHz > ClockHz)
            {
                throw new ArgumentOutOfRangeException(nameof(frequencyHz), "'" + name + "' is given " + frequencyHz
                    + " Hz. It must be above 0 and not above the clock of the board, " + ClockHz + " Hz.");
            }
            if (_lastGiven)
            {
                throw new InvalidOperationException("'" + name + "' comes after the part given with .Last(). Move it before that part.");
            }
            for (int i = 0; i < _clocked.Count; i++)
            {
                if (ReferenceEquals(_clocked[i].Device, device))
                {
                    throw new InvalidOperationException("'" + name + "' already has a clock, as '" + _clocked[i].Name + "'. It would run twice.");
                }
            }
            _clocked.Add(new ClockedPart(device, name, frequencyHz));
            _lastGiven = last;
        }

        /// <summary>Connects a part to the shared IRQ line.</summary>
        /// <param name="source">The part.</param>
        public void AddIrq(IInterruptSource source) => AddTo(_irq, source, "IRQ");

        /// <summary>Connects a part to the shared NMI line.</summary>
        /// <param name="source">The part.</param>
        public void AddNmi(IInterruptSource source) => AddTo(_nmi, source, "NMI");

        private static void AddTo(List<IInterruptSource> line, IInterruptSource source, string lineName)
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }
            if (line.Contains(source))
            {
                throw new InvalidOperationException("The same part is connected to " + lineName + " twice.");
            }
            line.Add(source);
        }
    }
}
