//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Machines.ND100;
using NUnit.Framework.Internal;

namespace RetroCore.Machines.ND100.Tests
{
    public class ND100_TestRomulus
    {

        ND100Machine machine;


        readonly ushort test_value = 0x7766;

        [Test]
        public void Test_ND100_1()
        {

            machine = new ND100Machine(MachineEnvironment.Test, "ND-100-1");

            Assert.That(machine, Is.Not.Null, "Machine created");

            Assert.Pass();


        }
    }
}
