//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.CPU.ND100.OldFramework.Machine;
using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using RetroCore.Machines.ND100;

namespace RetroCore.Machines.ND100.Tests
{
    /// <summary>
    /// Decode regression tests for the IOT instruction (opcode range 0160000-0163777).
    /// </summary>
    /// <remarks>
    /// IOT used to be registered as InstrType.SystemControlInstruction, whose 8-bit mask (0xFF00)
    /// only covers 0160000-0160377. Everything above that matched no dictionary entry at all,
    /// FindInstruction returned null, and CpuND100.Execute raised a bare ILLEGAL_INSTRUCTION.
    /// QED 4.3 hit this on its file-open / file-write path with IOT 1042 (opcode 161042) and
    /// reported "ERROR 24 AT 11452; ILLEGAL INSTRUCTION".
    ///
    /// The reference emulator nd100x registers it as Instruction_Add_Mask(0160000, 0xF800, ...),
    /// i.e. the full 5-bit-opcode range, and dispatches it exactly like IOX.
    /// </remarks>
    internal class ND100_IotDecodeTests
    {
        private CpuND100 cpu;

        [SetUp]
        public void Setup()
        {
            CpuND100.CpuType cputype = CpuND100.CpuType.ND100;

            ND100Memory mem = new ND100Memory(16 * 1024 * 1024 * 2, cputype, MachineEnvironment.Test);
            SystemBusAdapter systemBus = new SystemBusAdapter(mem);
            cpu = new CpuND100(systemBus, cputype);
        }

        /// <summary>
        /// The exact opcode QED 4.3 executes at 11452 must decode as IOT, not as "unknown".
        /// </summary>
        [Test]
        public void Iot161042_DecodesAsIot()
        {
            ushort opcode = (ushort)Numeric.ParseIntValue("0161042");

            Instruction instr = cpu.instructions.FindInstruction(opcode);

            Assert.That(instr, Is.Not.Null, "opcode 161042 did not decode to any instruction");
            Assert.That(instr.OpCodeName, Is.EqualTo("IOT"));
            Assert.That(instr.Priv, Is.True, "IOT must be gated by CheckPriv, like IOX");
        }

        /// <summary>
        /// Every opcode in 0160000-0163777 belongs to IOT. Walk the whole block so a future
        /// mask change cannot silently shrink the range again.
        /// </summary>
        [Test]
        public void IotCoversTheWholeRange_160000_To_163777()
        {
            ushort first = (ushort)Numeric.ParseIntValue("0160000");
            ushort last = (ushort)Numeric.ParseIntValue("0163777");

            for (int opcode = first; opcode <= last; opcode++)
            {
                Instruction instr = cpu.instructions.FindInstruction((ushort)opcode);

                Assert.That(instr, Is.Not.Null, $"opcode {Numeric.Num2Str((ushort)opcode)} decoded to null");
                Assert.That(instr.OpCodeName, Is.EqualTo("IOT"), $"opcode {Numeric.Num2Str((ushort)opcode)} decoded as {instr.OpCodeName}");
            }
        }

        /// <summary>
        /// The IOT block must not bleed into IOX (0164000-0167777) - both use the same 11-bit
        /// device field, so a mask that is one bit too wide would swallow every IOX.
        /// </summary>
        [Test]
        public void Iox164000_StillDecodesAsIox()
        {
            ushort first = (ushort)Numeric.ParseIntValue("0164000");
            ushort last = (ushort)Numeric.ParseIntValue("0167777");

            for (int opcode = first; opcode <= last; opcode++)
            {
                Instruction instr = cpu.instructions.FindInstruction((ushort)opcode);

                Assert.That(instr, Is.Not.Null, $"opcode {Numeric.Num2Str((ushort)opcode)} decoded to null");
                Assert.That(instr.OpCodeName, Is.EqualTo("IOX"), $"opcode {Numeric.Num2Str((ushort)opcode)} decoded as {instr.OpCodeName}");
            }
        }
    }
}
