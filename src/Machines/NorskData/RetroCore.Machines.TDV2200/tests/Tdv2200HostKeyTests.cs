//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>The keys of the PC this terminal keeps for itself.</summary>
    [TestFixture]
    public class Tdv2200HostKeyTests
    {
        /// <summary>
        /// F11 is HJELP, and MODE with Ctrl, which opens the set-up menu. A host takes F11 for full
        /// screen unless the machine claims it, and then the set-up menu cannot be opened.
        /// </summary>
        [Test]
        public void F11_BelongsToTheTerminal()
        {
            MachineAttribute machine = (MachineAttribute)Attribute.GetCustomAttribute(typeof(TDV2200Machine), typeof(MachineAttribute))!;
            Assert.That(machine.ClaimedHostKeys, Does.Contain(HostKey.F11));
        }
    }
}
