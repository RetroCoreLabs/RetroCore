//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Microcode.ND5000UC;
using RetroCore.Machines.Accp.Devices;
using NUnit.Framework;

namespace RetroCore.Machines.Accp.Tests
{
    /// <summary>
    /// The ACCP driving a REAL <see cref="ControlStore"/> - the ND-5000's own, not a recording
    /// stand-in.
    /// <para>
    /// Every other test in this area proves the link carries microwords correctly, but they all
    /// end at a test double. This one closes the last gap in the chain: the firmware's typed
    /// <c>LOAD-CONTROL-STORE</c> ends up in the same <see cref="ControlStore"/> object a
    /// <c>CpuND5000UC</c> executes from. Without it, "the controller loads code into the ND-5000"
    /// would still be one adapter short of true.
    /// </para>
    /// </summary>
    [TestFixture]
    public sealed class Nd5000RealControlStoreTests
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
        /// Adapts the ND-5000's control store to the ACCP's sink interface.
        /// <para>
        /// This is the whole reason <see cref="IControlStoreSink"/> exists as an interface: the
        /// ACCP package stays free of any dependency on the CPU package, and the two are joined
        /// here, in the wiring layer, by a few lines.
        /// </para>
        /// </summary>
        private sealed class ControlStoreAdapter : IControlStoreSink
        {
            private readonly ControlStore _store;

            /// <summary>Tracks which addresses have been written, so read-back can say "nothing there".</summary>
            private readonly bool[] _written;

            public ControlStoreAdapter(ControlStore store)
            {
                _store = store;
                _written = new bool[ControlStore.WordCount];
            }

            public int WordCount => ControlStore.WordCount;

            public void WriteWord(int address, ulong hi, ulong lo)
            {
                _store.WriteWord(address, hi, lo);
                _written[address] = true;
            }

            public bool TryReadWord(int address, out ulong hi, out ulong lo)
            {
                if (address < 0 || address >= ControlStore.WordCount || !_written[address])
                {
                    hi = 0;
                    lo = 0;
                    return false;
                }

                hi = _store.Hi[address];
                lo = _store.Lo[address];
                return true;
            }
        }

        private const uint CommandPort = 0x00220000;
        private const uint LatchPort = 0x00330000;
        private const uint DataHighPort = 0x00550000;

        private static void MoveWord(AccpMachine machine, uint address, ushort value)
        {
            machine.Bus.WriteMemory(address, (byte)(value >> 8));
            machine.Bus.WriteMemory(address + 1, (byte)(value & 0xFF));
        }

        /// <summary>
        /// A control-store write driven over the ACCP's bus lands in the ND-5000's real control
        /// store, at the right address, with the right 128 bits.
        /// <para>
        /// Fast rather than firmware-driven on purpose: the firmware path is already proven by
        /// <see cref="Nd5000LoadControlStoreCommandTests"/>. What is unproven until here is that
        /// the far end can be the genuine <see cref="ControlStore"/> a CPU executes from.
        /// </para>
        /// </summary>
        [Test]
        public void ControlStoreWrite_LandsInTheRealNd5000ControlStore()
        {
            ControlStore store = new ControlStore();
            ControlStoreAdapter adapter = new ControlStoreAdapter(store);
            AccpMachine machine = new AccpMachine(new AccpMachineConfig { ControlStoreSink = adapter });

            ushort[] words = { 0x1122, 0x3344, 0x5566, 0x7788, 0x99AA, 0xBBCC, 0xDDEE, 0xF001 };
            const int Address = 0x0100;

            // ROM 0x73B2, through the bus windows. The gate is NOT part of a write.
            AccpControlStoreSequences.WriteOneMicroword(
                v => MoveWord(machine, CommandPort, v),
                v => MoveWord(machine, DataHighPort, v),
                Address, words);

            Assert.Multiple(() =>
            {
                Assert.That(store.Hi[Address], Is.EqualTo(0x1122334455667788UL),
                    "the ND-5000's own control store must hold the high 64 bits");
                Assert.That(store.Lo[Address], Is.EqualTo(0x99AABBCCDDEEF001UL),
                    "and the low 64 bits");
            });
        }

        /// <summary>
        /// NEGATIVE: every other address is untouched. A link that wrote the right word to the
        /// wrong place - or to many places - would pass the test above.
        /// </summary>
        [Test]
        public void ControlStoreWrite_TouchesOnlyTheAddressedWord()
        {
            ControlStore store = new ControlStore();
            ControlStoreAdapter adapter = new ControlStoreAdapter(store);
            AccpMachine machine = new AccpMachine(new AccpMachineConfig { ControlStoreSink = adapter });

            const int Address = 0x0200;

            ushort[] allOnes = { 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF, 0xFFFF };
            AccpControlStoreSequences.WriteOneMicroword(
                v => MoveWord(machine, CommandPort, v),
                v => MoveWord(machine, DataHighPort, v),
                (ushort)Address, allOnes);

            int nonZero = 0;
            for (int i = 0; i < ControlStore.WordCount; i++)
            {
                if (store.Hi[i] != 0 || store.Lo[i] != 0) { nonZero++; }
            }

            Assert.Multiple(() =>
            {
                Assert.That(store.Hi[Address], Is.EqualTo(0xFFFFFFFFFFFFFFFFUL));
                Assert.That(nonZero, Is.EqualTo(1),
                    "exactly one control-store word may be touched by one operation");
            });
        }

        /// <summary>
        /// Read-back comes from the real store, so the firmware's verify step compares against
        /// what the ND-5000 actually holds rather than against the link's own staging buffer.
        /// </summary>
        [Test]
        public void ReadBack_ComesFromTheRealControlStore()
        {
            ControlStore store = new ControlStore();
            ControlStoreAdapter adapter = new ControlStoreAdapter(store);
            AccpMachine machine = new AccpMachine(new AccpMachineConfig { ControlStoreSink = adapter });
            Nd5000ControlStoreLink link = machine.ControlStoreLink!;

            ushort[] words = { 0xAABB, 0x1111, 0x2222, 0x3333, 0x4444, 0x5555, 0x6666, 0x7777 };

            AccpControlStoreSequences.WriteOneMicroword(
                v => MoveWord(machine, CommandPort, v),
                v => MoveWord(machine, DataHighPort, v),
                0x0300, words);

            // Now the firmware's own read-back: ROM 0x741E addresses and strobes AMIRCK, then
            // 0x775A opens the shift-in. Reading is what 0x0018 is FOR.
            AccpControlStoreSequences.ReadOneMicroword(
                v => MoveWord(machine, CommandPort, v),
                v => MoveWord(machine, DataHighPort, v),
                b => machine.Bus.WriteMemory(LatchPort, b),
                0x0300);
            MoveWord(machine, CommandPort, Nd5000ControlStoreLink.CommandVerify);
            for (int w = 0; w < words.Length; w++)
            {
                MoveWord(machine, CommandPort, Nd5000ControlStoreLink.CommandShiftInWord);
                Assert.That(link.ReadData(), Is.EqualTo(words[w]),
                    $"read-back word {w} must come from the ND-5000's control store");
            }
        }
    }
}
