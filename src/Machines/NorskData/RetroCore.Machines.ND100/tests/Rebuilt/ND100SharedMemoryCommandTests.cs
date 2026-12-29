//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Debugger.Dap.Server;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// <c>mem.dump</c> and <c>mem.write</c>, the memory commands every machine has, on the ND-100:
    /// an address is a word, a word is two bytes with the high byte first, and numbers are octal.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class ND100SharedMemoryCommandTests
    {
        private const uint Start = 512; // 1000 octal

        private ND100Machine _machine = null!;
        private DapDebugSession _session = null!;
        private SetUpScriptRunner _run = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            _session = new DapDebugSession();
            _session.Attach(_machine);
            _run = new SetUpScriptRunner(_machine, _session);
        }

        [TearDown]
        public void TearDown()
        {
            _session.Dispose();
        }

        [Test]
        public void MemWrite_Words_PutsThemAtTheAddressesThatFollow()
        {
            _run.RunText("mem.write --physical --words 1000 044004 134004 124376");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(Word(Start), Is.EqualTo(0x4804));
            Assert.That(Word(Start + 1), Is.EqualTo(0xB804));
            Assert.That(Word(Start + 2), Is.EqualTo(0xA8FE));
        }

        [Test]
        public void MemDump_Words_ShowsOctalWords_AndTheLineAddressesCountWords()
        {
            for (uint i = 0; i < 16; i++) _machine.mem.Bus.WriteMemory16((Start + i) << 1, (ushort)(0x4100 + i));

            _run.RunText("mem.dump 1000 --physical --words --count=16");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines, Has.Count.EqualTo(2));
            Assert.That(_run.Lines[0], Does.Match("^0*1000  040400 040401 040402 040403 040404 040405 040406 040407 "));
            Assert.That(_run.Lines[1], Does.Match("^0*1010  040410 040411 "));
        }

        [Test]
        public void MemDump_Bytes_LineAddressesCountWordsToo()
        {
            _machine.mem.Bus.WriteMemory16((Start + 8) << 1, 0x1234);

            _run.RunText("mem.dump 1000 --physical --count=32");

            Assert.That(_run.Lines[1], Does.Match("^0*1010  12 34 00 "));
        }

        [TestCase("--words ")]
        [TestCase("")]
        public void MemDump_AsWrite_GivesLinesThatPutTheMemoryBack(string words)
        {
            for (uint i = 0; i < 10; i++) _machine.mem.Bus.WriteMemory16((Start + i) << 1, (ushort)(0x9000 + (i * 0x111)));
            _run.RunText("mem.dump 1000 --physical " + words + "--as write --count=" + (words.Length == 0 ? 20 : 10).ToString(CultureInfo.InvariantCulture));
            List<string> lines = new List<string>(_run.Lines);
            Assert.That(lines, Has.Count.EqualTo(2));
            for (uint i = 0; i < 10; i++) _machine.mem.Bus.WriteMemory16((Start + i) << 1, 0);

            for (int i = 0; i < lines.Count; i++) _run.RunText(lines[i]);

            Assert.That(_run.Errors, Is.Empty);
            for (uint i = 0; i < 10; i++) Assert.That(Word(Start + i), Is.EqualTo(0x9000 + (i * 0x111)), "word " + i);
        }

        private ushort Word(uint address) => _machine.mem.Bus.ReadMemory16(address << 1);
    }
}
