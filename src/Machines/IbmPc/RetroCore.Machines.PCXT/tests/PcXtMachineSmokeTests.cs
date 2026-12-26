//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Storage;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.PCXT.Tests
{
    /// <summary>
    /// Smoke tests for the <see cref="PcXtMachine"/> integration capstone.
    /// These assert the machine constructs, resets, and runs a large instruction
    /// budget without throwing — NOT that it completes a BIOS POST (boot bring-up
    /// is an explicit follow-up that needs the CPU's hardware-interrupt poll). The
    /// machine is exercised without a BIOS so CI without a ROM still passes.
    /// </summary>
    [TestFixture]
    public class PcXtMachineSmokeTests
    {
        /// <summary>The machine constructs via the public parameterless ctor with bus + CPU + display wired.</summary>
        [Test]
        public void Construct_ParameterlessCtor_WiresBusCpuAndDisplay()
        {
            PcXtMachine machine = new PcXtMachine();

            Assert.That(machine, Is.Not.Null);
            Assert.That(machine.Bus, Is.Not.Null);
            Assert.That(machine.Cpu, Is.Not.Null);
            Assert.That(machine.Intel8086, Is.SameAs(machine.Cpu));

            // Every PC/XT chip is wired.
            Assert.That(machine.Pic, Is.Not.Null);
            Assert.That(machine.Pit, Is.Not.Null);
            Assert.That(machine.Ppi, Is.Not.Null);
            Assert.That(machine.Dma, Is.Not.Null);
            Assert.That(machine.Fdc, Is.Not.Null);
            Assert.That(machine.PostPort, Is.Not.Null);
            Assert.That(machine.Speaker, Is.Not.Null);

            // The capability interfaces are implemented.
            Assert.That(machine, Is.InstanceOf<IGraphicsMachine>());
            Assert.That(machine, Is.InstanceOf<IInputMachine>());
            Assert.That(machine, Is.InstanceOf<IAudioMachine>());
            Assert.That(machine, Is.InstanceOf<IConfigurableMachine>());

            // The display (IGraphicsMachine) and audio mixer (IAudioMachine) surfaces are non-null.
            IGraphicsMachine graphics = machine;
            Assert.That(graphics.Display, Is.Not.Null);
            Assert.That(graphics.Display, Is.SameAs(machine.Video));

            IAudioMachine audio = machine;
            Assert.That(audio.Mixer, Is.Not.Null);

            // The CPU starts halted-free and at the reset vector after the ctor's Reset().
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Stopped));
        }

        /// <summary>
        /// The construction reaches the 8086 reset vector. Real 8086 silicon resets
        /// to CS = 0xFFFF, IP = 0x0000 (linear 0xFFFF0 — the top 16 bytes of the 1 MB
        /// space, where the BIOS places its boot jump).
        /// </summary>
        [Test]
        public void Reset_LeavesCpuAtX86ResetVector()
        {
            PcXtMachine machine = new PcXtMachine();
            machine.Reset();

            // 8086 reset state: CS = 0xFFFF, IP = 0x0000 → linear 0xFFFF0.
            Assert.That(machine.Intel8086.Registers.State.CS, Is.EqualTo((ushort)0xFFFF));
            Assert.That(machine.Intel8086.Registers.State.IP, Is.EqualTo((ushort)0x0000));
            Assert.That(machine.Intel8086.LinearPC, Is.EqualTo(0xFFFF0u));
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Stopped));
        }

        /// <summary>The floppy storage slot is declared so the host can mount images.</summary>
        [Test]
        public void GetStorageSlots_ExposesFloppySlot()
        {
            PcXtMachine machine = new PcXtMachine();

            IReadOnlyList<StorageSlotDescriptor> slots = machine.GetStorageSlots();
            Assert.That(slots, Is.Not.Null);
            Assert.That(slots.Count, Is.GreaterThanOrEqualTo(1));

            bool foundFloppy = false;
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].SlotId == "floppy")
                {
                    foundFloppy = true;
                    break;
                }
            }
            Assert.That(foundFloppy, Is.True, "expected a 'floppy' storage slot");
        }

        /// <summary>
        /// The machine runs ~2,000,000 instructions without throwing and the CPU
        /// makes forward progress (instructions retired &gt; 0). Without a BIOS the
        /// machine does NOT POST — that is fine; we assert it RUNS, not that it boots.
        /// </summary>
        [Test]
        public void Run_TwoMillionInstructions_DoesNotThrowAndAdvances()
        {
            PcXtMachine machine = new PcXtMachine();
            machine.Reset();

            long before = machine.Intel8086.Registers.State.TotalInstructionsExecuted;

            long executed = 0;
            Assert.DoesNotThrow(() => executed = machine.Run(2_000_000));

            long after = machine.Intel8086.Registers.State.TotalInstructionsExecuted;

            // It either retired the full budget or halted early (HLT) — in both
            // cases it must have made progress without throwing.
            Assert.That(executed, Is.GreaterThan(0), "expected at least one instruction to retire");
            Assert.That(after, Is.GreaterThan(before), "CPU instruction counter must advance");
        }
    }
}
