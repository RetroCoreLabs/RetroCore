//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.C64.Cartridges
{
    /// <summary>
    /// The freeze button of a cartridge, and the logic that finds the moment the processor enters the
    /// interrupt the button causes.
    /// </summary>
    /// <remarks>
    /// From the maker's description of the Retro Replay (wiki.icomp.de, "Retro Replay", Theory of operation),
    /// which says that all freezers have these two flip-flops:
    ///
    /// - "Freeze Pending" is set when the button is let go. IRQ and NMI are pulled low.
    /// - The logic then waits for three write cycles in a row. Only an interrupt makes them: the program
    ///   counter and the status go to the stack, and the vector is read in the next cycle. It waits as
    ///   long as it takes; a program that shut out the IRQ and holds the NMI line low is not frozen.
    /// - That sets "Freeze Done" and resets "Freeze Pending", and the cartridge puts its ROM in the place of
    ///   the KERNAL in time for the vector. "Freeze Done" is <see cref="C64ActionReplayBoard"/>'s part.
    ///
    /// Not said there, and taken as the simplest reading: the two lines are let go when "Freeze Pending" is
    /// reset.
    /// </remarks>
    internal sealed class C64FreezeButton
    {
        // How long a press is, in clocks: a tenth of a second. The cartridge wants more than two
        // microseconds; a finger is slower. A program can see the button on a Retro Replay.
        private const int ClocksOfAPress = 98_525;

        private const int WritesOfAnInterrupt = 3;

        private int _clocksDown;
        private int _writes;

        /// <summary>Gets the pin on the IRQ line.</summary>
        internal InterruptPin Irq { get; } = new InterruptPin();

        /// <summary>Gets the pin on the NMI line.</summary>
        internal InterruptPin Nmi { get; } = new InterruptPin();

        /// <summary>Gets a value indicating whether the button is down.</summary>
        internal bool IsDown => _clocksDown > 0;

        /// <summary>Gets a value indicating whether the freeze waits for the processor.</summary>
        internal bool IsPending { get; private set; }

        /// <summary>
        /// Gets a value indicating whether <see cref="Clock"/> must be called in each clock. It is so only from
        /// a press to the freeze, so the button costs nothing the rest of the time.
        /// </summary>
        internal bool NeedsClock => IsDown || IsPending;

        /// <summary>The button goes down, and comes up by itself.</summary>
        internal void Press()
        {
            _clocksDown = ClocksOfAPress;
        }

        /// <summary>The RESET line, or the cartridge goes out: both flip-flops are reset.</summary>
        internal void Reset()
        {
            _clocksDown = 0;
            SetPending(false);
        }

        /// <summary>One clock, before the bus access of that clock.</summary>
        /// <param name="processorWrites">Whether that access is a write.</param>
        /// <param name="canFreeze">Whether the cartridge lets the button work now.</param>
        /// <returns><see langword="true"/> in the clock in which the processor reads the vector.</returns>
        internal bool Clock(bool processorWrites, bool canFreeze)
        {
            if (IsPending)
            {
                if (processorWrites)
                {
                    _writes++;
                }
                else if (_writes >= WritesOfAnInterrupt)
                {
                    SetPending(false);
                    return true;
                }
                else
                {
                    _writes = 0;
                }
            }
            if (IsDown)
            {
                _clocksDown--;
                if (!IsDown && canFreeze)
                {
                    SetPending(true);
                }
            }
            return false;
        }

        private void SetPending(bool pending)
        {
            IsPending = pending;
            _writes = 0;
            Irq.Set(pending);
            Nmi.Set(pending);
        }
    }
}
