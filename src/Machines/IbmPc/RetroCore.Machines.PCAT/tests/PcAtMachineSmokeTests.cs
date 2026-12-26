//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Storage;
using RetroCore.CPU.Intelx86;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Smoke tests for the IBM PC/AT-class machines (<see cref="PcAt286Machine"/> and
    /// <see cref="PcAt386Machine"/>). These assert each machine constructs, resets,
    /// and runs a large instruction budget without throwing — NOT that it completes a
    /// BIOS POST (boot bring-up needs the AT BIOS + the not-yet-ported 8042 keyboard
    /// controller and MC146818 RTC). The machines are exercised without a BIOS so CI
    /// without a ROM still passes.
    /// </summary>
    [TestFixture]
    public class PcAtMachineSmokeTests
    {
        /// <summary>The 286 variant constructs with bus + CPU + the AT chip set wired.</summary>
        [Test]
        public void Construct_286_WiresBusCpuAndChips()
        {
            PcAt286Machine machine = new PcAt286Machine();

            Assert.That(machine, Is.Not.Null);
            Assert.That(machine.Bus, Is.Not.Null);
            Assert.That(machine.Cpu, Is.Not.Null);
            Assert.That(machine.Cpu80x86, Is.SameAs(machine.Cpu));
            Assert.That(machine.Cpu80x86.Level, Is.EqualTo(CpuLevel.Intel80286));

            // The AT topology is wired: dual cascaded PIC + PIT + video + FDC + speaker.
            Assert.That(machine.MasterPic, Is.Not.Null);
            Assert.That(machine.SlavePic, Is.Not.Null);
            Assert.That(machine.MasterPic.IsMaster, Is.True);
            Assert.That(machine.SlavePic.IsMaster, Is.False);
            Assert.That(machine.Pit, Is.Not.Null);
            Assert.That(machine.Video, Is.Not.Null);
            Assert.That(machine.Fdc, Is.Not.Null);
            Assert.That(machine.Speaker, Is.Not.Null);
            Assert.That(machine.PostPort, Is.Not.Null);

            // Capability interfaces are implemented.
            Assert.That(machine, Is.InstanceOf<IGraphicsMachine>());
            Assert.That(machine, Is.InstanceOf<IInputMachine>());
            Assert.That(machine, Is.InstanceOf<IAudioMachine>());
            Assert.That(machine, Is.InstanceOf<IConfigurableMachine>());

            IGraphicsMachine graphics = machine;
            Assert.That(graphics.Display, Is.SameAs(machine.Video));
            IAudioMachine audio = machine;
            Assert.That(audio.Mixer, Is.Not.Null);

            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Stopped));
        }

        /// <summary>
        /// DMA2 (16-bit) resolves the AT channel-4-7 page registers, not DMA1's. The I8237A
        /// reports its internal 0-3 channel index, and the machine wiring adds 4 so DMA2
        /// internal channel 1 → AT channel 5 → page port 0x8B (the scrambled AT mapping),
        /// with the 16-bit physical address being (page bits 17-23) | (offset doubled).
        /// </summary>
        [Test]
        public void Dma2_16bit_uses_AT_channel_page_registers_and_doubles_offset()
        {
            PcAt286Machine machine = new PcAt286Machine();
            machine.Reset();

            // Seed AT channel 5/6/7 page latches (ports 0x8B/0x89/0x8A) and a decoy at DMA1
            // ch1 (0x83) that the buggy "internal channel without +4" path would wrongly pick.
            machine.Bus.WriteIO(0x83, 0x99);   // DMA1 ch1 — must NOT be selected
            machine.Bus.WriteIO(0x8B, 0x12);   // AT ch5 page
            machine.Bus.WriteIO(0x89, 0x34);   // AT ch6 page
            machine.Bus.WriteIO(0x8A, 0x56);   // AT ch7 page

            // GetDmaPhysicalAddress takes the AT channel number (the wiring passes ActiveChannel+4).
            // 16-bit: ((page << 16) & 0xFE0000) | (offset << 1).
            Assert.That(machine.GetDmaPhysicalAddress(5, 0x0100, word: true),
                Is.EqualTo(((0x12u << 16) & 0xFE0000u) | (0x0100u << 1)), "ch5 → page 0x8B");
            Assert.That(machine.GetDmaPhysicalAddress(6, 0x0001, word: true),
                Is.EqualTo(((0x34u << 16) & 0xFE0000u) | (0x0001u << 1)), "ch6 → page 0x89");
            Assert.That(machine.GetDmaPhysicalAddress(7, 0x7FFF, word: true),
                Is.EqualTo(((0x56u << 16) & 0xFE0000u) | (0x7FFFu << 1)), "ch7 → page 0x8A");
        }

        /// <summary>The 386 variant constructs at the 80386 silicon level.</summary>
        [Test]
        public void Construct_386_UsesIntel80386()
        {
            PcAt386Machine machine = new PcAt386Machine();

            Assert.That(machine.Cpu80x86.Level, Is.EqualTo(CpuLevel.Intel80386));
            Assert.That(machine.MasterPic, Is.Not.Null);
            Assert.That(machine.SlavePic, Is.Not.Null);
        }

        /// <summary>
        /// The 486 variant constructs at the 80486 silicon level — the level that has CPUID,
        /// which the Bochs rombios needs (a 386 has no CPUID and must not fake one).
        /// Since 2026-12-26 that level is the later 486 DX (<see cref="CpuLevel.Intel80486DX"/>);
        /// <see cref="CpuLevel.Intel80486"/> is the early 486, which has no CPUID.
        /// </summary>
        [Test]
        public void Construct_486_UsesTheLater486DxThatHasCpuid()
        {
            PcAt486Machine machine = new PcAt486Machine();

            Assert.That(machine.Cpu80x86.Level, Is.EqualTo(CpuLevel.Intel80486DX));
            Assert.That(machine.MasterPic, Is.Not.Null);
            Assert.That(machine.SlavePic, Is.Not.Null);
        }

        /// <summary>
        /// Construction reaches the x86 reset vector. Real x86 silicon resets to
        /// CS = 0xFFFF, IP = 0x0000 (linear 0xFFFF0), where the BIOS places its jump.
        /// </summary>
        [Test]
        public void Reset_286_LeavesCpuAtX86ResetVector()
        {
            PcAt286Machine machine = new PcAt286Machine();
            machine.Reset();

            Assert.That(machine.Cpu80x86.Registers.State.CS, Is.EqualTo((ushort)0xFFFF));
            Assert.That(machine.Cpu80x86.Registers.State.IP, Is.EqualTo((ushort)0x0000));
            Assert.That(machine.Cpu80x86.LinearPC, Is.EqualTo(0xFFFF0u));
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Stopped));
        }

        /// <summary>The floppy storage slot is declared so the host can mount images.</summary>
        [Test]
        public void GetStorageSlots_286_ExposesFloppySlot()
        {
            PcAt286Machine machine = new PcAt286Machine();

            IReadOnlyList<StorageSlotDescriptor> slots = machine.GetStorageSlots();
            Assert.That(slots, Is.Not.Null);
            Assert.That(slots.Count, Is.GreaterThanOrEqualTo(1));

            bool foundFloppy = false;
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].SlotId == "floppy")
                {
                    foundFloppy = true;
                    break;
                }
            }
            Assert.That(foundFloppy, Is.True, "expected a 'floppy' storage slot");
        }

        /// <summary>
        /// Host keystrokes are injected into the 8042 controller and surface FIFO at the
        /// data port (0x60) with the status OBF bit set, exactly as the BIOS reads them.
        /// </summary>
        [Test]
        public void Keyboard_286_InjectsScanCodesThroughThe8042()
        {
            PcAt286Machine machine = new PcAt286Machine();
            PcAtKeyboardLine.SetCommandByteAsTheAtBios(machine);
            IInputMachine input = machine;

            input.KeyDown(HostKey.A);   // make code 0x1E
            input.KeyUp(HostKey.A);     // break code 0x9E

            // Status port 0x64 bit 0 = OBF (a byte is waiting at 0x60). Each byte crosses the
            // keyboard line first, the next one only after the read (PcAtKeyboardLine).
            Assert.That(PcAtKeyboardLine.WaitForByte(machine), Is.True, "the make code crosses the keyboard line");
            Assert.That(machine.Bus.ReadIO(0x64) & 0x01, Is.EqualTo(0x01), "OBF should be set after a keypress");
            Assert.That(machine.Bus.ReadIO(0x60), Is.EqualTo((byte)0x1E), "first read returns the make code");
            Assert.That(PcAtKeyboardLine.WaitForByte(machine), Is.True, "the break code crosses the keyboard line");
            Assert.That(machine.Bus.ReadIO(0x60), Is.EqualTo((byte)0x9E), "second read returns the break code");
        }

        /// <summary>
        /// The 286 runs ~2,000,000 instructions without throwing and the CPU makes
        /// forward progress. Without a BIOS it does NOT POST — that is expected.
        /// </summary>
        [Test]
        public void Run_286_TwoMillionInstructions_DoesNotThrowAndAdvances()
        {
            PcAt286Machine machine = new PcAt286Machine();
            machine.Reset();

            long before = machine.Cpu80x86.Registers.State.TotalInstructionsExecuted;

            long executed = 0;
            Assert.DoesNotThrow(() => executed = machine.Run(2_000_000));

            long after = machine.Cpu80x86.Registers.State.TotalInstructionsExecuted;

            Assert.That(executed, Is.GreaterThan(0), "expected at least one instruction to retire");
            Assert.That(after, Is.GreaterThan(before), "CPU instruction counter must advance");
        }

        /// <summary>The IDE hard-disk storage slot ("hdd") is declared alongside the floppy.</summary>
        [Test]
        public void GetStorageSlots_286_ExposesHddSlot()
        {
            PcAt286Machine machine = new PcAt286Machine();

            IReadOnlyList<StorageSlotDescriptor> slots = machine.GetStorageSlots();

            bool foundHdd = false;
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].SlotId == "hdd")
                {
                    foundHdd = true;
                    break;
                }
            }
            Assert.That(foundHdd, Is.True, "expected an 'hdd' storage slot");
        }

        /// <summary>
        /// REGRESSION: a hard disk can be RE-MOUNTED (change image / toggle read-only) through
        /// the same <see cref="IStorageMountable.MountFile(string, int, string, bool)"/> path the Storage window uses.
        /// The first mount registers the "pcat-ide0" controller; the fix drops that registration
        /// before re-adding it, so the second mount no longer fails on a duplicate controller id
        /// (the bug that made the UI hard-disk mount silently fail while the floppy worked).
        /// </summary>
        [Test]
        public void MountFile_hdd_286_can_be_remounted_and_ejected()
        {
            PcAt286Machine machine = new PcAt286Machine();
            IStorageMountable storage = machine;

            // Two distinct 512-byte seed files; MountHardDiskFile extends each to the AT type size.
            string pathA = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pcat-hdd-a-" + System.Guid.NewGuid().ToString("N") + ".img");
            string pathB = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pcat-hdd-b-" + System.Guid.NewGuid().ToString("N") + ".img");
            System.IO.File.WriteAllBytes(pathA, new byte[512]);
            System.IO.File.WriteAllBytes(pathB, new byte[512]);
            try
            {
                // First mount of C: (master) — registers pcat-ide0.
                Assert.That(storage.MountFile("hdd", 0, pathA, readOnly: false), Is.True, "first hdd mount should succeed");
                Assert.That(storage.IsMounted("hdd", 0), Is.True, "C: should report mounted after the first mount");

                // Re-mount a DIFFERENT image into the same slot — this is the regression: before the
                // RemoveController fix, AddController('pcat-ide0') returned false and this failed.
                Assert.That(storage.MountFile("hdd", 0, pathB, readOnly: false), Is.True, "re-mount of the hdd slot should succeed");
                Assert.That(storage.IsMounted("hdd", 0), Is.True, "C: should still be mounted after the re-mount");

                // Eject frees the controller + ATA slot; IsMounted flips false.
                Assert.That(storage.Unmount("hdd", 0), Is.True, "eject should succeed");
                Assert.That(storage.IsMounted("hdd", 0), Is.False, "C: should be empty after eject");

                // And a fresh mount after ejecting works too (controller id was released).
                Assert.That(storage.MountFile("hdd", 0, pathA, readOnly: false), Is.True, "mount after eject should succeed");
                Assert.That(storage.IsMounted("hdd", 0), Is.True, "C: should be mounted again");
            }
            finally
            {
                try { System.IO.File.Delete(pathA); } catch { }
                try { System.IO.File.Delete(pathB); } catch { }
            }
        }
    }
}
