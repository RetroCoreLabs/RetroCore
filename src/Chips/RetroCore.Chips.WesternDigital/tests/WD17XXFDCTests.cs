//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.WesternDigital.Floppy.FD179X;
using NUnit.Framework;

namespace RetroCore.Chips.WesternDigital.Tests
{
    /// <summary>
    /// Smoke tests for <see cref="WD17XXFDC"/> — verifies the chip constructs,
    /// surfaces the expected port range, and wires register read/write through
    /// the <see cref="RetroCore.Abstractions.Chips.IIODevice"/>
    /// interface. Full command-dispatch coverage is a follow-up (see README).
    /// </summary>
    [TestFixture]
    public class WD17XXFDCTests
    {
        [Test]
        public void Construct_StartsInKnownState()
        {
            WD17XXFDC fdc = new WD17XXFDC(startPort: 0x20, length: 4, name: "FDC0");
            Assert.That(fdc.StartPort, Is.EqualTo(0x20u));
            Assert.That(fdc.EndPort, Is.EqualTo(0x23u));
            Assert.That(fdc.Name, Is.EqualTo("FDC0"));
            Assert.That(fdc.IsEnabled, Is.True);
        }

        [Test]
        public void IsMappedPort_CoversFourConsecutivePorts()
        {
            WD17XXFDC fdc = new WD17XXFDC(0x20, 4, "FDC0");
            Assert.That(fdc.IsMappedPort(0x20), Is.True);
            Assert.That(fdc.IsMappedPort(0x21), Is.True);
            Assert.That(fdc.IsMappedPort(0x22), Is.True);
            Assert.That(fdc.IsMappedPort(0x23), Is.True);
            Assert.That(fdc.IsMappedPort(0x24), Is.False);
            Assert.That(fdc.IsMappedPort(0x1F), Is.False);
        }

        [Test]
        public void TrackRegister_RoundTrips()
        {
            WD17XXFDC fdc = new WD17XXFDC(0x20, 4, "FDC0");
            fdc.WritePort(0x21, 0x3C);   // Write TrackRegister
            Assert.That(fdc.ReadPort(0x21), Is.EqualTo((byte)0x3C));
        }

        [Test]
        public void SectorRegister_RoundTrips()
        {
            WD17XXFDC fdc = new WD17XXFDC(0x20, 4, "FDC0");
            fdc.WritePort(0x22, 0x11);   // Write SectorRegister
            Assert.That(fdc.ReadPort(0x22), Is.EqualTo((byte)0x11));
        }

        [Test]
        public void Reset_LeavesChipResponsive()
        {
            WD17XXFDC fdc = new WD17XXFDC(0x20, 4, "FDC0");
            fdc.Reset();
            // Status read after reset should return without throwing.
            byte status = fdc.ReadPort(0x20);
            Assert.That(status, Is.TypeOf<byte>());
        }

        [Test]
        public void InterruptEvent_IsWireable()
        {
            WD17XXFDC fdc = new WD17XXFDC(0x20, 4, "FDC0");
            int fireCount = 0;
            fdc.OnIrqtRequest += (_, __) => fireCount++;
            // No command executed — just verify the subscription compiles and
            // does not fire on its own.
            Assert.That(fireCount, Is.EqualTo(0));
        }

        [Test]
        public void ChipRegisterMap_DeclaresFourRegistersWithDescriptions()
        {
            RetroCore.Abstractions.Chips.ChipRegisterMapAttribute? map =
                (RetroCore.Abstractions.Chips.ChipRegisterMapAttribute?)
                System.Attribute.GetCustomAttribute(typeof(WD17XXFDC),
                    typeof(RetroCore.Abstractions.Chips.ChipRegisterMapAttribute));

            Assert.That(map, Is.Not.Null, "WD17XXFDC must declare [ChipRegisterMap]");
            Assert.That(map!.RegisterEnum, Is.EqualTo(typeof(Registers)));

            System.Reflection.FieldInfo[] fields =
                typeof(Registers).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            Assert.That(fields.Length, Is.EqualTo(4), "WD17XX has 4 bus registers");

            for (int i = 0; i < fields.Length; i++)
            {
                System.ComponentModel.DescriptionAttribute? desc =
                    (System.ComponentModel.DescriptionAttribute?)System.Attribute.GetCustomAttribute(
                        fields[i], typeof(System.ComponentModel.DescriptionAttribute));
                Assert.That(desc, Is.Not.Null, $"{fields[i].Name} must carry a [Description]");
            }
        }

        [Test]
        public void Peek_MatchesRead_ForNonSideEffectingRegisters()
        {
            WD17XXFDC fdc = new WD17XXFDC(0x20, 4, "FDC0");
            fdc.WritePort(0x21, 0x3C);   // TrackRegister
            fdc.WritePort(0x22, 0x11);   // SectorRegister

            Assert.That(fdc.PeekPort(0x21), Is.EqualTo(fdc.ReadPort(0x21)));
            Assert.That(fdc.PeekPort(0x22), Is.EqualTo(fdc.ReadPort(0x22)));
        }

        [Test]
        public void Peek_IsIdempotent_AndDoesNotDisturbOtherRegisters()
        {
            WD17XXFDC fdc = new WD17XXFDC(0x20, 4, "FDC0");
            fdc.WritePort(0x21, 0x3C);   // TrackRegister
            fdc.WritePort(0x22, 0x11);   // SectorRegister

            // Peeking the side-effecting status/data registers repeatedly must
            // not mutate the chip — Track/Sector remain readable and unchanged.
            byte firstStatus = fdc.PeekPort(0x20);
            byte secondStatus = fdc.PeekPort(0x20);
            fdc.PeekPort(0x23);          // DataRegister peek
            fdc.PeekPort(0x23);

            Assert.That(secondStatus, Is.EqualTo(firstStatus),
                "Repeated PeekPort(status) must be stable");
            Assert.That(fdc.PeekPort(0x21), Is.EqualTo((byte)0x3C),
                "Peeking status/data must not disturb the Track register");
            Assert.That(fdc.PeekPort(0x22), Is.EqualTo((byte)0x11),
                "Peeking status/data must not disturb the Sector register");
        }
    }
}
