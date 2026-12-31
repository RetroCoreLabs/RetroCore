//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Testing;

namespace RetroCore.CPU.MC6809.Tests
{
    [TestFixture]
    public class CpuMC6809OptionsTests
    {
        [Test]
        public void TheOptions_FollowTheRuleOfEveryCpu()
        {
            CpuOptionsCheck.FollowTheRule(CpuTimings.Normal, options => new CpuMC6809(new CpuMC6809TestFixture.TestBus(), options));
        }
    }
}
