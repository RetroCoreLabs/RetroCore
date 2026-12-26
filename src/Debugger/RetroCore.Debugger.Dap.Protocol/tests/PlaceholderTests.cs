//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Reflection;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Protocol.Tests
{
    /// <summary>
    /// Placeholder test that keeps the test project compilable during scaffolding.
    /// Removed (or replaced) once real protocol tests land.
    /// </summary>
    [TestFixture]
    public class PlaceholderTests
    {
        /// <summary>Smoke test — package assembly has the expected name.</summary>
        [Test]
        public void Assembly_HasExpectedName()
        {
            Assembly? asm = typeof(DapProtocolAssemblyMarker).Assembly;
            Assert.That(asm.GetName().Name, Is.EqualTo("RetroCore.Debugger.Dap.Protocol"));
        }
    }
}
