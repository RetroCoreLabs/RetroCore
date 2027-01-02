//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;

namespace RetroCore.Commands.BuiltIn.Tests
{
    /// <summary>
    /// Tests the <c>licences</c> command on the notices of the SCSI bus, a DLL this package uses.
    /// </summary>
    [TestFixture]
    public sealed class LicenceCommandModuleTests
    {
        [Test]
        public void Alone_ListsTheParts()
        {
            RecordingContext ctx = Run("licences");
            Assert.That(ctx.Sink.Lines, Does.Contain("  RetroCore.Devices.SCSI"));
        }

        [TestCase("licences scsi")]
        [TestCase("licenses RetroCore.Devices.SCSI")]
        public void WithAPart_ShowsItsNotices(string line)
        {
            RecordingContext ctx = Run(line);
            string text = string.Join("\n", ctx.Sink.Lines);
            Assert.That(text, Does.Contain("Copyright Olivier Galibert"));
            Assert.That(text, Does.Contain("2. Redistributions in binary form must reproduce the above copyright"));
        }

        [Test]
        public void WithAPartThatIsNotThere_SaysSo()
        {
            RecordingContext ctx = Run("licences nosuchpart");
            Assert.That(ctx.Sink.Errors, Has.Count.EqualTo(1));
            Assert.That(ctx.Sink.Errors[0], Does.Contain("nosuchpart"));
        }

        private static RecordingContext Run(string line)
        {
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new LicenceCommandModule());
            RecordingContext ctx = new RecordingContext();
            registry.BindContext(ctx);
            new CommandDispatcher(registry).InvokeText(line, ctx);
            return ctx;
        }
    }
}
