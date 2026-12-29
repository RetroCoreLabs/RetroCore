//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using System.Collections.Generic;

using RetroCore.Abstractions.Input;
using RetroCore.Hosting.Machines.Input;

using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// The keys that released the mouse never reach the machine, and it holds no Ctrl or Alt after.
    /// </summary>
    [TestFixture]
    public class ReleaseKeyGuardTests
    {
        private readonly List<HostKey> _up = new List<HostKey>();
        private ReleaseKeyGuard _guard = null!;

        /// <summary>Ctrl and Alt go down in the machine, then the mouse is released with G.</summary>
        [SetUp]
        public void Release()
        {
            _up.Clear();
            _guard = new ReleaseKeyGuard();
            _guard.SentToMachine(HostKey.LeftCtrl, true);
            _guard.SentToMachine(HostKey.LeftAlt, true);
            _guard.MouseReleased(HostKey.G, _up.Add);
        }

        /// <summary>The machine is told that the two modifiers are up, and no other.</summary>
        [Test]
        public void TheMachine_LetsGoOfTheModifiersItSaw()
        {
            Assert.That(_up, Is.EqualTo(new[] { HostKey.LeftCtrl, HostKey.LeftAlt }));
        }

        /// <summary>Repeats and releases are kept; after that each key is an ordinary key.</summary>
        /// <param name="key">The key.</param>
        [TestCase(HostKey.G)]
        [TestCase(HostKey.LeftCtrl)]
        [TestCase(HostKey.LeftAlt)]
        public void EachKey_IsKept_UntilItIsUp(HostKey key)
        {
            Assert.That(_guard.KeepsDown(key), Is.True, "a repeat");
            Assert.That(_guard.KeepsUp(key), Is.True);
            Assert.That(_guard.KeepsDown(key), Is.False, "pressed anew");
            Assert.That(_guard.KeepsUp(key), Is.False);
        }

        /// <summary>The text of the held release key is kept, also when Ctrl is let go first.</summary>
        [Test]
        public void TheText_OfTheReleaseKey_IsKept()
        {
            _guard.KeepsUp(HostKey.LeftCtrl);
            Assert.That(_guard.KeepsText, Is.True);
            _guard.KeepsUp(HostKey.G);
            Assert.That(_guard.KeepsText, Is.False);
        }

        /// <summary>Another key goes to the machine, with its text, while the others are still held.</summary>
        [Test]
        public void AnotherKey_GoesToTheMachine()
        {
            Assert.That(_guard.KeepsDown(HostKey.C), Is.False);
            Assert.That(_guard.KeepsText, Is.False);
            Assert.That(_guard.KeepsUp(HostKey.C), Is.False);
        }

        /// <summary>When the window lost the keyboard nothing is kept any more.</summary>
        [Test]
        public void Clear_KeepsNothing()
        {
            _guard.Clear();
            Assert.That(_guard.KeepsDown(HostKey.G), Is.False);
            Assert.That(_guard.KeepsDown(HostKey.LeftCtrl), Is.False);
            Assert.That(_guard.KeepsText, Is.False);
        }
    }
}
