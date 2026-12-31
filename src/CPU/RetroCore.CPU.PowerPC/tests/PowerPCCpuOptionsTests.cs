//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Testing;

namespace RetroCore.CPU.PowerPC.Tests
{
    [TestFixture]
    public class PowerPCCpuOptionsTests
    {
        [Test]
        public void TheOptions_FollowTheRuleOfEveryCpu()
        {
            CpuOptionsCheck.FollowTheRule(CpuTimings.Fast, options => new PowerPCCpu(new TestBus(), CpuLevel.G3_750, options));
        }
    }
}
