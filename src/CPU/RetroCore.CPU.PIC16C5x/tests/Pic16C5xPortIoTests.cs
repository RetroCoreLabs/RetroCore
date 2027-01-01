//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.CPU.PIC16C5x.Tests
{
    /// <summary>
    /// End-to-end validation that executed instructions actually drive the output-port
    /// hook and pull input-port reads through the hook — first via hand-written programs
    /// through the real dispatch path, then via the real 342S0440-B firmware whose init
    /// sequence has a known, disassembly-verified port behaviour.
    /// </summary>
    [TestFixture]
    public class Pic16C5xPortIoTests : Pic16C5xTestFixture
    {
        // Base/Variant fixture default is the GI PIC1654S (wired-AND ports).

        [Test]
        public void OutputPort_WriteInstruction_DrivesHook()
        {
            Pic16C5xPort port = (Pic16C5xPort)(-1); byte value = 0; byte tris = 0xFF;
            cpu.OnPortWrite += (p, v, t) => { port = p; value = v; tris = t; };

            // MOVLW 0x5A ; MOVWF PORTB  → drives PORTB with 0x5A.
            LoadProg(EncLit(MOVLW, 0x5A), EncF(MOVWF, 0x06));
            Step(); // MOVLW
            Step(); // MOVWF PORTB

            Assert.That(port, Is.EqualTo(Pic16C5xPort.PortB));
            Assert.That(value, Is.EqualTo((byte)0x5A));
            Assert.That(tris, Is.EqualTo((byte)0x00)); // GI part drives all bits
        }

        [Test]
        public void InputPort_ReadInstruction_PullsThroughHook_WiredAnd()
        {
            // External pins present 0x0F; the output latch holds 0xF0.
            // GI wired-AND read → (0x0F & 0xF0) = 0x00 lands in W.
            cpu.OnPortRead = p => 0x0F;
            LoadProg(EncLit(MOVLW, 0xF0), EncF(MOVWF, 0x05), Enc(MOVF, toFile: false, 0x05));
            Step(); // MOVLW 0xF0
            Step(); // MOVWF PORTA (latch = 0xF0)
            Step(); // MOVF PORTA, W

            Assert.That(W, Is.EqualTo((byte)0x00));
        }

        [Test]
        public void InputPort_ReadInstruction_ReflectsExternalLevels()
        {
            // External pins present 0x5A; latch all high (0xFF) → read = 0x0A in W.
            // Port A has four pins: "The four MSB's are always read as logic 0's"
            // (Microchip DS33013A, "PIC1654S", 1990, page 4-37; also page 4-38).
            cpu.OnPortRead = p => 0x5A;
            LoadProg(EncLit(MOVLW, 0xFF), EncF(MOVWF, 0x05), Enc(MOVF, toFile: false, 0x05));
            Step(); Step(); Step();

            Assert.That(W, Is.EqualTo((byte)0x0A));
        }

        [Test]
        public void InputPort_ReadHookSeesTheCorrectPortIndex()
        {
            List<Pic16C5xPort> portsRead = new List<Pic16C5xPort>();
            cpu.OnPortRead = p => { portsRead.Add(p); return 0xFF; };

            LoadProg(Enc(MOVF, toFile: false, 0x05), Enc(MOVF, toFile: false, 0x06)); // read PORTA then PORTB
            Step(); Step();

            Assert.That(portsRead, Is.EqualTo(new List<Pic16C5xPort> { Pic16C5xPort.PortA, Pic16C5xPort.PortB }));
        }

        [Test]
        public void Read_Port_LandsValueInW_AndPropagatesToRam()
        {
            // Full read data path: pin → W → general-purpose RAM.
            // External pins = 0x3C, latch all-high so the wired-AND passes the four pins of port A through.
            // "The four MSB's are always read as logic 0's" (Microchip DS33013A, "PIC1654S", 1990, page 4-37;
            // also page 4-38), so the program sees 0x0C.
            cpu.OnPortRead = p => 0x3C;
            LoadProg(
                EncLit(MOVLW, 0xFF),       // W = 0xFF
                EncF(MOVWF, 0x05),         // PORTA latch = 0xFF
                Enc(MOVF, toFile: false, 0x05), // W = read(PORTA) = 0x3C & 0x0F
                EncF(MOVWF, GP));          // RAM[GP] = W
            Step(); Step(); Step(); Step();

            Assert.That(W, Is.EqualTo((byte)0x0C), "read value must land in W");
            Assert.That(Peek(GP), Is.EqualTo((byte)0x0C), "value must propagate into RAM");
        }

        [Test]
        public void Read_Port_ToFileRegister_UpdatesThePortLatch()
        {
            // MOVF PORTA, F is a read-modify-write: it samples the pin and stores the
            // result back into the PORTA latch. External = 0x0A, latch starts 0xFF.
            cpu.OnPortRead = p => 0x0A;
            LoadProg(
                EncLit(MOVLW, 0xFF),
                EncF(MOVWF, 0x05),             // latch = 0xFF
                Enc(MOVF, toFile: true, 0x05)); // read 0x0A, write it back to the latch
            Step(); Step(); Step();

            Assert.That(cpu.Registers.PORTA, Is.EqualTo((byte)0x0A), "latch must be updated by the read-back");
        }

        [Test]
        public void Write_Port_UpdatesLatch_AsWellAsDrivingThePin()
        {
            Pic16C5xPort driven = (Pic16C5xPort)(-1); byte drivenValue = 0;
            cpu.OnPortWrite += (p, v, t) => { driven = p; drivenValue = v; };

            // MOVLW 0x5A ; MOVWF PORTB
            LoadProg(EncLit(MOVLW, 0x5A), EncF(MOVWF, 0x06));
            Step(); Step();

            // (a) the pin was driven
            Assert.That(driven, Is.EqualTo(Pic16C5xPort.PortB));
            Assert.That(drivenValue, Is.EqualTo((byte)0x5A));
            // (b) the latch (the register behind the port) was actually updated
            Assert.That(cpu.Registers.PORTB, Is.EqualTo((byte)0x5A));
            // (c) a subsequent read-back observes the latched value (no read hook → pins idle-high)
            cpu.OnPortRead = null;
            LoadProg(Enc(MOVF, toFile: false, 0x06)); // MOVF PORTB, W
            Step();
            Assert.That(W, Is.EqualTo((byte)0x5A), "read-back must see the value the write latched");
        }

        [Test]
        public void Firmware_PortInit_DrivesExpectedValues()
        {
            // The real firmware's first two port writes are, per the disassembly:
            //   000 MOVLW 0xfb ; 001 MOVWF PORTA   → drive PORTA = 0xFB
            //   002 MOVLW 0xff ; 003 MOVWF PORTB   → drive PORTB = 0xFF
            // and it then polls PORTA (00E MOVF PORTA, W). This proves executed
            // instructions reach the output hook with the right values and that the
            // input hook is consulted while running the genuine firmware.
            Pic16C5xCpu fw = new Pic16C5xCpu(new NullBus(), Pic16C5xVariant.Pic1654S);
            fw.LoadProgram(AdbFirmware.Bytes());

            List<(int step, Pic16C5xPort port, byte value, byte tris)> writes = new List<(int, Pic16C5xPort, byte, byte)>();
            int[] reads = new int[4];
            int stepNo = 0;
            fw.OnPortWrite += (p, v, t) => writes.Add((stepNo, p, v, t));
            fw.OnPortRead = p => { int idx = (int)p; if (idx >= 0 && idx < 4) reads[idx]++; return 0xFF; }; // ADB lines idle-high

            fw.Reset();
            for (stepNo = 0; stepNo < 4000; stepNo++) fw.ExecuteOne();

            // Show the first port operations.
            TestContext.Out.WriteLine($"PORTA reads={reads[(int)Pic16C5xPort.PortA]}  PORTB reads={reads[(int)Pic16C5xPort.PortB]}  total writes={writes.Count}");
            int shown = 0;
            for (int i = 0; i < writes.Count && shown < 16; i++, shown++)
            {
                (int step, Pic16C5xPort port, byte value, byte tris) w = writes[i];
                TestContext.Out.WriteLine($"  write #{i}: step {w.step,4}  PORT{(char)('A' + (int)w.port)} = 0x{w.value:X2}  (tris 0x{w.tris:X2})");
            }

            // First write to PORTA must be 0xFB; first write to PORTB must be 0xFF.
            byte? firstA = null, firstB = null;
            for (int i = 0; i < writes.Count; i++)
            {
                if (writes[i].port == Pic16C5xPort.PortA && firstA == null) firstA = writes[i].value;
                if (writes[i].port == Pic16C5xPort.PortB && firstB == null) firstB = writes[i].value;
            }

            Assert.That(firstA, Is.EqualTo((byte)0xFB), "first PORTA drive should be 0xFB (firmware init)");
            Assert.That(firstB, Is.EqualTo((byte)0xFF), "first PORTB drive should be 0xFF (firmware init)");
            Assert.That(reads[(int)Pic16C5xPort.PortA], Is.GreaterThan(0), "firmware must poll PORTA (input)");
        }
    }
}
