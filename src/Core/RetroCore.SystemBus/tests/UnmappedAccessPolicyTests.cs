//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// Per-space unmapped-access policy tests. Verifies
    /// <see cref="SystemBus.SetSpaceUnmappedAccessHandler"/> behaves as
    /// documented.
    /// </summary>
    /// <remarks>
    /// Silent default byte when no handler is set (no regression for
    /// existing machines), callback invoked when installed, throws from
    /// the callback propagate out of the bus access for CPU-specific
    /// exception delivery (MC68K <c>BusErrorException</c>, SPARC data-
    /// access exception, etc.).
    /// </remarks>
    [TestFixture]
    public class UnmappedAccessPolicyTests
    {
        /// <summary>
        /// Custom exception used purely to verify that a callback throw
        /// propagates out of the bus read/write path; SystemBus itself
        /// stays CPU-agnostic and does not reference any CPU's bus-error
        /// type.
        /// </summary>
        private sealed class TestBusErrorException : Exception
        {
            public uint Address { get; }
            public bool IsRead { get; }

            public TestBusErrorException(uint address, bool isRead)
            {
                Address = address;
                IsRead = isRead;
            }
        }

        [Test]
        public void NoHandler_UnmappedRead_ReturnsDefault0xFF()
        {
            SystemBus bus = new SystemBus();
            bus.ConfigureMemorySpaces("A", "B");

            byte value = bus.ReadPhysical(0x1234, space: 0);

            Assert.That(value, Is.EqualTo((byte)0xFF), "Default policy on unmapped read = 0xFF (matches historical behaviour, no regression).");
        }

        [Test]
        public void NoHandler_UnmappedWrite_SilentlyDiscarded()
        {
            SystemBus bus = new SystemBus();
            bus.ConfigureMemorySpaces("A", "B");

            // Should not throw.
            bus.WritePhysical(0x1234, space: 0, value: 0xAA);

            // Reading back returns the default; the write didn't land anywhere.
            Assert.That(bus.ReadPhysical(0x1234, space: 0), Is.EqualTo((byte)0xFF));
        }

        [Test]
        public void Handler_UnmappedRead_HandlerInvokedThenDefaultReturned()
        {
            SystemBus bus = new SystemBus();
            bus.ConfigureMemorySpaces("A", "B");

            uint capturedAddress = 0;
            int capturedSpace = -1;
            bool capturedIsRead = false;
            int callCount = 0;

            bus.SetSpaceUnmappedAccessHandler(space: 0, (uint pa, int sp, bool isRead) =>
            {
                capturedAddress = pa;
                capturedSpace = sp;
                capturedIsRead = isRead;
                callCount++;
            }, defaultByte: 0x00);

            byte value = bus.ReadPhysical(0xCAFE, space: 0);

            Assert.That(callCount, Is.EqualTo(1));
            Assert.That(capturedAddress, Is.EqualTo(0xCAFEu));
            Assert.That(capturedSpace, Is.EqualTo(0));
            Assert.That(capturedIsRead, Is.True);
            Assert.That(value, Is.EqualTo((byte)0x00), "Custom default byte returned when handler does not throw.");
        }

        [Test]
        public void Handler_UnmappedWrite_HandlerInvokedWithIsReadFalse()
        {
            SystemBus bus = new SystemBus();
            bus.ConfigureMemorySpaces("A", "B");

            bool capturedIsRead = true;
            int callCount = 0;

            bus.SetSpaceUnmappedAccessHandler(space: 0, (uint _, int _, bool isRead) =>
            {
                capturedIsRead = isRead;
                callCount++;
            });

            bus.WritePhysical(0x1000, space: 0, value: 0x55);

            Assert.That(callCount, Is.EqualTo(1));
            Assert.That(capturedIsRead, Is.False, "Handler invoked with isRead=false for write path.");
        }

        [Test]
        public void Handler_ThrowsFromCallback_PropagatesOutOfReadPhysical()
        {
            SystemBus bus = new SystemBus();
            bus.ConfigureMemorySpaces("A", "B");
            bus.SetSpaceUnmappedAccessHandler(space: 1, (uint pa, int _, bool isRead) =>
            {
                throw new TestBusErrorException(pa, isRead);
            });

            TestBusErrorException? ex = Assert.Throws<TestBusErrorException>(() => bus.ReadPhysical(0xDEAD, space: 1));

            Assert.That(ex!.Address, Is.EqualTo(0xDEADu));
            Assert.That(ex.IsRead, Is.True);
        }

        [Test]
        public void Handler_ThrowsFromCallback_PropagatesOutOfWritePhysical()
        {
            SystemBus bus = new SystemBus();
            bus.ConfigureMemorySpaces("A", "B");
            bus.SetSpaceUnmappedAccessHandler(space: 1, (uint pa, int _, bool isRead) =>
            {
                throw new TestBusErrorException(pa, isRead);
            });

            TestBusErrorException? ex = Assert.Throws<TestBusErrorException>(() => bus.WritePhysical(0xBEEF, space: 1, value: 0x42));

            Assert.That(ex!.Address, Is.EqualTo(0xBEEFu));
            Assert.That(ex.IsRead, Is.False);
        }

        [Test]
        public void PerSpacePolicy_OneSpaceThrows_OtherSpaceSilent()
        {
            SystemBus bus = new SystemBus();
            bus.ConfigureMemorySpaces("A", "B");
            // Space 0 silent (no handler).
            // Space 1 throws.
            bus.SetSpaceUnmappedAccessHandler(space: 1, (uint pa, int _, bool isRead) =>
            {
                throw new TestBusErrorException(pa, isRead);
            });

            // Space 0 unmapped read: returns default, no throw.
            byte value = bus.ReadPhysical(0x1000, space: 0);
            Assert.That(value, Is.EqualTo((byte)0xFF));

            // Space 1 unmapped read: throws.
            Assert.Throws<TestBusErrorException>(() => bus.ReadPhysical(0x1000, space: 1));
        }

        [Test]
        public void MappedAddress_HandlerNotInvoked()
        {
            SystemBus bus = new SystemBus();
            bus.ConfigureMemorySpaces("A", "B");
            byte[] ram = new byte[0x10000];
            ram[0x1234] = 0xA5;
            bus.InstallSpaceFastMemory(space: 0, 0x0000, 0xFFFF, ram, isReadOnly: false, "RAM");

            int callCount = 0;
            bus.SetSpaceUnmappedAccessHandler(space: 0, (uint _, int _, bool _) => callCount++);

            byte value = bus.ReadPhysical(0x1234, space: 0);

            Assert.That(value, Is.EqualTo((byte)0xA5), "Mapped reads bypass the unmapped-access handler entirely.");
            Assert.That(callCount, Is.EqualTo(0), "Handler MUST NOT be invoked for mapped addresses.");
        }

        [Test]
        public void SetHandler_BeforeConfigureMemorySpaces_Throws()
        {
            SystemBus bus = new SystemBus();
            Assert.Throws<InvalidOperationException>(() =>
                bus.SetSpaceUnmappedAccessHandler(0, (uint _, int _, bool _) => { }));
        }

        [Test]
        public void SetHandler_InvalidSpaceIndex_Throws()
        {
            SystemBus bus = new SystemBus();
            bus.ConfigureMemorySpaces("A", "B");
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                bus.SetSpaceUnmappedAccessHandler(5, (uint _, int _, bool _) => { }));
        }

        [Test]
        public void GetSpaceUnmappedDefaultByte_ReturnsConfiguredValue()
        {
            SystemBus bus = new SystemBus();
            bus.ConfigureMemorySpaces("A", "B", "C");
            bus.SetSpaceUnmappedAccessHandler(0, (uint _, int _, bool _) => { }, defaultByte: 0x00);
            bus.SetSpaceUnmappedAccessHandler(1, (uint _, int _, bool _) => { }, defaultByte: 0x55);
            // Space 2 left at default (0xFF).

            Assert.That(bus.GetSpaceUnmappedDefaultByte(0), Is.EqualTo((byte)0x00));
            Assert.That(bus.GetSpaceUnmappedDefaultByte(1), Is.EqualTo((byte)0x55));
            Assert.That(bus.GetSpaceUnmappedDefaultByte(2), Is.EqualTo((byte)0xFF));
        }

    }
}
