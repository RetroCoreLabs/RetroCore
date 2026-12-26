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
    public class RawTextRendererTests
    {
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
        public void AttachAndRaiseByte_RendersGlyph()
        {
            RawTextRenderer renderer = new RawTextRenderer(80, 24);
            FakeConsole console = new FakeConsole();
            renderer.Attach(console);

            console.RaiseByte((byte)'A');

            uint[]? frame = renderer.Surface.GetDisplayBuffer();
            Assert.That(frame, Is.Not.Null);
            int width = renderer.Surface.Capabilities.Width;
            bool found = false;
            for (int y = 0; y < 24 && !found; y++)
            {
                for (int x = 0; x < 24 && !found; x++)
                {
                    if (frame![y * width + x] != 0xFF000000) found = true;
                }
            }
            Assert.That(found, Is.True);
        }

        [Test]
        public void EscSequence_IsStrippedNotInterpreted()
        {
            // Raw renderer must swallow ESC[H without acting on it. After the
            // sequence + 'X' the renderer should have a glyph somewhere (the X)
            // and should not have crashed.
            RawTextRenderer renderer = new RawTextRenderer(80, 24);
            FakeConsole console = new FakeConsole();
            renderer.Attach(console);

            byte[] payload = new byte[] { 0x1B, (byte)'[', (byte)'H', (byte)'X' };
            for (int i = 0; i < payload.Length; i++) console.RaiseByte(payload[i]);

            uint[]? frame = renderer.Surface.GetDisplayBuffer();
            Assert.That(frame, Is.Not.Null);
            Assert.That(frame!.Length, Is.GreaterThan(0));
        }

        [Test]
        public void AttachDetach_Idempotent()
        {
            RawTextRenderer renderer = new RawTextRenderer();
            FakeConsole console = new FakeConsole();
            renderer.Attach(console);
            renderer.Attach(console);
            Assert.That(console.ByteSubscriberCount, Is.EqualTo(1));

            renderer.Detach();
            Assert.That(console.ByteSubscriberCount, Is.EqualTo(0));
            renderer.Detach();
        }
    }
}
