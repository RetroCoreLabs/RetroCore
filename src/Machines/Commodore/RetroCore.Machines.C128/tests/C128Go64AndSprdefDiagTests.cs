//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text;

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// Diagnostics for two reported C128 faults: GO64 leaves a dead C64, and SPRDEF
    /// draws a garbled screen.
    /// </summary>
    /// <remarks>
    /// These REPORT rather than assert, because the first job is to find out what the
    /// machine actually does. Both reports came with a guess attached — "assuming it is
    /// hanging" and "I assume it is memory or MMU" — and a guess is what these are here
    /// to test, not to start from.
    ///
    /// The distinction that matters for GO64 is whether the CPU is MOVING. A hung CPU and
    /// a running one that ignores the keyboard look identical on screen, and they have
    /// completely different causes: the first is the processor, the second is the interrupt
    /// or the keyboard scan.
    ///
    /// Note the existing GO64 tests call EnterC64Mode() directly. The user typed GO64 at
    /// the BASIC prompt, which is a DIFFERENT path — BASIC's own routine, including its
    /// "ARE YOU SURE?" prompt — so a green suite says nothing about it.
    /// </remarks>
    [TestFixture]
    [Category("Diagnostic")]
    [Explicit("Reports machine state for the GO64 and SPRDEF bug reports; run by name.")]
    public class C128Go64AndSprdefDiagTests
    {
        private const int NativeScreenBase = 0x0400;
        private const int C64ScreenBase = 0x0400;

        /// <summary>Type a line into the editor and let the 60 Hz scan consume it.</summary>
        /// <param name="c128">The machine.</param>
        /// <param name="text">Characters to queue.</param>
        private static void TypeLine(C128Machine c128, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                ((IMatrixKeyboardMachine)c128).QueueChar(text[i]);
            }

            for (int i = 0; i < 600 && c128.Keyboard.QueuedCount > 0; i++)
            {
                c128.Run(8_000);
            }

            for (int i = 0; i < 40; i++)
            {
                c128.Run(20_000);
            }
        }

        /// <summary>Render 25x40 of screen RAM as readable text.</summary>
        /// <param name="c128">The machine.</param>
        /// <param name="screenBase">Screen RAM base address.</param>
        /// <returns>The rendered screen.</returns>
        private static string DumpScreen(C128Machine c128, int screenBase)
        {
            StringBuilder sb = new StringBuilder();
            for (int row = 0; row < 25; row++)
            {
                for (int col = 0; col < 40; col++)
                {
                    byte code = c128.Peek((uint)(screenBase + (row * 40) + col));
                    // Screen codes: 0x01-0x1A are A-Z, 0x30-0x39 digits, 0x20 space.
                    char ch;
                    if (code >= 0x01 && code <= 0x1A) ch = (char)('A' + code - 1);
                    else if (code >= 0x30 && code <= 0x39) ch = (char)('0' + code - 0x30);
                    else if (code == 0x20 || code == 0x00) ch = ' ';
                    else ch = '.';
                    sb.Append(ch);
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }

        [Test]
        public void Report_Go64_TypedAtTheBasicPrompt()
        {
            C128Machine? c128 = C128TestSupport.BuildBootMachine();
            if (c128 == null) { Assert.Ignore("C128 ROMs not present"); return; }

            c128.Reset();
            for (int i = 0; i < 200; i++) c128.Run(20_000);

            TestContext.Out.WriteLine("mode after boot: " + c128.Mode);

            // The user's exact path: GO64 typed at the prompt, then Y to "ARE YOU SURE?".
            TypeLine(c128, "GO64\r");
            TestContext.Out.WriteLine("mode after GO64: " + c128.Mode);
            TypeLine(c128, "Y\r");
            TestContext.Out.WriteLine("mode after Y:    " + c128.Mode);

            // Is the CPU MOVING? Sample the PC across separate runs. A stuck PC (or a tiny
            // repeating window) means hung; a wide spread means running but not listening.
            System.Collections.Generic.List<uint> pcs = new System.Collections.Generic.List<uint>();
            for (int i = 0; i < 12; i++)
            {
                c128.Run(5_000);
                pcs.Add(c128.Cpu.Registers.PC);
            }

            uint min = uint.MaxValue, max = 0;
            StringBuilder pcList = new StringBuilder();
            for (int i = 0; i < pcs.Count; i++)
            {
                if (pcs[i] < min) min = pcs[i];
                if (pcs[i] > max) max = pcs[i];
                pcList.Append("$" + pcs[i].ToString("X4") + " ");
            }

            TestContext.Out.WriteLine("PC samples: " + pcList.ToString());
            TestContext.Out.WriteLine("PC range:   $" + min.ToString("X4") + "..$" + max.ToString("X4")
                + (max - min < 0x40 ? "   <-- TIGHT LOOP: the CPU is spinning" : "   <-- CPU is ranging widely"));

            // The blinking cursor and the keyboard scan both live in the 60 Hz IRQ, so if
            // that is not arriving neither works while the CPU still looks busy.
            TestContext.Out.WriteLine("CIA1 IRQ enabled bits: $" + c128.Cia1.PeekByte(0x0D).ToString("X2"));

            // The jiffy clock at $A0-$A2 is incremented BY the 60 Hz IRQ handler. If it advances,
            // the interrupt is genuinely being delivered and serviced — which no amount of
            // looking at the screen can tell you.
            uint jiffy0 = (uint)((c128.Peek(0xA0) << 16) | (c128.Peek(0xA1) << 8) | c128.Peek(0xA2));
            for (int i = 0; i < 40; i++) c128.Run(20_000);
            uint jiffy1 = (uint)((c128.Peek(0xA0) << 16) | (c128.Peek(0xA1) << 8) | c128.Peek(0xA2));
            TestContext.Out.WriteLine("jiffy clock: " + jiffy0 + " -> " + jiffy1
                + (jiffy1 != jiffy0 ? "   <-- IRQ IS being serviced" : "   <-- FROZEN: no IRQ"));

            // And the actual user complaint: does a keypress reach the screen?
            TypeLine(c128, "PRINT");
            byte[] print = { 0x10, 0x12, 0x09, 0x0E, 0x14 };   // P R I N T in screen codes
            bool echoed = C128TestSupport.ScreenContains(c128, C64ScreenBase, print);
            TestContext.Out.WriteLine("typed PRINT echoed on the C64 screen: " + echoed);

            TestContext.Out.WriteLine("--- C64 screen ---");
            TestContext.Out.WriteLine(DumpScreen(c128, C64ScreenBase));

            Assert.Pass("Reported.");
        }

        [Test]
        public void Report_Sprdef_ScreenAndVideoState()
        {
            C128Machine? c128 = C128TestSupport.BuildBootMachine();
            if (c128 == null) { Assert.Ignore("C128 ROMs not present"); return; }

            c128.Reset();
            for (int i = 0; i < 200; i++) c128.Run(20_000);

            TestContext.Out.WriteLine("--- screen BEFORE sprdef ---");
            TestContext.Out.WriteLine(DumpScreen(c128, NativeScreenBase));

            // Where is the VIC looking BEFORE the command? The dump above reads $0400 out of
            // memory directly and never asks the VIC, so on its own it cannot tell a healthy
            // screen from a screen the chip is simply not showing. Without this there is no way
            // to know whether SPRDEF moved the pointer or whether it was wrong all along - and
            // those are different bugs with different fixes.
            TestContext.Out.WriteLine("BEFORE: VIC $D018 = $" + c128.Peek(0xD018).ToString("X2")
                + "   CIA2 PA = $" + c128.Peek(0xDD00).ToString("X2")
                + "   $D011 = $" + c128.Peek(0xD011).ToString("X2"));

            TypeLine(c128, "SPRDEF\r");
            for (int i = 0; i < 120; i++) c128.Run(20_000);

            TestContext.Out.WriteLine("--- screen AFTER sprdef ---");
            TestContext.Out.WriteLine(DumpScreen(c128, NativeScreenBase));

            // The user's hypothesis is memory/MMU. Print the state that would prove or
            // disprove it rather than assuming it: the MMU's own configuration registers
            // decide which bank the VIC and the CPU see.
            // Where is the VIC actually LOOKING? A sprite editor that draws into a screen the
            // VIC is not showing produces exactly the reported "totally messed up screen":
            // the chip renders whatever memory it IS pointed at.
            //  - $D018 bits 7-4 = screen base (x 0x0400), bits 3-1 = char base (x 0x0800).
            //  - CIA2 port A bits 0-1 select the 16 KB VIC bank (inverted).
            byte d018 = c128.Peek(0xD018);
            byte cia2pa = c128.Peek(0xDD00);
            int bank = (~cia2pa) & 0x03;
            int screenBase = (bank * 0x4000) + (((d018 >> 4) & 0x0F) * 0x0400);
            int charBase = (bank * 0x4000) + (((d018 >> 1) & 0x07) * 0x0800);
            TestContext.Out.WriteLine("VIC $D018 = $" + d018.ToString("X2")
                + "   CIA2 PA = $" + cia2pa.ToString("X2") + "  (VIC bank " + bank + ")");
            TestContext.Out.WriteLine("VIC screen base = $" + screenBase.ToString("X4")
                + "   char base = $" + charBase.ToString("X4")
                + (screenBase == 0x0400 ? "   (the page this test dumps)" : "   <-- NOT $0400: the editor may be drawing elsewhere"));
            TestContext.Out.WriteLine("VIC $D011 = $" + c128.Peek(0xD011).ToString("X2")
                + "   $D016 = $" + c128.Peek(0xD016).ToString("X2")
                + "   sprites enabled $D015 = $" + c128.Peek(0xD015).ToString("X2"));

            // $D011 bit 5 is BMM - bitmap mode. It matters more than anything else printed here,
            // because in bitmap mode the "screen base" holds COLOUR nibbles rather than
            // characters and the picture itself lives at the bitmap base. Dumping that page as
            // text, which this diagnostic used to do, shows nonsense whatever the machine is
            // doing and reads like a fault that is not there.
            bool bitmapMode = (c128.Peek(0xD011) & 0x20) != 0;
            TestContext.Out.WriteLine("bitmap mode (D011 bit5 BMM) = " + bitmapMode.ToString());

            if (bitmapMode)
            {
                // In bitmap mode $D018 bit 3 alone selects the bitmap: 0 = bank+$0000,
                // 1 = bank+$2000. The char-base arithmetic above does not apply.
                int bitmapBase = (bank * 0x4000) + (((d018 >> 3) & 0x01) * 0x2000);
                int nonZero = 0;
                for (int i = 0; i < 8000; i++)
                {
                    if (c128.Peek((ushort)(bitmapBase + i)) != 0) nonZero++;
                }

                TestContext.Out.WriteLine("bitmap base = $" + bitmapBase.ToString("X4")
                    + "   non-zero bytes of 8000 = " + nonZero);

                // Colour matrix, as nibble pairs - a blank editor screen and a drawn one differ
                // here even when the bitmap itself is empty.
                int nonZeroColour = 0;
                for (int i = 0; i < 1000; i++)
                {
                    if (c128.Peek((ushort)(screenBase + i)) != 0) nonZeroColour++;
                }

                TestContext.Out.WriteLine("colour matrix $" + screenBase.ToString("X4")
                    + " non-zero cells of 1000 = " + nonZeroColour);

                // LOOK AT THE PICTURE. Counting set bytes says something is drawn; it cannot
                // tell a sprite-editor grid from garbage, and that is the whole question here.
                // One character per 8x8 cell, shaded by how many of its 64 bits are set, so a
                // 320x200 bitmap fits in 40x25 and can simply be read.
                StringBuilder art = new StringBuilder();
                for (int cellRow = 0; cellRow < 25; cellRow++)
                {
                    for (int cellCol = 0; cellCol < 40; cellCol++)
                    {
                        // Bitmap layout is cell-linear: each 8x8 cell is 8 consecutive bytes,
                        // cells run left to right then down - the same order as text screen RAM.
                        int cell = (cellRow * 40) + cellCol;
                        int bits = 0;
                        for (int b = 0; b < 8; b++)
                        {
                            byte row = c128.Peek((ushort)(bitmapBase + (cell * 8) + b));
                            for (int bit = 0; bit < 8; bit++)
                            {
                                if ((row & (1 << bit)) != 0) bits++;
                            }
                        }

                        char shade;
                        if (bits == 0) shade = ' ';
                        else if (bits < 16) shade = '.';
                        else if (bits < 40) shade = '+';
                        else if (bits < 64) shade = '#';
                        else shade = '@';
                        art.Append(shade);
                    }

                    art.Append('\n');
                }

                TestContext.Out.WriteLine("--- bitmap at $" + bitmapBase.ToString("X4")
                    + ", one char per 8x8 cell ---");
                TestContext.Out.WriteLine(art.ToString());
            }
            else
            {
                TestContext.Out.WriteLine("--- screen at the VIC's actual base ---");
                TestContext.Out.WriteLine(DumpScreen(c128, screenBase));
            }

            // What does the CHIP actually put on the glass? Every number above is a register or
            // a memory read; this is the only line that says whether a person would see a
            // picture. A blank framebuffer with a populated bitmap means the renderer is the
            // fault, not the editor.
            // The C128 has TWO display chips - the 40-column VIC and the 80-column VDC - and the
            // host shows ONE of them. If SPRDEF draws on the VIC while the window is showing the
            // VDC, a healthy machine still looks like "a totally messed up screen". Naming which
            // chip is primary, and what each holds, is the only way to tell that apart from an
            // emulation fault. Two of the six bugs on this list were already host-side for the
            // same reason.
            IReadOnlyList<IDisplayChip> displays = ((IMultiDisplayMachine)c128).Displays;
            IDisplayChip primary = ((IGraphicsMachine)c128).Display;
            TestContext.Out.WriteLine("displays = " + displays.Count
                + "   primary = " + primary.GetType().Name);
            for (int d = 0; d < displays.Count; d++)
            {
                uint[]? buffer = displays[d].GetDisplayBuffer();
                int litPixels = 0;
                if (buffer != null)
                {
                    for (int i = 0; i < buffer.Length; i++)
                    {
                        if ((buffer[i] & 0x00FFFFFFu) != 0u) litPixels++;
                    }
                }

                TestContext.Out.WriteLine("   display[" + d + "] " + displays[d].GetType().Name
                    + (ReferenceEquals(displays[d], primary) ? " (PRIMARY)" : string.Empty)
                    + " pixels = " + (buffer == null ? -1 : buffer.Length)
                    + " non-black = " + litPixels);
            }

            uint[]? frame = c128.Framebuffer;
            if (frame == null)
            {
                TestContext.Out.WriteLine("VIC framebuffer = null");
            }
            else
            {
                int lit = 0;
                for (int i = 0; i < frame.Length; i++)
                {
                    if ((frame[i] & 0x00FFFFFFu) != 0u) lit++;
                }

                TestContext.Out.WriteLine("VIC framebuffer = " + frame.Length
                    + " pixels, non-black = " + lit);

                // "Non-black" on its own proves very little: a bitmap screen with a coloured
                // background is legitimately non-black in every pixel. What separates a drawn
                // screen from a flat one is how many DIFFERENT colours are on it, and how the
                // commonest one is spread. One colour everywhere is a blank screen wearing a
                // colour; a real editor grid shows a handful of colours in quantity.
                int[] distinct = new int[64];
                int distinctCount = 0;
                int[] counts = new int[64];
                for (int i = 0; i < frame.Length; i++)
                {
                    uint rgb = frame[i] & 0x00FFFFFFu;
                    int slot = -1;
                    for (int d = 0; d < distinctCount; d++)
                    {
                        if ((uint)distinct[d] == rgb) { slot = d; break; }
                    }

                    if (slot < 0)
                    {
                        if (distinctCount >= distinct.Length) continue;   // cap - only the shape matters
                        slot = distinctCount++;
                        distinct[slot] = (int)rgb;
                    }

                    counts[slot]++;
                }

                TestContext.Out.WriteLine("distinct colours (capped at 64) = " + distinctCount);
                for (int d = 0; d < distinctCount && d < 8; d++)
                {
                    TestContext.Out.WriteLine("   colour $" + ((uint)distinct[d]).ToString("X6")
                        + " x " + counts[d]);
                }
            }

            TestContext.Out.WriteLine("MMU CR  = $" + c128.Mmu.ConfigurationRegister().ToString("X2"));
            TestContext.Out.WriteLine("MMU MCR = $" + c128.Mmu.ModeConfigurationRegister().ToString("X2"));
            TestContext.Out.WriteLine("MMU RCR = $" + c128.Mmu.RAMConfigurationRegister().ToString("X2"));
            TestContext.Out.WriteLine("IoMode  = " + c128.IoMode);
            TestContext.Out.WriteLine("Mode    = " + c128.Mode);

            Assert.Pass("Reported.");
        }
    }
}
