//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Machines.Accp;     // AccpMachine, AccpMachineConfig
// Aliased rather than a whole-namespace import: RetroCore.CPU.Microcode.ND5000UC also
// declares types whose names collide with the ND500 ones used elsewhere in this namespace.
using ControlStore = RetroCore.CPU.Microcode.ND5000UC.ControlStore;
using CpuND5000UC = RetroCore.CPU.Microcode.ND5000UC.CpuND5000UC;
using MicrowordCache = RetroCore.CPU.Microcode.ND5000UC.MicrowordCache;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Handle for a real ACCP coupled to an ND-5000 station.
    /// </summary>
    public sealed class Nd5000AccpAttachment
    {
        /// <summary>
        /// The MC68000 machine running the real ND-324716 firmware.
        /// </summary>
        public AccpMachine Machine { get; }

        /// <summary>
        /// The control store the firmware loads, the station reads and a CpuND5000UC executes.
        /// </summary>
        public ControlStore ControlStore { get; }

        /// <summary>
        /// The adapter joining the ACCP's link to <see cref="ControlStore"/>.
        /// </summary>
        public Nd5000ControlStoreSink Sink { get; }

        private Nd5000AccpAttachment(AccpMachine machine, ControlStore controlStore, Nd5000ControlStoreSink sink)
        {
            Machine = machine;
            ControlStore = controlStore;
            Sink = sink;
        }

        /// <summary>
        /// Join a real ACCP to an ND-5000 station, sharing one control store.
        /// </summary>
        /// <param name="station">
        /// The station whose control store the ACCP should load.
        /// </param>
        /// <param name="romPath">
        /// Override dump, or null for the built-in real firmware.
        /// </param>
        /// <param name="accpStationNumber">
        /// The ACCP's own octobus station number.
        /// </param>
        /// <returns>
        /// The attachment handle.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="station"/> is null.
        /// </exception>
        /// <remarks>
        /// Static, and deliberately independent of <c>ND100Machine</c>: joining an ACCP to a
        /// station needs a station and nothing else, so this can be built and tested without
        /// standing up a whole ND-100.
        /// </remarks>
        public static Nd5000AccpAttachment Create(
            OctobusND5000Station station,
            string? romPath = null,
            byte accpStationNumber = 0x10)
        {
            if (station == null)
            {
                throw new ArgumentNullException(nameof(station));
            }

            ControlStore store = new ControlStore();
            Nd5000ControlStoreSink sink = new Nd5000ControlStoreSink(store);

            AccpMachine machine = new AccpMachine(new AccpMachineConfig
            {
                RomPath = romPath,
                ControlStoreSink = sink,
                StationNumber = accpStationNumber,
            });

            // The station must read the SAME store the firmware writes, or the two halves
            // each hold a private truth again.
            station.AttachControlStore(store);

            return new Nd5000AccpAttachment(machine, store, sink);
        }

        /// <summary>
        /// Build a microword CPU that executes the control store this ACCP loads.
        /// </summary>
        /// <returns>
        /// A CPU sharing <see cref="ControlStore"/>.
        /// </returns>
        /// <remarks>
        /// <para><b>This closes the chain</b></para>
        /// Firmware writes through the sink, the store holds it, the station reads its config
        /// out of it, and the CPU returned here executes it. Every one of those is the same
        /// object.
        /// <para><b>Why sharing the decoded cache is safe HERE</b></para>
        /// The shared-store constructor is documented as safe because a control store is
        /// immutable "except for the ACCP microcode-load path" - which is exactly the path
        /// this class enables, so that caveat needed checking rather than assuming.
        /// <see cref="MicrowordCache"/> subscribes to
        /// <see cref="ControlStore.OnWordWritten"/> and re-decodes the affected word, so a
        /// load performed after the cache was built does invalidate it. A cache that did not
        /// would keep executing the microwords that were there before the load - and would
        /// look perfectly healthy doing it.
        /// </remarks>
        public CpuND5000UC CreateSharedCpu()
        {
            MicrowordCache cache = new MicrowordCache(ControlStore);
            return new CpuND5000UC(ControlStore, cache);
        }
    }
}
