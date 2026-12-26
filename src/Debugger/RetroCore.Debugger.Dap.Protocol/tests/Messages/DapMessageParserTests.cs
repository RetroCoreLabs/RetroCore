//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;
using System.Text.Json;
using RetroCore.Debugger.Dap.Protocol.Framing;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Serialization;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Protocol.Tests.Messages
{
    /// <summary>
    /// Validates <see cref="DapMessageParser"/> dispatch on the <c>"type"</c>
    /// discriminator and round-trips the base messages through the shared
    /// <see cref="DapJsonOptions"/> options.
    /// </summary>
    [TestFixture]
    public class DapMessageParserTests
    {
        [Test]
        public void Parser_ReturnsDapRequest_ForRequestType()
        {
            string json = "{\"seq\":17,\"type\":\"request\",\"command\":\"initialize\"}";
            byte[] body = Encoding.UTF8.GetBytes(json);
            DapMessage msg = DapMessageParser.Parse(body);
            Assert.That(msg, Is.InstanceOf<DapRequest>());
            DapRequest req = (DapRequest)msg;
            Assert.That(req.Seq, Is.EqualTo(17));
            Assert.That(req.Command, Is.EqualTo("initialize"));
            Assert.That(req.Type, Is.EqualTo("request"));
        }

        [Test]
        public void Parser_ReturnsDapResponse_ForResponseType()
        {
            string json = "{\"seq\":2,\"type\":\"response\",\"request_seq\":17,\"success\":true,\"command\":\"initialize\"}";
            byte[] body = Encoding.UTF8.GetBytes(json);
            DapMessage msg = DapMessageParser.Parse(body);
            Assert.That(msg, Is.InstanceOf<DapResponse>());
            DapResponse resp = (DapResponse)msg;
            Assert.That(resp.RequestSeq, Is.EqualTo(17));
            Assert.That(resp.Success, Is.True);
            Assert.That(resp.Command, Is.EqualTo("initialize"));
        }

        [Test]
        public void Parser_ReturnsDapEvent_ForEventType()
        {
            string json = "{\"seq\":3,\"type\":\"event\",\"event\":\"stopped\"}";
            byte[] body = Encoding.UTF8.GetBytes(json);
            DapMessage msg = DapMessageParser.Parse(body);
            Assert.That(msg, Is.InstanceOf<DapEvent>());
            DapEvent evt = (DapEvent)msg;
            Assert.That(evt.Event, Is.EqualTo("stopped"));
        }

        [Test]
        public void Parser_MissingType_Throws()
        {
            string json = "{\"seq\":1}";
            byte[] body = Encoding.UTF8.GetBytes(json);
            Assert.That(() => DapMessageParser.Parse(body), Throws.InstanceOf<FormatException>());
        }

        [Test]
        public void Parser_UnknownType_Throws()
        {
            string json = "{\"seq\":1,\"type\":\"chimera\"}";
            byte[] body = Encoding.UTF8.GetBytes(json);
            Assert.That(() => DapMessageParser.Parse(body), Throws.InstanceOf<FormatException>());
        }

        [Test]
        public void DapRequest_SerialisesWithCamelCase()
        {
            // Caller only has a DapMessage reference; Serialize() must pick up the
            // runtime type so derived fields (command) are written.
            DapMessage req = new DapRequest { Seq = 1, Command = "setBreakpoints" };
            byte[] bytes = DapMessageParser.Serialize(req);
            string json = Encoding.UTF8.GetString(bytes);
            Assert.That(json, Does.Contain("\"seq\":1"));
            Assert.That(json, Does.Contain("\"type\":\"request\""));
            Assert.That(json, Does.Contain("\"command\":\"setBreakpoints\""));
        }

        [Test]
        public void DapResponse_OmitsNullBody()
        {
            DapResponse resp = new DapResponse
            {
                Seq = 1,
                RequestSeq = 0,
                Success = true,
                Command = "pause",
                Body = null,
                Message = null
            };
            string json = JsonSerializer.Serialize(resp, DapJsonOptions.Default);
            Assert.That(json, Does.Not.Contain("\"body\":"));
            Assert.That(json, Does.Not.Contain("\"message\":"));
        }
    }
}
