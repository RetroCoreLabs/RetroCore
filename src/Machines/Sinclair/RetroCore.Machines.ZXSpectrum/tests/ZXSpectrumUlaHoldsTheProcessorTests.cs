//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.Sinclair;
using RetroCore.CPU.Base;
using RetroCore.CPU.Z80;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    /// <summary>
    /// The ULA holds the processor back: the worked examples of the documents with their own numbers, the four cases of
    /// a port cycle, the byte a port without a device reads, the place of a border change, and the time of the
    /// interrupt after a program that was held.
    /// </summary>
    /// <remarks>
    /// <para>
    /// "FAQ 48K" is the comp.sys.sinclair FAQ, "48K ZX Spectrum" reference,
    /// https://worldofspectrum.org/faq/reference/48kreference.htm; "FAQ 128K" is its "128K ZX Spectrum" reference,
    /// https://worldofspectrum.org/faq/reference/128kreference.htm. "Wiki" is the Sinclair Wiki,
    /// https://sinclair.wiki.zxnet.co.uk/wiki/ with the page named.
    /// </para>
    /// <para>
    /// T-states are counted from the interrupt. The numbers in the tests are those of the documents; where a test
    /// for the 128K uses a number the documents give only for the 48K, it is the 48K number moved by the difference
    /// the FAQ 128K gives (the pattern "starts at 14361 ... as opposed to 14335, and repeats every 228").
    /// </para>
    /// </remarks>
    [TestFixture]
    public class ZXSpectrumUlaHoldsTheProcessorTests
    {
        private const int Border = UlaConstants.DefaultBorder;

        /// <summary>
        /// FAQ 48K, "Contended Memory": a NOP in contended memory "executed at cycle 14334, no delay will happen and the
        /// next instruction will (try to) be executed at cycle 14338, but if the NOP is executed at cycle 14335, it will
        /// be delayed for 6 cycles thus taking 6+4=10 cycles so the next instruction will (try to) be executed at cycle
        /// 14345". The table of that section: 14336 waits 5, 14337 4, 14338 3, 14339 2, 14340 1, 14341 and 14342 none,
        /// 14343 6.
        /// </summary>
        /// <param name="start">
        /// T-state at which the NOP starts.
        /// </param>
        /// <param name="next">
        /// T-state at which the next instruction starts.
        /// </param>
        [TestCase(14334, 14338)]
        [TestCase(14335, 14345)]
        [TestCase(14336, 14345)]
        [TestCase(14337, 14345)]
        [TestCase(14338, 14345)]
        [TestCase(14339, 14345)]
        [TestCase(14340, 14345)]
        [TestCase(14341, 14345)]
        [TestCase(14342, 14346)]
        [TestCase(14343, 14353)]
        public void ANopInContendedMemory_TakesTheTimeOfTheFaq(int start, int next)
        {
            ContentionRig rig = Rig("48k");
            rig.Registers.PC = 0x6000;
            rig.Machine.Bus.WriteMemory(0x6000, 0x00);
            rig.MoveTo(start);

            rig.Machine.Run(1);

            Assert.That(rig.Machine.Ula.FrameTState, Is.EqualTo(next));
        }

        /// <summary>
        /// The waits at the end of a picture line and in the border after it.
        /// </summary>
        /// <remarks>
        /// FAQ 48K, "Contended Memory": "until the cycle 14463 ..., in which the electron beam reaches the border again
        /// for 96 more cycles. At cycle 14559 the same situation repeats. This is valid for all 192 lines of screen
        /// data. While the ULA is updating the border the delay does not happen at any time."
        /// </remarks>
        /// <param name="start">
        /// T-state at which the NOP starts.
        /// </param>
        /// <param name="wait">
        /// T-states it is held.
        /// </param>
        [TestCase(14455, 6, TestName = "TheLastWaitsOfALine")]
        [TestCase(14460, 1, TestName = "TheLastWaitOfALine")]
        [TestCase(14463, 0, TestName = "TheBorderAfterThePictureDoesNotWait")]
        [TestCase(14558, 0, TestName = "TheEndOfTheLineDoesNotWait")]
        [TestCase(14559, 6, TestName = "TheSecondLineWaits")]
        [TestCase(14335 + (191 * 224), 6, TestName = "TheLastPictureLineWaits")]
        [TestCase(14335 + (192 * 224), 0, TestName = "TheBorderBelowDoesNotWait")]
        [TestCase(14335 - 224, 0, TestName = "TheBorderAboveDoesNotWait")]
        public void TheWait_ComesOnlyWhileThePictureIsDrawn(int start, int wait)
        {
            ContentionRig rig = Rig("48k");
            rig.Registers.PC = 0x6000;
            rig.Machine.Bus.WriteMemory(0x6000, 0x00);
            rig.MoveTo(start);

            rig.Machine.Run(1);

            Assert.That(rig.Machine.Ula.FrameTState, Is.EqualTo(start + wait + 4));
        }

        /// <summary>
        /// FAQ 48K, "Contended Memory", example 1: "PC = 25000 and HL = 26000 and the instruction at address 25000 is
        /// LD (HL),A and we're in cycle 14335": 6 inserted, the fetch of 4 ends at 14345, 4 inserted going to 14349, the
        /// store of 3, "Next opcode will be read at cycle 14352".
        /// </summary>
        [Test]
        public void FaqExample1_LdHlA_InContendedMemoryToContendedMemory()
        {
            ContentionRig rig = Rig("48k");
            rig.Registers.PC = 25000;
            rig.Registers.H = 26000 >> 8;
            rig.Registers.L = 26000 & 0xFF;
            rig.Registers.A = 0x5A;
            rig.Machine.Bus.WriteMemory(25000, 0x77);
            rig.MoveTo(14335);

            rig.Machine.Run(1);

            Assert.That(rig.Machine.Ula.FrameTState, Is.EqualTo(14352));
            Assert.That(rig.Machine.Bus.ReadMemory(26000), Is.EqualTo(0x5A));
        }

        /// <summary>
        /// FAQ 48K, "Contended Memory", example 2: "same but PC=40000 (not contended)": the fetch of 4, "We're at cycle
        /// 14339", 2 inserted, "We're at 14341", the store of 3 ends at 14344.
        /// </summary>
        [Test]
        public void FaqExample2_LdHlA_FromFreeMemoryToContendedMemory()
        {
            ContentionRig rig = Rig("48k");
            rig.Registers.PC = 40000;
            rig.Registers.H = 26000 >> 8;
            rig.Registers.L = 26000 & 0xFF;
            rig.Machine.Bus.WriteMemory(40000, 0x77);
            rig.MoveTo(14335);

            rig.Machine.Run(1);

            Assert.That(rig.Machine.Ula.FrameTState, Is.EqualTo(14344));
        }

        /// <summary>
        /// FAQ 128K, "Contended Memory": "the 6,5,4,3,2,1,0,0 pattern starts at 14361 T states after the interrupt as
        /// opposed to 14335, and repeats every 228 T states".
        /// </summary>
        /// <param name="start">
        /// T-state at which a NOP in contended memory starts.
        /// </param>
        /// <param name="wait">
        /// T-states it is held.
        /// </param>
        [TestCase(14360, 0)]
        [TestCase(14361, 6)]
        [TestCase(14362, 5)]
        [TestCase(14366, 1)]
        [TestCase(14367, 0)]
        [TestCase(14368, 0)]
        [TestCase(14369, 6)]
        [TestCase(14361 + 127, 0)]
        [TestCase(14361 + 128, 0)]
        [TestCase(14361 + 224, 0)]
        [TestCase(14361 + 228, 6)]
        [TestCase(14361 + (191 * 228), 6)]
        [TestCase(14361 + (192 * 228), 0)]
        public void On128K_ThePatternStartsAt14361AndRepeatsEvery228(int start, int wait)
        {
            ContentionRig rig = Rig("128k");
            rig.Registers.PC = 0x6000;
            rig.Machine.Bus.WriteMemory(0x6000, 0x00);
            rig.MoveTo(start);

            rig.Machine.Run(1);

            Assert.That(rig.Machine.Ula.FrameTState, Is.EqualTo(start + wait + 4));
        }

        /// <summary>
        /// Wiki, "Contended memory", "Spectrum 128 and +2": "memory pages 1, 3, 5 and 7 are contended. This means that RAM
        /// from 0x4000 to 0x7fff is always contended (as memory page 5 is always mapped in there) and RAM from 0xc000 to
        /// 0xffff can be contended if page 1, 3, 5 or 7 is paged in there."
        /// </summary>
        /// <param name="bank">
        /// RAM bank paged in at $C000.
        /// </param>
        /// <param name="wait">
        /// T-states a NOP there is held at 14361.
        /// </param>
        [TestCase(0, 0)]
        [TestCase(1, 6)]
        [TestCase(2, 0)]
        [TestCase(3, 6)]
        [TestCase(4, 0)]
        [TestCase(5, 6)]
        [TestCase(6, 0)]
        [TestCase(7, 6)]
        public void On128K_TheOddBanksAtC000AreContended(int bank, int wait)
        {
            ContentionRig rig = Rig("128k");
            rig.Machine.Bus.WriteIO(0x7FFD, (byte)bank);
            rig.Registers.PC = 0xC000;
            rig.Machine.Bus.WriteMemory(0xC000, 0x00);
            rig.MoveTo(14361);

            rig.Machine.Run(1);

            Assert.That(rig.Machine.Ula.FrameTState, Is.EqualTo(14361 + wait + 4));
        }

        /// <summary>
        /// The 48K has no memory of the ULA at $C000, and bank 2 of a 128K at $8000 is not contended either.
        /// </summary>
        /// <param name="model">
        /// Machine model.
        /// </param>
        /// <param name="first">
        /// The first T-state with a wait.
        /// </param>
        /// <param name="address">
        /// Where the NOP is.
        /// </param>
        [TestCase("48k", 14335, 0x8000)]
        [TestCase("48k", 14335, 0xC000)]
        [TestCase("128k", 14361, 0x8000)]
        public void FreeMemory_IsNeverHeld(string model, int first, int address)
        {
            ContentionRig rig = Rig(model);
            rig.Registers.PC = (uint)address;
            rig.Machine.Bus.WriteMemory((uint)address, 0x00);
            rig.MoveTo(first);

            rig.Machine.Run(1);

            Assert.That(rig.Machine.Ula.FrameTState, Is.EqualTo(first + 4));
        }

        /// <summary>
        /// Wiki, "Contended I/O", the table of four cases, for IN A,(n) in free memory whose port cycle begins in the
        /// first T-state that waits.
        /// </summary>
        /// <remarks>
        /// Before the port cycle come 7 T-states (pc:4, pc+1:3).
        ///  - High byte free, bit 0 reset: "N:1, C:3": 1, then held 5 (second step of the pattern), then 3: 9.
        ///  - High byte free, bit 0 set: "N:4": 4.
        ///  - High byte contended, bit 0 reset: "C:1, C:3": held 6, 1, held 0 (eighth step), 3: 10.
        ///  - High byte contended, bit 0 set: "C:1, C:1, C:1, C:1": held 6, 1, held 0, 1, held 6, 1, held 0, 1: 16.
        /// </remarks>
        /// <param name="model">
        /// Machine model.
        /// </param>
        /// <param name="first">
        /// The first T-state with a wait.
        /// </param>
        /// <param name="high">
        /// High byte of the port address.
        /// </param>
        /// <param name="low">
        /// Low byte of the port address.
        /// </param>
        /// <param name="portCycle">
        /// T-states the port cycle takes.
        /// </param>
        [TestCase("48k", 14335, 0x81, 0xFE, 9)]
        [TestCase("48k", 14335, 0x81, 0xFF, 4)]
        [TestCase("48k", 14335, 0x41, 0xFE, 10)]
        [TestCase("48k", 14335, 0x41, 0xFF, 16)]
        [TestCase("128k", 14361, 0x81, 0xFE, 9)]
        [TestCase("128k", 14361, 0x81, 0xFF, 4)]
        [TestCase("128k", 14361, 0x41, 0xFE, 10)]
        [TestCase("128k", 14361, 0x41, 0xFF, 16)]
        public void APortRead_IsHeldAsTheFourCasesSay(string model, int first, int high, int low, int portCycle)
        {
            ContentionRig rig = Rig(model);
            rig.Registers.A = (byte)high;
            rig.Machine.Bus.WriteMemory(0x8000, 0xDB);
            rig.Machine.Bus.WriteMemory(0x8001, (byte)low);
            rig.MoveTo(first - 7);

            rig.Machine.Run(1);

            Assert.That(rig.Machine.Ula.FrameTState, Is.EqualTo(first + portCycle));
        }

        /// <summary>
        /// The same four cases for a port write, OUT (C),A, which has 8 T-states before its port cycle (pc:4, pc+1:4).
        /// </summary>
        /// <param name="model">
        /// Machine model.
        /// </param>
        /// <param name="first">
        /// The first T-state with a wait.
        /// </param>
        /// <param name="high">
        /// High byte of the port address.
        /// </param>
        /// <param name="low">
        /// Low byte of the port address.
        /// </param>
        /// <param name="portCycle">
        /// T-states the port cycle takes.
        /// </param>
        [TestCase("48k", 14335, 0x81, 0xFE, 9)]
        [TestCase("48k", 14335, 0x81, 0xFF, 4)]
        [TestCase("48k", 14335, 0x41, 0xFE, 10)]
        [TestCase("48k", 14335, 0x41, 0xFF, 16)]
        [TestCase("128k", 14361, 0x81, 0xFE, 9)]
        [TestCase("128k", 14361, 0x81, 0xFF, 4)]
        [TestCase("128k", 14361, 0x41, 0xFE, 10)]
        [TestCase("128k", 14361, 0x41, 0xFF, 16)]
        public void APortWrite_IsHeldAsTheFourCasesSay(string model, int first, int high, int low, int portCycle)
        {
            ContentionRig rig = Rig(model);
            rig.Registers.B = (byte)high;
            rig.Registers.C = (byte)low;
            rig.Machine.Bus.WriteMemory(0x8000, 0xED);
            rig.Machine.Bus.WriteMemory(0x8001, 0x79);
            rig.MoveTo(first - 8);

            rig.Machine.Run(1);

            Assert.That(rig.Machine.Ula.FrameTState, Is.EqualTo(first + portCycle));
        }

        /// <summary>
        /// Wiki, "Floating bus": on the 48K the ULA has on its bus at 14338 a bitmap byte, at 14339 its attribute byte, at
        /// 14340 the next bitmap byte, at 14341 its attribute byte, and is idle (the port reads $FF) for the 4 T-states
        /// after; on the 128K the same from 14364.
        /// </summary>
        /// <remarks>
        /// "The Z80 samples the data bus during the final T-state of the I/O machine cycle", which is T-state 11
        /// of IN A,(n), so the instruction starts 10 earlier. The port is $FF, which no device answers.
        /// </remarks>
        /// <param name="model">
        /// Machine model.
        /// </param>
        /// <param name="first">
        /// T-state of the first fetch of the ULA.
        /// </param>
        /// <param name="line">
        /// T-states in a line.
        /// </param>
        [TestCase("48k", 14338, 224)]
        [TestCase("128k", 14364, 228)]
        public void APortWithoutADevice_ReadsWhatTheUlaFetches(string model, int first, int line)
        {
            ContentionRig rig = Rig(model);
            ZXSpectrumMachine machine = rig.Machine;
            for (uint address = 0x4000; address < 0x5B00; address++) machine.Bus.WriteMemory(address, Stored(address));
            machine.Bus.WriteMemory(0x8000, 0xDB);
            machine.Bus.WriteMemory(0x8001, 0xFF);

            Assert.That(FloatingAt(rig, first - 1), Is.EqualTo(0xFF), "the T-state before the first fetch");
            Assert.That(FloatingAt(rig, first), Is.EqualTo(Stored(0x4000)), "first bitmap byte");
            Assert.That(FloatingAt(rig, first + 1), Is.EqualTo(Stored(0x5800)), "first attribute byte");
            Assert.That(FloatingAt(rig, first + 2), Is.EqualTo(Stored(0x4001)), "second bitmap byte");
            Assert.That(FloatingAt(rig, first + 3), Is.EqualTo(Stored(0x5801)), "second attribute byte");
            Assert.That(FloatingAt(rig, first + 4), Is.EqualTo(0xFF), "idle 1");
            Assert.That(FloatingAt(rig, first + 5), Is.EqualTo(0xFF), "idle 2");
            Assert.That(FloatingAt(rig, first + 6), Is.EqualTo(0xFF), "idle 3");
            Assert.That(FloatingAt(rig, first + 7), Is.EqualTo(0xFF), "idle 4");
            Assert.That(FloatingAt(rig, first + 8), Is.EqualTo(Stored(0x4002)), "third bitmap byte");
            Assert.That(FloatingAt(rig, first + 9), Is.EqualTo(Stored(0x5802)), "third attribute byte");
            Assert.That(FloatingAt(rig, first + 122), Is.EqualTo(Stored(0x401F)), "last bitmap byte of the line");
            Assert.That(FloatingAt(rig, first + 123), Is.EqualTo(Stored(0x581F)), "last attribute byte of the line");
            Assert.That(FloatingAt(rig, first + 124), Is.EqualTo(0xFF), "after the last fetch of the line");
            Assert.That(FloatingAt(rig, first + 128), Is.EqualTo(0xFF), "right border");
            Assert.That(FloatingAt(rig, first + line - 1), Is.EqualTo(0xFF), "the end of the line");
            Assert.That(FloatingAt(rig, first + line), Is.EqualTo(Stored(0x4100)), "second line, bitmap");
            Assert.That(FloatingAt(rig, first + line + 1), Is.EqualTo(Stored(0x5800)), "second line, attribute");
            Assert.That(FloatingAt(rig, first + (8 * line)), Is.EqualTo(Stored(0x4020)), "ninth line, bitmap");
            Assert.That(FloatingAt(rig, first + (8 * line) + 1), Is.EqualTo(Stored(0x5820)), "ninth line, attribute");
            Assert.That(FloatingAt(rig, first + (191 * line) + 2), Is.EqualTo(Stored(0x57E1)), "last line, bitmap");
            Assert.That(FloatingAt(rig, first + (192 * line)), Is.EqualTo(0xFF), "border below");
            Assert.That(FloatingAt(rig, first - line), Is.EqualTo(0xFF), "border above");
        }

        /// <summary>
        /// FAQ 128K, "Memory": "Reading from 0x7ffd produces no special results: floating bus values will be returned as
        /// would be returned from any other port not attached to any hardware."
        /// </summary>
        [Test]
        public void On128K_Port7FFD_ReadsTheFloatingBus()
        {
            ContentionRig rig = Rig("128k");
            ZXSpectrumMachine machine = rig.Machine;
            machine.Bus.WriteMemory(0x5801, 0x47);
            machine.Bus.WriteMemory(0x8000, 0xED);
            machine.Bus.WriteMemory(0x8001, 0x78);   // IN A,(C): pc:4, pc+1:4, then the port cycle
            rig.Registers.B = 0x7F;
            rig.Registers.C = 0xFD;

            // The high byte $7F is that of an address in contended memory and bit 0 is set, so each of the four
            // T-states of the port cycle can be held (Wiki, "Contended I/O": "C:1, C:1, C:1, C:1"). The instruction
            // starts at 14350: the port cycle has its T-states at 14358, 14359 and 14360, where nothing is held, and
            // its last one wants 14361, is held 6 and is done at 14367. There the ULA has the second attribute byte
            // on its bus (Wiki, "Floating bus": bitmap, attribute, bitmap, attribute from 14364 on the 128K).
            rig.MoveTo(14350);

            machine.Run(1);

            Assert.That(machine.Ula.FrameTState, Is.EqualTo(14368));
            Assert.That(rig.Registers.A, Is.EqualTo(0x47));
        }

        /// <summary>
        /// A port a device answers is not the floating bus. The Kempston joystick at port $1F reads 0 in every bit with
        /// nothing pushed (World of Spectrum, peripherals reference, Kempston joystick interface: 1 = pushed), also in
        /// the T-state in which the ULA has its first bitmap byte on the bus, which is not 0 here.
        /// </summary>
        /// <param name="model">
        /// Machine model.
        /// </param>
        /// <param name="first">
        /// T-state of the first fetch of the ULA.
        /// </param>
        [TestCase("48k", 14338)]
        [TestCase("128k", 14364)]
        public void APortWithADevice_IsAnsweredByTheDevice_NotByTheFloatingBus(string model, int first)
        {
            ContentionRig rig = Rig(model);
            rig.Machine.Bus.WriteMemory(0x4000, 0x3C);
            rig.Machine.Bus.WriteMemory(0x8000, 0xDB);   // IN A,(n): the byte is taken in its eleventh T-state
            rig.Machine.Bus.WriteMemory(0x8001, 0x1F);
            rig.Registers.A = 0x80;
            rig.MoveTo(first - 10);

            rig.Machine.Run(1);

            Assert.That(rig.Machine.Ula.FrameTState, Is.EqualTo(first + 1));
            Assert.That(rig.Registers.A, Is.Zero);
        }

        /// <summary>
        /// An OUT to port $FE changes the border at the 8 pixels the ULA draws when the OUT ends.
        /// </summary>
        /// <remarks>
        /// FAQ 48K, "Screen": "if you execute an OUT to Port 0xfe such that the OUT ends when 14339, 14340, 14341 or 14342
        /// T states have passed since the ULA pulled /INT low, the border will change at exactly the position of byte
        /// 16384 of the screen. The other positions can be computed by remembering that 8 pixels take 4 T states, and a
        /// line takes 224 T states." The FAQ says this "if we forget about the screen", because the port cycle is held
        /// in a picture line; so the test is made 194 lines further down, in the border below the picture, where
        /// nothing is held. The 128K is 26 T-states later (FAQ 128K: 14361 "as opposed to 14335") with 228 to a line.
        /// </remarks>
        /// <param name="model">
        /// Machine model.
        /// </param>
        /// <param name="end">
        /// T-states passed when the OUT ends, in the first picture line.
        /// </param>
        /// <param name="x">
        /// First pixel with the new colour, 0 being the left edge of the picture.
        /// </param>
        [TestCase("48k", 14335, -8)]
        [TestCase("48k", 14338, -8)]
        [TestCase("48k", 14339, 0)]
        [TestCase("48k", 14340, 0)]
        [TestCase("48k", 14341, 0)]
        [TestCase("48k", 14342, 0)]
        [TestCase("48k", 14343, 8)]
        [TestCase("48k", 14346, 8)]
        [TestCase("48k", 14347, 16)]
        [TestCase("48k", 14339 + 128, 256)]
        [TestCase("128k", 14364, -8)]
        [TestCase("128k", 14365, 0)]
        [TestCase("128k", 14368, 0)]
        [TestCase("128k", 14369, 8)]
        [TestCase("128k", 14365 + 128, 256)]
        public void AnOutToTheBorder_ChangesItAtThePixelTheFaqGives(string model, int end, int x)
        {
            const int Line = 194;
            ContentionRig rig = Rig(model);
            ZXSpectrumMachine machine = rig.Machine;
            machine.Bus.WriteIO(0xFE, 5);
            machine.Bus.WriteMemory(0x8000, 0xD3);   // OUT ($FE),A: 11 T-states
            machine.Bus.WriteMemory(0x8001, 0xFE);
            rig.Registers.A = 2;
            rig.MoveTo(end + (Line * rig.LineTStates) - 11);

            machine.Run(1);

            Assert.That(machine.Ula.FrameTState, Is.EqualTo(end + (Line * rig.LineTStates)), "the OUT is not held in the border");
            rig.MoveTo(1);   // the frame is finished and is the picture the host gets
            AssertBorderChangesAt(machine, x, Line, 5, 2);
        }

        /// <summary>
        /// The same OUT, after an instruction that was held.
        /// </summary>
        /// <remarks>
        /// In the first picture line LD (HL),A with HL in contended memory starts at 14456 in free memory: its store
        /// would begin at 14460 and is held 1 (FAQ 48K, "Contended Memory": the sixth step of the pattern waits 1),
        /// so it ends at 14464, and the OUT that follows, whose port cycle lies after the last wait of the line
        /// (14463), ends at 14475. By the rule of the FAQ that is 136 T-states after 14339, 34 cells: pixel 272.
        /// Without the wait it would end at 14474: pixel 264.
        /// </remarks>
        [Test]
        public void AnOutAfterAnInstructionThatWasHeld_ChangesTheBorder8PixelsLater()
        {
            ContentionRig rig = Rig("48k");
            ZXSpectrumMachine machine = rig.Machine;
            machine.Bus.WriteIO(0xFE, 5);
            machine.Bus.WriteMemory(0x8000, 0x77);   // LD (HL),A
            machine.Bus.WriteMemory(0x8001, 0xD3);   // OUT ($FE),A
            machine.Bus.WriteMemory(0x8002, 0xFE);
            rig.Registers.A = 2;
            rig.Registers.H = 0x5A;
            rig.Registers.L = 0xFF;
            rig.MoveTo(14456);

            machine.Run(2);

            Assert.That(machine.Ula.FrameTState, Is.EqualTo(14475));
            rig.MoveTo(1);
            AssertBorderChangesAt(machine, 272, 0, 5, 2);
        }

        /// <summary>
        /// A store into the picture is seen by the ULA from the T-state of the store on, and not from the start of the
        /// instruction.
        /// </summary>
        /// <remarks>
        /// The ULA fetches the attribute byte of the second cell of the first line at 14341 on the 48K
        /// and 14367 on the 128K (Wiki, "Floating bus": bitmap, attribute, bitmap, attribute from 14338, and from 14364
        /// on the 128K). LD (HL),A in free memory with HL at that byte takes 4 T-states for its fetch and then stores
        /// (FAQ 48K, "Contended Memory": pc:4, hl:3). Started 4 T-states before that fetch of the ULA, its store cycle
        /// begins in the T-state of the fetch, which does not wait (the seventh step of the pattern), so the ULA still
        /// gets the old byte for the first line and the new one for the second. Started 7 T-states earlier, the whole
        /// store lies before the first wait and before the fetch: the first line has the new byte.
        /// </remarks>
        /// <param name="model">
        /// Machine model.
        /// </param>
        /// <param name="start">
        /// T-state at which the instruction starts.
        /// </param>
        /// <param name="end">
        /// T-state at which it ends.
        /// </param>
        /// <param name="firstLinePaper">
        /// Paper colour of the cell in the first line.
        /// </param>
        [TestCase("48k", 14337, 14344, 1)]
        [TestCase("48k", 14330, 14337, 2)]
        [TestCase("128k", 14363, 14370, 1)]
        [TestCase("128k", 14356, 14363, 2)]
        public void AStoreIntoThePicture_IsSeenFromItsOwnTStateOn(string model, int start, int end, int firstLinePaper)
        {
            ContentionRig rig = Rig(model);
            ZXSpectrumMachine machine = rig.Machine;
            machine.Bus.WriteMemory(0x4001, 0x00);
            machine.Bus.WriteMemory(0x4101, 0x00);
            machine.Bus.WriteMemory(0x5801, 1 << 3);
            machine.Bus.WriteMemory(0x8000, 0x77);
            rig.Registers.H = 0x58;
            rig.Registers.L = 0x01;
            rig.Registers.A = 2 << 3;
            rig.MoveTo(start);

            machine.Run(1);

            Assert.That(machine.Ula.FrameTState, Is.EqualTo(end));
            rig.MoveTo(1);
            Assert.That(Pixel(machine, 8, 0), Is.EqualTo(UlaPalette.Argb(firstLinePaper, false)), "first line of the cell");
            Assert.That(Pixel(machine, 8, 1), Is.EqualTo(UlaPalette.Argb(2, false)), "second line of the cell");
        }

        /// <summary>
        /// The interrupt comes later when the program before it was held.
        /// </summary>
        /// <remarks>
        /// From T-state 10000 the processor does EI and then NOPs in contended memory. Each is held by the table of the
        /// FAQ 48K, "Contended Memory" (FAQ 128K for the 128K), so in the picture lines every NOP starts at a T-state
        /// that does not wait, and the NOP that is running when the frame ends (69888 T-states on the 48K, 70908 on the
        /// 128K) ends 1 T-state into the new frame on the 48K and 3 on the 128K. Worked out by hand with the table:
        /// 11900 instructions on the 48K, 12156 on the 128K. Without waits 14972 instructions would end exactly with the
        /// frame on the 48K, and 15227 on the 128K. The processor accepts the interrupt at the end of that NOP and takes
        /// 19 T-states in mode 2 to reach the handler (Zilog, Z80 CPU User Manual UM008011-0816, page 20), none of them
        /// held, because nothing is held so early in a frame.
        /// </remarks>
        /// <param name="model">
        /// Machine model.
        /// </param>
        /// <param name="instructions">
        /// Instructions done before the interrupt.
        /// </param>
        /// <param name="handlerStart">
        /// T-state of the new frame at which the first instruction of the handler starts.
        /// </param>
        [TestCase("48k", 11900, 20)]
        [TestCase("128k", 12156, 22)]
        public void TheInterrupt_AfterAProgramThatWasHeld_ComesAtTheTStateTheTableGives(string model, int instructions, int handlerStart)
        {
            const ushort Handler = 0xBDBD;
            ContentionRig rig = Rig(model);
            ZXSpectrumMachine machine = rig.Machine;
            for (uint address = 0x4000; address < 0x8000; address++) machine.Bus.WriteMemory(address, 0x00);
            machine.Bus.WriteMemory(0x4000, 0xFB);   // EI
            for (uint i = 0; i < 257; i++) machine.Bus.WriteMemory(0xBE00 + i, Handler & 0xFF);
            machine.Bus.WriteMemory(Handler, 0x00);
            rig.Registers.PC = 0x4000;
            rig.Registers.SP = 0xBD00;
            rig.Registers.I = 0xBE;
            rig.Registers.InterruptMode = InterruptMode.Mode2;
            rig.MoveTo(10000);

            int done = 0;
            while (rig.Registers.PC != Handler && done < 20000)
            {
                machine.Run(1);
                done++;
            }

            // The last Run did the interrupt and no instruction.
            Assert.That(rig.Registers.PC, Is.EqualTo(Handler), "the handler is reached");
            Assert.That(done - 1, Is.EqualTo(instructions), "instructions before the interrupt");
            Assert.That(machine.Ula.FrameTState, Is.EqualTo(handlerStart));
        }

        /// <summary>
        /// The T-states the processor counts and the T-states the ULA is given are the same, with waits: after a whole
        /// frame of a program in contended memory the ULA is as many T-states further as the processor says it ran.
        /// </summary>
        /// <param name="model">
        /// Machine model.
        /// </param>
        [TestCase("48k")]
        [TestCase("128k")]
        public void TheProcessorAndTheUla_CountTheSameTStates(string model)
        {
            ContentionRig rig = Rig(model);
            ZXSpectrumMachine machine = rig.Machine;
            for (uint address = 0x4000; address < 0x8000; address++) machine.Bus.WriteMemory(address, 0x00);
            machine.Bus.WriteMemory(0x7FFD, 0xC3);   // JP $4000
            machine.Bus.WriteMemory(0x7FFE, 0x00);
            machine.Bus.WriteMemory(0x7FFF, 0x40);
            rig.Registers.PC = 0x4000;
            rig.MoveTo(0);
            long before = machine.Z80.TotalCycles;
            int frames = 0;
            machine.Ula.OnInterruptRaised += () => frames++;

            machine.Run(40000);

            long ran = machine.Z80.TotalCycles - before;
            Assert.That(frames, Is.GreaterThanOrEqualTo(2), "more than two frames were run");
            Assert.That(ran, Is.EqualTo(((long)frames * machine.Ula.TStatesPerFrame) + machine.Ula.FrameTState));
        }

        private static ContentionRig Rig(string model)
        {
            ContentionRig rig = new ContentionRig(model, 0);
            Assert.That(rig.Next(), Is.True);
            return rig;
        }

        // A byte that says where it is stored, and is never $FF.
        private static byte Stored(uint address) => (byte)(address % 251);

        // Reads port $FF with IN A,(n) so that the last T-state of the port cycle is the one given.
        private static byte FloatingAt(ContentionRig rig, int frameTState)
        {
            rig.Registers.PC = 0x8000;
            rig.Registers.A = 0x81;
            rig.MoveTo(frameTState - 10);
            rig.Machine.Run(1);
            Assert.That(rig.Machine.Ula.FrameTState, Is.EqualTo(frameTState + 1), "the port cycle was not held");
            return rig.Registers.A;
        }

        private static void AssertBorderChangesAt(ZXSpectrumMachine machine, int x, int y, int oldColour, int newColour)
        {
            Assert.That(Pixel(machine, x - 1, y), Is.EqualTo(UlaPalette.Argb(oldColour, false)), $"pixel {x - 1} has the old colour");
            Assert.That(Pixel(machine, x, y), Is.EqualTo(UlaPalette.Argb(newColour, false)), $"pixel {x} has the new colour");
        }

        private static uint Pixel(ZXSpectrumMachine machine, int x, int y)
        {
            int width = machine.Ula.Capabilities.Width;
            return machine.Ula.GetDisplayBuffer()![((Border + y) * width) + Border + x];
        }
    }
}
