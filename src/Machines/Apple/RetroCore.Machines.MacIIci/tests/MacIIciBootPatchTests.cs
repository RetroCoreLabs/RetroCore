//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Machines.MacIIci.BootPatches;

namespace RetroCore.Machines.MacIIci.Tests
{
    /// <summary>
    /// Boot-patch unit tests — each BP fires at its documented trigger and
    /// mutates CPU state per the legacy fix.
    /// </summary>
    [TestFixture]
    public class MacIIciBootPatchTests
    {
        private static MacIIciMachine NewMachine() => new MacIIciMachine();

        private static void StepPatch(MacIIciMachine machine, uint pc)
        {
            machine.Cpu68030.State.PC = pc;
            machine.BootPatches.Apply(machine.Cpu68030);
        }

        [Test]
        public void BP0_RedirectsTo_408000B8_And_IncrementsCounter()
        {
            MacIIciMachine machine = NewMachine();
            StepPatch(machine, 0x40000000u + MacIIciBootPatches.Bp0TriggerOffset);
            Assert.That(machine.Cpu68030.State.PC, Is.EqualTo(0x408000B8u));
            Assert.That(machine.BootPatches.Bp0FireCount, Is.EqualTo(1));
        }

        [Test]
        public void BP1_FiresOnce_OnPrevPc_AtTriggerOffset()
        {
            MacIIciMachine machine = NewMachine();
            // BP1 fires when the PREVIOUS PC was the trigger. Prime _prevPc by
            // calling Apply once with PC at the trigger so the next call sees
            // it as prevRomOff.
            machine.Cpu68030.State.PC = 0x40000000u + MacIIciBootPatches.Bp1TriggerOffset;
            machine.BootPatches.Apply(machine.Cpu68030);
            // Now PC moves on (simulating the JSR's destination).
            machine.Cpu68030.State.PC = 0x40805DE0u;
            machine.BootPatches.Apply(machine.Cpu68030);

            Assert.That(machine.BootPatches.Bp1Applied, Is.True);
            Assert.That(machine.Cpu68030.State.PC, Is.EqualTo(0x40801232u));
            Assert.That(machine.Cpu68030.State.D0, Is.EqualTo(0u));
        }

        [Test]
        public void BP3_FiresOnce_SetsD6Zero_AndPopsReturnAddress()
        {
            MacIIciMachine machine = NewMachine();
            // BP3 simulates RTS by reading 4 bytes from SSP and jumping there.
            // Set SSP to a known RAM address and write a return address there.
            machine.Cpu68030.State.SSP = 0x1000u;
            // Big-endian store 0xDEADBEEF at 0x1000-0x1003 via direct RAM.
            // We need the bus to read it — use the machine's bus via Cpu.
            machine.Cpu68030.State.D6 = 0xFFu;

            // Simulate writing return addr 0x40004000 to RAM[0x1000..0x1003].
            // The machine's RAM is private; access via the bus.
            machine.Bus.WriteMemory(0x1000u, 0x40);
            machine.Bus.WriteMemory(0x1001u, 0x00);
            machine.Bus.WriteMemory(0x1002u, 0x40);
            machine.Bus.WriteMemory(0x1003u, 0x00);

            StepPatch(machine, 0x40000000u + MacIIciBootPatches.Bp3TriggerOffset);
            Assert.That(machine.BootPatches.Bp3Applied, Is.True);
            Assert.That(machine.Cpu68030.State.D6, Is.EqualTo(0u));
            Assert.That(machine.Cpu68030.State.PC, Is.EqualTo(0x40004000u));
            Assert.That(machine.Cpu68030.State.SSP, Is.EqualTo(0x1004u));
        }

        [Test]
        public void BP4_FiresOnce_RedirectsTo_408435DA()
        {
            MacIIciMachine machine = NewMachine();
            StepPatch(machine, 0x40000000u + MacIIciBootPatches.Bp4TriggerOffset);
            Assert.That(machine.BootPatches.Bp4Applied, Is.True);
            Assert.That(machine.Cpu68030.State.PC, Is.EqualTo(0x408435DAu));
        }

        [Test]
        public void BP5_FiresOnce_RedirectsToA6_WithD6Zero()
        {
            MacIIciMachine machine = NewMachine();
            machine.Cpu68030.State.A6 = 0x12345678u;
            machine.Cpu68030.State.D6 = 0xFFu;
            StepPatch(machine, 0x40000000u + MacIIciBootPatches.Bp5TriggerOffset);
            Assert.That(machine.BootPatches.Bp5Applied, Is.True);
            Assert.That(machine.Cpu68030.State.PC, Is.EqualTo(0x12345678u));
            Assert.That(machine.Cpu68030.State.D6, Is.EqualTo(0u));
        }

        [Test]
        public void BP6_FiresUpToMax_RedirectsToA6_WithD6Zero()
        {
            MacIIciMachine machine = NewMachine();
            for (int i = 0; i < MacIIciBootPatches.MaxBP6Fires; i++)
            {
                machine.Cpu68030.State.A6 = 0x10000000u + (uint)i;
                machine.Cpu68030.State.D6 = 0xFFu;
                StepPatch(machine, 0x40000000u + MacIIciBootPatches.Bp6TriggerOffset);
                Assert.That(machine.Cpu68030.State.PC, Is.EqualTo(0x10000000u + (uint)i));
                Assert.That(machine.Cpu68030.State.D6, Is.EqualTo(0u));
            }
            Assert.That(machine.BootPatches.Bp6FireCount, Is.EqualTo(MacIIciBootPatches.MaxBP6Fires));
        }

        [Test]
        public void BP7_FiresOnce_RedirectsTo_40844D96()
        {
            MacIIciMachine machine = NewMachine();
            StepPatch(machine, 0x40000000u + MacIIciBootPatches.Bp7TriggerOffset);
            Assert.That(machine.BootPatches.Bp7Applied, Is.True);
            Assert.That(machine.Cpu68030.State.PC, Is.EqualTo(0x40844D96u));
        }

        [Test]
        public void BP8_FiresOnce_RedirectsTo_40844EA0()
        {
            MacIIciMachine machine = NewMachine();
            StepPatch(machine, 0x40000000u + MacIIciBootPatches.Bp8TriggerOffset);
            Assert.That(machine.BootPatches.Bp8Applied, Is.True);
            Assert.That(machine.Cpu68030.State.PC, Is.EqualTo(0x40844EA0u));
        }

        [Test]
        public void BP9_FiresOnce_ClearsD2_AtPostRouteResultEntry()
        {
            // BP9 forces D2 = 0 at POST_RouteResult so the routing logic
            // takes the normal-boot branch (bit 3 of POST_BootFlags = 0)
            // instead of the diagnostic path (bit 8 = 1). Per
            // DOCS/MacIIci_BIOS_POST_Analysis.md §"Fix Required for Normal Boot".
            MacIIciMachine machine = NewMachine();
            machine.Cpu68030.State.D2 = 0xDC000505u; // documented "failing test" D2
            StepPatch(machine, 0x40000000u + MacIIciBootPatches.Bp9TriggerOffset);
            Assert.That(machine.BootPatches.Bp9Applied, Is.True);
            Assert.That(machine.Cpu68030.State.D2, Is.EqualTo(0u));
            // PC must NOT be redirected — POST_RouteResult is allowed to run
            // to its own beq.b 0x400008fa normal-boot branch with D2 = 0.
            Assert.That(machine.Cpu68030.State.PC, Is.EqualTo(0x40000000u + MacIIciBootPatches.Bp9TriggerOffset));
        }

        [Test]
        public void BP2_FiresOnPrevPc_WithA0InMaskedRomRange()
        {
            MacIIciMachine machine = NewMachine();
            // Prime: previous PC at trigger.
            machine.Cpu68030.State.PC = 0x40000000u + MacIIciBootPatches.Bp2TriggerOffset;
            machine.Cpu68030.State.A0 = 0x00805000u; // masked ROM range [0x800000..0x880000)
            machine.BootPatches.Apply(machine.Cpu68030);
            // Next tick: prev PC was the trigger; A0 still in range → BP2 fires.
            machine.Cpu68030.State.PC = 0x4080DBB0u;
            machine.BootPatches.Apply(machine.Cpu68030);

            Assert.That(machine.BootPatches.Bp2FireCount, Is.EqualTo(1));
            Assert.That(machine.Cpu68030.State.PC, Is.EqualTo(0x4080DBECu));
            // A0 should now be the block header = (0x00805000 | 0x40000000) - 12.
            Assert.That(machine.Cpu68030.State.A0, Is.EqualTo(0x40804FF4u));
        }

        [Test]
        public void Reset_ClearsAllPatchCounters()
        {
            MacIIciMachine machine = NewMachine();
            StepPatch(machine, 0x40000000u + MacIIciBootPatches.Bp0TriggerOffset);
            Assert.That(machine.BootPatches.Bp0FireCount, Is.EqualTo(1));
            machine.BootPatches.Reset();
            Assert.That(machine.BootPatches.Bp0FireCount, Is.EqualTo(0));
            Assert.That(machine.BootPatches.BootPatchesActive, Is.True);
        }
    }
}
