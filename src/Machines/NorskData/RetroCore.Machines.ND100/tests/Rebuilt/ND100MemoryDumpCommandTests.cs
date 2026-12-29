//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Buses.NDBus.OldFramework.Machine;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The old ND-100 debugger's <c>Opcodes</c>.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class ND100MemoryDumpCommandTests
    {
        private ND100Machine _machine = null!;
        private SetUpScriptRunner _run = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            _run = new SetUpScriptRunner(_machine);
        }

        // ── Opcodes ──────────────────────────────────────────────

        [Test]
        public void Opcodes_ListsEveryInstructionTheCpuKnows()
        {
            _run.RunText("cpu.opcodes");

            Assert.That(_run.Errors, Is.Empty);
            System.Collections.Generic.List<string> known = ((RetroCore.CPU.ND100.CpuND100)_machine.cpu).DumpOpCodes();
            Assert.That(known.Count, Is.GreaterThan(100));
            Assert.That(_run.Lines, Is.EqualTo(known));
            Assert.That(_run.Lines[0], Is.EqualTo("OpCode: STZ   Mask: 0xF800   Signature: 0x0000 Cycles:1"));
        }
    }
}
