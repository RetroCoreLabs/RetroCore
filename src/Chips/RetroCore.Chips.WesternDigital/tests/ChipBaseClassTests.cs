//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.WesternDigital.SCSI.WD33C93;

namespace RetroCore.Chips.WesternDigital.Tests
{
    /// <summary>
    /// Every chip of the package is built on <see cref="ChipBase"/>.
    /// </summary>
    [TestFixture]
    public class ChipBaseClassTests
    {
        /// <summary>
        /// A class that can be made and that is a chip, by <see cref="IChip"/> or by its
        /// <see cref="ChipAttribute"/>, has <see cref="ChipBase"/> among its ancestors. A chip that is on another
        /// bus too holds its connection to that bus as a part.
        /// </summary>
        [Test]
        public void EveryChipClass_IsBuiltOnChipBase()
        {
            Type[] types = typeof(WD33C93A).Assembly.GetTypes();
            List<string> wrong = new List<string>();
            int chips = 0;
            for (int i = 0; i < types.Length; i++)
            {
                Type type = types[i];
                if (!type.IsClass || type.IsAbstract) continue;
                if (!typeof(IChip).IsAssignableFrom(type) && type.GetCustomAttribute<ChipAttribute>() == null) continue;
                chips++;
                if (!type.IsSubclassOf(typeof(ChipBase))) wrong.Add(type.FullName + " is built on " + type.BaseType);
            }

            Assert.That(chips, Is.GreaterThan(0), "the package has chips");
            Assert.That(wrong, Is.Empty, "chip classes that are not built on ChipBase");
        }
    }
}