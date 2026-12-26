//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Chips.Sinclair.Tests
{
    [TestFixture]
    public class UlaPortTests
    {
        private static Ula NewUla() => new Ula(UlaVariant.Ula48K);

        [Test]
        public void DecodesEvenPortsOnly()
        {
            Ula ula = NewUla();
            Assert.That(ula.IsMappedPort(0x00FE), Is.True, "even port = A0 low");
            Assert.That(ula.IsMappedPort(0xFEFE), Is.True);
            Assert.That(ula.IsMappedPort(0x001F), Is.False, "odd port = A0 high (Kempston)");
            Assert.That(ula.IsMappedPort(0xFFFD), Is.False, "odd port (AY select)");
        }

        [Test]
        public void Write_LatchesBorderColour()
        {
            Ula ula = NewUla();
            ula.WritePort(0x00FE, 0x05);   // border 5 (cyan), MIC/EAR low
            Assert.That(ula.BorderColour, Is.EqualTo(5));
        }

        [Test]
        public void Write_BeeperBits_FireEventOnChange()
        {
            Ula ula = NewUla();
            bool ear = false, mic = false;
            int fires = 0;
            ula.OnBeeperBitsChanged += (e, m) => { ear = e; mic = m; fires++; };

            ula.WritePort(0x00FE, 0x10);   // EAR (bit 4) high
            Assert.That(fires, Is.EqualTo(1));
            Assert.That(ear, Is.True);
            Assert.That(mic, Is.False);

            ula.WritePort(0x00FE, 0x18);   // EAR + MIC (bits 4,3) high
            Assert.That(fires, Is.EqualTo(2));
            Assert.That(mic, Is.True);

            ula.WritePort(0x00FE, 0x18);   // no change -> no fire
            Assert.That(fires, Is.EqualTo(2));
        }

        [Test]
        public void Read_ReturnsKeyboardColumnsForSelectedRow()
        {
            Ula ula = NewUla();
            // Stub: row select 0xFE (bit0 clear = row 0) -> 0x1B columns; else all up.
            ula.OnKeyboardScan = rowSelect => rowSelect == 0xFE ? (byte)0x1B : (byte)0x1F;

            byte row0 = ula.ReadPort(0xFEFE);
            Assert.That(row0 & 0x1F, Is.EqualTo(0x1B), "row 0 columns surface in bits 0-4");

            byte row1 = ula.ReadPort(0xFDFE);
            Assert.That(row1 & 0x1F, Is.EqualTo(0x1F), "other rows all keys up");
        }

        [Test]
        public void Peek_UsesNonAdvancingScanHandler_LiveUsesAdvancingHandler()
        {
            Ula ula = NewUla();
            int liveCalls = 0, peekCalls = 0;
            ula.OnKeyboardScan = _ => { liveCalls++; return 0x1F; };   // advances the paste queue
            ula.OnKeyboardPeek = _ => { peekCalls++; return 0x1F; };   // debug-safe, no advance

            ula.ReadPort(0xFEFE);
            Assert.That(liveCalls, Is.EqualTo(1), "live read uses the advancing scan");
            Assert.That(peekCalls, Is.EqualTo(0));

            ula.PeekPort(0xFEFE);
            Assert.That(peekCalls, Is.EqualTo(1), "peek uses the non-advancing scan");
            Assert.That(liveCalls, Is.EqualTo(1), "peek must NOT trigger the live (queue-advancing) scan");
        }

        [Test]
        public void Read_UnusedBitsAndEarIn()
        {
            Ula ula = NewUla();
            ula.OnKeyboardScan = _ => 0x1F;

            byte v = ula.ReadPort(0x00FE);
            Assert.That(v & 0x20, Is.EqualTo(0x20), "bit 5 unused = 1");
            Assert.That(v & 0x40, Is.EqualTo(0x00), "bit 6 EAR-in low by default");
            Assert.That(v & 0x80, Is.EqualTo(0x80), "bit 7 = 1");

            ula.SetEarInput(true);
            v = ula.ReadPort(0x00FE);
            Assert.That(v & 0x40, Is.EqualTo(0x40), "bit 6 reflects EAR-in");
        }
    }
}
