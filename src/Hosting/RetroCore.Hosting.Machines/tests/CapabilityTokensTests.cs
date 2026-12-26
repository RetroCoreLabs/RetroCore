//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Machines.Bootstrap;
using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// Covers <see cref="CapabilityTokens"/> — the bootstrap-published
    /// <c>chip:</c> / <c>cpu:</c> / <c>family:</c> string tokens that
    /// drive <c>RequireCapabilities</c> gating on <c>[CommandModule]</c>.
    /// Uses an in-memory <see cref="IMachineAttachmentInfo"/> fake so the
    /// tests don't depend on a real machine + bus.
    /// </summary>
    [TestFixture]
    public sealed class CapabilityTokensTests
    {
        // ─── helper-method round trip ─────────────────────────────────────

        [Test]
        public void Chip_Helper_Uses_Simple_Type_Name()
        {
            Assert.That(CapabilityTokens.Chip(typeof(FakeSid)), Is.EqualTo("chip:FakeSid"));
            Assert.That(CapabilityTokens.Chip(typeof(IFakeSoundChip)), Is.EqualTo("chip:IFakeSoundChip"));
        }

        [Test]
        public void Cpu_Helper_Uses_Simple_Type_Name()
        {
            Assert.That(CapabilityTokens.Cpu(typeof(FakeCpu)), Is.EqualTo("cpu:FakeCpu"));
        }

        [Test]
        public void Family_Helper_Prepends_Prefix()
        {
            Assert.That(CapabilityTokens.Family("Sun"), Is.EqualTo("family:Sun"));
        }

        // ─── publication — chip type + interface tokens ───────────────────

        [Test]
        public void PublishToState_Adds_Chip_Type_Tokens()
        {
            Dictionary<string, object?> state = NewState();
            FakeAttachmentInfo info = new FakeAttachmentInfo();
            info.AddChipType(typeof(FakeSid));
            info.AddChipType(typeof(FakeAy));

            CapabilityTokens.PublishToState(state, info);

            Assert.That(state.ContainsKey("chip:FakeSid"), Is.True);
            Assert.That(state.ContainsKey("chip:FakeAy"), Is.True);
        }

        [Test]
        public void PublishToState_Adds_Chip_Interface_Tokens()
        {
            Dictionary<string, object?> state = NewState();
            FakeAttachmentInfo info = new FakeAttachmentInfo();
            info.AddChipInterface(typeof(IFakeSoundChip));
            info.AddChipInterface(typeof(IFakeDisplayChip));

            CapabilityTokens.PublishToState(state, info);

            Assert.That(state.ContainsKey("chip:IFakeSoundChip"), Is.True);
            Assert.That(state.ContainsKey("chip:IFakeDisplayChip"), Is.True);
        }

        // ─── publication — CPU walks the base-class chain ─────────────────

        [Test]
        public void PublishToState_Cpu_Walks_Base_Class_Chain()
        {
            // FakeCpu68030 : FakeCpuMC68K : FakeCpuBase. All three should
            // appear so a module gated on the family base activates.
            Dictionary<string, object?> state = NewState();
            FakeAttachmentInfo info = new FakeAttachmentInfo { CpuType = typeof(FakeCpu68030) };

            CapabilityTokens.PublishToState(state, info);

            Assert.That(state.ContainsKey("cpu:FakeCpu68030"), Is.True, "concrete CPU token");
            Assert.That(state.ContainsKey("cpu:FakeCpuMC68K"), Is.True, "family base-class token");
            Assert.That(state.ContainsKey("cpu:FakeCpuBase"), Is.True, "topmost CPU base before object");
            // sentinel — should NOT publish object
            Assert.That(state.ContainsKey("cpu:Object"), Is.False);
        }

        [Test]
        public void PublishToState_With_Null_CpuType_Skips_Cpu_Tokens()
        {
            Dictionary<string, object?> state = NewState();
            FakeAttachmentInfo info = new FakeAttachmentInfo { CpuType = null };

            CapabilityTokens.PublishToState(state, info);

            foreach (string key in state.Keys)
            {
                Assert.That(key.StartsWith("cpu:"), Is.False);
            }
        }

        // ─── publication — family + machine ───────────────────────────────

        [Test]
        public void PublishToState_Adds_Family_Token_When_Set()
        {
            Dictionary<string, object?> state = NewState();
            FakeAttachmentInfo info = new FakeAttachmentInfo { MachineFamily = "Sun" };

            CapabilityTokens.PublishToState(state, info);

            Assert.That(state.ContainsKey("family:Sun"), Is.True);
        }

        [Test]
        public void PublishToState_Skips_Family_Token_When_Empty()
        {
            Dictionary<string, object?> state = NewState();
            FakeAttachmentInfo info = new FakeAttachmentInfo { MachineFamily = null };

            CapabilityTokens.PublishToState(state, info);

            foreach (string key in state.Keys)
            {
                Assert.That(key.StartsWith("family:"), Is.False);
            }
        }

        // ─── stale-token cleanup on republication ─────────────────────────

        [Test]
        public void Republishing_Removes_Stale_Tokens_From_Previous_Attach()
        {
            // First attach: SID + ND-family.
            Dictionary<string, object?> state = NewState();
            FakeAttachmentInfo first = new FakeAttachmentInfo { MachineFamily = "Nord" };
            first.AddChipType(typeof(FakeSid));
            CapabilityTokens.PublishToState(state, first);
            Assert.That(state.ContainsKey("chip:FakeSid"), Is.True);
            Assert.That(state.ContainsKey("family:Nord"), Is.True);

            // Second attach: AY only, Sun family. Stale FakeSid + Nord
            // must clear.
            FakeAttachmentInfo second = new FakeAttachmentInfo { MachineFamily = "Sun" };
            second.AddChipType(typeof(FakeAy));
            CapabilityTokens.PublishToState(state, second);

            Assert.That(state.ContainsKey("chip:FakeAy"), Is.True);
            Assert.That(state.ContainsKey("family:Sun"), Is.True);
            Assert.That(state.ContainsKey("chip:FakeSid"), Is.False, "previous chip token must be cleared");
            Assert.That(state.ContainsKey("family:Nord"), Is.False, "previous family token must be cleared");
        }

        [Test]
        public void Republishing_From_Empty_Info_Clears_All_Tokens()
        {
            Dictionary<string, object?> state = NewState();
            FakeAttachmentInfo populated = new FakeAttachmentInfo { MachineFamily = "Sun", CpuType = typeof(FakeCpu68030) };
            populated.AddChipType(typeof(FakeSid));
            populated.AddChipInterface(typeof(IFakeSoundChip));
            CapabilityTokens.PublishToState(state, populated);
            Assert.That(state.Count, Is.GreaterThan(0));

            // Detach equivalent — empty info.
            CapabilityTokens.PublishToState(state, new FakeAttachmentInfo());

            foreach (string key in state.Keys)
            {
                Assert.That(
                    key.StartsWith("chip:") ||
                    key.StartsWith("cpu:") || key.StartsWith("family:"),
                    Is.False,
                    "all owned tokens should be cleared; survivor: " + key);
            }
        }

        [Test]
        public void Republishing_Preserves_Non_Owned_State_Keys()
        {
            Dictionary<string, object?> state = NewState();
            state["cli.radix"] = NumericRadix.Oct;          // not owned by capabilities
            state["custom.user-flag"] = "keep";

            FakeAttachmentInfo info = new FakeAttachmentInfo();
            info.AddChipType(typeof(FakeSid));
            CapabilityTokens.PublishToState(state, info);

            Assert.That(state["cli.radix"], Is.EqualTo(NumericRadix.Oct));
            Assert.That(state["custom.user-flag"], Is.EqualTo("keep"));
        }

        // ─── defensive null handling ──────────────────────────────────────

        [Test]
        public void PublishToState_Throws_On_Null_State()
        {
            Assert.Throws<ArgumentNullException>(() =>
                CapabilityTokens.PublishToState(null!, new FakeAttachmentInfo()));
        }

        [Test]
        public void PublishToState_Throws_On_Null_Info()
        {
            Assert.Throws<ArgumentNullException>(() =>
                CapabilityTokens.PublishToState(NewState(), null!));
        }

        // ─── helpers ──────────────────────────────────────────────────────

        private static Dictionary<string, object?> NewState()
            => new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);

        private interface IFakeSoundChip { }
        private interface IFakeDisplayChip { }

        private sealed class FakeSid : IFakeSoundChip { }
        private sealed class FakeAy : IFakeSoundChip { }

        private abstract class FakeCpuBase { }
        private abstract class FakeCpuMC68K : FakeCpuBase { }
        private sealed class FakeCpu68030 : FakeCpuMC68K { }
        private sealed class FakeCpu { }

        /// <summary>In-memory <see cref="IMachineAttachmentInfo"/> for tests.</summary>
        private sealed class FakeAttachmentInfo : IMachineAttachmentInfo
        {
            private readonly List<Type> _chipTypes = new List<Type>();
            private readonly List<Type> _chipInterfaces = new List<Type>();
            private readonly List<string> _partNumbers = new List<string>();

            public Type? MachineType { get; set; }
            public Type? CpuType { get; set; }
            public string? MachineFamily { get; set; }

            public IReadOnlyCollection<Type> ChipTypes => _chipTypes;
            public IReadOnlyCollection<Type> ChipInterfaces => _chipInterfaces;
            public IReadOnlyCollection<string> ChipPartNumbers => _partNumbers;
            public IReadOnlyList<object> AllChips => Array.Empty<object>();

            public IReadOnlyList<T> GetChips<T>() where T : class => Array.Empty<T>();
            public T? GetChip<T>() where T : class => null;
            public object? FindChipByName(string chipName) => null;

            public double? GetScheduledFrequency(object chip) => null;
            public string? GetChipSpaceName(object chip) => null;

            public void AddChipType(Type t) => _chipTypes.Add(t);
            public void AddChipInterface(Type t) => _chipInterfaces.Add(t);
            public void AddPartNumber(string s) => _partNumbers.Add(s);
        }
    }
}
