//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Debugger.Abstractions.Symbols;

namespace RetroCore.Commands.BuiltIn.Tests
{
    /// <summary>
    /// The <c>symbol.*</c> commands on a machine that is no Norsk Data machine. What they print is
    /// tested in the ND-100's tests, where they come from.
    /// </summary>
    [TestFixture]
    public sealed class SymbolCommandModuleTests
    {
        private FakeLoaderMachine _machine = null!;
        private RecordingContext _ctx = null!;
        private CommandDispatcher _dispatcher = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new FakeLoaderMachine();
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new SymbolCommandModule());
            _dispatcher = new CommandDispatcher(registry);
            _ctx = new RecordingContext { Host = _machine };
            registry.BindContext(_ctx);
        }

        [Test]
        public void AddListAndClear_WorkOnAnyMachine()
        {
            _dispatcher.InvokeText("symbol.add 0x1000 START --kind function", _ctx);

            Assert.That(_ctx.Sink.Errors, Is.Empty);
            ISymbolProvider symbols = _machine.Cpu.SymbolProvider!;
            Assert.That(symbols.TryResolveExactAddress(0x1000, out SymbolEntry entry), Is.True);
            Assert.That(entry.Name, Is.EqualTo("START"));
            Assert.That(entry.Kind, Is.EqualTo(SymbolKind.Function));

            _dispatcher.InvokeText("symbol.list", _ctx);
            Assert.That(_ctx.Sink.Lines, Does.Contain("Total symbols: 1"));

            _dispatcher.InvokeText("symbol.clear", _ctx);
            Assert.That(symbols.EnumerateSymbols().Count, Is.EqualTo(0));
            Assert.That(_ctx.Sink.Errors, Is.Empty);
        }

        [TestCase("symbol.load ", "START=0x1000")]
        [TestCase("symbol.load --kernel ", "00001000 T START")]
        public void Load_ReadsAFile_OnAnyMachine(string command, string line)
        {
            string file = Path.Combine(TestContext.CurrentContext.WorkDirectory, "symbols-" + Guid.NewGuid().ToString("N") + ".txt");
            File.WriteAllLines(file, new[] { line });
            try
            {
                _dispatcher.InvokeText(command + "\"" + file + "\"", _ctx);

                Assert.That(_ctx.Sink.Errors, Is.Empty);
                Assert.That(_machine.Cpu.SymbolProvider!.TryResolveExactAddress(0x1000, out SymbolEntry entry), Is.True);
                Assert.That(entry.Name, Is.EqualTo("START"));
            }
            finally
            {
                File.Delete(file);
            }
        }

        [TestCase("symbol.add 0x1000 START")]
        [TestCase("symbol.list")]
        [TestCase("symbol.clear")]
        [TestCase("symbol.load names.txt")]
        public void WithNoMachine_EveryCommandSaysSo(string command)
        {
            _ctx.Host = null;

            _dispatcher.InvokeText(command, _ctx);

            Assert.That(_ctx.Sink.Errors, Is.EqualTo(new[] { "No machine attached. Use 'machine.start <id>' first." }));
        }
    }
}
