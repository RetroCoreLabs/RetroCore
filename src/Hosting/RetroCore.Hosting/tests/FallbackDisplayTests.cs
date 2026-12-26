//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using NUnit.Framework;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// A machine with no framebuffer of its own must still put something on screen.
    ///
    /// <para><b>The defect these tests exist for:</b> the frame publisher used only
    /// <c>(machine as IGraphicsMachine)?.Display</c>. For a serial-only machine — ACCP, CP/M,
    /// ND-100 — that is <see langword="null"/>, so nothing was ever published into the frame
    /// exchange and the host window stayed black with no explanation. The host now supplies the
    /// console renderer's surface as a stand-in, and
    /// <see cref="EmulationEngine.ActiveDisplay"/> is what actually gets blitted.</para>
    /// </summary>
    [TestFixture]
    public sealed class FallbackDisplayTests
    {
        /// <summary>Minimal display chip — enough to be selected and published.</summary>
        private sealed class FakeDisplay : IDisplayChip
        {
            private readonly uint[] _buffer;
            private readonly DisplayCapabilities _caps;

            public FakeDisplay(int width, int height)
            {
                _caps = new DisplayCapabilities { Width = width, Height = height, IsActive = true };
                _buffer = new uint[width * height];
            }

            public string Name => "fake-display";
            public string ChipType => "FakeDisplay";
            public bool IsEnabled { get => true; set { } }
            public DisplayCapabilities Capabilities => _caps;
            public bool HasNewFrame => true;
            public uint[]? GetDisplayBuffer() => _buffer;
            public DisplayStatistics GetDisplayStatistics() => default;
            public void SetActive(bool active) { }
            public void Reset() { }
        }

        [Test]
        public void ActiveDisplay_IsNull_WhenNeitherMachineNorFallbackProvidesOne()
        {
            EmulationEngine engine = new EmulationEngine();

            Assert.That(engine.ActiveDisplay, Is.Null,
                "Nothing attached and no stand-in — there is genuinely nothing to blit.");
        }

        [Test]
        public void ActiveDisplay_UsesTheFallback_WhenTheMachineHasNoFramebuffer()
        {
            EmulationEngine engine = new EmulationEngine();
            FakeDisplay standIn = new FakeDisplay(640, 350);

            engine.SetFallbackDisplay(standIn);

            Assert.That(engine.ActiveDisplay, Is.SameAs(standIn),
                "A serial-only machine must fall back to the host-supplied console surface.");
        }

        [Test]
        public void ClearingTheFallback_LeavesNothingToBlit()
        {
            EmulationEngine engine = new EmulationEngine();
            engine.SetFallbackDisplay(new FakeDisplay(640, 350));
            Assert.That(engine.ActiveDisplay, Is.Not.Null);

            engine.SetFallbackDisplay(null);

            Assert.That(engine.ActiveDisplay, Is.Null,
                "Detaching must stop the host blitting a stale console surface.");
        }
    }
}
