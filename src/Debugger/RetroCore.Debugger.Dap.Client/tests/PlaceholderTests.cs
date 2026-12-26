//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Reflection;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Client.Tests
{
    /// <summary>Smoke test keeping the test project compilable during scaffolding.</summary>
    [TestFixture]
    public class PlaceholderTests
    {
        /// <summary>Package assembly has the expected name.</summary>
        [Test]
        public void Assembly_HasExpectedName()
        {
            Assembly asm = typeof(DapClientAssemblyMarker).Assembly;
            Assert.That(asm.GetName().Name, Is.EqualTo("RetroCore.Debugger.Dap.Client"));
        }
    }
}
