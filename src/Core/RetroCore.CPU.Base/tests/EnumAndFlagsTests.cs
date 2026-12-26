//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Abstractions;
using NUnit.Framework;

namespace RetroCore.CPU.Base.Tests
{
    [TestFixture]
    public class EnumAndFlagsTests
    {
        [Test]
        public void IrqType_FlagsAreBitwiseDistinct()
        {
            Assert.That((byte)IrqType.NONE, Is.EqualTo(0));
            Assert.That((byte)IrqType.RESET, Is.EqualTo(1));
            Assert.That((byte)IrqType.NMI, Is.EqualTo(2));
            Assert.That((byte)IrqType.IRQ, Is.EqualTo(4));
            Assert.That((byte)IrqType.FIRQ, Is.EqualTo(8));
            Assert.That((byte)IrqType.RDY, Is.EqualTo(16));
        }

        [Test]
        public void StopMode_FlagsAreBitwiseDistinct()
        {
            Assert.That((int)StopMode.NONE, Is.EqualTo(0));
            Assert.That((int)StopMode.CRASHED, Is.EqualTo(1));
            Assert.That((int)StopMode.PAUSED, Is.EqualTo(2));
            Assert.That((int)StopMode.STOP, Is.EqualTo(4));
            Assert.That((int)StopMode.WAIT, Is.EqualTo(8));
            Assert.That((int)StopMode.HALT, Is.EqualTo(16));
        }

        [Test]
        public void BlockingState_ValuesAreStable()
        {
            Assert.That((int)BlockingState.None, Is.EqualTo(0));
            Assert.That((int)BlockingState.Other, Is.GreaterThan(0), "Other must follow the waiting states.");
        }

        [Test]
        public void BreakpointType_ExecutionIsBitZero()
        {
            Assert.That((int)BreakpointType.Execution, Is.EqualTo(0x01));
            Assert.That((int)BreakpointType.ALL, Is.EqualTo(0x3FFF));
        }

        [Test]
        public void InstructionFlagsHelper_IsAnyCall_MatchesIsCallInstruction()
        {
            InstructionFlags f = InstructionFlags.IsCallInstruction | InstructionFlags.UsesImmediate;
            Assert.That(InstructionFlagsHelper.IsAnyCall(f), Is.True);
            Assert.That(InstructionFlagsHelper.IsAnyReturn(f), Is.False);
        }

        [Test]
        public void InstructionFlagsHelper_AccessesMemory_DetectsReadAndWrite()
        {
            Assert.That(InstructionFlagsHelper.AccessesMemory(InstructionFlags.ReadsMemory), Is.True);
            Assert.That(InstructionFlagsHelper.AccessesMemory(InstructionFlags.WritesMemory), Is.True);
            Assert.That(InstructionFlagsHelper.AccessesMemory(InstructionFlags.None), Is.False);
        }

        [Test]
        public void InstructionFlagsHelper_GetCallStackDescription_Call()
        {
            Assert.That(InstructionFlagsHelper.GetCallStackDescription(InstructionFlags.IsCallInstruction),
                Is.EqualTo("Call"));
            Assert.That(InstructionFlagsHelper.GetCallStackDescription(InstructionFlags.IsCallInstruction | InstructionFlags.IsConditionalCall),
                Is.EqualTo("Conditional Call"));
        }

        [Test]
        public void BreakPoint_CanBeConstructedWithDescription()
        {
            BreakPoint bp = new BreakPoint { address = 0x1234u, type = BreakpointType.Execution, description = "PC trap" };
            Assert.That(bp.address, Is.EqualTo(0x1234u));
            Assert.That(bp.type, Is.EqualTo(BreakpointType.Execution));
            Assert.That(bp.description, Is.EqualTo("PC trap"));
        }
    }
}
