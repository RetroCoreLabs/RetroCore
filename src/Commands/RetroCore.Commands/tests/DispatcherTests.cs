//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Commands.Tests.Samples;
using NUnit.Framework;

namespace RetroCore.Commands.Tests
{
    [TestFixture]
    public sealed class DispatcherTests
    {
        private CoreTestModule _module = null!;
        private CommandRegistry _registry = null!;
        private CommandDispatcher _dispatcher = null!;
        private TestContext _ctx = null!;

        [SetUp]
        public void SetUp()
        {
            _module = new CoreTestModule();
            _registry = new CommandRegistry();
            _registry.AddModule(_module);
            _dispatcher = new CommandDispatcher(_registry);
            _ctx = new TestContext();
            _registry.BindContext(_ctx);
        }

        [Test]
        public void Text_Dispatch_Invokes_Handler_With_String_Argument()
        {
            ICommandResult r = _dispatcher.InvokeText("echo hello", _ctx);
            Assert.That(r.Success, Is.True);
            Assert.That(_module.LastCalled, Is.EqualTo("echo"));
            Assert.That(_module.LastString, Is.EqualTo("hello"));
        }

        [Test]
        public void Text_Dispatch_Quoted_String_Preserves_Spaces()
        {
            ICommandResult r = _dispatcher.InvokeText("echo \"hello world\"", _ctx);
            Assert.That(r.Success, Is.True);
            Assert.That(_module.LastString, Is.EqualTo("hello world"));
        }

        [TestCase("echo hello world", "'echo' takes 1 word; 'world' is one too many")]
        [TestCase("add 5 7 9", "'add' takes 2 words; '9' is one too many")]
        [TestCase("add 5 7 -9", "'add' takes 2 words; '-9' is one too many")]
        [TestCase("throws now", "'throws' takes no words; 'now' is one too many")]
        [TestCase("disk.mount hd 0 --readonli", "'disk.mount' takes 2 words; '--readonli' is one too many (it has no such option)")]
        public void Text_Dispatch_AWordTooMany_IsAnError_AndTheCommandDoesNotRun(string line, string message)
        {
            ICommandResult r = _dispatcher.InvokeText(line, _ctx);

            Assert.That(r.Success, Is.False);
            Assert.That(r.ErrorMessage, Is.EqualTo(message));
            Assert.That(_module.LastCalled, Is.Null.Or.Empty, "the command did not run");
        }

        [TestCase("say one two  \"three\"")]
        [TestCase("disk.mount hd 0 --readonly")]
        public void Text_Dispatch_TheRestOfTheLineAndOptions_AreNotWordsTooMany(string line)
        {
            Assert.That(_dispatcher.InvokeText(line, _ctx).Success, Is.True);
        }

        [Test]
        public void Text_Dispatch_Invokes_With_Integer_Arguments()
        {
            ICommandResult r = _dispatcher.InvokeText("add 5 7", _ctx);
            Assert.That(r.Success, Is.True);
            Assert.That(r.ReturnValue, Is.EqualTo(12));
        }

        [Test]
        public void Text_Dispatch_Parses_Hex_Literal()
        {
            ICommandResult r = _dispatcher.InvokeText("add 0x10 0x20", _ctx);
            Assert.That(r.Success, Is.True);
            Assert.That(r.ReturnValue, Is.EqualTo(48));
        }

        [Test]
        public void Text_Dispatch_Supports_DottedPath_With_Space()
        {
            ICommandResult r = _dispatcher.InvokeText("disk mount scsi0 0", _ctx);
            Assert.That(r.Success, Is.True);
            Assert.That(_module.LastCalled, Is.EqualTo("disk.mount"));
            Assert.That(_module.LastString, Is.EqualTo("scsi0:0"));
        }

        // A dotted first word is the whole command: "port.mux 3270" is port.mux with 3270,
        // not the longer command port.mux.3270 (the console.mux 3270 start-script trap).
        [Test]
        public void Text_Dispatch_DottedFirstWord_IsNotJoinedWithItsArgument()
        {
            ICommandResult r = _dispatcher.InvokeText("port.mux 3270", _ctx);
            Assert.That(r.Success, Is.True);
            Assert.That(_module.LastCalled, Is.EqualTo("port.mux"));
            Assert.That(_module.LastString, Is.EqualTo("3270"));
        }

        // The spaced form still finds the longer command.
        [Test]
        public void Text_Dispatch_SpacedWords_StillReachTheLongerCommand()
        {
            ICommandResult r = _dispatcher.InvokeText("port mux 3270 on", _ctx);
            Assert.That(r.Success, Is.True);
            Assert.That(_module.LastCalled, Is.EqualTo("port.mux.3270"));
            Assert.That(_module.LastString, Is.EqualTo("on"));
        }

        [Test]
        public void Text_Dispatch_Supports_DottedPath_Directly()
        {
            ICommandResult r = _dispatcher.InvokeText("disk.mount scsi0 0", _ctx);
            Assert.That(r.Success, Is.True);
            Assert.That(_module.LastCalled, Is.EqualTo("disk.mount"));
        }

        [Test]
        public void Text_Dispatch_Applies_Boolean_Flag()
        {
            ICommandResult r = _dispatcher.InvokeText("disk mount scsi0 0 --readonly", _ctx);
            Assert.That(r.Success, Is.True);
            Assert.That(_module.LastFlag, Is.True);
        }

        // 2026-12-04: "machine.import --replace <file>" never reached the command. The "--replace"
        // word was taken as an option the command does not have, it took the file name as its value,
        // and both were thrown away. A word that starts with "--" and is not one of the command's own
        // options is an argument like any other and reaches the command as typed.
        [Test]
        public void Text_Dispatch_Rest_Argument_Keeps_A_Word_That_Starts_With_Two_Dashes()
        {
            ICommandResult r = _dispatcher.InvokeText("say --replace C:\\Exports\\dos.rcsetup", _ctx);
            Assert.That(r.Success, Is.True, r.ErrorMessage);
            Assert.That(_module.LastCalled, Is.EqualTo("say"));
            Assert.That(_module.LastString, Is.EqualTo("--replace C:\\Exports\\dos.rcsetup"));
        }

        [Test]
        public void Text_Dispatch_Plain_Argument_Takes_A_Word_That_Starts_With_Two_Dashes()
        {
            ICommandResult r = _dispatcher.InvokeText("echo --replace", _ctx);
            Assert.That(r.Success, Is.True, r.ErrorMessage);
            Assert.That(_module.LastString, Is.EqualTo("--replace"));
        }

        [Test]
        public void Text_Dispatch_Plain_Argument_Takes_A_Dashed_Word_With_A_Value_As_Typed()
        {
            ICommandResult r = _dispatcher.InvokeText("echo --net=user", _ctx);
            Assert.That(r.Success, Is.True, r.ErrorMessage);
            Assert.That(_module.LastString, Is.EqualTo("--net=user"));
        }

        [Test]
        public void Text_Dispatch_Own_Option_Is_Still_An_Option_Before_The_Arguments()
        {
            ICommandResult r = _dispatcher.InvokeText("disk mount --readonly scsi0 0", _ctx);
            Assert.That(r.Success, Is.True, r.ErrorMessage);
            Assert.That(_module.LastString, Is.EqualTo("scsi0:0"));
            Assert.That(_module.LastFlag, Is.True);
        }

        [Test]
        public void Ui_Invocation_Uses_Structured_Invocation()
        {
            ICommandInvocation inv = new Abstractions.Models.CommandInvocation(
                "disk.mount",
                new object?[] { "hawk0", 1 },
                new System.Collections.Generic.Dictionary<string, object?> { { "readonly", true } },
                CommandInvocationSource.Ui);
            ICommandResult r = _dispatcher.Invoke(inv, _ctx);
            Assert.That(r.Success, Is.True);
            Assert.That(_module.LastString, Is.EqualTo("hawk0:1"));
            Assert.That(_module.LastFlag, Is.True);
        }

        [Test]
        public void Unknown_Command_Returns_NotFound()
        {
            ICommandResult r = _dispatcher.InvokeText("nonexistent", _ctx);
            Assert.That(r.Success, Is.False);
            Assert.That(r.Kind, Is.EqualTo(CommandResultKind.NotFound));
        }

        [Test]
        public void Handler_Exception_Captured()
        {
            ICommandResult r = _dispatcher.InvokeText("throws", _ctx);
            Assert.That(r.Success, Is.False);
            Assert.That(r.Kind, Is.EqualTo(CommandResultKind.Exception));
            Assert.That(r.Exception, Is.Not.Null);
        }

        [Test]
        public void Inactive_Module_Returns_Inactive_Result()
        {
            CommandRegistry reg = new CommandRegistry();
            reg.AddModule(new Nd500TestModule());
            CommandDispatcher d = new CommandDispatcher(reg);
            TestContext ctx = new TestContext(host: null);
            reg.BindContext(ctx);

            ICommandResult r = d.InvokeText("domload something.dom", ctx);
            Assert.That(r.Success, Is.False);
            Assert.That(r.Kind, Is.EqualTo(CommandResultKind.Inactive));
        }

        // Before 2026-12-29 the value was dropped without a word and "--readonly false" meant true.
        [TestCase("disk.mount c 0 --readonly", true)]
        [TestCase("disk.mount c 0 --readonly true", true)]
        [TestCase("disk.mount c 0 --readonly false", false)]
        [TestCase("disk.mount --readonly false c 0", false)]
        [TestCase("disk.mount c 0 --readonly=false", false)]
        [TestCase("disk.mount c 0 --readonly=no", false)]
        [TestCase("disk.mount c 0", false)]
        [TestCase("disk.mount --readonly c 0", true)]
        public void YesNoOption_TakesItsValue(string line, bool expected)
        {
            ICommandResult r = _dispatcher.InvokeText(line, _ctx);
            Assert.That(r.Success, Is.True);
            Assert.That(_module.LastString, Is.EqualTo("c:0"));
            Assert.That(_module.LastFlag, Is.EqualTo(expected));
        }

        [Test]
        public void Resolve_Distinguishes_NotFound_Inactive_Active()
        {
            CommandRegistry reg = new CommandRegistry();
            reg.AddModule(new Nd500TestModule());
            CommandDispatcher d = new CommandDispatcher(reg);
            TestContext ctx = new TestContext(host: null);
            reg.BindContext(ctx);

            Assert.That(d.Resolve("nonexistent", ctx).Descriptor, Is.Null);
            ICommandResolution inactive = d.Resolve("domload", ctx);
            Assert.That(inactive.Descriptor, Is.Not.Null);
            Assert.That(inactive.IsActive, Is.False);

            ctx.SetHost(new Nd500Host());
            ICommandResolution active = d.Resolve("domload", ctx);
            Assert.That(active.IsActive, Is.True);
        }
    }
}
