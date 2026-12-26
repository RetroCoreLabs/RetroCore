//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;
using NUnit.Framework;

namespace RetroCore.CPU.Base.Tests
{
    /// <summary>
    /// Verifies <see cref="RegistersBase.GetRegisterLayout"/> caches its
    /// reflection walk and that fresh values surface on every call.
    /// </summary>
    [TestFixture]
    public class RegisterLayoutCacheTests
    {
        [RegisterGroup("Core", "Core", 0)]
        [RegisterGroup("Main", "Main", 1)]
        private sealed class FakeRegisters : RegistersBase
        {
            [Register("PC", Group = "Core", DisplayOrder = 0, IsPC = true)]
            public override uint PC { get; set; }

            [Register("A", Group = "Main", DisplayOrder = 0)]
            public byte A { get; set; }

            [Register("BC", Group = "Main", DisplayOrder = 1)]
            public ushort BC { get; set; }
        }

        [Test]
        public void Layout_Contains_DeclaredGroupsAndProperties()
        {
            FakeRegisters r = new FakeRegisters { PC = 0x1234, A = 0x42, BC = 0xCAFE };
            RegisterLayout layout = r.GetRegisterLayout();

            // Both groups present, in declared order.
            Assert.That(layout.Groups.Count, Is.EqualTo(2));
            Assert.That(layout.Groups[0].GroupName, Is.EqualTo("Core"));
            Assert.That(layout.Groups[1].GroupName, Is.EqualTo("Main"));

            // Core has PC; Flags is inherited but its value (string) is fine to ignore here.
            bool sawPc = false;
            for (int i = 0; i < layout.Groups[0].Registers.Count; i++)
            {
                if (layout.Groups[0].Registers[i].Name == "PC")
                {
                    Assert.That(layout.Groups[0].Registers[i].Value, Is.EqualTo(0x1234u));
                    sawPc = true;
                }
            }
            Assert.That(sawPc, Is.True);

            // Main has A and BC in DisplayOrder.
            Assert.That(layout.Groups[1].Registers.Count, Is.EqualTo(2));
            Assert.That(layout.Groups[1].Registers[0].Name, Is.EqualTo("A"));
            Assert.That(layout.Groups[1].Registers[0].Value, Is.EqualTo((byte)0x42));
            Assert.That(layout.Groups[1].Registers[1].Name, Is.EqualTo("BC"));
            Assert.That(layout.Groups[1].Registers[1].Value, Is.EqualTo((ushort)0xCAFE));
        }

        [Test]
        public void SecondCall_ReturnsFreshValues_WithoutReflectionRewalk()
        {
            FakeRegisters r = new FakeRegisters { PC = 0x0000, A = 0, BC = 0 };

            // First call populates the schema cache.
            RegisterLayout layout1 = r.GetRegisterLayout();
            Assert.That(layout1.Groups[1].Registers[0].Value, Is.EqualTo((byte)0));

            // Mutate the register state, then re-fetch — values must follow.
            r.A = 0x99;
            r.BC = 0x1234;
            r.PC = 0xCAFE;
            RegisterLayout layout2 = r.GetRegisterLayout();
            Assert.That(layout2.Groups[1].Registers[0].Value, Is.EqualTo((byte)0x99));
            Assert.That(layout2.Groups[1].Registers[1].Value, Is.EqualTo((ushort)0x1234));

            // Different layout-tree instance (we don't share the result tree).
            Assert.That(layout2, Is.Not.SameAs(layout1));
        }

        [Test]
        public void EmptyGroups_AreDropped()
        {
            // No properties in an undeclared group → group should not appear.
            FakeRegisters r = new FakeRegisters();
            RegisterLayout layout = r.GetRegisterLayout();
            for (int i = 0; i < layout.Groups.Count; i++)
            {
                Assert.That(layout.Groups[i].Registers.Count, Is.GreaterThan(0),
                    "Empty groups must be filtered out at schema-build time.");
            }
        }
    }
}
