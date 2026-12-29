//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Serialization;
using RetroCore.Debugger.Dap.Protocol.Types;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Protocol.Tests.Types
{
    /// <summary>
    /// The access type of a break point on data is optional in the standard: whether it was given goes
    /// over the wire too.
    /// </summary>
    [TestFixture]
    public class DataBreakpointWireTests
    {
        [Test]
        public void WithoutAnAccessType_TheFieldIsNotSent()
        {
            string json = JsonSerializer.Serialize(new DataBreakpoint { DataId = "reg:A" }, DapJsonOptions.Default);

            Assert.That(json, Does.Not.Contain("accessType"));
            DataBreakpoint back = JsonSerializer.Deserialize<DataBreakpoint>(json, DapJsonOptions.Default)!;
            Assert.That(back.HasAccessType, Is.False);
        }

        [TestCase(DapDataAccessType.Read, "\"accessType\":\"read\"")]
        [TestCase(DapDataAccessType.Write, "\"accessType\":\"write\"")]
        [TestCase(DapDataAccessType.ReadWrite, "\"accessType\":\"readWrite\"")]
        public void WithAnAccessType_ItArrives(DapDataAccessType access, string sent)
        {
            string json = JsonSerializer.Serialize(new DataBreakpoint { DataId = "reg:A", AccessType = access }, DapJsonOptions.Default);

            Assert.That(json, Does.Contain(sent));
            DataBreakpoint back = JsonSerializer.Deserialize<DataBreakpoint>(json, DapJsonOptions.Default)!;
            Assert.That(back.HasAccessType, Is.True);
            Assert.That(back.AccessType, Is.EqualTo(access));
        }
    }
}
