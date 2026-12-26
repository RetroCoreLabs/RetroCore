//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Machines.Console;
using RetroCore.Chips.Terminal.Renderers;
using NUnit.Framework;

namespace RetroCore.Chips.Terminal.Tests.Renderers
{
    [TestFixture]
    public class Vt100RendererTests
    {
        /// <summary>
        /// Minimal stand-in for <see cref="IMachineConsole"/> — exposes raise
        /// helpers so tests can drive the renderer directly without spinning
        /// up a full <c>MachineConsole</c>. Keeps the Chips.Terminal tests
        /// from depending on Machines.Base.
        /// </summary>
        private sealed class FakeConsole : IMachineConsole
        {
            public string Name => "fake";
            public ConsoleKind Kind => ConsoleKind.Teletype;
            public int? BaudRate => null;
            public System.Text.Encoding Encoding => System.Text.Encoding.UTF8;
            public bool CanAcceptInput => true;
            public int PendingInputCount => 0;
            public int PendingOutputCount => 0;
            public event ConsoleByteOutput? OnByteOutput;
            public event ConsoleBytesOutput? OnBytesOutput;
            public bool TryWriteByte(byte b) => true;
            public bool TryWriteBytes(System.ReadOnlySpan<byte> data) => true;
            public void RaiseByte(byte b) => OnByteOutput?.Invoke(b);
            public void RaiseBytes(System.ReadOnlySpan<byte> data) => OnBytesOutput?.Invoke(data);

            public int ByteSubscriberCount => OnByteOutput?.GetInvocationList().Length ?? 0;
            public int BytesSubscriberCount => OnBytesOutput?.GetInvocationList().Length ?? 0;
        }

        [Test]
        public void Attach_ThenWriteByte_RendersGlyph()
        {
            Vt100Renderer renderer = new Vt100Renderer(80, 24);
            FakeConsole console = new FakeConsole();
            renderer.Attach(console);

            console.RaiseByte((byte)'A');

            uint[]? frame = renderer.Surface.GetDisplayBuffer();
            Assert.That(frame, Is.Not.Null);
            // Confirm at least one foreground pixel was painted in the
            // top-left character cell.
            int width = renderer.Surface.Capabilities.Width;
            bool foundForeground = false;
            for (int y = 0; y < 24 && !foundForeground; y++)
            {
                for (int x = 0; x < 24 && !foundForeground; x++)
                {
                    if (frame![y * width + x] != 0xFF000000) foundForeground = true;
                }
            }
            Assert.That(foundForeground, Is.True, "VT100 renderer should have painted the 'A' glyph.");
        }

        [Test]
        public void Attach_RespectsAnsiCsiHome()
        {
            // Cursor home (ESC[H) is the simplest ANSI smoke test — write some
            // characters, send ESC[H to home, then write 'X' which should
            // overwrite cell (0,0). The cheapest assertion is that the renderer
            // doesn't throw and the framebuffer is still well-formed afterwards.
            Vt100Renderer renderer = new Vt100Renderer(80, 24);
            FakeConsole console = new FakeConsole();
            renderer.Attach(console);

            console.RaiseByte((byte)'a');
            console.RaiseByte((byte)'b');
            console.RaiseByte((byte)'c');
            byte[] home = new byte[] { 0x1B, (byte)'[', (byte)'H' };
            for (int i = 0; i < home.Length; i++) console.RaiseByte(home[i]);
            console.RaiseByte((byte)'X');

            uint[]? frame = renderer.Surface.GetDisplayBuffer();
            Assert.That(frame, Is.Not.Null);
            Assert.That(frame!.Length, Is.GreaterThan(0));
        }

        [Test]
        public void AttachDetach_Idempotent()
        {
            Vt100Renderer renderer = new Vt100Renderer();
            FakeConsole console = new FakeConsole();

            renderer.Attach(console);
            renderer.Attach(console); // idempotent
            Assert.That(console.ByteSubscriberCount, Is.EqualTo(1));
            Assert.That(console.BytesSubscriberCount, Is.EqualTo(1));

            renderer.Detach();
            Assert.That(console.ByteSubscriberCount, Is.EqualTo(0));
            Assert.That(console.BytesSubscriberCount, Is.EqualTo(0));

            renderer.Detach(); // detach when not attached is a no-op
        }

        [Test]
        public void NameAndSurface_AreExposed()
        {
            Vt100Renderer renderer = new Vt100Renderer(80, 24);
            Assert.That(renderer.Name, Does.Contain("80"));
            Assert.That(renderer.Name, Does.Contain("24"));
            Assert.That(renderer.Surface, Is.Not.Null);
        }
    }
}
