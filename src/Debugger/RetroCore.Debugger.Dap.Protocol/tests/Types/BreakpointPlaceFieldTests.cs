//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json;
using NUnit.Framework;
using RetroCore.Debugger.Dap.Protocol.Types;

namespace RetroCore.Debugger.Dap.Protocol.Tests.Types
{
    /// <summary>
    /// The optional fields that say where a break point is.
    /// </summary>
    [TestFixture]
    public sealed class BreakpointPlaceFieldTests
    {
        [TestCase("{\"instructionReference\":\"0x10\",\"program\":3}", "3")]
        [TestCase("{\"instructionReference\":\"0x10\",\"program\":\"context:3\"}", "context:3")]
        [TestCase("{\"instructionReference\":\"0x10\"}", null)]
        public void Program_IsANumberOrText(string json, string? program)
        {
            InstructionBreakpoint read = JsonSerializer.Deserialize<InstructionBreakpoint>(json)!;
            Assert.That(read.Program, Is.EqualTo(program));
        }

        /// <summary>
        /// A client that does not know the fields sees none of them.
        /// </summary>
        [Test]
        public void AnAnswerWithoutThem_DoesNotNameThem()
        {
            JsonSerializerOptions options = new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };
            string json = JsonSerializer.Serialize(new Breakpoint { Id = 1, Verified = true }, options);
            Assert.That(json, Does.Not.Contain("processor").And.Not.Contain("program").And.Not.Contain("addressSpace"));
        }
    }
}
