//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Buses.NDBus;
using RetroCore.CPU.ND500;
using CpuND5000UC = RetroCore.CPU.Microcode.ND5000UC.CpuND5000UC;

namespace RetroCore.Machines.ND100
{
    /// <content>
    /// Puts ND-500 and ND-5000 processors behind their cards with the sizes a real SINTRAN needs.
    /// The joining itself is in <c>AttachNd5000Cpu</c>, <c>AttachNd5000MicrocodeCpu</c> and
    /// <c>AttachNd500Cpu</c>.
    /// </content>
    public partial class ND100Machine
    {
        /// <summary>
        /// The ND-5000's own memory: 16 MB for its segments. The mailbox and the shared program are
        /// in the memory of the card, not here.
        /// </summary>
        private const uint Nd5000OwnMemoryBytes = 16u * 1024u * 1024u;

        /// <summary>68000 instructions the control processor card runs for each tick of the Octobus. Must not be 0, or its firmware stands still.</summary>
        private const int AccpInstructionsPerTick = 64;

        /// <summary>Puts one more ND-5000 processor on the Octobus, on the next free number (1 to 4).</summary>
        /// <param name="octobus">The Octobus card.</param>
        /// <returns>The processor and its station.</returns>
        /// <exception cref="InvalidOperationException">There are four already.</exception>
        public Nd5000CpuAttachment AddNd5000Processor(NDBusOctobus octobus)
        {
            int number = 1;
            while (_nd5000Cpus.ContainsKey(number)) number++;
            if (number > 4) throw new InvalidOperationException("The Octobus has four ND-5000 processors already.");

            var ownBus = new RetroCore.SystemBus.MachineBuilder().Memory().Ram(0, Nd5000OwnMemoryBytes - 1, "RAM").Build();
            CpuND500 cpu = new CpuND500(new Registers(), ownBus);

            // A fetch while the program address translation is off means the processor was started
            // without a valid context. It then traps, and does not run through zeros for ever.
            cpu.TrapUnmappedFetch = true;

            Nd5000CpuAttachment added = AttachNd5000Cpu(octobus, number, cpu: cpu);

            // With ND500_MONLOG set, every message, monitor call and answer goes to a file, one per station.
            added.Bridge?.OpenMonLogFromEnvironment("st" + added.StationNumber);
            return added;
        }

        /// <summary>Puts an ND-5000 processor that runs the real microcode on the Octobus.</summary>
        /// <param name="octobus">The Octobus card.</param>
        /// <param name="microcodeFile">The control store image (MICRO-5800-B30, 262,144 bytes).</param>
        /// <param name="realControlProcessor">Also put in the real control processor card (68000 with its own firmware).</param>
        /// <returns>The processor and its station.</returns>
        /// <remarks>
        /// SINTRAN talks to the control processor built into the processor's station (70 octal). The real
        /// card answers at station 10 hexadecimal beside it and shares the control store.
        /// </remarks>
        public Nd5000MicrocodeCpuAttachment AddNd5000MicrocodeProcessor(NDBusOctobus octobus, string microcodeFile, bool realControlProcessor)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(microcodeFile);

            // SINTRAN keeps offsets into the shared memory in the mailbox pointers, so the processor
            // sees that memory from address 0.
            Nd5000MicrocodeCpuAttachment added = AttachNd5000MicrocodeCpu(octobus, cpu, portBZeroBasedMpm: true);
            if (realControlProcessor) AttachAccpFirmware(added.Station, octobus, AccpInstructionsPerTick);
            return added;
        }

        /// <summary>Puts an ND-500 processor that runs the real microcode behind the 3022 interface card.</summary>
        /// <param name="card">The interface card.</param>
        /// <param name="microcodeFile">The control store image (CONT-STORE-10611, 147,456 bytes).</param>
        /// <returns>The processor as the card sees it.</returns>
        /// <exception cref="InvalidOperationException">The processor did not take the control store.</exception>
        public CpuND500UCAdapter AddNd500MicrocodeProcessor(NDBusND500IF card, string microcodeFile)
        {
            var store = new RetroCore.CPU.Microcode.ND500UC.ControlStore();
            store.LoadImage(microcodeFile);

            CpuND500UCAdapter added = card.AttachMicrowordCpu(new RetroCore.CPU.Microcode.ND500UC.CpuND500UC(store));
            if (!added.ControlStoreLoaded) throw new InvalidOperationException("The ND-500 did not take the microcode in " + microcodeFile);
            return added;
        }
    }
}
