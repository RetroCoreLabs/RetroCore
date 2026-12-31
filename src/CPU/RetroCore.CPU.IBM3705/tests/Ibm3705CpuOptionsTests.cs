//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.SystemBus;
using RetroCore.Testing;

namespace RetroCore.CPU.IBM3705.Tests
{
    [TestFixture]
    public class Ibm3705CpuOptionsTests
    {
        [Test]
        public void TheOptions_FollowTheRuleOfEveryCpu()
        {
            CpuOptionsCheck.FollowTheRule(CpuTimings.Normal, options => new Ibm3705Cpu(new MachineBuilder().Memory().Ram(0, 256 * 1024 - 1, "storage").Build(), Ibm3705Model.Ibm3705IIModelsEToH, 256 * 1024, options));
        }
    }
}
