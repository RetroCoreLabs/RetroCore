//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// Validates the host-facing graphics + audio contract the EmulationEngine /
    /// AudioPump rely on to render the machine — the same surface Apple I exposes
    /// (IGraphicsMachine.Display + IDisplayChip; IAudioMachine.Mixer). These tests
    /// lock the metadata + interfaces against regression.
    /// </summary>
    [TestFixture]
    public class HostIntegrationTests
    {
        [Test]
        public void Machine_ImplementsHostInterfaces()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            Assert.That(m, Is.InstanceOf<IGraphicsMachine>());
            Assert.That(m, Is.InstanceOf<IAudioMachine>());
            Assert.That(m, Is.InstanceOf<IInputMachine>());
            Assert.That(m, Is.InstanceOf<IMatrixKeyboardMachine>());
        }

        [Test]
        public void Graphics_DisplayMetadata_IsConsistentAndDiscoverable()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            IGraphicsMachine gfx = m;
            IDisplayChip display = gfx.Display;

            Assert.That(display, Is.Not.Null);

            DisplayCapabilities caps = display.Capabilities;
            Assert.That(caps.Type, Is.EqualTo(DisplayType.Primary), "primary display so the host picks it");
            Assert.That(caps.IsActive, Is.True);
            Assert.That(caps.Width, Is.GreaterThan(0));
            Assert.That(caps.Height, Is.GreaterThan(0));

            // The [Machine] window metadata must match the display the host pulls.
            MachineAttribute? meta = m.GetDescription();
            Assert.That(meta, Is.Not.Null);
            Assert.That(meta!.ScreenWidth, Is.EqualTo(caps.Width), "[Machine].ScreenWidth must match the display");
            Assert.That(meta.ScreenHeight, Is.EqualTo(caps.Height), "[Machine].ScreenHeight must match the display");
        }

        [Test]
        public void Graphics_AfterRender_PresentsANewFrameOfTheRightSize()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            IDisplayChip display = ((IGraphicsMachine)m).Display;

            // Put a character on the MODE 7 screen and render a frame through the
            // composite output, as the run loop does each field (teletext-on first).
            m.VideoUla.WriteControl(0x02);   // bit 1 = teletext select (MODE 7)
            m.Bus.WriteMemory(0x7C00, (byte)'A');
            m.RenderVideoFrame();

            Assert.That(display.HasNewFrame, Is.True, "the engine only redraws when HasNewFrame is set");

            System.ReadOnlySpan<uint> fb = display.GetDisplayBufferSpan();
            Assert.That(fb.Length, Is.EqualTo(display.Capabilities.Width * display.Capabilities.Height),
                "framebuffer span length must match the advertised dimensions");

            bool anyLit = false;
            for (int i = 0; i < fb.Length; i++) if (fb[i] != 0xFF000000 && fb[i] != 0) { anyLit = true; break; }
            Assert.That(anyLit, Is.True, "rendered frame should contain visible pixels");
        }

        [Test]
        [Timeout(60_000)]
        public void Host_ParameterlessCtor_BootsAndRendersWithoutExplicitReset()
        {
            // Reproduces the host path: the generic runner / Avalonia host builds the
            // machine via Activator.CreateInstance (parameterless ctor) and then calls
            // Run() — it never calls Reset() itself. The ctor must therefore leave the
            // machine already booting, otherwise the host shows a black screen.
            BBCMicroMachine m = new BBCMicroMachine();
            if (m.HasMissingRequiredRoms) { Assert.Ignore("OS/BASIC ROMs absent"); return; }

            IDisplayChip display = ((IGraphicsMachine)m).Display;

            // Run ~50 fields WITHOUT an explicit Reset() — just like the host.
            bool sawFrame = false;
            for (int frame = 0; frame < 50; frame++)
            {
                m.Run(40_000);
                if (display.HasNewFrame) sawFrame = true;
            }
            Assert.That(sawFrame, Is.True, "a booting machine must present new frames to the host");

            System.ReadOnlySpan<uint> fb = display.GetDisplayBufferSpan();
            bool anyLit = false;
            for (int i = 0; i < fb.Length; i++) if (fb[i] != 0xFF000000 && fb[i] != 0) { anyLit = true; break; }
            Assert.That(anyLit, Is.True, "the boot banner must render to the framebuffer with no explicit Reset()");
        }

        [Test]
        public void Audio_PsgPushesToMixer_AndMixerRendersStereo()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            ISoundMixer mixer = ((IAudioMachine)m).Mixer;
            Assert.That(mixer, Is.Not.Null);

            // Program a loud audible tone directly on the PSG and clock it; this
            // pushes samples into the mixer (proving AddChip wired the chip).
            m.Sound.Write(0x80 | 0x0B);   // tone 0 period low nibble
            m.Sound.Write(0x1A);          // tone 0 period high → audible
            m.Sound.Write(0x90);          // tone 0 attenuation = 0 (loudest)
            for (int i = 0; i < 60_000; i++) m.Sound.Tick();

            float[] stereo = new float[512 * 2];
            mixer.Render(stereo, 0, 512);

            bool anyNonZero = false;
            for (int i = 0; i < stereo.Length; i++) if (stereo[i] != 0f) { anyNonZero = true; break; }
            Assert.That(anyNonZero, Is.True, "a programmed tone must produce non-silent mixer output");
        }

        [Test]
        public void Audio_MixerRender_IsSafeWithNoSound()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            ISoundMixer mixer = ((IAudioMachine)m).Mixer;
            float[] stereo = new float[256 * 2];
            // Must not throw and must fill the buffer (silence is acceptable here).
            Assert.DoesNotThrow(() => mixer.Render(stereo, 0, 256));
        }
    }
}
