//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// SPARCstation LX as a host sees it: the catalogue entry, the PROM the host loads after
    /// building the machine, and the mouse.
    /// </summary>
    [TestFixture]
    public sealed class Sun4mLxMachineHostTests
    {
        // ba . ; nop - the CPU loops in place, so the scheduler can run.
        private static readonly uint[] SpinCode = { 0x1080_0000u, 0x0100_0000u };

        // SCC0 (keyboard and mouse) channel A data register: base 0x71000000, channel A data at +6.
        private const uint KeyboardData = 0x7100_0006u;

        // DMA2 Ethernet E_CSR (the PROM's address), the 89C105 system interrupt pending register,
        // and its ME bit (Figure 6-11).
        private const uint ECsr = 0x7840_0010u;
        private const uint SystemInterruptPending = 0x71E1_0000u;
        private const uint ModuleErrorBit = 1u << 30;

        // An SBus slot 0 address with no card.
        private const uint NothingThere = 0x3000_0000u;

        [Test]
        public void Machine_IsInTheCatalogue_WithASunMouseAndARequiredPromSlot()
        {
            MachineAttribute? machine = (MachineAttribute?)Attribute.GetCustomAttribute(typeof(Sun4mLxMachine), typeof(MachineAttribute));
            // The screen cards have ROM entries of their own beside the boot PROM's.
            MachineRomAttribute[] roms = (MachineRomAttribute[])Attribute.GetCustomAttributes(typeof(Sun4mLxMachine), typeof(MachineRomAttribute));
            MachineRomAttribute? rom = Array.Find(roms, r => r.Slot == "prom");

            Assert.That(machine, Is.Not.Null);
            Assert.That(machine!.Id, Is.EqualTo("sun4m-lx"));
            Assert.That(machine.Hidden, Is.False);
            Assert.That(machine.Mouse, Is.EqualTo(MouseType.SunMouseSystems));
            Assert.That(rom, Is.Not.Null);
            Assert.That(rom!.Required, Is.True);
            Assert.That(rom.Files, Does.Contain("lx.bin"));
        }

        [Test]
        public void ParameterlessMachine_HasNoPromUntilTheHostLoadsIt()
        {
            string root = Path.Combine(
                RetroCore.Abstractions.Paths.RetroCorePaths.ResolveUserDataRoot(), "Machines", "Sun4m");
            string promPath = Path.Combine(root, "ROMs", "lx.bin");
            if (!File.Exists(promPath))
            {
                Assert.Fail($"LX PROM not at {promPath}.");
            }
            byte[] image = File.ReadAllBytes(promPath);

            Sun4mLxMachine machine = new Sun4mLxMachine();
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            Assert.That(machine.IsRomLoaded, Is.False);
            Assert.That(bus.ReadPhysical32(0x7000_0000u, 0), Is.EqualTo(0xFFFF_FFFFu), "blank before loading");

            Assert.That(machine.TryLoadRomFromDirectory(root), Is.True);

            uint first = ((uint)image[0] << 24) | ((uint)image[1] << 16) | ((uint)image[2] << 8) | image[3];
            Assert.That(machine.IsRomLoaded, Is.True);
            Assert.That(bus.ReadPhysical32(0x7000_0000u, 0), Is.EqualTo(first));
        }

        [Test]
        public void TryLoadRomFromDirectory_WithNoPromThere_ReturnsFalse()
        {
            Sun4mLxMachine machine = new Sun4mLxMachine();

            Assert.That(machine.TryLoadRomFromDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))), Is.False);
            Assert.That(machine.IsRomLoaded, Is.False);
        }

        /// <summary>
        /// A move with the left button held is sent as one packet on the next 24 Hz tick:
        /// header 0x83 (0x80, left pressed = bit 2 clear, middle and right released).
        /// </summary>
        [Test]
        public void MovePointer_IsSentByTheScheduler_WithLeftButtonInTheHeader()
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(MakeProm(SpinCode));
            Assert.That(machine, Is.InstanceOf<IPointerInputMachine>());

            machine.MovePointer(5, 3, button1: true, button2: false);
            Assert.That(machine.Mouse.HasPendingState, Is.True);

            // 50 MHz / 24 Hz is about 2.1 million scheduler ticks per packet; give it more than one.
            for (int i = 0; i < 80 && machine.Mouse.HasPendingState; i++)
            {
                machine.Run(65536);
            }

            Assert.That(machine.Mouse.HasPendingState, Is.False, "the scheduler never ticked the mouse");
            Assert.That(machine.Mouse.LastButtonByte, Is.EqualTo((byte)0x83));

            // The middle button is bit 1 of the header. SunView moves windows with it.
            machine.MoveThreeButtonPointer(0, 0, button1: false, button2: false, button3: true);
            for (int i = 0; i < 80 && machine.Mouse.HasPendingState; i++) machine.Run(65536);
            Assert.That(machine.Mouse.LastButtonByte, Is.EqualTo((byte)0x85));
        }

        [Test]
        public void KeyboardResetCommand_IsAnsweredWithTheType4Reply()
        {
            // SPARC Keyboard Specification 3.2.2: 0xFF, 0x04, then IDLE 0x7F when no key is down.
            Sun4mLxMachine machine = new Sun4mLxMachine(MakeProm(SpinCode));
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            bus.WritePhysical(KeyboardData, 0, 0x01);

            Assert.That(bus.ReadPhysical(KeyboardData, 0), Is.EqualTo((byte)0xFF));
            Assert.That(bus.ReadPhysical(KeyboardData, 0), Is.EqualTo((byte)0x04));
            Assert.That(bus.ReadPhysical(KeyboardData, 0), Is.EqualTo((byte)0x7F));
        }

        [Test]
        public void KeyboardLayoutCommand_IsAnsweredWithTheUnitedStatesLayout()
        {
            // Spec 3.2.2 and 3.2.3: 0x0F gets 0xFE, then the layout switches; table 3 gives
            // 00000000 for United States.
            Sun4mLxMachine machine = new Sun4mLxMachine(MakeProm(SpinCode));
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            bus.WritePhysical(KeyboardData, 0, 0x0F);

            Assert.That(bus.ReadPhysical(KeyboardData, 0), Is.EqualTo((byte)0xFE));
            Assert.That(bus.ReadPhysical(KeyboardData, 0), Is.EqualTo((byte)0x00));
        }

        [Test]
        public void KeyboardLedCommand_TakesTheNextByteAsItsStatus_NotAsACommand()
        {
            // Status 0x01 (Num Lock) has the reset command's value: a keyboard that took it as a
            // command would answer 0xFF 0x04 0x7F before the layout reply.
            Sun4mLxMachine machine = new Sun4mLxMachine(MakeProm(SpinCode));
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            bus.WritePhysical(KeyboardData, 0, 0x0E);
            bus.WritePhysical(KeyboardData, 0, 0x01);
            bus.WritePhysical(KeyboardData, 0, 0x0F);

            Assert.That(machine.KeyboardLeds, Is.EqualTo((byte)0x01), "Num Lock");
            Assert.That(bus.ReadPhysical(KeyboardData, 0), Is.EqualTo((byte)0xFE));
        }

        [Test]
        public void KeyboardCommand_NotInTheSpecification_Throws()
        {
            Sun4mLxMachine machine = new Sun4mLxMachine(MakeProm(SpinCode));
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;

            Assert.Throws<NotSupportedException>(() => bus.WritePhysical(KeyboardData, 0, 0x05));
        }

        [Test]
        public void ByteStoreToECsr_FillsTheAfsrAsTheLxPromExpects_AndRaisesLevel15()
        {
            // The LX PROM's "DMA2 E_CSR Register Test" (0x70004334 to 0x70004428): a supervisor
            // byte store to E_CSR gets an error acknowledge (NCR89C100 page 3-11), E_CSR reads
            // A0000040 (E_SLAVE_ERR), the AFAR 0x78400010 and the AFSR 0x93820000 (Table 10.1).
            Sun4mLxMachine machine = new Sun4mLxMachine(MakeProm(SpinCode));
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            bus.WritePhysical32(ECsr, 0, 0);

            bus.WritePhysical(ECsr, 0, 0x80);

            Assert.That(bus.ReadPhysical32(ECsr, 0), Is.EqualTo(0xA000_0040u));
            Assert.That(bus.ReadPhysical32(SystemInterruptPending, 0) & ModuleErrorBit, Is.EqualTo(ModuleErrorBit), "level 15 module error");
            Assert.That(machine.Iommu.ReadRegister(0x1004u), Is.EqualTo(ECsr));
            Assert.That(machine.Iommu.ReadRegister(0x1000u), Is.EqualTo(0x9382_0000u));
            Assert.That(bus.ReadPhysical32(SystemInterruptPending, 0) & ModuleErrorBit, Is.EqualTo(0u), "the AFSR read clears it");
        }

        [Test]
        public void WordStoreToNothing_IsOneTimeoutOfAWord()
        {
            // Table 10.1: a write timeout sets TO and SIZE (000 = word), not one fault per byte.
            Sun4mLxMachine machine = new Sun4mLxMachine(MakeProm(SpinCode));
            SystemBus.SystemBus bus = (SystemBus.SystemBus)machine.Bus;
            Assert.That(bus.GetSpace(0)!.IsAddressMapped(NothingThere), Is.False, "precondition: nothing at the address");

            bus.WritePhysical32(NothingThere, 0, 0x1234_5678u);

            Assert.That(machine.Iommu.ReadRegister(0x1000u), Is.EqualTo((1u << 31) | (1u << 29) | (1u << 24) | (0x8u << 20) | (1u << 17)),
                "ERR, TO, size word, S (reset is supervisor), forced 1000, FAV; no ME");
        }

        private static byte[] MakeProm(uint[] words)
        {
            byte[] prom = new byte[256 * 1024];
            Array.Fill(prom, (byte)0xFF);
            for (int i = 0; i < words.Length; i++)
            {
                prom[4 * i] = (byte)(words[i] >> 24);
                prom[4 * i + 1] = (byte)(words[i] >> 16);
                prom[4 * i + 2] = (byte)(words[i] >> 8);
                prom[4 * i + 3] = (byte)words[i];
            }
            return prom;
        }
    }
}
