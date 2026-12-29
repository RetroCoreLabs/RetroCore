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
    /// Verifies <see cref="MachineOptionParser"/> reflects declared options,
    /// resolves <see cref="MachineOptionKind.Auto"/>, validates chosen values,
    /// and emits the canonical <c>--name=value</c> tokens that
    /// <c>ConfigureFromArgs</c> consumes.
    /// </summary>
    [TestFixture]
    public class MachineOptionParserTests
    {
        // ── Fake machine types under test (mirror the real declarations:
        //    AtariST's enum 'rom', Sun4m's int-ish 'ram' + repeatable 'prom-env') ──

        /// <summary>A machine with a representative spread of option kinds.</summary>
        [MachineOption(Name = "rom", Default = "emutos", Values = "emutos|tos",
            ValueDescriptions = "TOS=The original Atari ROM, version=1.04|missing=Not one of the values",
            Description = "OS ROM family.")]
        [MachineOption(Name = "ram", Default = "32", Values = "16|32|64|128|256",
            Description = "Main memory size in MB.")]
        [MachineOption(Name = "label", Description = "Free-form text label.")]
        [MachineOption(Name = "slots", Kind = MachineOptionKind.Int, Min = 1, Max = 8,
            Description = "Number of expansion slots.")]
        [MachineOption(Name = "prom-env", Repeatable = true,
            Description = "Repeatable K=V environment variables.")]
        private sealed class FakeOptionMachine
        {
        }

        /// <summary>A machine that declares no options at all.</summary>
        private sealed class FakeBareMachine
        {
        }

        /// <summary>A capability interface that carries an option for every machine implementing it.</summary>
        [MachineOption(Name = "screens", Default = "tabs", Values = "tabs|windows",
            Description = "Capability option from the interface.")]
        private interface IFakeCapability
        {
        }

        /// <summary>A machine with no options of its own that implements the capability.</summary>
        private sealed class FakeCapableMachine : IFakeCapability
        {
        }

        /// <summary>A machine that implements the capability and declares the same option itself.</summary>
        [MachineOption(Name = "screens", Default = "windows", Values = "tabs|windows",
            Description = "The machine's own declaration.")]
        private sealed class FakeOverridingMachine : IFakeCapability
        {
        }

        /// <summary>A base machine whose option offers two values.</summary>
        [MachineOption(Name = "floppy", Default = "chip", Values = "chip|patched-rom",
            Description = "The base class offers both paths.")]
        private class FakeBaseMachine
        {
        }

        /// <summary>A variant that narrows the base class's option to one value.</summary>
        [MachineOption(Name = "floppy", Default = "chip", Values = "chip",
            Description = "This model has the chip path only.")]
        private sealed class FakeNarrowingVariant : FakeBaseMachine
        {
        }

        /// <summary>A variant that does not have the base class's option.</summary>
        [MachineOption(Name = "FLOPPY", NotOnThisModel = true)]
        [MachineOption(Name = "tape", Default = "none")]
        private sealed class FakeVariantWithoutTheOption : FakeBaseMachine
        {
        }

        /// <summary>A variant that declares nothing and inherits the base class's option.</summary>
        private sealed class FakePlainVariant : FakeBaseMachine
        {
        }

        // ── Options declared on a base class ──

        /// <summary>
        /// A variant's own declaration of an option replaces its base class's, once, instead of
        /// being listed next to it; a variant with no declaration inherits the base class's.
        /// </summary>
        [Test]
        public void AVariantsDeclaration_ReplacesTheBaseClasss()
        {
            IReadOnlyList<MachineOptionDescriptor> narrowed = MachineOptionParser.GetOptions(typeof(FakeNarrowingVariant));
            Assert.That(narrowed.Count, Is.EqualTo(1), "one floppy option, not one per class");
            Assert.That(narrowed[0].Values, Is.EqualTo(new[] { "chip" }));
            Assert.That(narrowed[0].Description, Does.Contain("chip path only"));

            IReadOnlyList<MachineOptionDescriptor> inherited = MachineOptionParser.GetOptions(typeof(FakePlainVariant));
            Assert.That(inherited.Count, Is.EqualTo(1));
            Assert.That(inherited[0].Values, Is.EqualTo(new[] { "chip", "patched-rom" }));
        }

        // ── Options declared on an interface ──

        /// <summary>
        /// A machine gets an option declared on an interface it implements, without declaring it.
        /// </summary>
        [Test]
        public void InterfaceOption_ReachesTheMachine()
        {
            Assert.That(MachineOptionParser.HasOptions(typeof(FakeCapableMachine)), Is.True);
            IReadOnlyList<MachineOptionDescriptor> options = MachineOptionParser.GetOptions(typeof(FakeCapableMachine));
            Assert.That(options.Count, Is.EqualTo(1));
            Assert.That(options[0].Name, Is.EqualTo("screens"));
            Assert.That(options[0].Default, Is.EqualTo("tabs"));
        }

        /// <summary>
        /// When the class declares the same option, the class declaration is the only one listed.
        /// </summary>
        [Test]
        public void ClassOption_WinsOverTheInterfaceOption()
        {
            IReadOnlyList<MachineOptionDescriptor> options = MachineOptionParser.GetOptions(typeof(FakeOverridingMachine));
            Assert.That(options.Count, Is.EqualTo(1), "the option must be listed once.");
            Assert.That(options[0].Default, Is.EqualTo("windows"), "the class's own declaration must win.");
        }

        // ── HasOptions ──

        [Test]
        public void HasOptions_True_WhenDeclared()
        {
            Assert.That(MachineOptionParser.HasOptions(typeof(FakeOptionMachine)), Is.True);
        }

        [Test]
        public void HasOptions_False_WhenNoneDeclared()
        {
            Assert.That(MachineOptionParser.HasOptions(typeof(FakeBareMachine)), Is.False);
        }

        [Test]
        public void HasOptions_False_ForNullType()
        {
            Assert.That(MachineOptionParser.HasOptions(null!), Is.False);
        }

        // ── GetOptions / kind resolution ──

        [Test]
        public void GetOptions_ReturnsAll_InDeclarationOrderCount()
        {
            IReadOnlyList<MachineOptionDescriptor> opts = MachineOptionParser.GetOptions(typeof(FakeOptionMachine));
            Assert.That(opts.Count, Is.EqualTo(5));
        }

        [Test]
        public void GetOptions_ResolvesAutoWithValues_ToEnum()
        {
            MachineOptionDescriptor rom = FindOption("rom");
            Assert.That(rom.Kind, Is.EqualTo(MachineOptionKind.Enum));
            Assert.That(rom.Values.Count, Is.EqualTo(2));
            Assert.That(rom.Values[0], Is.EqualTo("emutos"));
            Assert.That(rom.Values[1], Is.EqualTo("tos"));
        }

        [Test]
        public void GetOptions_ResolvesAutoFreeForm_ToText()
        {
            MachineOptionDescriptor label = FindOption("label");
            Assert.That(label.Kind, Is.EqualTo(MachineOptionKind.Text));
            Assert.That(label.Values.Count, Is.EqualTo(0));
        }

        [Test]
        public void GetOptions_KeepsExplicitIntKindAndBounds()
        {
            MachineOptionDescriptor slots = FindOption("slots");
            Assert.That(slots.Kind, Is.EqualTo(MachineOptionKind.Int));
            Assert.That(slots.Min, Is.EqualTo(1));
            Assert.That(slots.Max, Is.EqualTo(8));
        }

        [Test]
        public void GetOptions_FlagsRepeatable()
        {
            MachineOptionDescriptor env = FindOption("prom-env");
            Assert.That(env.Repeatable, Is.True);
        }

        [Test]
        public void GetOptions_DefaultsRequiresResetTrue()
        {
            MachineOptionDescriptor rom = FindOption("rom");
            Assert.That(rom.RequiresReset, Is.True);
        }

        // ── BuildArgs: happy path ──

        [Test]
        public void BuildArgs_EmitsCanonicalDashDashTokens()
        {
            Dictionary<string, string> values = new Dictionary<string, string>
            {
                { "rom", "tos" },
                { "ram", "128" },
            };
            IReadOnlyList<string> errors;
            string[] args = MachineOptionParser.BuildArgs(typeof(FakeOptionMachine), values, out errors);

            Assert.That(errors.Count, Is.EqualTo(0));
            Assert.That(args, Contains.Item("--rom=tos"));
            Assert.That(args, Contains.Item("--ram=128"));
            Assert.That(args.Length, Is.EqualTo(2));
        }

        [Test]
        public void BuildArgs_SkipsEmptyValues_KeepingMachineDefault()
        {
            Dictionary<string, string> values = new Dictionary<string, string>
            {
                { "rom", "" },
                { "label", "   " },
            };
            IReadOnlyList<string> errors;
            string[] args = MachineOptionParser.BuildArgs(typeof(FakeOptionMachine), values, out errors);

            Assert.That(errors.Count, Is.EqualTo(0));
            Assert.That(args.Length, Is.EqualTo(0));
        }

        [Test]
        public void BuildArgs_AcceptsFreeFormText()
        {
            Dictionary<string, string> values = new Dictionary<string, string>
            {
                { "label", "my machine" },
            };
            IReadOnlyList<string> errors;
            string[] args = MachineOptionParser.BuildArgs(typeof(FakeOptionMachine), values, out errors);

            Assert.That(errors.Count, Is.EqualTo(0));
            Assert.That(args, Contains.Item("--label=my machine"));
        }

        // ── BuildArgs: repeatable ──

        [Test]
        public void BuildArgs_Repeatable_EmitsOneTokenPerLine()
        {
            Dictionary<string, string> values = new Dictionary<string, string>
            {
                { "prom-env", "auto-boot?=false\nboot-args=-s" },
            };
            IReadOnlyList<string> errors;
            string[] args = MachineOptionParser.BuildArgs(typeof(FakeOptionMachine), values, out errors);

            Assert.That(errors.Count, Is.EqualTo(0));
            Assert.That(args.Length, Is.EqualTo(2));
            Assert.That(args, Contains.Item("--prom-env=auto-boot?=false"));
            Assert.That(args, Contains.Item("--prom-env=boot-args=-s"));
        }

        [Test]
        public void BuildArgs_Repeatable_SkipsBlankLines()
        {
            Dictionary<string, string> values = new Dictionary<string, string>
            {
                { "prom-env", "a=1\n\n  \nb=2" },
            };
            IReadOnlyList<string> errors;
            string[] args = MachineOptionParser.BuildArgs(typeof(FakeOptionMachine), values, out errors);

            Assert.That(errors.Count, Is.EqualTo(0));
            Assert.That(args.Length, Is.EqualTo(2));
        }

        // ── BuildArgs: validation failures ──

        [Test]
        public void BuildArgs_RejectsValueOutsideEnum()
        {
            Dictionary<string, string> values = new Dictionary<string, string>
            {
                { "rom", "kickstart" },
            };
            IReadOnlyList<string> errors;
            string[] args = MachineOptionParser.BuildArgs(typeof(FakeOptionMachine), values, out errors);

            Assert.That(args.Length, Is.EqualTo(0));
            Assert.That(errors.Count, Is.EqualTo(1));
        }

        [Test]
        public void BuildArgs_RejectsNonNumericInt()
        {
            Dictionary<string, string> values = new Dictionary<string, string>
            {
                { "slots", "lots" },
            };
            IReadOnlyList<string> errors;
            string[] args = MachineOptionParser.BuildArgs(typeof(FakeOptionMachine), values, out errors);

            Assert.That(args.Length, Is.EqualTo(0));
            Assert.That(errors.Count, Is.EqualTo(1));
        }

        [Test]
        public void BuildArgs_RejectsIntOutOfRange()
        {
            Dictionary<string, string> values = new Dictionary<string, string>
            {
                { "slots", "99" },
            };
            IReadOnlyList<string> errors;
            string[] args = MachineOptionParser.BuildArgs(typeof(FakeOptionMachine), values, out errors);

            Assert.That(args.Length, Is.EqualTo(0));
            Assert.That(errors.Count, Is.EqualTo(1));
        }

        [Test]
        public void BuildArgs_AcceptsIntInRange()
        {
            Dictionary<string, string> values = new Dictionary<string, string>
            {
                { "slots", "4" },
            };
            IReadOnlyList<string> errors;
            string[] args = MachineOptionParser.BuildArgs(typeof(FakeOptionMachine), values, out errors);

            Assert.That(errors.Count, Is.EqualTo(0));
            Assert.That(args, Contains.Item("--slots=4"));
        }

        [Test]
        public void BuildArgs_PartialValidity_AppliesGoodDropsBad()
        {
            Dictionary<string, string> values = new Dictionary<string, string>
            {
                { "rom", "tos" },        // valid
                { "ram", "999" },        // not in the value set
            };
            IReadOnlyList<string> errors;
            string[] args = MachineOptionParser.BuildArgs(typeof(FakeOptionMachine), values, out errors);

            Assert.That(args, Contains.Item("--rom=tos"));
            Assert.That(args.Length, Is.EqualTo(1));
            Assert.That(errors.Count, Is.EqualTo(1));
        }

        [Test]
        public void BuildArgs_NullValues_ReturnsEmpty()
        {
            IReadOnlyList<string> errors;
            string[] args = MachineOptionParser.BuildArgs(typeof(FakeOptionMachine), null!, out errors);
            Assert.That(args.Length, Is.EqualTo(0));
            Assert.That(errors.Count, Is.EqualTo(0));
        }

        [Test]
        public void ValueDescriptions_LineUpWithTheValues()
        {
            MachineOptionDescriptor rom = FindOption("rom");

            // One entry per value; a value with no pair is empty, the name matches without case,
            // the text keeps an '=' of its own, and a pair for an unknown value is dropped.
            Assert.That(rom.ValueDescriptions.Count, Is.EqualTo(rom.Values.Count));
            Assert.That(rom.ValueDescriptions[0], Is.EqualTo(""));
            Assert.That(rom.ValueDescriptions[1], Is.EqualTo("The original Atari ROM, version=1.04"));
        }

        [Test]
        public void ValueDescriptions_AreEmpty_WhenNoneAreDeclared()
        {
            MachineOptionDescriptor ram = FindOption("ram");

            Assert.That(ram.ValueDescriptions.Count, Is.EqualTo(ram.Values.Count));
            for (int i = 0; i < ram.ValueDescriptions.Count; i++)
            {
                Assert.That(ram.ValueDescriptions[i], Is.EqualTo(""));
            }
        }

        [Test]
        public void AnOptionNotOnThisModel_IsGone_WithTheBaseClassesDeclaration()
        {
            IReadOnlyList<MachineOptionDescriptor> options = MachineOptionParser.GetOptions(typeof(FakeVariantWithoutTheOption));
            Assert.That(options, Has.Count.EqualTo(1));
            Assert.That(options[0].Name, Is.EqualTo("tape"));
            Assert.That(MachineOptionParser.GetOptions(typeof(FakeBaseMachine)), Has.Count.EqualTo(1), "the base class keeps it");
        }

        [Test]
        public void UnknownNames_AreTheSavedNamesTheMachineHasNoOptionFor()
        {
            Dictionary<string, string> saved = new Dictionary<string, string> { ["Tape"] = "x", ["floppy"] = "chip", ["display"] = "cgsix" };
            Assert.That(MachineOptionParser.UnknownNames(typeof(FakeVariantWithoutTheOption), saved), Is.EquivalentTo(new[] { "floppy", "display" }));
            Assert.That(MachineOptionParser.UnknownNames(typeof(FakePlainVariant), new Dictionary<string, string> { ["floppy"] = "chip" }), Is.Empty);
        }

        // ── Helper ──

        /// <summary>Looks up a resolved descriptor by name from the fake machine.</summary>
        private static MachineOptionDescriptor FindOption(string name)
        {
            IReadOnlyList<MachineOptionDescriptor> opts = MachineOptionParser.GetOptions(typeof(FakeOptionMachine));
            for (int i = 0; i < opts.Count; i++)
            {
                if (opts[i].Name == name) return opts[i];
            }
            Assert.Fail("Option not found: " + name);
            return null!;
        }
    }
}
