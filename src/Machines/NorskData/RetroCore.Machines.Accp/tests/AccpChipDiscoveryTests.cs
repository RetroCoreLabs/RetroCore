//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Reflection;
using RetroCore.Abstractions.Chips;
using RetroCore.Machines.Accp.Devices;
using NUnit.Framework;

namespace RetroCore.Machines.Accp.Tests
{
    /// <summary>
    /// The ACCP's chips must be discoverable and decorated, so the Cli chip browser is
    /// a real debugger surface for this card rather than an empty list.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why this needs a test at all.</b> Every device on this machine is installed
    /// with <c>MemoryBuilder.Device(...)</c>, which puts it in the address mapper but —
    /// unlike <c>MemoryBuilder.Chip&lt;T&gt;(...)</c> — does <b>not</b> call
    /// <c>RegisterChipForDiscovery</c>. The machine therefore compiles, boots and passes
    /// every other test in this suite while reporting "No chips on the attached machine"
    /// to anyone who opens it in the Cli. That is a silent failure of exactly the kind a
    /// regression test exists to catch: nothing throws, nothing looks wrong, the
    /// capability is just absent.
    /// </para>
    /// <para>
    /// So these tests assert on the bus's own discovery list, not on the machine's
    /// private fields.
    /// </para>
    /// </remarks>
    [TestFixture]
    public sealed class AccpChipDiscoveryTests
    {
        /// <summary>
        /// The machine holds no firmware bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when the EPROM file is not
        /// installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(AccpMachine));
        }

        /// <summary>
        /// Every chip the card carries must appear in the bus's discovery list, under
        /// the name the Cli will actually print.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>The name asserted here is the <c>[Chip]</c> ATTRIBUTE name, not the
        /// instance <c>Name</c> property.</b> That is what <c>ChipBrowserCommandModule</c>
        /// resolves — <c>attr?.Name ?? chip.GetType().Name</c> — so it is what a user
        /// sees. Asserting the instance property instead would pass or fail for reasons
        /// unrelated to the Cli: neither <c>SCN2681Duart</c> nor <c>NDOBCON</c> assigns
        /// it, so both carry the <c>ChipBase</c> default of empty string while still
        /// displaying correctly.
        /// </para>
        /// <para>
        /// <b>Known limitation, recorded rather than papered over:</b> all thirteen
        /// unmodelled selects are instances of one class, so they all print as
        /// <c>ACCP-STUB</c>. They are told apart in <c>chip.list</c> by the address
        /// window column, not by name. Class-level metadata cannot distinguish
        /// per-instance identity, so this is a property of the Cli's name resolution and
        /// not something to fake by inventing thirteen subclasses.
        /// </para>
        /// </remarks>
        [Test]
        public void EveryChipIsRegisteredForDiscovery()
        {
            AccpMachine machine = new AccpMachine();
            IReadOnlyList<IChip> chips = machine.Bus.GetRegisteredDevices();

            List<string> shown = new List<string>();
            for (int i = 0; i < chips.Count; i++)
            {
                ChipAttribute? attr = chips[i].GetChipMetadata();
                shown.Add(attr?.Name ?? chips[i].GetType().Name);
            }

            TestContext.Out.WriteLine($"registered chips ({chips.Count}), as chip.list names them:");
            for (int i = 0; i < shown.Count; i++)
            {
                TestContext.Out.WriteLine($"  {shown[i]}   (instance Name=\"{chips[i].Name}\")");
            }

            // The two real chips. Without these the Cli shows nothing useful at all.
            Assert.That(shown, Does.Contain("SCN2681 DUART"),
                        $"the console DUART must be discoverable. Got: {string.Join(", ", shown)}");
            Assert.That(shown, Does.Contain("NDOBCON"),
                        $"the octobus controller must be discoverable. Got: {string.Join(", ", shown)}");
            Assert.That(shown, Does.Contain("ACCP-STATUS-66"),
                        "the live status port must be discoverable");

            // And the unmodelled selects, which are the ones somebody debugging an
            // unexplained access most needs to see. Counted rather than named, for the
            // reason in the remarks.
            int stubs = 0;
            for (int i = 0; i < shown.Count; i++) if (shown[i] == "ACCP-STUB") stubs++;
            Assert.That(stubs, Is.GreaterThan(8),
                        $"the unmodelled selects must be discoverable; saw {stubs}");
        }

        /// <summary>
        /// The signature port is only present when a matrix is configured, and it must
        /// be discoverable when it is.
        /// </summary>
        [Test]
        public void SignaturePortIsDiscoverableWhenConfigured()
        {
            AccpMachineConfig config = new AccpMachineConfig();
            config.SignatureMatrixReads = AccpSignatureMatrix.ReadsForCpuClass(2);

            AccpMachine machine = new AccpMachine(config);
            IReadOnlyList<IChip> chips = machine.Bus.GetRegisteredDevices();

            bool found = false;
            for (int i = 0; i < chips.Count; i++)
            {
                if (chips[i] is AccpSignatureReadPort) { found = true; break; }
            }

            Assert.That(found, Is.True,
                        "a configured signature port must appear in the discovery list");
        }

        /// <summary>
        /// The ACCP-local chips must carry <c>[Chip]</c> identity, or <c>chip.list</c>
        /// shows a bare CLR class name with no part number, vendor or description.
        /// </summary>
        [Test]
        public void AccpChipsCarryChipIdentity()
        {
            Type[] decorated =
            {
                typeof(AccpStatusPort),
                typeof(AccpSignatureReadPort),
                typeof(AccpLoggingStub),
            };

            for (int i = 0; i < decorated.Length; i++)
            {
                ChipAttribute? meta = decorated[i].GetCustomAttribute<ChipAttribute>();
                Assert.That(meta, Is.Not.Null,
                            $"{decorated[i].Name} must carry [Chip]");
                Assert.That(meta!.Name, Is.Not.Null.And.Not.Empty,
                            $"{decorated[i].Name}: [Chip].Name is what the user types");
                Assert.That(meta.Manufacturer, Is.EqualTo("Norsk Data"),
                            $"{decorated[i].Name}: manufacturer");
                Assert.That(meta.Description, Is.Not.Null.And.Not.Empty,
                            $"{decorated[i].Name}: chip.info renders the description");
            }
        }

        /// <summary>
        /// The two ports with real registers must declare a register map; the stub must
        /// NOT.
        /// </summary>
        /// <remarks>
        /// The negative half is the point. A stub covers a 64 KB window for hardware
        /// nobody has carved — giving it a register map would put invented names in
        /// front of a user and imply the window is understood. Asserting its absence
        /// keeps a future well-meaning decoration pass from adding one.
        /// </remarks>
        [Test]
        public void RegisterMapsAreDeclaredOnlyWhereRegistersAreKnown()
        {
            Assert.That(typeof(AccpStatusPort).GetCustomAttribute<ChipRegisterMapAttribute>(),
                        Is.Not.Null, "the status word has two named, carved bytes");
            Assert.That(typeof(AccpSignatureReadPort).GetCustomAttribute<ChipRegisterMapAttribute>(),
                        Is.Not.Null, "the signature port has a named high/low half");

            Assert.That(typeof(AccpLoggingStub).GetCustomAttribute<ChipRegisterMapAttribute>(),
                        Is.Null,
                        "a stub covers UNMODELLED hardware - it must not claim to have registers");
        }

        /// <summary>
        /// Peeking the signature port must not consume a sequence entry.
        /// </summary>
        /// <remarks>
        /// <para>
        /// This is the contract that makes the Cli safe to point at a running card. A
        /// live read of the low byte advances the burst index and can disarm it, so a
        /// <c>chip.read</c> during the sixteen-word burst would change the matrix the
        /// firmware builds — and therefore the CPU model class it derives — purely by
        /// being looked at.
        /// </para>
        /// <para>
        /// Note the port serves the SAME word until the low byte is read live: that is
        /// why peeking twice must return the same pair.
        /// </para>
        /// </remarks>
        [Test]
        public void PeekingTheSignaturePortDoesNotConsumeAnEntry()
        {
            ushort[] sequence = AccpSignatureMatrix.ReadsForCpuClass(2);
            AccpLoggingStub log = new AccpLoggingStub("CMD-22", 0x00220000, 0x0022FFFF);
            AccpSignatureReadPort port =
                new AccpSignatureReadPort(0x00220000, 0x0022FFFF, sequence, log);

            // Arm the burst the way the firmware does: a word write of 0x0007.
            port.WriteByte(0x00220000, (byte)(AccpSignatureReadPort.ArmCommand >> 8));
            port.WriteByte(0x00220001, (byte)(AccpSignatureReadPort.ArmCommand & 0xFF));

            byte firstHigh = port.PeekByte(0x00220000);
            byte firstLow = port.PeekByte(0x00220001);
            byte againHigh = port.PeekByte(0x00220000);
            byte againLow = port.PeekByte(0x00220001);

            Assert.That(againHigh, Is.EqualTo(firstHigh),
                        "peek must not advance the sequence");
            Assert.That(againLow, Is.EqualTo(firstLow),
                        "peek must not advance the sequence");

            ushort peeked = (ushort)((firstHigh << 8) | firstLow);
            Assert.That(peeked, Is.EqualTo(sequence[0]),
                        "peek must return the word a live read would have returned");

            // A LIVE read does consume it, and the next word must differ from the first
            // for that to be observable - assert the fixture is capable of showing it.
            byte liveHigh = port.ReadByte(0x00220000);
            byte liveLow = port.ReadByte(0x00220001);
            Assert.That((ushort)((liveHigh << 8) | liveLow), Is.EqualTo(sequence[0]),
                        "the live read returns the same word peek showed");

            ushort next = (ushort)((port.PeekByte(0x00220000) << 8) | port.PeekByte(0x00220001));
            Assert.That(next, Is.EqualTo(sequence[1]),
                        "the live read DID consume the entry");
        }

        /// <summary>
        /// Peeking a logging stub must not append to its access ring.
        /// </summary>
        /// <remarks>
        /// The ring is the raw material for the <c>0x220000</c> write census, which
        /// reasons about exact access counts and their monotonic sequence numbers. A
        /// debugger read that appended an entry would corrupt that data invisibly — the
        /// census would still look plausible.
        /// </remarks>
        [Test]
        public void PeekingAStubDoesNotRecordAnAccess()
        {
            AccpLoggingStub stub = new AccpLoggingStub("CMD-22", 0x00220000, 0x0022FFFF, 0x5A);

            long before = stub.AccessCount;
            byte peeked = stub.PeekByte(0x00220000);
            Assert.That(stub.AccessCount, Is.EqualTo(before),
                        "peek must not touch the access ring");
            Assert.That(peeked, Is.EqualTo(0x5A),
                        "peek must still return the value a read would return");

            byte read = stub.ReadByte(0x00220000);
            Assert.That(read, Is.EqualTo(peeked), "read and peek must agree on the value");
            Assert.That(stub.AccessCount, Is.EqualTo(before + 1),
                        "a live read DOES record - otherwise this test proves nothing");
        }
    }
}
