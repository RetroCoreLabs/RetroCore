//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using RetroCore.Buses.IEC;
using NUnit.Framework;

namespace RetroCore.Machines.CommodoreLCD.Tests
{
    /// <summary>
    /// End-to-end proof that the Commodore LCD loads a file over the authentic bit-level
    /// IEC serial bus. A tiny 6502 stub calls the genuine KERNAL <c>SETLFS</c> / <c>SETNAM</c>
    /// / <c>LOAD</c> ($FFBA / $FFBD / $FFD5) against an HLE 1541 mounted at device 8, so the
    /// real CLCD KERNAL bit-bangs ATN/CLK/DATA on VIA0 Port B and the drive's Butterfield
    /// handshake answers it — the same shared drive FSM the C64 and C128 exercise, driven
    /// here through the CLCD's VIA0 bridge instead of a CIA.
    /// </summary>
    /// <remarks>
    /// The internal V1541 RAM disk is device 1, so device 8 is unambiguously the external
    /// serial drive. Driving the KERNAL LOAD vector directly (rather than through BASIC 3.6's
    /// DLOAD soft-key, which only targets the internal V1541) isolates the transport: a pass
    /// means the VIA0 ↔ IECBus bridge + the drive FSM interoperate with the genuine ROM.
    /// The machine boots on its embedded ROM set, so this test always runs.
    /// </remarks>
    [TestFixture]
    public class CommodoreLcdIecLoadTests
    {
        /// <summary>
        /// The machine holds no ROM bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when a required ROM file is not
        /// installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(CommodoreLcdMachine));
        }

        // KERNAL jump-table entries (standard CBM ABI, confirmed in the CLCD KERNAL disasm).
        private const int SetLfs = 0xFFBA;
        private const int SetNam = 0xFFBD;
        private const int Load = 0xFFD5;

        // Scratch RAM for the loader stub + filename + result markers.
        private const int StubAddr = 0x0B00;
        private const int NameAddr = 0x0B40;
        private const int DoneMarker = 0x0B30;   // = $EE once LOAD returns
        private const int ErrMarker = 0x0B31;    // A after LOAD (KERNAL error code if carry set)
        private const int StatusMarker = 0x0B32; // processor status after LOAD (carry = bit 0)

        // The mounted PRG loads to its own address ($4000) under secondary 1.
        private const int LoadTarget = 0x4000;

        // VIA0 register file (MMU forwards $F800-$F9FF; reg = (addr-$F800) & 0x0F).
        private const uint Via0Orb = 0xF800;   // reg 0 — Port B output / input
        private const uint Via0Ddrb = 0xF802;  // reg 2 — Port B data direction

        // Port B IEC bits: PB3 ATN out, PB4 CLK out, PB5 DATA out, PB6 CLK in, PB7 DATA in.
        private const byte PbAtnOut = 0x08;
        private const byte PbClkOut = 0x10;
        private const byte PbClkIn = 0x40;
        private const byte PbDataIn = 0x80;

        /// <summary>
        /// Deterministic bridge check (no KERNAL): drive ATN+CLK on VIA0 Port B and confirm
        /// the wired-OR bus asserts them, a drive acknowledges ATN by pulling DATA, and that
        /// ACK reflects back onto PB7 (DATA in). Proves the VIA0 ↔ IECBus polarity + wiring.
        /// </summary>
        [Test]
        public void Bridge_AtnCommandPhase_DriveAcksWithData_ReflectedOnPb7()
        {
            CommodoreLcdMachine machine = new CommodoreLcdMachine();
            // DDRB = $3F: PB0-5 outputs (incl. the IEC out bits), PB6/PB7 inputs, as the KERNAL sets.
            machine.Bus.WriteMemory(Via0Ddrb, 0x3F);

            // ATN + CLK asserted together (a written 1 pulls the line low) — the command phase.
            machine.Bus.WriteMemory(Via0Orb, (byte)(PbAtnOut | PbClkOut));

            Assert.Multiple(() =>
            {
                Assert.That(machine.IecBus.IsAsserted(IECLine.Atn), Is.True, "ATN asserted on the bus");
                Assert.That(machine.IecBus.IsAsserted(IECLine.Clk), Is.True, "CLK asserted on the bus");
                Assert.That(machine.IecBus.IsAsserted(IECLine.Data), Is.True,
                    "a drive should acknowledge ATN by pulling DATA");

                // Read Port B back: PB6 (CLK in) and PB7 (DATA in) both read 1 when the line is
                // asserted (CLCD inverts vs the C64 — bus low reads back as 1 here).
                byte pb = machine.Bus.ReadMemory(Via0Orb);
                Assert.That(pb & PbClkIn, Is.EqualTo(PbClkIn), "PB6 (CLK in) = 1 while CLK is asserted");
                Assert.That(pb & PbDataIn, Is.EqualTo(PbDataIn), "PB7 (DATA in) = 1 while the drive holds DATA");
            });

            // Releasing ATN + CLK drops the drives out of command mode → DATA released.
            machine.Bus.WriteMemory(Via0Orb, 0x00);
            Assert.That(machine.IecBus.IsAsserted(IECLine.Data), Is.False, "DATA released when ATN lifts");
        }

        [Test]
        public void LoadOverBus_RealKernal_LoadsFileFromDevice8()
        {
            string folder = Path.Combine(Path.GetTempPath(), "clcd_iecload_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            // PRG = 2-byte load address ($4000) + three sentinel bytes.
            File.WriteAllBytes(Path.Combine(folder, "HELLO.PRG"), new byte[] { 0x00, 0x40, 0xAA, 0xBB, 0xCC });
            try
            {
                CommodoreLcdMachine machine = new CommodoreLcdMachine();
                machine.Rtc.SetTimeProvider(() => new DateTime(2025, 3, 14, 15, 9, 26, DateTimeKind.Local));
                machine.BootToApp(CommodoreLcdApp.Basic);   // KERNAL init sets the RAM I/O vectors
                machine.MountDrive(0, folder);              // HLE 1541 at device 8

                // Let BASIC settle at READY so the KERNAL / zero page are fully initialised.
                machine.Run(4_000_000);

                InjectLoaderStub(machine);

                // Latch whether the KERNAL touched the serial bus at all during the run.
                bool busActivity = false;
                machine.IecBus.OnBusChanged += s => { if (s != IECLine.None) busActivity = true; };

                // Passive protocol sniffer: log the exact command + data byte stream so we can
                // see what the CLCD KERNAL sent (LISTEN/OPEN/filename/TALK) and what came back.
                System.Text.StringBuilder trace = new System.Text.StringBuilder();
                IecBusSniffer sniffer = new IecBusSniffer();
                sniffer.OnCommand += (info, raw) => trace.Append("[").Append(info.Command).Append(" a=").Append(info.Address).Append(" $").Append(raw.ToString("X2")).Append("] ");
                sniffer.OnData += (b, dir, eoi) => trace.Append(dir == IecByteDirection.DeviceToController ? "<" : ">").Append("$").Append(b.ToString("X2")).Append(' ');
                machine.IecBus.AttachMonitor(sniffer);

                // Hijack the CPU to run our stub (BASIC is idle; its IRQ keeps scanning).
                machine.Cpu65C02.Registers.PC = StubAddr;

                // The load lands in PHYSICAL RAM bank 0 at $4000 (secondary 0 relocated to X/Y).
                // Verify against physical RAM, not the CPU window, because the KERNAL leaves the
                // MMU banking such that CPU $4000 may map to a different bank after LOAD returns.
                byte[] ram = machine.Mmu.Ram;

                // Bit-banged serial is slow — poll for the stub's completion marker + the loaded
                // sentinel in physical RAM. Generous budget; exits as soon as the load lands.
                bool loaded = false;
                for (int i = 0; i < 200 && !loaded; i++)
                {
                    machine.Run(250_000);
                    loaded = machine.Bus.ReadMemory(DoneMarker) == 0xEE
                             && ram[LoadTarget] == 0xAA;
                }

                TestContext.Out.WriteLine("done=" + machine.Bus.ReadMemory(DoneMarker).ToString("X2")
                    + " phys$4000=" + ram[LoadTarget].ToString("X2") + " " + ram[LoadTarget + 1].ToString("X2") + " " + ram[LoadTarget + 2].ToString("X2")
                    + " busActivity=" + busActivity);
                TestContext.Out.WriteLine("trace: " + trace.ToString());

                Assert.Multiple(() =>
                {
                    Assert.That(busActivity, Is.True,
                        "the KERNAL never bit-banged the IEC bus — the VIA0 bridge is not driving it.");
                    Assert.That(machine.Bus.ReadMemory(DoneMarker), Is.EqualTo(0xEE),
                        "KERNAL LOAD did not return — the serial handshake never completed.");
                    Assert.That(ram[LoadTarget], Is.EqualTo(0xAA),
                        "sentinel byte 0 did not load over the bit-level IEC bus into RAM.");
                    Assert.That(ram[LoadTarget + 1], Is.EqualTo(0xBB), "sentinel byte 1");
                    Assert.That(ram[LoadTarget + 2], Is.EqualTo(0xCC), "sentinel byte 2");
                });
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        // Hand-assembled 6502: SETLFS(1,8,1) → SETNAM("HELLO") → LOAD(0) → mark $0B30=$EE → spin.
        private static void InjectLoaderStub(CommodoreLcdMachine machine)
        {
            byte[] stub =
            {
                0xA9, 0x01,                         // LDA #$01   logical file 1
                0xA2, 0x08,                         // LDX #$08   device 8
                0xA0, 0x00,                         // LDY #$00   secondary 0 (relocate to X/Y)
                0x20, (byte)(SetLfs & 0xFF), (byte)(SetLfs >> 8),   // JSR SETLFS
                0xA9, 0x05,                         // LDA #$05   name length
                0xA2, (byte)(NameAddr & 0xFF),      // LDX #<name
                0xA0, (byte)(NameAddr >> 8),        // LDY #>name
                0x20, (byte)(SetNam & 0xFF), (byte)(SetNam >> 8),   // JSR SETNAM
                0xA9, 0x00,                         // LDA #$00   0 = load (not verify)
                0xA2, (byte)(LoadTarget & 0xFF),    // LDX #<$4000  load address lo
                0xA0, (byte)(LoadTarget >> 8),      // LDY #>$4000  load address hi
                0x20, (byte)(Load & 0xFF), (byte)(Load >> 8),       // JSR LOAD
                0x8D, (byte)(ErrMarker & 0xFF), (byte)(ErrMarker >> 8),    // STA $0B31  (A = error code)
                0x08,                               // PHP
                0x68,                               // PLA
                0x8D, (byte)(StatusMarker & 0xFF), (byte)(StatusMarker >> 8), // STA $0B32 (status)
                0xA9, 0xEE,                         // LDA #$EE   completion marker value
                0x8D, (byte)(DoneMarker & 0xFF), (byte)(DoneMarker >> 8),  // STA $0B30
            };
            for (int i = 0; i < stub.Length; i++)
            {
                machine.Bus.WriteMemory((uint)(StubAddr + i), stub[i]);
            }
            // Self-loop JMP right after the stub (address = StubAddr + stub.Length).
            int loopAddr = StubAddr + stub.Length;
            machine.Bus.WriteMemory((uint)loopAddr, 0x4C);
            machine.Bus.WriteMemory((uint)(loopAddr + 1), (byte)(loopAddr & 0xFF));
            machine.Bus.WriteMemory((uint)(loopAddr + 2), (byte)(loopAddr >> 8));

            // Filename "HELLO" (PETSCII == ASCII for uppercase).
            byte[] name = { 0x48, 0x45, 0x4C, 0x4C, 0x4F };
            for (int i = 0; i < name.Length; i++)
            {
                machine.Bus.WriteMemory((uint)(NameAddr + i), name[i]);
            }
        }
    }
}
