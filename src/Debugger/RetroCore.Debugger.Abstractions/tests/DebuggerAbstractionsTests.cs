//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Debugger.Abstractions.Tests
{
    [TestFixture]
    public class DebuggerAbstractionsTests
    {
        [Test]
        public void MemoryHookInfo_Values_AreStable()
        {
            // Pin the numeric values — they map onto DAP "reason" strings / legacy hook
            // protocol codes. Any reordering is a breaking change.
            Assert.That((int)MemoryHookInfo.EverythingOK, Is.EqualTo(0x00));
            Assert.That((int)MemoryHookInfo.ReturnWithRTS, Is.EqualTo(0x01));
            Assert.That((int)MemoryHookInfo.ReturnWithRTSEnableDebuglog, Is.EqualTo(0x02));
            Assert.That((int)MemoryHookInfo.EverythingOKEnableDebugLog, Is.EqualTo(0x03));
            Assert.That((int)MemoryHookInfo.NoHookFound, Is.EqualTo(0xFD));
            Assert.That((int)MemoryHookInfo.StopExecuting, Is.EqualTo(0xFE));
            Assert.That((int)MemoryHookInfo.EverythingOkCallmeAgain, Is.EqualTo(0xFF));
        }

        [Test]
        public void DebuggerStopReason_None_IsZero()
        {
            // Keep `None = 0` so default(DebuggerStopReason) == None.
            Assert.That((int)DebuggerStopReason.None, Is.EqualTo(0));
        }

        [Test]
        public void InstructionMetadataAttribute_CarriesFlags()
        {
            InstructionMetadataAttribute attr = new InstructionMetadataAttribute(
                InstructionFlags.IsCallInstruction | InstructionFlags.UsesImmediate);

            Assert.That(attr.Flags, Is.EqualTo(InstructionFlags.IsCallInstruction | InstructionFlags.UsesImmediate));
        }

        [Test]
        public void InstructionMetadataAttribute_GetFlags_OnNullDelegate_ReturnsNone()
        {
            Assert.That(InstructionMetadataAttribute.GetFlags(null), Is.EqualTo(InstructionFlags.None));
        }

        [Test]
        public void InstructionMetadataAttribute_GetFlags_ReadsFromAnnotatedMethod()
        {
            System.Action call = AnnotatedCall;
            System.Action plain = PlainMethod;

            Assert.That(InstructionMetadataAttribute.GetFlags(call),
                Is.EqualTo(InstructionFlags.IsCallInstruction | InstructionFlags.UsesImmediate));
            Assert.That(InstructionMetadataAttribute.GetFlags(plain),
                Is.EqualTo(InstructionFlags.None));
        }

        [InstructionMetadata(InstructionFlags.IsCallInstruction | InstructionFlags.UsesImmediate)]
        private static void AnnotatedCall() { }

        private static void PlainMethod() { }
    }
}
