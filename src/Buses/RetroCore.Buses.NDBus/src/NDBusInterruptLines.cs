//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.CPU.ND100;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Says that a card's interrupt bits have changed.
    /// </summary>
    /// <param name="card">The card whose <see cref="NDBusDeviceBase.InterruptBits"/> changed.</param>
    public delegate void NDBusInterruptBitsChanged(NDBusDeviceBase card);

    /// <summary>
    /// The interrupt request lines of the ND bus: levels 10 to 13, each the OR of the cards that
    /// ask on it. The lines go into the ND-100 CPU, which takes them into its PID register (the
    /// pending interrupts) at the start of every instruction.
    /// </summary>
    /// <remarks>
    /// <para>What this replaces. In the old code the machine called every card after each
    /// instruction, ORed their <see cref="NDBusDeviceBase.InterruptBits"/> into one 16-bit value
    /// and gave it to the CPU (<c>ND100Machine.ClockIODevices</c>, then
    /// <see cref="CpuND100.ExternalInterruptUpdate"/>). In this repository the device scheduler
    /// calls the cards, so nobody is left to carry that value. Here the cards say when their bits
    /// change, this class keeps the OR, and the CPU reads it.</para>
    /// <para>What is kept exactly. A card holds its line until the IDENT instruction (or the card
    /// itself) lets go of it, and the CPU takes the lines in again before every instruction. So a
    /// level the program has cleared in PID comes back at the next instruction while a card still
    /// asks, as before. The value the CPU sees before instruction N+1 is the cards' state after
    /// all of them have had their tick for instruction N, as before: the machine's run loop runs
    /// the scheduler between two instructions.</para>
    /// <para>A card that is not connected here raises its bits as before and nothing hears it;
    /// the card tests use cards that way.</para>
    /// </remarks>
    public sealed class NDBusInterruptLines
    {
        private readonly CpuND100 _cpu;

        // In the order the cards were connected. Walked only when a card's bits change.
        private readonly List<NDBusDeviceBase> _cards = new List<NDBusDeviceBase>();

        /// <summary>
        /// Connects the lines to the CPU. From this call on the CPU takes the lines in before
        /// every instruction.
        /// </summary>
        /// <param name="cpu">The ND-100 CPU the lines go into.</param>
        public NDBusInterruptLines(CpuND100 cpu)
        {
            _cpu = cpu;
            _cpu.SetExternalInterruptLines(0);
        }

        /// <summary>
        /// The lines now: the OR of the interrupt bits of every connected card. Only bits 10 to
        /// 13 mean something; the CPU masks the rest away.
        /// </summary>
        public ushort Bits { get; private set; }

        /// <summary>
        /// Puts a card on the lines.
        /// </summary>
        /// <param name="card">The card that was plugged in.</param>
        public void Connect(NDBusDeviceBase card)
        {
            _cards.Add(card);
            card.InterruptBitsChanged += OnCardBitsChanged;
            Recalculate();
        }

        /// <summary>
        /// Takes a card off the lines.
        /// </summary>
        /// <param name="card">The card that was taken out.</param>
        public void Disconnect(NDBusDeviceBase card)
        {
            card.InterruptBitsChanged -= OnCardBitsChanged;
            _cards.Remove(card);
            Recalculate();
        }

        private void OnCardBitsChanged(NDBusDeviceBase card)
        {
            Recalculate();
        }

        private void Recalculate()
        {
            ushort bits = 0;
            for (int i = 0; i < _cards.Count; i++)
            {
                bits |= _cards[i].InterruptBits;
            }
            Bits = bits;
            _cpu.SetExternalInterruptLines(bits);
        }
    }
}
