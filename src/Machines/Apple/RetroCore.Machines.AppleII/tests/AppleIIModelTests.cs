//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;
using RetroCore.CPU.MOS6502;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// Tests for the Apple II family model system — the per-model config table
    /// and the gating it drives (CPU, video model, soft-switch behaviour, and the
    /// uppercase/lowercase keyboard encoder).
    /// </summary>
    [TestFixture]
    public class AppleIIModelTests
    {
        // ── Config table ───────────────────────────────────────────────────────

        [Test]
        public void Config_AppleII_IsNmosUppercaseClassicVideo()
        {
            AppleIIModelConfig c = AppleIIModelConfigs.For(AppleIIModel.AppleII);
            Assert.That(c.Cpu, Is.EqualTo(CpuLevel6502.NMOS));
            Assert.That(c.Video, Is.EqualTo(AppleIIVideoModel.II));
            Assert.That(c.IIeMemoryManagement, Is.False);
            Assert.That(c.AllowLowercase, Is.False);
            Assert.That(c.HasAuxMemory, Is.False);
        }

        [Test]
        public void Config_EnhancedIIe_IsCmosLowercaseMouseText()
        {
            AppleIIModelConfig c = AppleIIModelConfigs.For(AppleIIModel.AppleIIeEnhanced);
            Assert.That(c.Cpu, Is.EqualTo(CpuLevel6502.CMOS_65C02));
            Assert.That(c.Video, Is.EqualTo(AppleIIVideoModel.IIeEnhanced));
            Assert.That(c.IIeMemoryManagement, Is.True);
            Assert.That(c.AllowLowercase, Is.True);
            Assert.That(c.HasAuxMemory, Is.True);
        }

        [Test]
        public void Config_JPlus_UsesJPlusVideoModel()
        {
            Assert.That(AppleIIModelConfigs.For(AppleIIModel.AppleIIJPlus).Video, Is.EqualTo(AppleIIVideoModel.JPlus));
        }

        [Test]
        public void TryParse_AcceptsAliases()
        {
            Assert.That(AppleIIModelConfigs.TryParse("ii+", out AppleIIModel a), Is.True);
            Assert.That(a, Is.EqualTo(AppleIIModel.AppleIIPlus));
            Assert.That(AppleIIModelConfigs.TryParse("Enhanced", out AppleIIModel b), Is.True);
            Assert.That(b, Is.EqualTo(AppleIIModel.AppleIIeEnhanced));
            Assert.That(AppleIIModelConfigs.TryParse("nonsense", out _), Is.False);
        }

        // ── Subclass wiring ─────────────────────────────────────────────────────

        [Test]
        public void Subclasses_PinTheirModelAndCpu()
        {
            Assert.That(new AppleIIOriginalMachine().Model, Is.EqualTo(AppleIIModel.AppleII));
            Assert.That(new AppleIIPlusMachine().Model, Is.EqualTo(AppleIIModel.AppleIIPlus));
            Assert.That(new AppleIIeMachine().Model, Is.EqualTo(AppleIIModel.AppleIIe));

            AppleIIeEnhancedMachine enhanced = new AppleIIeEnhancedMachine();
            Assert.That(enhanced.Model, Is.EqualTo(AppleIIModel.AppleIIeEnhanced));
            Assert.That(enhanced.MOS6502.CpuLevel, Is.EqualTo(CpuLevel6502.CMOS_65C02));

            Assert.That(new AppleIIPlusMachine().MOS6502.CpuLevel, Is.EqualTo(CpuLevel6502.NMOS));
        }

        [Test]
        public void Subclasses_SetDisplayVideoModel()
        {
            Assert.That(new AppleIIPlusMachine().Video.VideoModel, Is.EqualTo(AppleIIVideoModel.II));
            Assert.That(new AppleIIeMachine().Video.VideoModel, Is.EqualTo(AppleIIVideoModel.IIe));
            Assert.That(new AppleIIeEnhancedMachine().Video.VideoModel, Is.EqualTo(AppleIIVideoModel.IIeEnhanced));
            Assert.That(new AppleIIJPlusMachine().Video.VideoModel, Is.EqualTo(AppleIIVideoModel.JPlus));
        }

        // ── Keyboard encoder: uppercase ][ / ][+ vs lowercase //e ───────────────

        [Test]
        public void TextInput_Plus_FoldsLowercaseToUppercase()
        {
            AppleIIPlusMachine m = new AppleIIPlusMachine();
            ((IInputMachine)m).TextInput('a');
            Assert.That(m.Keyboard.KeyboardRegister & 0x7F, Is.EqualTo((byte)'A'));
        }

        [Test]
        public void TextInput_IIe_KeepsLowercase()
        {
            AppleIIeMachine m = new AppleIIeMachine();
            ((IInputMachine)m).TextInput('a');
            Assert.That(m.Keyboard.KeyboardRegister & 0x7F, Is.EqualTo((byte)'a'));
        }

        // ── Soft-switch gating: IIe MMU off for the ][ / ][+ ────────────────────

        [Test]
        public void SoftSwitch_80Col_GatedOff_OnPlus()
        {
            AppleIIPlusMachine m = new AppleIIPlusMachine();
            // $C00D = SET80COL on a IIe. On the ][+ the control pairs are inert.
            m.Bus.WriteMemory(0xC00D, 0x00);
            Assert.That(m.SoftSwitches.Col80, Is.False);
        }

        [Test]
        public void SoftSwitch_80Col_Live_OnIIe()
        {
            AppleIIeMachine m = new AppleIIeMachine();
            m.Bus.WriteMemory(0xC00D, 0x00);   // SET80COL
            Assert.That(m.SoftSwitches.Col80, Is.True);
        }

        [Test]
        public void CapsLock_Latch_FoldsIIeToUppercase()
        {
            AppleIIeMachine m = new AppleIIeMachine();
            IInputMachine input = m;

            input.TextInput('a');                       // Caps Lock off → lowercase
            Assert.That(m.Keyboard.KeyboardRegister & 0x7F, Is.EqualTo((byte)'a'));

            input.KeyDown(HostKey.CapsLock);            // latch Caps Lock on
            input.TextInput('a');                       // now folds to uppercase
            Assert.That(m.Keyboard.KeyboardRegister & 0x7F, Is.EqualTo((byte)'A'));

            input.KeyDown(HostKey.CapsLock);            // release → lowercase again
            input.TextInput('a');
            Assert.That(m.Keyboard.KeyboardRegister & 0x7F, Is.EqualTo((byte)'a'));
        }

        [Test]
        public void Numpad_Works_OnIIe_Ignored_OnPlus()
        {
            AppleIIeMachine iie = new AppleIIeMachine();
            iie.Keyboard.HostKeyDown(HostKey.NumPad5, shift: false);
            Assert.That(iie.Keyboard.KeyboardRegister & 0x7F, Is.EqualTo((byte)'5'));

            AppleIIPlusMachine plus = new AppleIIPlusMachine();
            plus.Keyboard.HostKeyDown(HostKey.NumPad5, shift: false);
            // ][+ has no numeric keypad — no character latched (strobe bit 7 clear).
            Assert.That(plus.Keyboard.KeyboardRegister & 0x80, Is.EqualTo(0));
        }

        [Test]
        public void Annunciator2_TogglesOnAllModels()
        {
            AppleIIJPlusMachine m = new AppleIIJPlusMachine();
            m.Bus.ReadMemory(0xC05D);   // AN2 on
            Assert.That(m.SoftSwitches.An2, Is.True);
            m.Bus.ReadMemory(0xC05C);   // AN2 off
            Assert.That(m.SoftSwitches.An2, Is.False);
        }
    }
}
