//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.Buses.NDBus.SharedMemory;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    // The real control processor card (ACCP), when one is attached.
    public partial class NDBusOctobus
    {
        #region Real ACCP card (opt-in)

        // The real ND-324716 card, when one has been attached. Null in every existing setup:
        // the emulated command layer in OctobusND5000Station stays the default, and this
        // sits BESIDE it rather than replacing it. Ronny's call, 2026-08-04.
        private AccpOctobusStation? _accpStation;

        /// <summary>
        /// The real ACCP card on this bus, or null when only the emulated station is present.
        /// </summary>
        public AccpOctobusStation? AccpStation => _accpStation;

        /// <summary>
        /// MC68000 instructions to advance the real ACCP on each card tick.
        /// </summary>
        /// <remarks>
        /// Instructions, not clock cycles - that is what the ACCP machine's Run budget counts.
        /// Zero means the card does not advance at all. That is deliberately the default for a
        /// card attached without a budget: a stuck-looking card is easier to spot than a card
        /// silently eating host time. <see cref="AttachAccpCard"/> sets a real value.
        /// </remarks>
        public int AccpInstructionsPerClock { get; set; }

        /// <summary>
        /// Put a real ACCP on this bus and have <see cref="Clock"/> advance it.
        /// </summary>
        /// <param name="machine">
        /// The MC68000 machine running the real firmware.
        /// </param>
        /// <param name="stationNumber">
        /// The card's octobus station number.
        /// </param>
        /// <param name="instructionsPerClock">
        /// How far to advance the card on each tick.
        /// </param>
        /// <returns>
        /// The registered station.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="machine"/> is null.
        /// </exception>
        /// <remarks>
        /// <para><b>This does NOT displace the emulated station</b></para>
        /// The two occupy different station numbers and both stay registered. Nothing that
        /// relies on the emulated ACCP command layer changes behaviour by attaching this.
        /// <para><b>The card only lives while it is being run</b></para>
        /// Its firmware answers by transmitting some instructions after a frame arrives, so a
        /// card that is never advanced is indistinguishable from one that ignores commands.
        /// That is what <paramref name="instructionsPerClock"/> is for, and why
        /// <see cref="AccpOctobusStation.FramesDropped"/> is worth reading before blaming a
        /// protocol.
        /// </remarks>
        public AccpOctobusStation AttachAccpCard(
            RetroCore.Machines.Accp.AccpMachine machine,
            byte stationNumber,
            int instructionsPerClock)
        {
            if (machine == null)
            {
                throw new ArgumentNullException(nameof(machine));
            }

            if (_accpStation != null)
            {
                _fabric.UnregisterStation(_accpStation.StationNumber);
            }

            _accpStation = new AccpOctobusStation(machine, stationNumber);
            RegisterStation(_accpStation);   // also attaches the fabric
            AccpInstructionsPerClock = instructionsPerClock;

            return _accpStation;
        }

        #endregion
    }
}
