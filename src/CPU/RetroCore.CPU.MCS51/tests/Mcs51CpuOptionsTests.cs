//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Testing;

namespace RetroCore.CPU.MCS51.Tests
{
    [TestFixture]
    public class Mcs51CpuOptionsTests
    {
        [Test]
        public void TheOptions_FollowTheRuleOfEveryCpu()
        {
            CpuOptionsCheck.FollowTheRule(CpuTimings.Normal, options => new Mcs51Cpu(Mcs51TestFixture.BuildBus(new byte[0x10000], new byte[0x10000]), Mcs51Variant.I8051, options));
        }
    }
}
