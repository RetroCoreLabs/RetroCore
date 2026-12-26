//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Serialization;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Protocol.Tests.Enums
{
    /// <summary>
    /// Verifies that every DAP protocol enum serialises and deserialises using the
    /// <see cref="JsonStringEnumConverterWithValue{TEnum}"/> converter and the wire
    /// strings declared via <c>[EnumMember(Value = "...")]</c>. Covers both simple
    /// (single-string) and <c>[Flags]</c> (string-array) representations.
    /// </summary>
    [TestFixture]
    public class EnumWireFormatTests
    {
        private static readonly JsonSerializerOptions s_options = DapJsonOptions.Default;

        [TestCase(DapStopReason.Step, "\"step\"")]
        [TestCase(DapStopReason.Breakpoint, "\"breakpoint\"")]
        [TestCase(DapStopReason.FunctionBreakpoint, "\"function breakpoint\"")]
        [TestCase(DapStopReason.DataBreakpoint, "\"data breakpoint\"")]
        [TestCase(DapStopReason.InstructionBreakpoint, "\"instruction breakpoint\"")]
        public void StopReason_SerialisesToExpectedWireString(DapStopReason value, string expected)
        {
            string json = JsonSerializer.Serialize(value, s_options);
            Assert.That(json, Is.EqualTo(expected));
            DapStopReason roundTrip = JsonSerializer.Deserialize<DapStopReason>(json, s_options);
            Assert.That(roundTrip, Is.EqualTo(value));
        }

        [TestCase(DapOutputCategory.Console, "\"console\"")]
        [TestCase(DapOutputCategory.Stdout, "\"stdout\"")]
        [TestCase(DapOutputCategory.Stderr, "\"stderr\"")]
        [TestCase(DapOutputCategory.Telemetry, "\"telemetry\"")]
        [TestCase(DapOutputCategory.Important, "\"important\"")]
        [TestCase(DapOutputCategory.Progress, "\"progress\"")]
        [TestCase(DapOutputCategory.Log, "\"log\"")]
        public void OutputCategory_RoundTrip(DapOutputCategory value, string expected)
        {
            string json = JsonSerializer.Serialize(value, s_options);
            Assert.That(json, Is.EqualTo(expected));
            DapOutputCategory roundTrip = JsonSerializer.Deserialize<DapOutputCategory>(json, s_options);
            Assert.That(roundTrip, Is.EqualTo(value));
        }

        [TestCase(DapDataAccessType.Read, "\"read\"")]
        [TestCase(DapDataAccessType.Write, "\"write\"")]
        [TestCase(DapDataAccessType.ReadWrite, "\"readWrite\"")]
        public void DataAccessType_RoundTrip(DapDataAccessType value, string expected)
        {
            string json = JsonSerializer.Serialize(value, s_options);
            Assert.That(json, Is.EqualTo(expected));
            Assert.That(JsonSerializer.Deserialize<DapDataAccessType>(json, s_options), Is.EqualTo(value));
        }

        [TestCase(DapDataAddressSpace.Virtual, "\"virtual\"")]
        [TestCase(DapDataAddressSpace.Physical, "\"physical\"")]
        public void DataAddressSpace_RoundTrip(DapDataAddressSpace value, string expected)
        {
            string json = JsonSerializer.Serialize(value, s_options);
            Assert.That(json, Is.EqualTo(expected));
            Assert.That(JsonSerializer.Deserialize<DapDataAddressSpace>(json, s_options), Is.EqualTo(value));
        }

        [TestCase(SteppingGranularity.Statement, "\"statement\"")]
        [TestCase(SteppingGranularity.Line, "\"line\"")]
        [TestCase(SteppingGranularity.Instruction, "\"instruction\"")]
        public void SteppingGranularity_RoundTrip(SteppingGranularity value, string expected)
        {
            string json = JsonSerializer.Serialize(value, s_options);
            Assert.That(json, Is.EqualTo(expected));
            Assert.That(JsonSerializer.Deserialize<SteppingGranularity>(json, s_options), Is.EqualTo(value));
        }

        [TestCase(ExceptionBreakMode.Never, "\"never\"")]
        [TestCase(ExceptionBreakMode.Always, "\"always\"")]
        [TestCase(ExceptionBreakMode.Unhandled, "\"unhandled\"")]
        [TestCase(ExceptionBreakMode.UserUnhandled, "\"userUnhandled\"")]
        public void ExceptionBreakMode_RoundTrip(ExceptionBreakMode value, string expected)
        {
            string json = JsonSerializer.Serialize(value, s_options);
            Assert.That(json, Is.EqualTo(expected));
            Assert.That(JsonSerializer.Deserialize<ExceptionBreakMode>(json, s_options), Is.EqualTo(value));
        }

        [Test]
        public void FlagsEnum_SerialisesAsStringArray()
        {
            DapPresentationHintAttribute value =
                DapPresentationHintAttribute.Static |
                DapPresentationHintAttribute.ReadOnly |
                DapPresentationHintAttribute.HasDataBreakpoint;

            string json = JsonSerializer.Serialize(value, s_options);

            // Order depends on enum declaration order (which matches bit order).
            Assert.That(json, Is.EqualTo("[\"static\",\"readOnly\",\"hasDataBreakpoint\"]"));

            DapPresentationHintAttribute roundTrip =
                JsonSerializer.Deserialize<DapPresentationHintAttribute>(json, s_options);
            Assert.That(roundTrip, Is.EqualTo(value));
        }

        [Test]
        public void FlagsEnum_None_SerialisesAsEmptyArray()
        {
            DapPresentationHintAttribute value = DapPresentationHintAttribute.None;
            string json = JsonSerializer.Serialize(value, s_options);
            Assert.That(json, Is.EqualTo("[]"));

            DapPresentationHintAttribute roundTrip =
                JsonSerializer.Deserialize<DapPresentationHintAttribute>(json, s_options);
            Assert.That(roundTrip, Is.EqualTo(value));
        }

        [Test]
        public void FlagsEnum_AllBitsSet_RoundTrips()
        {
            DapPresentationHintAttribute value =
                DapPresentationHintAttribute.Static |
                DapPresentationHintAttribute.Constant |
                DapPresentationHintAttribute.ReadOnly |
                DapPresentationHintAttribute.RawString |
                DapPresentationHintAttribute.HasObjectId |
                DapPresentationHintAttribute.CanHaveObjectId |
                DapPresentationHintAttribute.HasSideEffects |
                DapPresentationHintAttribute.HasDataBreakpoint |
                DapPresentationHintAttribute.CannotEvaluate;

            string json = JsonSerializer.Serialize(value, s_options);
            DapPresentationHintAttribute roundTrip =
                JsonSerializer.Deserialize<DapPresentationHintAttribute>(json, s_options);
            Assert.That(roundTrip, Is.EqualTo(value));
        }
    }
}
