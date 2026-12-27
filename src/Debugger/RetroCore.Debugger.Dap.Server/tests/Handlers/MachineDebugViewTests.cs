//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Abstractions;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Handlers
{
    /// <summary>
    /// A machine's own debugger views (<see cref="IMachineDebugViews"/>): the session lists them
    /// after its own views and asks the machine for their lines.
    /// </summary>
    [TestFixture]
    public class MachineDebugViewTests
    {
        private MockMachineWithViews _machine = null!;
        private DapDebugSession _session = null!;
        private InProcessTransport _transport = null!;
        private DapClient _client = null!;

        [SetUp]
        public void Setup()
        {
            _machine = MockMachineWithViews.Create();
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
        public void Scopes_ListTheMachinesViewsAfterTheRegisters()
        {
            ScopesResponseBody body = _client.Scopes(frameId: 0);

            Assert.That(body.Scopes, Has.Count.EqualTo(3));
            Assert.That(body.Scopes[0].Name, Is.EqualTo("Registers"));
            Assert.That(body.Scopes[1].Name, Is.EqualTo("Levels"));
            Assert.That(body.Scopes[1].VariablesReference, Is.EqualTo(MockMachineWithViews.LevelsReference));
            Assert.That(body.Scopes[1].Expensive, Is.False);
            Assert.That(body.Scopes[2].Name, Is.EqualTo("Lines"));
            Assert.That(body.Scopes[2].VariablesReference, Is.EqualTo(MockMachineWithViews.LinesReference));
            Assert.That(body.Scopes[2].Expensive, Is.True);
        }

        [Test]
        public void Scopes_LeaveOutAViewWithANumberOfTheDebuggersOwn()
        {
            _machine.AlsoOfferViewWithDebuggerNumber = true;

            ScopesResponseBody body = _client.Scopes(frameId: 0);

            Assert.That(body.Scopes, Has.Count.EqualTo(3));
            for (int i = 0; i < body.Scopes.Count; i++)
            {
                Assert.That(body.Scopes[i].Name, Is.Not.EqualTo("Wrong number"));
            }
        }

        [Test]
        public void Variables_OfAMachineView_ComeFromTheMachine()
        {
            VariablesResponseBody vars = _client.Variables(MockMachineWithViews.LevelsReference);

            Assert.That(vars.Variables, Has.Count.EqualTo(2));
            Assert.That(vars.Variables[0].Name, Is.EqualTo("Current level"));
            Assert.That(vars.Variables[0].Value, Is.EqualTo("3"));
            Assert.That(vars.Variables[0].Type, Is.EqualTo("level"));
            Assert.That(vars.Variables[0].VariablesReference, Is.EqualTo(0));
            Assert.That(vars.Variables[1].Name, Is.EqualTo("Level 3"));
            Assert.That(vars.Variables[1].VariablesReference, Is.EqualTo(MockMachineWithViews.Level3Reference));
        }

        [Test]
        public void Variables_BelowALineThatOpens_ComeFromTheMachine()
        {
            VariablesResponseBody vars = _client.Variables(MockMachineWithViews.Level3Reference);

            Assert.That(vars.Variables, Has.Count.EqualTo(2));
            Assert.That(vars.Variables[0].Name, Is.EqualTo("P"));
            Assert.That(vars.Variables[0].Value, Is.EqualTo("001234"));
            Assert.That(vars.Variables[1].Name, Is.EqualTo("A"));
            Assert.That(vars.Variables[1].Value, Is.EqualTo("000042"));
        }

        [Test]
        public void Variables_OfANumberTheMachineDoesNotKnow_AreEmpty()
        {
            VariablesResponseBody vars = _client.Variables(MachineDebugViewReferences.Base + 999);

            Assert.That(vars.Variables, Is.Empty);
            Assert.That(_machine.VariableRequests, Is.EqualTo(1));
        }

        [Test]
        public void Variables_OfTheRegisters_AreNotAskedOfTheMachine()
        {
            ScopesResponseBody scopes = _client.Scopes(frameId: 0);
            VariablesResponseBody vars = _client.Variables(scopes.Scopes[0].VariablesReference);

            Assert.That(vars.Variables.Count, Is.GreaterThan(0));
            Assert.That(_machine.VariableRequests, Is.EqualTo(0));
        }
    }
}
