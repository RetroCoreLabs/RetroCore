//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.MOS6502;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// Structural tests for the BBC Micro machine: construction + variant gating,
    /// bus/CPU wiring, ROM report, the graphics/audio capability surfaces, and that
    /// the run loop executes and renders without a real ROM present (the boot-to-
    /// banner test is separate and needs real ROM files).
    /// </summary>
    [TestFixture]
    public class BBCMicroMachineTests
    {
        [Test]
        public void Construct_Default_IsModelB_With32KbRam()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            Assert.That(m.Bus, Is.Not.Null);
            Assert.That(m.Cpu, Is.Not.Null);
            Assert.That(m.Cpu, Is.InstanceOf<CpuMOS6502>());
            Assert.That(m.Cpu, Is.SameAs(m.MOS6502));
            Assert.That(m.Config.Variant, Is.EqualTo(BBCMicroMachineVariant.ModelB));
            Assert.That(m.Config.RamSizeBytes, Is.EqualTo(32u * 1024));
        }

        [Test]
        public void Construct_ModelA_Has16KbRam()
        {
            BBCMicroMachine m = new BBCMicroMachine("a");
            Assert.That(m.Config.Variant, Is.EqualTo(BBCMicroMachineVariant.ModelA));
            Assert.That(m.Config.RamSizeBytes, Is.EqualTo(16u * 1024));
        }

        /// <summary>
        /// The 16 KB of a Model A answers again at $4000. OS 1.20 counts the memory by that: it clears
        /// it page by page, and stops when the write to $4001 comes out at $0001 (its code at $D9EE).
        /// </summary>
        [Test]
        public void ModelA_ItsRamAnswersAgainAt4000_TheModelBHas32Kb()
        {
            BBCMicroMachine a = new BBCMicroMachine("a");
            a.Bus.WriteMemory(0x4001, 0x5A);
            a.Bus.WriteMemory(0x3FFF, 0xA5);
            Assert.That(a.Bus.ReadMemory(0x0001), Is.EqualTo(0x5A));
            Assert.That(a.Bus.ReadMemory(0x7FFF), Is.EqualTo(0xA5));

            BBCMicroMachine b = new BBCMicroMachine("b");
            b.Bus.WriteMemory(0x4001, 0x5A);
            Assert.That(b.Bus.ReadMemory(0x0001), Is.Zero);
        }

        [Test]
        public void ModelA_HasNoUserPortVia_WhileModelBDoes()
        {
            // The Model A shipped without the user-port VIA; $FE60-$FE7F reads back open
            // bus (0xFF) and ignores writes. The Model B's user VIA responds (IFR = 0).
            BBCMicroMachine a = new BBCMicroMachine("a");
            Assert.That(a.Sheila.UserViaFitted, Is.False);
            Assert.That(a.Sheila.ReadByte(0xFE6D), Is.EqualTo(0xFF), "Model A: no user VIA → open bus");
            // Writes are dropped (still open bus).
            a.Sheila.WriteByte(0xFE62, 0x00);
            Assert.That(a.Sheila.ReadByte(0xFE62), Is.EqualTo(0xFF));

            BBCMicroMachine b = new BBCMicroMachine("b");
            Assert.That(b.Sheila.UserViaFitted, Is.True);
            Assert.That(b.Sheila.ReadByte(0xFE6D), Is.Not.EqualTo(0xFF), "Model B: user VIA responds (IFR)");
        }

        [TestCase("b+", BBCMicroMachineVariant.ModelBPlus64, 64u * 1024)]
        [TestCase("b+64", BBCMicroMachineVariant.ModelBPlus64, 64u * 1024)]
        [TestCase("b+128", BBCMicroMachineVariant.ModelBPlus128, 128u * 1024)]
        public void Construct_BPlusModels_AreSupported_WithBankedMemory(string configId, BBCMicroMachineVariant expected, uint ramBytes)
        {
            // Both B+ models are hardware-wired (shadow + private RAM paging via
            // BbcBPlusMemory; the 128K adds sideways RAM), so they report as supported
            // and expose their banked memory.
            BBCMicroMachine m = new BBCMicroMachine(configId);
            Assert.That(m.Config.Variant, Is.EqualTo(expected));
            Assert.That(m.Config.IsSupportedInV1, Is.True);
            Assert.That(m.BPlusMemory, Is.Not.Null, "B+ models must build the banked memory device");
            Assert.That(m.Config.RamSizeBytes, Is.EqualTo(ramBytes));
            Assert.That(m.Bus, Is.Not.Null);
            Assert.That(m.Cpu, Is.Not.Null);
        }

        [Test]
        public void Construct_BPlus128_HasFourSidewaysRamBanks_At_0_1_12_13()
        {
            // Acorn Application Note 030, page 3: the extra 64 KB is RAM with the ROM numbers C, D, 0 and 1.
            BbcModelBPlus128Machine m = new BbcModelBPlus128Machine();
            Assert.That(m.SidewaysRom.IsSlotRam(0), Is.True);
            Assert.That(m.SidewaysRom.IsSlotRam(1), Is.True);
            Assert.That(m.SidewaysRom.IsSlotRam(12), Is.True);
            Assert.That(m.SidewaysRom.IsSlotRam(13), Is.True);
            // The language ROM bank (15) is NOT RAM.
            Assert.That(m.SidewaysRom.IsSlotRam(15), Is.False);
        }

        [Test]
        public void CpuLevel_IsCmos65C02_OnlyForTheMaster()
        {
            // The Master 128 uses a CMOS 65C02 (it boots MOS 3.20, which relies on CMOS
            // opcodes like TRB/TSB/STZ); every other BBC is an NMOS 6502.
            Assert.That(new BBCMicroMachine("a").MOS6502.CpuLevel, Is.EqualTo(CpuLevel6502.NMOS));
            Assert.That(new BBCMicroMachine("b").MOS6502.CpuLevel, Is.EqualTo(CpuLevel6502.NMOS));
            Assert.That(new BbcModelBPlus64Machine().MOS6502.CpuLevel, Is.EqualTo(CpuLevel6502.NMOS));
            Assert.That(new BbcModelBPlus128Machine().MOS6502.CpuLevel, Is.EqualTo(CpuLevel6502.NMOS));
            Assert.That(new BbcMaster128Machine().MOS6502.CpuLevel, Is.EqualTo(CpuLevel6502.CMOS_65C02),
                "the Master 128 must run the CMOS 65C02");
        }

        [Test]
        public void Construct_Master128_IsSupported_WithMasterMemoryAndCmosRtc()
        {
            // The Master 128 is fully wired: CMOS 65C02 + Master memory map (shadow /
            // Hazel) + HD146818 CMOS/RTC. It boots the real MOS 3.20.
            BbcMaster128Machine m = new BbcMaster128Machine();
            Assert.That(m.Config.Variant, Is.EqualTo(BBCMicroMachineVariant.Master128));
            Assert.That(m.Config.IsSupportedInV1, Is.True);
            Assert.That(m.Config.RamSizeBytes, Is.EqualTo(128u * 1024));
            Assert.That(m.MasterMemory, Is.Not.Null, "Master must build its banked memory device");
            Assert.That(m.Rtc, Is.Not.Null, "Master must build its CMOS/RTC");
            Assert.That(m.BPlusMemory, Is.Null, "the Master uses MasterMemory, not the B+ banked memory");
            // Master sideways RAM banks 4-7 (Advanced Reference Manual, page 30).
            Assert.That(m.SidewaysRom.IsSlotRam(4), Is.True);
            Assert.That(m.SidewaysRom.IsSlotRam(7), Is.True);
        }

        [Test]
        public void Variants_AreDistinctCatalogueMachines_OverSharedFolder()
        {
            // The four subclasses each pin their own [Machine] id but share the
            // "BBCMicro" folder (ROMs / config / media). Model A is fully wired;
            // B+/Master are WIP best-effort.
            Assert.That(new BbcModelAMachine().Config.Variant, Is.EqualTo(BBCMicroMachineVariant.ModelA));
            Assert.That(new BbcModelBPlus64Machine().Config.Variant, Is.EqualTo(BBCMicroMachineVariant.ModelBPlus64));
            Assert.That(new BbcModelBPlus128Machine().Config.Variant, Is.EqualTo(BBCMicroMachineVariant.ModelBPlus128));
            Assert.That(new BbcMaster128Machine().Config.Variant, Is.EqualTo(BBCMicroMachineVariant.Master128));
        }

        [Test]
        public void RomReport_DeclaresOsBasicDfsAdfsAnfsNfsSlots()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            Assert.That(m.RomReport, Is.Not.Null);
            // os + basic + dfs + adfs + anfs (Master) + nfs (DNFS, Model B Econet).
            Assert.That(m.RomReport.Count, Is.EqualTo(6));
        }

        [Test]
        public void Display_IsTheCompositeVideoOutput_640x500()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            // The host pulls the composite output (MODE 7 + bitmap), not the bare
            // SAA5050 — a single stable display that routes between the two paths.
            Assert.That(m.Display, Is.SameAs(m.Video));
            Assert.That(m.Display, Is.Not.SameAs(m.Teletext));
            Assert.That(m.Display.Capabilities.Width, Is.EqualTo(640));
            Assert.That(m.Display.Capabilities.Height, Is.EqualTo(500));
        }

        [Test]
        public void Mixer_IsExposed()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            Assert.That(m.Mixer, Is.Not.Null);
        }

        [Test]
        public void Reset_ThenRun_ExecutesInstructionsWithoutThrowing()
        {
            // Even with no ROM resolved (zero-filled OS region), the CPU must run
            // the harness cleanly — this exercises Reset + the Run loop + chip ticks.
            BBCMicroMachine m = new BBCMicroMachine();
            m.Reset();
            long executed = m.Run(5000);
            Assert.That(executed, Is.EqualTo(5000));
            Assert.That(m.RunState, Is.EqualTo(MachineRunState.Stopped));
        }

        [Test]
        public void Teletext_RendersFromScreenRam_ViaTheCompositeOutput()
        {
            // Prove the MODE 7 path through the composite output: the ULA defaults to
            // teletext-off at power-on, so force teletext on, poke a character into the
            // MODE 7 screen RAM at $7C00, render a field, and the framebuffer lights up.
            BBCMicroMachine m = new BBCMicroMachine();
            m.VideoUla.WriteControl(0x02);          // bit 1 = teletext select
            m.Bus.WriteMemory(0x7C00, (byte)'A');

            m.RenderVideoFrame();

            uint[] fb = m.Display.GetDisplayBuffer()!;
            bool anyWhite = false;
            for (int i = 0; i < fb.Length; i++) if (fb[i] == 0xFFFFFFFF) { anyWhite = true; break; }
            Assert.That(anyWhite, Is.True, "a character in screen RAM should render visible pixels");
        }
    }
}
