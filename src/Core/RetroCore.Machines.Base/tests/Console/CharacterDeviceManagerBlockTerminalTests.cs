//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base.Console;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests.Console
{
    /// <summary>
    /// The block terminals (3270 display stations) a machine offers through its shared serial
    /// server (serial-port-shared-server-design.md, "3270 terminals"): registered once, listed in
    /// order as a copy, taken off again, and seen by the server through
    /// <see cref="IBlockTerminalRegistry"/>. The character devices are not touched.
    /// </summary>
    [TestFixture]
    public sealed class CharacterDeviceManagerBlockTerminalTests
    {
        [Test]
        public void Block_terminals_register_once_in_order_and_unregister()
        {
            CharacterDeviceManager mgr = new CharacterDeviceManager();
            StubEndpoint a = new StubEndpoint("0C0");
            StubEndpoint b = new StubEndpoint("0C1");
            Assert.That(mgr.BlockTerminals.Count, Is.EqualTo(0));

            mgr.RegisterBlockTerminal(a);
            mgr.RegisterBlockTerminal(b);
            mgr.RegisterBlockTerminal(a);   // same object again: nothing
            IReadOnlyList<IBlockTerminalEndpoint> list = ((IBlockTerminalRegistry)mgr).BlockTerminals;
            Assert.That(list.Count, Is.EqualTo(2));
            Assert.That(list[0].Address, Is.EqualTo("0C0"));
            Assert.That(list[1].Address, Is.EqualTo("0C1"));

            Assert.That(mgr.UnregisterBlockTerminal(a), Is.True);
            Assert.That(mgr.UnregisterBlockTerminal(a), Is.False);
            Assert.That(mgr.BlockTerminals.Count, Is.EqualTo(1));
            Assert.That(list.Count, Is.EqualTo(2), "a list handed out earlier is a copy");
            Assert.That(mgr.Devices.Count, Is.EqualTo(0), "no character device came with it");
            Assert.Throws<ArgumentNullException>(() => mgr.RegisterBlockTerminal(null!));
        }

        private sealed class StubEndpoint : IBlockTerminalEndpoint
        {
            public StubEndpoint(string address) => Address = address;

            public string Kind => "3270";

            public string Address { get; }

            public int Model => 2;

            public string Group => string.Empty;

            public bool IsBusy => false;

            public string? Holder => null;

            public IBlockTerminalSession? TryConnect(BlockTerminalRequest request, IBlockTerminalClient client) =>
                throw new NotSupportedException("not used by these tests");

            public IBlockTerminalSession ShowMessage(BlockTerminalRequest request, IBlockTerminalClient client, string message) =>
                throw new NotSupportedException("not used by these tests");
        }
    }
}
