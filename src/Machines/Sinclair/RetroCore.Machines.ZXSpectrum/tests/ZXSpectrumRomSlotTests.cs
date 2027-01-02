//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    /// <summary>
    /// Every model in the family lists its own ROM slots. <see cref="MachineRomAttribute"/> is not
    /// inherited, so a model that declares none has an empty ROM page in the settings, and a file
    /// picked for it is never looked at.
    /// </summary>
    [TestFixture]
    public class ZXSpectrumRomSlotTests
    {
        [TestCase(typeof(ZXSpectrumMachine))]
        [TestCase(typeof(ZXSpectrumPlusMachine))]
        [TestCase(typeof(ZXSpectrum128Machine))]
        [TestCase(typeof(ZXSpectrumPlus2Machine))]
        [TestCase(typeof(ZXSpectrum16KMachine))]
        public void TheModelDeclaresEverySlotItUses(Type model)
        {
            MachineBase machine = (MachineBase)Activator.CreateInstance(model)!;
            object[] declared = model.GetCustomAttributes(typeof(MachineRomAttribute), inherit: false);
            List<string> slots = new List<string>();
            for (int i = 0; i < declared.Length; i++) slots.Add(((MachineRomAttribute)declared[i]).Slot);
            List<string> used = new List<string>();
            for (int i = 0; i < machine.RomReport.Count; i++) used.Add(machine.RomReport[i].Slot);

            Assert.That(used, Is.Not.Empty);
            Assert.That(slots, Is.EqualTo(used));
        }
    }
}
