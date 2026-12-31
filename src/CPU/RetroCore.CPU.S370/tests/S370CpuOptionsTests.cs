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

namespace RetroCore.CPU.S370.Tests
{
    [TestFixture]
    public class S370CpuOptionsTests
    {
        [Test]
        public void TheOptions_FollowTheRuleOfEveryCpu()
        {
            CpuOptionsCheck.FollowTheRule(CpuTimings.Fast, options => new S370Cpu(new MachineBuilder().Memory().Ram(0, S370TestFixture.DefaultStorage - 1, "main storage").Build(), S370Model.System370, S370TestFixture.DefaultStorage, options));
        }
    }
}
