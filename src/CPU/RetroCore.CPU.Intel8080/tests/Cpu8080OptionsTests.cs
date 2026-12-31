//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Testing;

namespace RetroCore.CPU.Intel8080.Tests
{
    [TestFixture]
    public class Cpu8080OptionsTests
    {
        [Test]
        public void TheOptions_FollowTheRuleOfEveryCpu()
        {
            CpuOptionsCheck.FollowTheRule(CpuTimings.Normal, options => new Cpu8080(new Cpu8080TestFixture.TestBus(), Cpu8080.CpuType.CPU8085, options));
        }
    }
}
