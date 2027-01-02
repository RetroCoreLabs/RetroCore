//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Testing;

namespace RetroCore.CPU.Z80.Tests
{
    [TestFixture]
    public class CpuZ80OptionsTests
    {
        [Test]
        public void TheOptions_FollowTheRuleOfEveryCpu()
        {
            CpuOptionsCheck.FollowTheRule(CpuTimings.Normal | CpuTimings.Accurate, options => new CpuZ80(new CpuZ80TestFixture.TestBus(), options));
        }
    }
}
