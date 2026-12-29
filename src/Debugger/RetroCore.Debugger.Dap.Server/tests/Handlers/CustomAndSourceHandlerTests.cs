//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Handlers
{
    /// <summary>Per-handler tests for source/modules/cancel and libdap custom commands.</summary>
    [TestFixture]
    public class CustomAndSourceHandlerTests
    {
        private MockMachine _machine = null!;
        private DapDebugSession _session = null!;
        private InProcessTransport _transport = null!;
        private DapClient _client = null!;

        [SetUp]
        public void Setup()
        {
            _machine = MockMachine.Create();
            _session = new DapDebugSession();
            _session.Attach(_machine);
            _transport = new InProcessTransport(_session);
            _client = new DapClient(_transport);
            _transport.Open();
        }

        [TearDown]
        public void Teardown()
        {
            _client.Dispose();
            _transport.Dispose();
            _session.Dispose();
        }

        [Test]
        public void Modules_EmptyInBaseImpl_ReturnsEmptyList()
        {
            ModulesResponseBody body = _client.Modules();
            Assert.That(body.Modules, Is.Empty);
        }

        [Test]
        public void LoadedSources_EmptyInBaseImpl_ReturnsEmptyList()
        {
            LoadedSourcesResponseBody body = _client.LoadedSources();
            Assert.That(body.Sources, Is.Empty);
        }

        [Test]
        public void Source_WithoutAFile_IsRefused()
        {
            var resp = _client.SendRequest(DapCommands.Source, new Protocol.Requests.SourceRequest());
            Assert.That(resp.Success, Is.False);
            Assert.That(resp.Message, Does.Contain("no source file"));
        }

        [Test]
        public void SymbolList_UnderItsOldName_AnswersTheSame()
        {
            var resp = _client.SendRequest("$symbols/list", new Protocol.Requests.SymbolListRequest());

            Assert.That(resp.Success, Is.True, resp.Message);
            Assert.That(resp.Command, Is.EqualTo("$symbols/list"));
            Assert.That(DapClient.DeserializeBody<SymbolListResponseBody>(resp).Symbols, Is.Empty);
        }

        [Test]
        public void SymbolList_EmptyInBaseImpl()
        {
            SymbolListResponseBody body = _client.SymbolList();
            Assert.That(body.Symbols, Is.Empty);
        }

        [Test]
        public void ConsoleEnable_Succeeds()
        {
            _client.ConsoleEnable(terminal: 192, enable: true);
            // Nothing visible without a console hook; just verifying the handler returns success.
            Assert.Pass();
        }

        [Test]
        public void ConsoleWrite_PlainAndHex_BothSucceed()
        {
            _client.ConsoleWrite(terminal: 192, input: "hello");
            _client.ConsoleWrite(terminal: 192, input: "0d0a", hex: true);
            Assert.Pass();
        }

        [Test]
        public void Cancel_AlwaysSucceeds()
        {
            var resp = _client.SendRequest(DapCommands.Cancel, new Protocol.Requests.CancelRequest { RequestId = 42 });
            Assert.That(resp.Success, Is.True);
        }

        [Test]
        public void UnknownCommand_ReturnsNotSupported()
        {
            var resp = _client.SendRequest("wildly-unknown", new { });
            Assert.That(resp.Success, Is.False);
            Assert.That(resp.Message, Does.Contain("not supported"));
        }
    }
}
