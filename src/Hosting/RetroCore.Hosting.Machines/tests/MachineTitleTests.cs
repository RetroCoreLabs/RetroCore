//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Hosting.Machines.Session;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// The window title and key-hint line a host builds from a machine's own metadata.
    /// </summary>
    [TestFixture]
    public class MachineTitleTests
    {
        private const string Program = "RetroCore (retrocore-cli)";
        private const string HostKeys = "F12 toggles CLI";

        /// <summary>With no machine the title names the program and the host's own keys only.</summary>
        [Test]
        public void NoMachine_TitleHasNoMachineText()
        {
            Assert.That(MachineTitle.Build(Program, HostKeys, null), Is.EqualTo("RetroCore (retrocore-cli) — F12 toggles CLI"));
            Assert.That(MachineTitle.KeyHintLine(null), Is.Null);
        }

        /// <summary>A machine without key hints adds its name and nothing else.</summary>
        [Test]
        public void MachineWithoutHints_TitleShowsItsName()
        {
            Assert.That(MachineTitle.Build(Program, HostKeys, new PlainMachine()), Is.EqualTo("RetroCore (retrocore-cli) — Plain One — F12 toggles CLI"));
            Assert.That(MachineTitle.KeyHintLine(new PlainMachine()), Is.Null);
        }

        /// <summary>The hints written in the metadata are shown: the first in the title, all in the line.</summary>
        [Test]
        public void MetadataHints_FirstInTitle_AllInLine()
        {
            HintedMachine machine = new HintedMachine();

            Assert.That(MachineTitle.Build(Program, HostKeys, machine), Is.EqualTo("RetroCore (retrocore-cli) — Hinted — F12 toggles CLI · F11+A = abort"));
            Assert.That(MachineTitle.KeyHintLine(machine), Is.EqualTo("Keys on Hinted: F11+A = abort · Pause = BREAK"));
        }

        /// <summary>A running machine that gives its own list overrides the metadata, also with an empty list.</summary>
        [Test]
        public void RunningMachinesOwnList_WinsOverMetadata()
        {
            LiveMachine changed = new LiveMachine(new[] { "Home = clear screen" });
            LiveMachine none = new LiveMachine(new string[0]);

            Assert.That(MachineTitle.Build(Program, HostKeys, changed), Is.EqualTo("RetroCore (retrocore-cli) — Live — F12 toggles CLI · Home = clear screen"));
            Assert.That(MachineTitle.Build(Program, HostKeys, none), Is.EqualTo("RetroCore (retrocore-cli) — Live — F12 toggles CLI"));
            Assert.That(MachineTitle.KeyHintLine(none), Is.Null);
        }

        /// <summary>A host with no keys of its own to mention still shows the machine's hint.</summary>
        [Test]
        public void NoHostKeys_TitleStillShowsTheMachinesHint()
        {
            Assert.That(MachineTitle.Build("RetroCore", null, new HintedMachine()), Is.EqualTo("RetroCore — Hinted — F11+A = abort"));
            Assert.That(MachineTitle.Build("RetroCore", null, null), Is.EqualTo("RetroCore"));
        }

        /// <summary>The name falls back to the window title when the metadata has no display name.</summary>
        [Test]
        public void NameFallsBackToWindowTitle()
        {
            Assert.That(MachineTitle.NameOf(new TitledOnlyMachine()), Is.EqualTo("Titled Only Emulator"));
            Assert.That(MachineTitle.NameOf(new object()), Is.Null);
        }

        /// <summary>Only a machine that names a key in its metadata gets that key from the host.</summary>
        [Test]
        public void ClaimsHostKey_OnlyForTheKeysTheMetadataNames()
        {
            Assert.That(MachineTitle.ClaimsHostKey(new ClaimingMachine(), HostKey.F11), Is.True);
            Assert.That(MachineTitle.ClaimsHostKey(new ClaimingMachine(), HostKey.F10), Is.False);
            Assert.That(MachineTitle.ClaimsHostKey(new PlainMachine(), HostKey.F11), Is.False);
            Assert.That(MachineTitle.ClaimsHostKey(null, HostKey.F11), Is.False);
        }

        [Machine(FolderName = "Claiming", DisplayName = "Claiming", ClaimedHostKeys = new[] { HostKey.F11 })]
        private sealed class ClaimingMachine
        {
        }

        [Machine(FolderName = "PlainOne", DisplayName = "Plain One")]
        private sealed class PlainMachine
        {
        }

        [Machine(FolderName = "Hinted", DisplayName = "Hinted", KeyHints = new[] { "F11+A = abort", "Pause = BREAK" })]
        private sealed class HintedMachine
        {
        }

        [Machine(FolderName = "TitledOnly", WindowTitle = "Titled Only Emulator")]
        private sealed class TitledOnlyMachine
        {
        }

        [Machine(FolderName = "Live", DisplayName = "Live", KeyHints = new[] { "F11+A = abort" })]
        private sealed class LiveMachine : IMachineKeyHints
        {
            private readonly string[] _hints;

            public LiveMachine(string[] hints)
            {
                _hints = hints;
            }

            public IReadOnlyList<string> KeyHints => _hints;
        }
    }
}
