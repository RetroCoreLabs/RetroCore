//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;

using RetroCore.Abstractions.Chips;
using RetroCore.Machines.Base;

using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Every part that a machine shows in its chip list has a name and a description of its own.
    /// </summary>
    /// <remarks>
    /// The chip list (<c>chip.list</c> and the Chip Inspector) shows the class name of a part that carries no
    /// <see cref="ChipAttribute"/>, with nothing about what the part is. This test builds every machine of the
    /// catalogue as the program does and looks at the same list.
    /// </remarks>
    [TestFixture]
    public sealed class EveryChipHasANameTests
    {
        /// <summary>
        /// On every machine of the catalogue, every part in the chip list carries a <see cref="ChipAttribute"/> with a
        /// name and a description.
        /// </summary>
        [Test]
        public void EveryPartInTheChipListOfEveryMachine_HasANameAndADescription()
        {
            List<Type> machines = EveryMachineStorageSlotGateTests.FindMachineTypes();
            Assert.That(machines.Count, Is.GreaterThan(20), "the machine DLLs were not found next to the test");

            StringBuilder problems = new StringBuilder();
            HashSet<Type> seen = new HashSet<Type>();
            for (int i = 0; i < machines.Count; i++)
            {
                LookAtMachine(machines[i], seen, problems);

                // Some machines have 1 GiB of RAM.
                GC.Collect();
            }
            TestContext.Out.WriteLine($"{machines.Count} machines, {seen.Count} classes of parts in their chip lists");
            Assert.That(problems.ToString(), Is.Empty);
        }

        // Adds one line for each class of part without a name or a description; a class is reported once.
        private static void LookAtMachine(Type type, HashSet<Type> seen, StringBuilder problems)
        {
            MachineBase machine = (MachineBase)Activator.CreateInstance(type)!;
            try
            {
                List<DiscoveredChip> chips = ChipDiscovery.CollectVisible(machine.Bus);
                for (int i = 0; i < chips.Count; i++)
                {
                    object chip = chips[i].Chip;
                    if (!seen.Add(chip.GetType())) continue;
                    ChipAttribute? metadata = ChipRegisterInspection.Metadata(chip);
                    if (metadata == null)
                    {
                        problems.AppendLine($"{chip.GetType().FullName}: no [Chip] attribute ({type.Name})");
                    }
                    else if (string.IsNullOrWhiteSpace(metadata.Name))
                    {
                        problems.AppendLine($"{chip.GetType().FullName}: [Chip] without a name ({type.Name})");
                    }
                    else if (string.IsNullOrWhiteSpace(metadata.Description))
                    {
                        problems.AppendLine($"{chip.GetType().FullName}: [Chip] without a description ({type.Name})");
                    }
                }
            }
            finally
            {
                if (machine is IDisposable disposable) disposable.Dispose();
            }
        }
    }
}
