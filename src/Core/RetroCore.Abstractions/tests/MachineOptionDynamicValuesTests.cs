//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Machines;
using NUnit.Framework;

namespace RetroCore.Abstractions.Tests
{
    /// <summary>
    /// Verifies a <c>[MachineOption(DynamicValues=...)]</c> folds the host-provided live
    /// values into the descriptor as editable suggestions with lenient validation — the
    /// mechanism behind the real-network-adapter dropdown.
    /// </summary>
    [TestFixture]
    public class MachineOptionDynamicValuesTests
    {
        [MachineOption(Name = "net-device", DynamicValues = "test-adapters",
            Description = "Pick a host adapter.")]
        private sealed class FakeNicMachine
        {
        }

        [SetUp]
        public void Reset() => MachineOptionValueProviders.Clear();

        [TearDown]
        public void Cleanup() => MachineOptionValueProviders.Clear();

        [Test]
        public void Provider_Register_Get_Clear()
        {
            MachineOptionValueProviders.Register("test-adapters", () => new[] { "eth0", "eth1" });
            IReadOnlyList<string> values = MachineOptionValueProviders.GetValues("test-adapters");
            Assert.That(values.Count, Is.EqualTo(2));
            Assert.That(values[0], Is.EqualTo("eth0"));

            MachineOptionValueProviders.Clear();
            Assert.That(MachineOptionValueProviders.GetValues("test-adapters").Count, Is.EqualTo(0));
        }

        [Test]
        public void GetValues_UnknownKey_OrThrowingProvider_ReturnsEmpty()
        {
            Assert.That(MachineOptionValueProviders.GetValues("nope").Count, Is.EqualTo(0));

            MachineOptionValueProviders.Register("boom", () => throw new System.InvalidOperationException());
            Assert.That(MachineOptionValueProviders.GetValues("boom").Count, Is.EqualTo(0));
        }

        [Test]
        public void GetOptions_FoldsLiveValues_AsSuggestions()
        {
            MachineOptionValueProviders.Register("test-adapters", () => new[] { "Intel Ethernet", "Wi-Fi" });

            IReadOnlyList<MachineOptionDescriptor> opts = MachineOptionParser.GetOptions(typeof(FakeNicMachine));
            Assert.That(opts.Count, Is.EqualTo(1));

            MachineOptionDescriptor d = opts[0];
            Assert.That(d.ValuesAreSuggestions, Is.True);
            Assert.That(d.Kind, Is.EqualTo(MachineOptionKind.Text), "suggestions are free-form, not a strict enum");
            Assert.That(d.Values.Count, Is.EqualTo(2));
            Assert.That(d.Values, Contains.Item("Intel Ethernet"));
        }

        [Test]
        public void GetOptions_NoProvider_NoSuggestions_StillFreeForm()
        {
            // DynamicValues declared but no host provider registered → no suggestions, but
            // still flagged so the UI knows it's an (empty) suggestion field, not strict.
            IReadOnlyList<MachineOptionDescriptor> opts = MachineOptionParser.GetOptions(typeof(FakeNicMachine));
            Assert.That(opts[0].ValuesAreSuggestions, Is.True);
            Assert.That(opts[0].Values.Count, Is.EqualTo(0));
        }

        [Test]
        public void BuildArgs_SuggestionValue_IsAcceptedLeniently()
        {
            // A value not in the live list must still be accepted (the list can change).
            MachineOptionValueProviders.Register("test-adapters", () => new[] { "eth0" });

            Dictionary<string, string> chosen = new Dictionary<string, string> { { "net-device", "some-other-nic" } };
            MachineOptionParser.BuildArgs(typeof(FakeNicMachine), chosen, out System.Collections.Generic.IReadOnlyList<string> errors);

            Assert.That(errors.Count, Is.EqualTo(0));
        }
    }
}
