//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Abstractions.Paths;
using RetroCore.Buses.IEC;
using RetroCore.Devices.IEC.Lle;
using RetroCore.Machines.Base;
using RetroCore.Machines.C64;
using RetroCore.Machines.C128;
using NUnit.Framework;

namespace RetroCore.Devices.IEC.Tests
{
    /// <summary>
    /// Phase-3 validation of the LLE 1571 drive's IEC bus seat: VIA1 ($1800) wired to the shared
    /// wired-OR <see cref="IECBus"/> so the genuine drive ROM bit-bangs ATN-ack / CLK / DATA exactly
    /// as on real hardware.
    /// </summary>
    /// <remarks>
    /// <para>The first group of tests is deterministic and needs no ROMs at all — they drive VIA1's
    /// registers directly (poking ORB / DDRB through the drive's own memory bus) and assert the bus
    /// lines the drive pulls, and that bus levels appear on VIA1's input pins. This is the pure
    /// VIA1↔IECBus mapping the higher-level serial handshake is built on, and it is the strongest
    /// guarantee that does not depend on the (Commodore-copyright) drive ROM.</para>
    /// <para>The real-ROM tests self-skip when the genuine 1571 ROM (and, for the end-to-end LOAD,
    /// the C64 KERNAL/BASIC ROMs) are absent.</para>
    /// </remarks>
    [TestFixture]
    public class Lle1571IecTests
    {
        private const int RomSize = 0x8000;

        // VIA1 register offsets (the 6522 decodes the low 4 bits of the $1800 window).
        private const uint Via1Orb = 0x1800 + 0x00;   // ORB / IRB
        private const uint Via1Ddrb = 0x1800 + 0x02;  // DDRB

        // VIA1 Port B IEC bit roles (verified clean-room against VICE via1d1541.c read_prb).
        private const byte Pb0DataIn = 0x01;
        private const byte Pb1DataOut = 0x02;
        private const byte Pb2ClkIn = 0x04;
        private const byte Pb3ClkOut = 0x08;
        private const byte Pb4Atna = 0x10;
        private const byte Pb7AtnIn = 0x80;

        // Build a C64 with the genuine BASIC/KERNAL/CHARGEN ROMs from the repository ROM library,
        // or null when they are not present (the caller then self-skips). Mirrors the C64 test
        // suite's own ROM discovery (walk up to Emulated.Machines/ROMS/C64).
        private static C64Machine? TryBuildC64()
        {
            string? romDir = FindC64RomDir();
            if (romDir == null)
            {
                return null;
            }
            byte[] basic = File.ReadAllBytes(Path.Combine(romDir, "c64-basic.rom"));
            byte[] kernal = File.ReadAllBytes(Path.Combine(romDir, "c64-kernal.rom"));
            byte[] chargen = File.ReadAllBytes(Path.Combine(romDir, "c64-chargen.rom"));
            return new C64Machine(basic, kernal, chargen);
        }

        private static string? FindC64RomDir()
        {
            string dir = TestContext.CurrentContext.TestDirectory;
            for (int i = 0; i < 12 && dir != null; i++)
            {
                string candidate = Path.Combine(dir, "Emulated.Machines", "ROMS", "C64");
                if (File.Exists(Path.Combine(candidate, "c64-kernal.rom")))
                {
                    return candidate;
                }
                dir = Path.GetDirectoryName(dir)!;
            }
            return null;
        }

        // Build a C128 with the genuine BASIC-LO/BASIC-HI/KERNAL/CHARGEN ROMs from the repository
        // ROM library, or null when they are not present (the caller self-skips). Mirrors the C128
        // test suite's own ROM discovery (walk up to Emulated.Machines/ROMS/C128Roms).
        private static C128Machine? TryBuildC128()
        {
            string? romDir = FindC128RomDir();
            if (romDir == null)
            {
                return null;
            }
            byte[] basicLo = File.ReadAllBytes(Path.Combine(romDir, "basic-4000-lo-part.bin"));
            byte[] basicHi = File.ReadAllBytes(Path.Combine(romDir, "basic-8000-hi-part.bin"));
            byte[] kernal = File.ReadAllBytes(Path.Combine(romDir, "kernal.bin"));
            byte[] chargen = File.ReadAllBytes(Path.Combine(romDir, "characters.bin"));
            // Pass the Z80 BIOS (4 KB) when present — required for any CP/M boot (the Z80 boots from it).
            string z80Path = Path.Combine(romDir, "z80bios.bin");
            byte[]? z80Bios = File.Exists(z80Path) ? File.ReadAllBytes(z80Path) : null;
            return new C128Machine(basicLo, basicHi, kernal, chargen, null, z80Bios);
        }

        private static string? FindC128RomDir()
        {
            string dir = TestContext.CurrentContext.TestDirectory;
            for (int i = 0; i < 12 && dir != null; i++)
            {
                string candidate = Path.Combine(dir, "Emulated.Machines", "ROMS", "C128Roms");
                if (File.Exists(Path.Combine(candidate, "kernal.bin")))
                {
                    return candidate;
                }
                dir = Path.GetDirectoryName(dir)!;
            }
            return null;
        }

        // Scan the C128 native 40-col text screen for a screen-code sequence (mirrors C128TestSupport).
        private static bool ScreenContains(C128Machine c128, int screenBase, byte[] codes)
        {
            for (int b = screenBase; b <= screenBase + 1000 - codes.Length; b++)
            {
                bool match = true;
                for (int j = 0; j < codes.Length; j++)
                {
                    if (c128.Peek((uint)(b + j)) != codes[j]) { match = false; break; }
                }
                if (match) { return true; }
            }
            return false;
        }

        private static byte[]? TryLoad1571Rom()
        {
            string romsDir = Path.Combine(RetroCorePaths.GetRoot(), "Drives", "1571", "ROMs");
            string[] names = { "1571-rom.310654-05.bin", "1571cr-rom.318047-02.bin" };
            for (int i = 0; i < names.Length; i++)
            {
                string path = Path.Combine(romsDir, names[i]);
                if (File.Exists(path))
                {
                    byte[] data = File.ReadAllBytes(path);
                    if (data.Length == RomSize)
                    {
                        return data;
                    }
                }
            }
            return null;
        }

        // A passive "controller" that drives ATN/CLK/DATA on the bus from the test, mirroring how a
        // host CIA/VIA pulls the lines. Reused so the drive's reaction can be measured in isolation.
        private static IecController AttachController(IECBus bus)
        {
            IecController controller = new IecController();
            bus.AddDevice(controller);
            return controller;
        }

        // ── VIA1 → bus (output) mapping ──

        /// <summary>
        /// Driving VIA1 Port B output bits (DATA OUT = PB1, CLK OUT = PB3) pulls the matching
        /// wired-OR bus lines low; an input-configured pin must NOT drive the bus (the 6522 input
        /// pull-up floats it). Uses the placeholder ROM so the CPU spins harmlessly while we poke
        /// VIA1 directly through the drive's own memory bus.
        /// </summary>
        [Test]
        public void Via1PortBOutput_PullsDataAndClk_OnlyWhenConfiguredAsOutput()
        {
            IECBus bus = new IECBus();
            AttachController(bus);                       // a passive controller; leaves ATN released
            Lle1571Drive drive = new Lle1571Drive((byte[]?)null);
            bus.AddDevice(drive);

            // DDRB: make PB1 (DATA OUT) and PB3 (CLK OUT) outputs; everything else input.
            drive.Poke(Via1Ddrb, (byte)(Pb1DataOut | Pb3ClkOut));

            // Assert DATA OUT only.
            drive.Poke(Via1Orb, Pb1DataOut);
            Assert.Multiple(() =>
            {
                Assert.That(bus.IsAsserted(IECLine.Data), Is.True, "PB1=1 should pull DATA low");
                Assert.That(bus.IsAsserted(IECLine.Clk), Is.False, "CLK must stay released");
            });

            // Assert CLK OUT as well.
            drive.Poke(Via1Orb, (byte)(Pb1DataOut | Pb3ClkOut));
            Assert.Multiple(() =>
            {
                Assert.That(bus.IsAsserted(IECLine.Data), Is.True, "DATA still pulled");
                Assert.That(bus.IsAsserted(IECLine.Clk), Is.True, "PB3=1 should pull CLK low");
            });

            // Release both.
            drive.Poke(Via1Orb, 0x00);
            Assert.Multiple(() =>
            {
                Assert.That(bus.IsAsserted(IECLine.Data), Is.False, "DATA released");
                Assert.That(bus.IsAsserted(IECLine.Clk), Is.False, "CLK released");
            });

            // With DDRB clearing PB1 to an input, setting ORB bit 1 must NOT pull DATA (pin floats).
            drive.Poke(Via1Ddrb, 0x00);                 // all inputs
            drive.Poke(Via1Orb, (byte)(Pb1DataOut | Pb3ClkOut));
            Assert.Multiple(() =>
            {
                Assert.That(bus.IsAsserted(IECLine.Data), Is.False, "an input pin must not drive DATA");
                Assert.That(bus.IsAsserted(IECLine.Clk), Is.False, "an input pin must not drive CLK");
            });
        }

        // ── bus → VIA1 (input) mapping ──

        /// <summary>
        /// Bus levels appear on VIA1's input pins: when the controller asserts CLK / DATA the drive,
        /// reading Port B with DDRB = 0 (all inputs), sees CLK IN (PB2) and DATA IN (PB0) set — the
        /// IN pins read 1 when the line is asserted (the VICE <c>drv_port ^ 0x85</c> convention).
        /// </summary>
        [Test]
        public void BusLevels_AppearOnVia1InputPins()
        {
            IECBus bus = new IECBus();
            IecController controller = AttachController(bus);
            Lle1571Drive drive = new Lle1571Drive((byte[]?)null);
            bus.AddDevice(drive);

            drive.Poke(Via1Ddrb, 0x00);                 // Port B all inputs

            // Nothing asserted → IN pins low.
            controller.SetLines(atn: false, clk: false, data: false);
            byte idle = drive.Peek(Via1Orb);
            Assert.Multiple(() =>
            {
                Assert.That(idle & Pb0DataIn, Is.EqualTo(0), "DATA IN low when bus idle");
                Assert.That(idle & Pb2ClkIn, Is.EqualTo(0), "CLK IN low when bus idle");
                Assert.That(idle & Pb7AtnIn, Is.EqualTo(0), "ATN IN low when bus idle");
            });

            // Controller asserts CLK + DATA → PB2 + PB0 set.
            controller.SetLines(atn: false, clk: true, data: true);
            byte busy = drive.Peek(Via1Orb);
            Assert.Multiple(() =>
            {
                Assert.That(busy & Pb0DataIn, Is.EqualTo(Pb0DataIn), "DATA asserted → PB0 = 1");
                Assert.That(busy & Pb2ClkIn, Is.EqualTo(Pb2ClkIn), "CLK asserted → PB2 = 1");
            });
        }

        /// <summary>
        /// The device-number jumpers are presented on VIA1 PB5-6: a drive constructed for device 8
        /// reads jumpers 00; device 11 reads jumpers 11. (Read with DDRB = 0 so the jumper bits show.)
        /// </summary>
        [Test]
        public void DeviceNumberJumpers_AppearOnPortB()
        {
            IECBus bus = new IECBus();
            AttachController(bus);

            Lle1571Drive drive8 = new Lle1571Drive((byte[]?)null, 8);
            bus.AddDevice(drive8);
            drive8.Poke(Via1Ddrb, 0x00);
            Assert.That(drive8.Peek(Via1Orb) & 0x60, Is.EqualTo(0x00), "device 8 → jumpers 00");
            Assert.That(drive8.DeviceNumber, Is.EqualTo(8));

            Lle1571Drive drive11 = new Lle1571Drive((byte[]?)null, 11);
            bus.AddDevice(drive11);
            drive11.Poke(Via1Ddrb, 0x00);
            Assert.That(drive11.Peek(Via1Orb) & 0x60, Is.EqualTo(0x60), "device 11 → jumpers 11");
            Assert.That(drive11.DeviceNumber, Is.EqualTo(11));
        }

        // ── ATN-acknowledge hardware auto-pull ──

        /// <summary>
        /// The 1571 hardware ANDs incoming ATN with the drive's ATNA latch through a gate that pulls
        /// DATA low whenever they DISAGREE: <c>DATA pulled = DATA OUT OR (ATN ≠ ATNA)</c>. So with
        /// ATNA = 0 (not acknowledged), the controller asserting ATN auto-holds DATA low even though
        /// the ROM is driving nothing; setting ATNA = 1 to acknowledge the ATN releases DATA.
        /// Verified clean-room against VICE via1d1541.c store_prb's <c>(~drive_data ^ cpu_bus)</c>
        /// bit-7 gate.
        /// </summary>
        [Test]
        public void AtnAcknowledge_AutoPullsData_UntilAtnaMatchesAtn()
        {
            IECBus bus = new IECBus();
            IecController controller = AttachController(bus);
            Lle1571Drive drive = new Lle1571Drive((byte[]?)null);
            bus.AddDevice(drive);

            // ATNA = PB4 is an output, but leave its level at 0 (not acknowledged).
            drive.Poke(Via1Ddrb, Pb4Atna);
            drive.Poke(Via1Orb, 0x00);                  // ATNA = 0

            // No ATN on the bus yet → the auto-pull is inactive (ATN == ATNA == 0).
            controller.SetLines(atn: false, clk: false, data: false);
            Assert.That(bus.IsAsserted(IECLine.Data), Is.False, "no ATN → no auto-pull");

            // Controller asserts ATN; ATNA is still 0 → ATN ≠ ATNA → DATA auto-pulled low.
            controller.SetLines(atn: true, clk: false, data: false);
            Assert.That(bus.IsAsserted(IECLine.Data), Is.True,
                "un-acknowledged ATN must auto-hold DATA low (the ATN-ack gate)");

            // ROM acknowledges by raising ATNA to match ATN → the gate releases DATA.
            drive.Poke(Via1Orb, Pb4Atna);               // ATNA = 1
            Assert.That(bus.IsAsserted(IECLine.Data), Is.False,
                "matching ATNA to ATN must release the auto-pull");
        }

        // ── 6526 CIA at $4000 mapped (the IRQ-dispatcher gate) ──

        /// <summary>
        /// The 1571's 6526 CIA must be mapped at $4000 and read a quiescent ICR ($400D = $00) when
        /// idle. The genuine ROM's IRQ dispatcher reads $400D first (<c>LDA $400D / AND #$08</c>) to
        /// decide whether the CIA is the interrupt source; if $4000 were unmapped the ICR floated to
        /// $FF, bit 3 read as set on every IRQ, and the dispatcher was permanently hijacked into
        /// phantom-CIA handling — it never serviced the VIA1 ATN/serial path and the byte handshake
        /// deadlocked. This is ROM-independent (placeholder ROM): it guards the decode + the idle
        /// ICR value, which is exactly the condition the dispatcher depends on.
        /// </summary>
        [Test]
        public void Cia4000_IsMapped_AndIcrReadsZeroWhenIdle()
        {
            IECBus bus = new IECBus();
            AttachController(bus);
            Lle1571Drive drive = new Lle1571Drive((byte[]?)null);
            bus.AddDevice(drive);
            drive.Reset();

            // The ICR ($400D) reads $00 when no interrupt is pending → AND #$08 = 0 → the ROM's
            // dispatcher takes the "not the CIA" branch and falls through to the VIA serial service.
            Assert.That(drive.Peek(0x400D), Is.EqualTo(0x00),
                "idle 6526 ICR must read $00 (bit 3 clear) so the IRQ dispatcher is not hijacked");

            // The window decodes (the 6526 mirrors every 16 bytes across $4000-$7FFF): write DDRA at
            // $4002 through one alias and read it back through another to prove the chip is mapped.
            drive.Poke(0x4002, 0x5A);
            Assert.That(drive.Peek(0x4002), Is.EqualTo(0x5A), "CIA DDRA must be readable at $4002");
            Assert.That(drive.Peek(0x4012), Is.EqualTo(0x5A), "CIA register window must mirror every 16 bytes");

            // A quiescent CIA never pulls the drive's /IRQ, so it cannot spuriously interrupt.
            Assert.That(drive.Cia, Is.Not.Null);
        }

        // ── Fast-serial (burst) wiring: CIA CNT→SRQ, SP→DATA reach the wired-OR bus ──

        /// <summary>
        /// Phase-4 wiring: when the drive's 6526 CIA shifts a byte out in serial-OUTPUT mode, its
        /// CNT pin (the burst fast clock) must toggle the bus SRQ line and its SP pin (the burst data
        /// bit) must drive the bus DATA line — proving the fast-serial pins are wired to the shared
        /// wired-OR bus. ROM-independent: drives the CIA registers directly through the drive bus and
        /// steps the board so the scheduler ticks the CIA's Timer-A-paced shift register.
        /// </summary>
        [Test]
        public void Cia_SerialOutput_DrivesBurstClockAndDataOntoBus()
        {
            IECBus bus = new IECBus();
            AttachController(bus);
            Lle1571Drive drive = new Lle1571Drive((byte[]?)null);
            drive.BurstWiringEnabled = true;          // opt in to the fast-serial CIA↔bus wiring
            bus.AddDevice(drive);
            drive.Reset();

            // The drive only DRIVES the fast-serial bus when SER DIR (VIA1 PA1) = 1 (talk mode),
            // mirroring the real 1571 (MAME c1571.cpp VIA0 PA1). Set it as an output and high.
            // VIA1 window $1800: DDRA = $03, ORA = $01.
            drive.Poke(0x1803, 0x02);                 // VIA1 DDRA: PA1 (SER DIR) = output
            drive.Poke(0x1801, 0x02);                 // VIA1 PA1 = 1 → talk

            // 6526 register offsets within the $4000 window: TALO=$04, TAHI=$05, SDR=$0C, CRA=$0E.
            // Configure serial OUTPUT: a small Timer A latch (fast underflow), start + SP-output mode,
            // then queue a byte to shift out.
            drive.Poke(0x4004, 0x04);                 // Timer A low
            drive.Poke(0x4005, 0x00);                 // Timer A high
            drive.Poke(0x400E, 0x41);                 // CRA = START | SP-output (bit6)
            drive.Poke(0x400C, 0xA5);                 // SDR — the byte to shift out

            // Step the board: the placeholder ROM just spins, but the scheduler ticks the CIA each
            // cycle so its shift register clocks bits out on CNT/SP, which must reach the bus.
            int srqTransitions = 0;
            int dataTransitions = 0;
            bool prevSrq = bus.IsAsserted(IECLine.Srq);
            bool prevData = bus.IsAsserted(IECLine.Data);
            for (int i = 0; i < 20000 && (srqTransitions < 2 || dataTransitions < 1); i++)
            {
                drive.Step();
                bool srq = bus.IsAsserted(IECLine.Srq);
                bool data = bus.IsAsserted(IECLine.Data);
                if (srq != prevSrq) { srqTransitions++; prevSrq = srq; }
                if (data != prevData) { dataTransitions++; prevData = data; }
            }

            Assert.That(srqTransitions, Is.GreaterThanOrEqualTo(2),
                "the CIA serial clock (CNT) must toggle the bus SRQ line during a burst shift-out");
            Assert.That(dataTransitions, Is.GreaterThanOrEqualTo(1),
                "the CIA serial data (SP) must drive the bus DATA line during a burst shift-out");
        }

        // ── bus reset releases the drive's lines ──

        /// <summary>A bus RESET drops the drive back to power-on state and releases every line it held.</summary>
        [Test]
        public void BusReset_ReleasesDriveLines()
        {
            IECBus bus = new IECBus();
            IecController controller = AttachController(bus);
            Lle1571Drive drive = new Lle1571Drive((byte[]?)null);
            bus.AddDevice(drive);

            // Make the drive pull DATA + CLK.
            drive.Poke(Via1Ddrb, (byte)(Pb1DataOut | Pb3ClkOut));
            drive.Poke(Via1Orb, (byte)(Pb1DataOut | Pb3ClkOut));
            Assert.That(drive.OutputLines & (IECLine.Data | IECLine.Clk),
                Is.EqualTo(IECLine.Data | IECLine.Clk), "drive holds DATA + CLK before reset");

            // Pull RESET on the bus → drive resets and releases all its lines.
            controller.SetReset(true);
            Assert.That(drive.OutputLines & (IECLine.Data | IECLine.Clk), Is.EqualTo(IECLine.None),
                "a bus RESET must release the drive's lines");
        }

        // ── Real-ROM: ATN edge → CA1 → the drive's ATN-service handler ──

        /// <summary>
        /// HONEST real-ROM probe: seat the genuine 1571 ROM on a bus, let it boot to its idle/IEC-wait
        /// loop, then assert ATN on the bus and step the drive. VICE turns the ATN edge into a VIA1
        /// CA1 signal that vectors the ROM into its ATN-service handler. We assert the OBSERVABLE
        /// consequence that does not require disassembling the ROM: while ATN is held and the ROM has
        /// not yet acknowledged it (raised ATNA), the drive holds DATA low — i.e. the drive reacted to
        /// ATN exactly as a listener must (the ATN-ack handshake). Self-skips without the 1571 ROM.
        /// </summary>
        [Test]
        public void RealRom_AtnAsserted_DriveHoldsDataUnderAtn()
        {
            byte[]? rom = TryLoad1571Rom();
            if (rom == null)
            {
                Assert.Ignore("Genuine 1571 ROM not present — skipping the real-ROM ATN handshake probe.");
                return;
            }

            IECBus bus = new IECBus();
            IecController controller = AttachController(bus);
            Lle1571Drive drive = new Lle1571Drive(rom);
            bus.AddDevice(drive);
            drive.Reset();

            // Let the ROM finish its power-on self-test and settle into the IEC-wait loop.
            const long WarmUp = 5_000_000;
            for (long i = 0; i < WarmUp; i++)
            {
                drive.Step();
            }

            // Bus is idle before ATN: the drive should not be holding DATA spuriously.
            controller.SetLines(atn: false, clk: false, data: false);
            for (int i = 0; i < 2000; i++)
            {
                drive.Step();
            }

            // Assert ATN. The hardware ATN-ack gate pulls DATA low immediately (ATN ≠ ATNA), and the
            // ROM's CA1 ATN-IRQ handler runs; either way DATA must be held low under ATN.
            controller.SetLines(atn: true, clk: true, data: false);
            bool dataHeldUnderAtn = false;
            for (int i = 0; i < 200_000 && !dataHeldUnderAtn; i++)
            {
                drive.Step();
                if (bus.IsAsserted(IECLine.Data))
                {
                    dataHeldUnderAtn = true;
                }
            }

            Assert.That(dataHeldUnderAtn, Is.True,
                $"the drive never pulled DATA low under ATN (PC=${drive.ProgramCounter:X4}) — " +
                "the ATN listener handshake did not engage");
        }

        // ── End-to-end: real C64 KERNAL LOAD over the bit-level bus through the genuine 1571 ROM ──

        /// <summary>
        /// PHASE-3 done-gate: a real C64 with the KERNAL LOAD trap DISABLED issues
        /// <c>LOAD"TEST",8,1</c> over the bit-level IEC serial bus, and the request is served end-to-end
        /// by the genuine 1571 ROM running on the LLE drive seated on the C64's own <see cref="IECBus"/>
        /// (the HLE drive at device 8 is detached first so only the LLE drive answers). The sentinel
        /// PRG bytes must appear in C64 RAM — proving the whole chain works: ATN command/filename phase,
        /// the drive's GCR seek+read of the directory and the file, the TALK turnaround, and the file
        /// bytes streaming back. This is reflection-light, real-hardware-faithful, and slow (bit-banged
        /// serial). Self-skips when either the C64 ROMs OR the 1571 ROM are absent.
        /// </summary>
        [Test]
        public void LoadOverBus_RealKernal_ThroughGenuine1571Rom()
        {
            byte[]? driveRom = TryLoad1571Rom();
            if (driveRom == null)
            {
                Assert.Ignore("Genuine 1571 ROM not present — skipping the LLE-1571 over-the-bus LOAD test.");
                return;
            }

            C64Machine? host = TryBuildC64();
            if (host == null)
            {
                Assert.Ignore("C64 ROMs not present — skipping the LLE-1571 over-the-bus LOAD test.");
                return;
            }

            // Build a valid, LOAD-able .d64 with a known PRG (load $C000, sentinel AA BB CC).
            byte[] d64 = BuildD64WithPrg("TEST", new byte[] { 0x00, 0xC0, 0xAA, 0xBB, 0xCC });
            CbmDiskImage image = new CbmDiskImage(d64);

            // Seat the LLE 1571 on the C64's shared bus IN PLACE OF the HLE drive at device 8 — so
            // exactly one device answers address #8 (otherwise both would drive the wired-OR lines).
            IECBus bus = host.IecBus;
            bus.RemoveDevice(host.Drive);                 // remove the HLE device-8 seat
            Lle1571Drive lle = new Lle1571Drive(driveRom, 8);
            lle.MountD64(image);
            bus.AddDevice(lle);
            lle.Reset();

            host.KernalTrapEnabled = false;               // force the authentic serial path

            // Boot to the editor input loop.
            for (int i = 0; i < 40; i++)
            {
                host.Run(100_000);
            }

            // Type LOAD"TEST",8,1 + RETURN through the keyboard matrix.
            IMatrixKeyboardMachine kb = host;
            const string command = "LOAD\"TEST\",8,1\r";
            for (int i = 0; i < command.Length; i++)
            {
                kb.QueueChar(command[i]);
            }

            // Bit-banged serial through a real drive ROM is slow — give it a bounded budget. The full
            // exchange is: ATN command/filename phase over the bit-level bus → the drive seeks from the
            // directory track (18) down to the file's track and reads it via its GCR head → TALK
            // turnaround → the file bytes stream back to the C64. On success the sentinel PRG bytes
            // (load address $C000, payload AA BB CC) appear in C64 RAM.
            bool loaded = false;
            for (int i = 0; i < 80 && !loaded; i++)
            {
                host.Run(100_000);
                if (host.Peek(0xC000) == 0xAA && host.Peek(0xC002) == 0xCC)
                {
                    loaded = true;
                }
            }

            Assert.That(loaded, Is.True,
                $"LOAD\"TEST\",8,1 did not complete over the bit-level IEC bus through the genuine 1571 ROM " +
                $"(drive PC=${lle.ProgramCounter:X4}, currentTrack={lle.CurrentTrack}, bus={bus.BusState}). " +
                "Run Diag_LoadOverBus_TraceStall ([Explicit]) for a full trace.");
            Assert.That(host.Peek(0xC001), Is.EqualTo(0xBB),
                "the middle sentinel byte must also have loaded — proves the whole PRG payload streamed back");
        }

        /// <summary>
        /// The C128 analogue of <see cref="LoadOverBus_RealKernal_ThroughGenuine1571Rom"/>: a genuine
        /// C128 in native mode, real KERNAL, boots to the BASIC 7.0 READY prompt with the genuine-ROM
        /// LLE 1571 seated, types LOAD"TEST",8,1 and loads it over the bit-level SLOW IEC bus. The
        /// burst fast-serial wiring is OFF (the production default) — so this proves the C128↔1571
        /// slow LOAD path works end to end (the drive never arms fast serial because no fast lines are
        /// wired). Burst (P4) is an optimization layered on top and is still being brought up; this is
        /// the functional baseline. Self-skips when the C128 or 1571 ROMs are absent.
        /// </summary>
        [Test]
        public void LoadOverBus_C128_RealKernal_ThroughGenuine1571Rom_SlowSerial()
        {
            byte[]? driveRom = TryLoad1571Rom();
            C128Machine? host = TryBuildC128();
            if (driveRom == null || host == null)
            {
                Assert.Ignore("C128 or 1571 ROMs not present — skipping the C128 LLE-1571 over-the-bus LOAD test.");
                return;
            }

            // Sentinel PRG loads to $2000 (plain RAM in every C128 banking config) = AA BB CC.
            byte[] d64 = BuildD64WithPrg("TEST", new byte[] { 0x00, 0x20, 0xAA, 0xBB, 0xCC });
            CbmDiskImage image = new CbmDiskImage(d64);

            IECBus bus = host.IecBus;
            bus.RemoveDevice(host.Drive);                 // remove the HLE device-8 seat
            Lle1571Drive lle = new Lle1571Drive(driveRom, 8);
            lle.MountD64(image);
            bus.AddDevice(lle);
            lle.Reset();
            host.KernalTrapEnabled = false;               // force the authentic serial path
            // Burst wiring stays OFF (default) — the slow path is the verified-working one.

            // Boot to the BASIC 7.0 READY prompt (R=18 E=5 A=1 D=4 Y=25 in screen codes).
            byte[] readyCodes = { 18, 5, 1, 4, 25 };
            bool reachedReady = false;
            for (int i = 0; i < 100 && !reachedReady; i++)
            {
                host.Run(200_000);
                reachedReady = ScreenContains(host, 0x0400, readyCodes);
            }
            Assert.That(reachedReady, Is.True,
                $"C128 did not reach the BASIC 7.0 READY prompt with the LLE 1571 seated (hostPC=${host.ProgramCounter:X4}).");

            // Type LOAD"TEST",8,1 + RETURN through the keyboard matrix.
            IMatrixKeyboardMachine kb = host;
            const string command = "LOAD\"TEST\",8,1\r";
            for (int i = 0; i < command.Length; i++)
            {
                kb.QueueChar(command[i]);
            }

            // Bit-banged slow serial through a real drive ROM is slow — bounded budget. On success the
            // sentinel PRG (load $2000, payload AA BB CC) appears in C128 RAM.
            bool loaded = false;
            for (int i = 0; i < 800 && !loaded; i++)
            {
                host.Run(8_000);
                if (host.Peek(0x2000) == 0xAA && host.Peek(0x2002) == 0xCC)
                {
                    loaded = true;
                }
            }

            Assert.That(loaded, Is.True,
                $"C128 LOAD\"TEST\",8,1 did not complete over the slow IEC bus through the genuine 1571 ROM " +
                $"(drive PC=${lle.ProgramCounter:X4}, currentTrack={lle.CurrentTrack}, bus={bus.BusState}).");
            Assert.That(host.Peek(0x2001), Is.EqualTo((byte)0xBB),
                "the middle sentinel byte must also have loaded — proves the whole PRG payload streamed back");
        }

        // ── DIAGNOSTIC (Explicit): trace a genuine-ROM LOAD over the bit-level bus ──

        /// <summary>
        /// Diagnostic only (Explicit, not part of the suite): replays the genuine-ROM
        /// <c>LOAD"TEST",8,1</c> over the bit-level bus at host-instruction granularity and writes a
        /// concise report to the temp folder — whether the LOAD completed, the wired-OR bus-transition
        /// count, the head seek range (min/max track), the drive job queue (ZP $00-$0F) and the last
        /// bus transitions. A fast way to watch the over-the-bus LOAD end-to-end when working on the
        /// drive (e.g. the Phase-4 burst-serial / Phase-5 MFM paths).
        /// </summary>
        /// <remarks>
        /// History: this tool located the two Phase-3 blockers, both now FIXED — the unmapped 6526 CIA
        /// at $4000 (floating ICR hijacked the ROM IRQ dispatcher → serial deadlock), and the GCR
        /// disk-READ stall (head parked on the wrong track + a half-track stepper that never moved on
        /// single half-steps). With both fixed the genuine-ROM LOAD completes end-to-end.
        /// </remarks>
        [Test]
        [Explicit("Diagnostic: trace a genuine-ROM LOAD over the bit-level IEC bus")]
        public void Diag_LoadOverBus_TraceStall()
        {
            byte[]? driveRom = TryLoad1571Rom();
            C64Machine? host = TryBuildC64();
            if (driveRom == null || host == null)
            {
                Assert.Ignore("ROMs not present — diagnostic skipped.");
                return;
            }

            byte[] d64 = BuildD64WithPrg("TEST", new byte[] { 0x00, 0xC0, 0xAA, 0xBB, 0xCC });
            CbmDiskImage image = new CbmDiskImage(d64);

            IECBus bus = host.IecBus;
            bus.RemoveDevice(host.Drive);
            Lle1571Drive lle = new Lle1571Drive(driveRom, 8);
            lle.MountD64(image);
            bus.AddDevice(lle);
            lle.Reset();
            host.KernalTrapEnabled = false;

            for (int i = 0; i < 40; i++)
            {
                host.Run(100_000);
            }

            const string command = "LOAD\"TEST\",8,1\r";
            IMatrixKeyboardMachine kb = host;
            for (int i = 0; i < command.Length; i++)
            {
                kb.QueueChar(command[i]);
            }

            // Ring of the last bus transitions — the most revealing record of the serial handshake.
            const int TransRing = 256;
            long[] tIdx = new long[TransRing];
            IECLine[] tBus = new IECLine[TransRing];
            ushort[] tHost = new ushort[TransRing];
            ushort[] tDrive = new ushort[TransRing];
            int tPos = 0;
            long tCount = 0;

            IECLine prevBus = bus.BusState;
            long lastTransAt = 0;
            bool loaded = false;
            int maxTrack = 0;
            int minTrack = 99;
            const long Budget = 12_000_000;
            long n = 0;
            for (; n < Budget; n++)
            {
                host.Run(1);
                IECLine b = bus.BusState;
                if (b != prevBus)
                {
                    tIdx[tPos] = n;
                    tBus[tPos] = b;
                    tHost[tPos] = host.ProgramCounter;
                    tDrive[tPos] = lle.ProgramCounter;
                    tPos = (tPos + 1) % TransRing;
                    tCount++;
                    prevBus = b;
                    lastTransAt = n;
                }
                int ct = lle.CurrentTrack;
                if (ct > maxTrack) maxTrack = ct;
                if (ct > 0 && ct < minTrack) minTrack = ct;
                if (host.Peek(0xC000) == 0xAA && host.Peek(0xC002) == 0xCC)
                {
                    loaded = true;
                    break;
                }
                // Early-out: a hard deadlock = no bus transition for a long stretch.
                if (n - lastTransAt > 2_000_000 && tCount >= 2)
                {
                    break;
                }
            }

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.AppendLine($"loaded={loaded} instructions={n} busTransitions={tCount} lastTransAt={lastTransAt}");
            sb.AppendLine($"final: hostPC=${host.ProgramCounter:X4} drivePC=${lle.ProgramCounter:X4} bus={prevBus}");
            sb.AppendLine($"motorOn={lle.MotorOn} currentTrack={lle.CurrentTrack} seekRange minTrack={minTrack} maxTrack={maxTrack}");
            System.Text.StringBuilder zp = new System.Text.StringBuilder("drive job queue ZP $00-$0F: ");
            for (uint a = 0; a < 0x10; a++)
            {
                zp.Append($"{lle.Peek(a):X2} ");
            }
            sb.AppendLine(zp.ToString());
            sb.AppendLine("--- last bus transitions (oldest first) [idx | bus | hostPC | drivePC] ---");
            int shown = (int)(tCount < TransRing ? tCount : TransRing);
            int start = (int)(tCount < TransRing ? 0 : tPos);
            for (int k = 0; k < shown; k++)
            {
                int idx = (start + k) % TransRing;
                sb.AppendLine($"{tIdx[idx],10} | {tBus[idx],-18} | ${tHost[idx]:X4} | ${tDrive[idx]:X4}");
            }

            string outPath = Path.Combine(Path.GetTempPath(), "lle1571-load-trace.txt");
            File.WriteAllText(outPath, sb.ToString());
            TestContext.Progress.WriteLine($"Diagnostic report → {outPath} (loaded={loaded})");
            Assert.Pass($"Diagnostic complete (loaded={loaded}); report at {outPath}");
        }

        // ── DIAGNOSTIC (Explicit): C128 burst — observe a C128-mode LOAD over the bus ──

        /// <summary>
        /// Diagnostic only (Explicit, not part of the suite): boots a genuine C128 in native mode,
        /// seats the LLE 1571 on its shared bus, and types <c>LOAD"TEST",8,1</c> with the KERNAL
        /// LOAD trap disabled so the request runs over the real bit-level bus. Records bus + SRQ
        /// transitions and writes a report to the temp folder. P4 BASELINE: SRQ is not yet wired to
        /// the CIA serial pins, so this is expected to show the C128 attempting burst and stalling
        /// (or falling back) — it establishes the harness + starting point for the SRQ bit-level
        /// wiring. NOT a pass/fail gate.
        /// </summary>
        [Test]
        [Explicit("Diagnostic: observe a C128-mode burst LOAD over the bit-level IEC bus")]
        public void Diag_C128_LoadOverBus_TraceBurst()
        {
            byte[]? driveRom = TryLoad1571Rom();
            C128Machine? host = TryBuildC128();
            if (driveRom == null || host == null)
            {
                Assert.Ignore("ROMs not present — C128 burst diagnostic skipped.");
                return;
            }

            // PRG loads to $2000 (low RAM, plain RAM in every C128 banking config so Peek reads it
            // back) with sentinel AA BB CC.
            byte[] d64 = BuildD64WithPrg("TEST", new byte[] { 0x00, 0x20, 0xAA, 0xBB, 0xCC });
            CbmDiskImage image = new CbmDiskImage(d64);

            IECBus bus = host.IecBus;
            bus.RemoveDevice(host.Drive);                 // remove the HLE device-8 seat
            Lle1571Drive lle = new Lle1571Drive(driveRom, 8);
            lle.MountD64(image);
            bus.AddDevice(lle);
            lle.Reset();
            host.KernalTrapEnabled = false;               // force the authentic serial path
            // Opt in to the fast-serial (burst) wiring on both ends (default OFF in production).
            lle.BurstWiringEnabled = true;
            host.BurstFastSerialInputsEnabled = true;

            // CIA serial-port usage probes — subscribed BEFORE boot so we can tell whether either
            // side drives its burst serial port (CNT/SP) during the C128 boot phase (a spurious
            // boot-time SRQ on the host would clock the drive CIA and hijack the 1571 dispatcher).
            long ciaByteOut = 0, ciaCntEdges = 0, ciaSpEdges = 0;
            lle.Cia.OnSerialOutput += _ => ciaByteOut++;
            lle.Cia.OnCntOutput += _ => ciaCntEdges++;
            lle.Cia.OnSpOutput += _ => ciaSpEdges++;
            long hostByteOut = 0, hostCntEdges = 0, hostSpEdges = 0;
            System.Collections.Generic.List<byte> hostSentBytes = new System.Collections.Generic.List<byte>();
            host.Cia1.OnSerialOutput += b => { hostByteOut++; if (hostSentBytes.Count < 32) hostSentBytes.Add(b); };
            host.Cia1.OnCntOutput += _ => hostCntEdges++;
            host.Cia1.OnSpOutput += _ => hostSpEdges++;
            // RECEIVE probes: did the drive CIA clock in the host's fast capability byte, and vice
            // versa? (The MAME reference shows the drive must receive it to arm fast serial at $9D94.)
            long driveByteIn = 0, hostByteIn = 0;
            byte lastDriveByteIn = 0, lastHostByteIn = 0;
            lle.Cia.OnSerialInput += d => { driveByteIn++; lastDriveByteIn = d; };
            host.Cia1.OnSerialInput += d => { hostByteIn++; lastHostByteIn = d; };
            System.Text.StringBuilder driveBits = new System.Text.StringBuilder();
            lle.Cia.OnSerialBitInput += b => { if (driveBits.Length < 80) driveBits.Append(b ? '1' : '0'); };
            // Reverse direction (drive -> host): what the drive SENDS and what the host shifts in.
            System.Collections.Generic.List<byte> driveSentBytes = new System.Collections.Generic.List<byte>();
            lle.Cia.OnSerialOutput += b => { if (driveSentBytes.Count < 16) driveSentBytes.Add(b); };
            System.Text.StringBuilder hostBits = new System.Text.StringBuilder();
            host.Cia1.OnSerialBitInput += b => { if (hostBits.Length < 80) hostBits.Append(b ? '1' : '0'); };
            // Count the drive's IRQ-dispatcher decision points to see WHERE it diverges from MAME:
            // $9D8D = dispatcher reads ICR; $9D94 = SP/fast path; $9DF2 = VIA1/ATN check reached
            // (only if SP clear); $9DF9 = ATN-seen path (sets $7c). MAME reaches $9DF9 7x; we expect 0.
            long pc9D8D = 0, pc9D94 = 0, pc9DF2 = 0, pc9DF9 = 0, pc9DDE = 0;
            // ATN-service / command-decode path (MAME): $A7B3 service entry, $80CE ATN reset (clears
            // $79/$7a), $813B LISTEN/TALK decode (and #$60), $8132/$8136 set addressing (sta $79/$7a).
            long pcA7B3 = 0, pc80CE = 0, pc813B = 0, pc8132 = 0;
            lle.OnDriveStep += pc =>
            {
                switch (pc)
                {
                    case 0x9D8D: pc9D8D++; break; case 0x9D94: pc9D94++; break; case 0x9DF2: pc9DF2++; break;
                    case 0x9DF9: pc9DF9++; break; case 0x9DDE: pc9DDE++; break;
                    case 0xA7B3: pcA7B3++; break; case 0x80CE: pc80CE++; break; case 0x813B: pc813B++; break; case 0x8132: pc8132++; break;
                }
            };
            // Per host SP-output edge: record (SP bit driven, host FSDIR, bus DATA asserted, bus SRQ
            // asserted) so we can see whether bus DATA actually follows the data bit the host drives.
            System.Collections.Generic.List<string> spEdgeLog = new System.Collections.Generic.List<string>();
            // Log at host CNT edges (the SRQ clock). The drive samples DATA when CNT goes high
            // (SRQ released) — so busDATA at CNT=1 edges is exactly what the drive shifts in.
            host.Cia1.OnCntOutput += lvl =>
            {
                if (spEdgeLog.Count < 40)
                {
                    IECLine bs = bus.BusState;
                    spEdgeLog.Add($"CNT={(lvl ? 1 : 0)} busDATA={((bs & IECLine.Data) != 0 ? 1 : 0)} busSRQ={((bs & IECLine.Srq) != 0 ? 1 : 0)}");
                }
            };

            // Boot until the BASIC 7.0 "READY." prompt actually reaches the native 40-col screen
            // ($0400) — the editor input loop is not a verified-timing gate, so gate on the prompt
            // rather than a fixed instruction count (R=18 E=5 A=1 D=4 Y=25).
            byte[] readyCodes = { 18, 5, 1, 4, 25 };
            bool reachedReady = false;
            System.Collections.Generic.HashSet<ushort> bootHostPcs = new System.Collections.Generic.HashSet<ushort>();
            System.Collections.Generic.HashSet<ushort> bootDrivePcs = new System.Collections.Generic.HashSet<ushort>();
            // Batch boot to the BASIC READY prompt (proven to reach it within ~12M instructions);
            // gate on the prompt rather than a fixed count. Sample host/drive PCs once well in, so a
            // genuine hang (vs idle) is still visible in the report.
            for (int i = 0; i < 200 && !reachedReady; i++)
            {
                host.Run(100_000);
                reachedReady = ScreenContains(host, 0x0400, readyCodes);
                if (i >= 60 && !reachedReady && bootHostPcs.Count < 400) { bootHostPcs.Add(host.ProgramCounter); bootDrivePcs.Add(lle.ProgramCounter); }
            }
            System.Text.StringBuilder bootTrans = new System.Text.StringBuilder();
            // Snapshot the BOOT-phase CIA serial activity (before any LOAD typing).
            long bootHostCnt = hostCntEdges, bootHostSp = hostSpEdges, bootHostByte = hostByteOut;
            long bootDriveCnt = ciaCntEdges, bootDriveSp = ciaSpEdges;

            IMatrixKeyboardMachine kb = host;
            const string command = "LOAD\"TEST\",8,1\r";
            for (int i = 0; i < command.Length; i++)
            {
                kb.QueueChar(command[i]);
            }
            // Drip the paste queue in small batches (the proven C128 keyboard-test pattern): each
            // char is picked up by the editor's keyboard-scan IRQ a frame at a time.
            for (int i = 0; i < 600 && host.Keyboard.QueuedCount > 0; i++)
            {
                host.Run(8_000);
            }

            const int TransRing = 256;
            long[] tIdx = new long[TransRing];
            IECLine[] tBus = new IECLine[TransRing];
            ushort[] tDpc = new ushort[TransRing];
            bool[] tSerDir = new bool[TransRing];
            ushort[] tHpc = new ushort[TransRing];
            int tPos = 0;
            long tCount = 0;
            long srqTransitions = 0;
            bool srqEverAsserted = false;

            IECLine prevBus = bus.BusState;
            long lastTransAt = 0;
            bool loaded = false;
            const long Budget = 20_000_000;
            long n = 0;
            for (; n < Budget; n++)
            {
                host.Run(1);
                IECLine b = bus.BusState;
                if (b != prevBus)
                {
                    if (((b ^ prevBus) & IECLine.Srq) != 0) { srqTransitions++; }
                    if ((b & IECLine.Srq) != 0) { srqEverAsserted = true; }
                    tIdx[tPos] = n;
                    tBus[tPos] = b;
                    tDpc[tPos] = lle.ProgramCounter;
                    tHpc[tPos] = host.ProgramCounter;
                    tSerDir[tPos] = (lle.Via1.PortAOutputRegister & 0x02) != 0;
                    tPos = (tPos + 1) % TransRing;
                    tCount++;
                    prevBus = b;
                    lastTransAt = n;
                }
                if (host.Peek(0x2000) == 0xAA && host.Peek(0x2002) == 0xCC)
                {
                    loaded = true;
                    break;
                }
                if (n - lastTransAt > 3_000_000 && tCount >= 2)
                {
                    break;
                }
            }

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.AppendLine($"loaded={loaded} instructions={n} busTransitions={tCount} lastTransAt={lastTransAt}");
            sb.AppendLine($"SRQ: everAsserted={srqEverAsserted} transitions={srqTransitions} (SRQ not yet wired to the CIA serial pins)");
            sb.AppendLine($"drive 6526 CIA usage: byteOut={ciaByteOut} cntEdges={ciaCntEdges} spEdges={ciaSpEdges} " +
                          $"CRA=${lle.Cia.PeekByte(0x400E):X2} (CRA bit6=SP-output) ICR=${lle.Cia.PeekByte(0x400D):X2}");
            sb.AppendLine($"host C128 CIA1 usage: byteOut={hostByteOut} cntEdges={hostCntEdges} spEdges={hostSpEdges}");
            sb.AppendLine($"  BOOT-phase host CIA1: cntEdges={bootHostCnt} spEdges={bootHostSp} byteOut={bootHostByte} | drive CIA cnt={bootDriveCnt} sp={bootDriveSp}");
            sb.AppendLine($"  SERIAL RECEIVE: drive received {driveByteIn} byte(s) (last=${lastDriveByteIn:X2}); host received {hostByteIn} byte(s) (last=${lastHostByteIn:X2})");
            System.Text.StringBuilder hsent = new System.Text.StringBuilder("  HOST SENT fast bytes: ");
            for (int k = 0; k < hostSentBytes.Count; k++) { hsent.Append($"{hostSentBytes[k]:X2} "); }
            sb.AppendLine(hsent.ToString());
            sb.AppendLine($"  DRIVE shifted-in bits (MSB-first per byte): {driveBits}");
            sb.AppendLine($"  DRIVE fast-serial armed? $37=${lle.Peek(0x37):X2} (bit6 set = armed); vector $02A9/$02AA=${lle.Peek(0x02A9):X2}{lle.Peek(0x02AA):X2} (expect DE9D when armed)");
            sb.AppendLine($"  DRIVE ATN-service reaches: $A7B3(service)={pcA7B3} $80CE(atn-reset)={pc80CE} $813B(LT-decode)={pc813B} $8132(set-addr)={pc8132}");
            sb.AppendLine($"  DRIVE dispatcher reaches: $9DDE(armed-hdlr)={pc9DDE} $9D8D(ICR-read)={pc9D8D} $9D94(SP-path)={pc9D94} $9DF2(VIA1/ATN-check)={pc9DF2} $9DF9(ATN-seen)={pc9DF9}  [MAME: 9DF9 x7]");
            sb.AppendLine($"  DRIVE turnaround state: $7c(ATN-seen)=${lle.Peek(0x7C):X2} $02AF(fast-gate)=${lle.Peek(0x02AF):X2} $00(jobcmd)=${lle.Peek(0x00):X2} $79(listen?)=${lle.Peek(0x79):X2} $7A(talk?)=${lle.Peek(0x7A):X2}");
            System.Text.StringBuilder dsent = new System.Text.StringBuilder("  DRIVE SENT fast bytes: ");
            for (int k = 0; k < driveSentBytes.Count; k++) { dsent.Append($"{driveSentBytes[k]:X2} "); }
            sb.AppendLine(dsent.ToString());
            sb.AppendLine($"  HOST shifted-in bits (drive->host): {hostBits}");
            sb.AppendLine("  --- host SP-out edges (does bus DATA follow the bit?) ---");
            for (int k = 0; k < spEdgeLog.Count; k++) { sb.AppendLine("    " + spEdgeLog[k]); }
            if (bootHostPcs.Count > 0)
            {
                ushort[] pcs = new ushort[bootHostPcs.Count];
                bootHostPcs.CopyTo(pcs);
                System.Array.Sort(pcs);
                System.Text.StringBuilder pcl = new System.Text.StringBuilder("  boot-stuck host PCs: ");
                for (int k = 0; k < pcs.Length && k < 40; k++) { pcl.Append($"${pcs[k]:X4} "); }
                sb.AppendLine(pcl.ToString());
                System.Text.StringBuilder by = new System.Text.StringBuilder("  host KERNAL bytes $E4E8-$E520: ");
                for (uint a = 0xE4E8; a <= 0xE520; a++) { by.Append($"{host.Peek(a):X2} "); }
                sb.AppendLine(by.ToString());
                ushort[] dpcs = new ushort[bootDrivePcs.Count];
                bootDrivePcs.CopyTo(dpcs);
                System.Array.Sort(dpcs);
                System.Text.StringBuilder dl = new System.Text.StringBuilder($"  boot-stuck DRIVE PCs ({dpcs.Length}): ");
                for (int k = 0; k < dpcs.Length && k < 60; k++) { dl.Append($"${dpcs[k]:X4} "); }
                sb.AppendLine(dl.ToString());
            }
            // Did the typed command register on the native 40-col screen ($0400)? L=12 O=15 A=1 D=4.
            bool sawLoadOnScreen = false;
            for (uint a = 0x0400; a <= 0x0400 + 1000 - 4 && !sawLoadOnScreen; a++)
            {
                if (host.Peek(a) == 12 && host.Peek(a + 1) == 15 && host.Peek(a + 2) == 1 && host.Peek(a + 3) == 4)
                {
                    sawLoadOnScreen = true;
                }
            }
            sb.AppendLine($"reachedReadyBeforeTyping={reachedReady} typed-LOAD-visible-on-screen={sawLoadOnScreen} keyboardQueueRemaining={host.Keyboard.QueuedCount}");
            sb.AppendLine($"final: hostPC=${host.ProgramCounter:X4} drivePC=${lle.ProgramCounter:X4} bus={prevBus}");
            sb.AppendLine($"drive: motorOn={lle.MotorOn} currentTrack={lle.CurrentTrack}");
            System.Text.StringBuilder zp = new System.Text.StringBuilder("drive job queue ZP $00-$0F: ");
            for (uint a = 0; a < 0x10; a++) { zp.Append($"{lle.Peek(a):X2} "); }
            sb.AppendLine(zp.ToString());
            sb.AppendLine("--- last bus transitions (oldest first) [idx | bus] ---");
            int shown = (int)(tCount < TransRing ? tCount : TransRing);
            int start = (int)(tCount < TransRing ? 0 : tPos);
            for (int k = 0; k < shown; k++)
            {
                int idx = (start + k) % TransRing;
                sb.AppendLine($"{tIdx[idx],10} | {tBus[idx],-18} | hPC=${tHpc[idx]:X4} dPC=${tDpc[idx]:X4} serdir={(tSerDir[idx] ? 1 : 0)}");
            }
            sb.Append(bootTrans.ToString());

            string outPath = Path.Combine(Path.GetTempPath(), "lle1571-c128-burst-trace.txt");
            File.WriteAllText(outPath, sb.ToString());
            TestContext.Progress.WriteLine($"C128 burst diagnostic report → {outPath} (loaded={loaded}, srqEverAsserted={srqEverAsserted})");
            Assert.Pass($"C128 burst diagnostic complete (loaded={loaded}); report at {outPath}");
        }

        // ── Loadable .d64 builder (a valid CBM filesystem with one PRG) ──

        // Build a 35-track .d64 with a single closed PRG file written through CbmDiskImage on a
        // freshly-formatted (blank) BAM/directory — exactly what the drive DOS expects to find.
        private static byte[] BuildD64WithPrg(string name, byte[] prg)
        {
            CbmDiskImage img = new CbmDiskImage(BuildBlankD64());
            img.WriteFile(name, prg);
            // CbmDiskImage mutates its backing array in place; expose it via a round-trip read.
            byte[] copy = new byte[174848];
            for (int t = 1; t <= 35; t++)
            {
                int spt = SectorsPerTrack(t);
                for (int s = 0; s < spt; s++)
                {
                    System.Span<byte> sectorSpan = new System.Span<byte>(copy, OffsetOf(t, s), 256);
                    img.ReadRawSector(t, s, sectorSpan);
                }
            }
            return copy;
        }

        // A blank, formatted 35-track .d64: valid BAM (track 18/0) with all non-directory sectors
        // free, an empty directory sector (18/1), and a disk ID. Mirrors the IecDriveTests helper.
        private static byte[] BuildBlankD64()
        {
            byte[] d = new byte[174848];
            int bam = OffsetOf(18, 0);
            d[bam + 0] = 18;   // first directory sector track
            d[bam + 1] = 1;    // first directory sector sector
            d[bam + 2] = 0x41; // DOS version 'A'
            for (int i = 0; i < 16; i++)
            {
                d[bam + 0x90 + i] = 0xA0;
            }
            d[bam + 0xA2] = (byte)'0';
            d[bam + 0xA3] = (byte)'0';
            d[bam + 0xA5] = (byte)'2';
            d[bam + 0xA6] = (byte)'A';

            for (int t = 1; t <= 35; t++)
            {
                int entry = bam + 4 + (t - 1) * 4;
                if (t == 18)
                {
                    continue; // directory track left as 0 free (allocator skips it)
                }
                int spt = SectorsPerTrack(t);
                d[entry] = (byte)spt;
                for (int s = 0; s < spt; s++)
                {
                    d[entry + 1 + (s >> 3)] |= (byte)(1 << (s & 7));
                }
            }

            int dir = OffsetOf(18, 1);
            d[dir + 0] = 0;     // last directory sector
            d[dir + 1] = 0xFF;  // all 8 slots empty
            return d;
        }

        private static int OffsetOf(int track, int sector)
        {
            int sectorsBefore = 0;
            for (int t = 1; t < track; t++)
            {
                sectorsBefore += SectorsPerTrack(t);
            }
            return (sectorsBefore + sector) * 256;
        }

        private static int SectorsPerTrack(int track)
        {
            if (track <= 17)
            {
                return 21;
            }
            if (track <= 24)
            {
                return 19;
            }
            if (track <= 30)
            {
                return 18;
            }
            return 17;
        }

        /// <summary>
        /// Diagnostic (#2 + #1): isolate the C128↔1571 command-phase turnaround bug at its CLEANEST
        /// repro — the C128's reset-time auto-boot serial probe of device 8 — WITHOUT typing any LOAD
        /// (the boot probe alone drives the LISTEN/OPEN/TALK command phase, so it hits the exact same
        /// no-turnaround stall before READY). Attaches the passive <see cref="IecBusSniffer"/> so the
        /// slow ATN command/data bytes the C128 emits are decoded straight off the wire (LISTEN/TALK/
        /// OPEN + channel + data + direction) — that decoded sequence is exactly what we diff against
        /// the MAME c128+c1571 reference. Burst wiring ON (opt-in). NOT a pass/fail gate.
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        [Explicit("Diagnostic: decode the C128 boot-time IEC command phase to the LLE 1571 via the bus sniffer")]
        public void Diag_C128_BootProbe_SnifferDecode(bool burst)
        {
            byte[]? driveRom = TryLoad1571Rom();
            C128Machine? host = TryBuildC128();
            if (driveRom == null || host == null)
            {
                Assert.Ignore("ROMs not present — C128 boot-probe sniffer diagnostic skipped.");
                return;
            }

            // PRG sentinel as in the LOAD diagnostic; the disk just needs to be present + readable so
            // the C128's boot-time device-8 probe has something to talk to.
            byte[] d64 = BuildD64WithPrg("TEST", new byte[] { 0x00, 0x20, 0xAA, 0xBB, 0xCC });
            CbmDiskImage image = new CbmDiskImage(d64);

            IECBus bus = host.IecBus;
            bus.RemoveDevice(host.Drive);                 // remove the HLE device-8 seat
            Lle1571Drive lle = new Lle1571Drive(driveRom, 8);
            lle.MountD64(image);
            bus.AddDevice(lle);
            lle.Reset();
            host.KernalTrapEnabled = false;               // force the authentic serial path
            // CONTROL KNOB: with burst=false the fast wiring is fully off, so the command phase runs
            // over slow IEC only — if it STILL corrupts, the bug is in the slow path, not burst.
            lle.BurstWiringEnabled = burst;
            host.BurstFastSerialInputsEnabled = burst;

            // Passive protocol decode straight off the wired-OR bus — works for the genuine-ROM LLE
            // drive identically to an HLE one. This is the byte-stream we compare against MAME.
            IecBusSniffer sniffer = new IecBusSniffer();
            System.Collections.Generic.List<string> proto = new System.Collections.Generic.List<string>();
            // Each decoded byte is annotated with the host FSDIR + whether the host fast-serial path is
            // pulling DATA AT THAT MOMENT — the hypothesis is that bytes after the first corrupt because
            // the CIA1 fast DATA contribution ORs onto the slow command's DATA line under ATN.
            sniffer.OnCommand += (info, raw) =>
            {
                if (proto.Count < 400)
                {
                    bool fd = (host.FastSerialContribution & IECLine.Data) != 0;
                    // Decode via the enum metadata (IecDecode) rather than hand-rolled text.
                    proto.Add($"CMD {IecDecode.Describe(info)}  [FSDIR={(host.FsDir ? 1 : 0)} fastDATA={(fd ? 1 : 0)}]");
                }
            };
            sniffer.OnData += (b, dir, eoi) => { if (proto.Count < 400) { proto.Add($"DAT {IecDecode.DescribeData(b, dir)}{(eoi ? " EOI" : string.Empty)}"); } };
            bus.AttachMonitor(sniffer);

            // RAW edge correlation: count bus edges where ATN is asserted (slow command phase in
            // progress) AND the host fast-serial path is simultaneously pulling DATA / SRQ. Any non-zero
            // count means the fast path is corrupting the concurrent slow command on the shared lines.
            // Drive CIA serial RECEIVE clocking, tagged by ATN state — WHERE does the drive shift in
            // the bits that arm fast serial? MAME never clocks the drive here because the host only
            // drives SRQ when FSDIR=1 (burst), which is never during boot/slow-command.
            long driveBitsUnderAtn = 0, driveBitsNoAtn = 0, driveBytesIn = 0;
            bool atnNow = false;
            lle.Cia.OnSerialBitInput += _ => { if (atnNow) { driveBitsUnderAtn++; } else { driveBitsNoAtn++; } };
            lle.Cia.OnSerialInput += _ => driveBytesIn++;
            // DRIVE BURST-RESPONSE accounting (whole run): does the drive's 6526 ever enter OUTPUT mode
            // and shift a fast byte BACK to the host? The host's $E414 detection loop exits early only
            // if the drive pulses the line in response. CNT-output edges = the response clock; bytesOut
            // = completed 8-bit response bytes. If these are 0, the ROM never reaches the burst-responder
            // (an input/IRQ-path divergence); if >0 but the host still times out, it is a bus-gating bug.
            // Step-1 race probe on the 8502: detection-anchor histogram + first-detect drive timestamp.
            BurstDetectProbe probe = new BurstDetectProbe();
            host.Cpu.Debugger = probe;

            long driveCntOutEdges = 0, driveSpOutEdges = 0, driveBytesOut = 0;
            // Drive-instruction timestamp of each of the first burst CNT edges → the empirical burst
            // bit-rate (delta between edges = the CIA Timer-A half-bit period actually in force), and
            // the drive-instr latency from the host's first $E414 detect entry to the drive's first
            // line drive (the number that must fit inside the host's ~$22-try detection window).
            System.Collections.Generic.List<long> cntEdgeDriveInstr = new System.Collections.Generic.List<long>();
            long firstResponseDriveInstr = -1;
            // Context captured at the FIRST burst byte the drive sends back: was SER DIR=1 (so the
            // CIA SP/CNT output actually reached the bus), and where was the host (still in its $E414
            // detection window, or already given up at the slow $E4F5 wait)?
            bool firstByteOutSerDir = false; ushort firstByteOutHostPc = 0; byte firstByteOutValue = 0;
            bool firstByteOutSeen = false;
            // After the drive sends its first burst byte, record the next distinct-consecutive drive PCs
            // (the post-send loop) — this shows WHERE the ROM waits: an internal SP-IRQ/Timer re-arm, or a
            // spin waiting for a host inter-byte handshake on the slow CLK/DATA lines.
            System.Collections.Generic.List<ushort> postByteOutPcs = new System.Collections.Generic.List<ushort>();
            bool capturingPostByte = false; ushort lastCapPc = 0xFFFF;
            // Cycle-aligned first-turnaround diff vs MAME: capture the drive PC stream (distinct-
            // consecutive) starting at the FIRST $80CE atn-reset for ~300 PCs — the command + turnaround
            // phase where MAME's drive latches TALK and ours loses it. Diff against MAME rc_drive_boot.tr.
            System.Collections.Generic.List<ushort> firstAtnPcs = new System.Collections.Generic.List<ushort>();
            bool capturingAtn = false; ushort lastAtnCapPc = 0xFFFF;
            // CNT-output edges that actually drove the bus SRQ (serDir=1) vs gated off (serDir=0).
            long cntOutWhileTalking = 0, cntOutWhileListening = 0;
            lle.Cia.OnCntOutput += _ =>
            {
                driveCntOutEdges++;
                if (lle.SerDir) { cntOutWhileTalking++; } else { cntOutWhileListening++; }
                if (cntEdgeDriveInstr.Count < 20) { cntEdgeDriveInstr.Add(probe.CurrentDriveInstr); }
                if (firstResponseDriveInstr < 0) { firstResponseDriveInstr = probe.CurrentDriveInstr; }
            };
            lle.Cia.OnSpOutput += _ => driveSpOutEdges++;
            lle.Cia.OnSerialOutput += val =>
            {
                driveBytesOut++;
                if (!firstByteOutSeen)
                {
                    firstByteOutSeen = true;
                    firstByteOutSerDir = lle.SerDir;
                    firstByteOutHostPc = host.ProgramCounter;
                    firstByteOutValue = val;
                    capturingPostByte = true;
                }
            };
            // Whole-run (NOT ATN-gated) host SRQ drive: does our C128 toggle bus SRQ outside burst?
            long hostSrqDrivenTotal = 0, busSrqEdgesTotal = 0;

            long atnEdges = 0, atnEdgesFsdir = 0, atnEdgesFastData = 0, atnEdgesFastSrq = 0;
            // DRIVE-side fast contribution under ATN: does the 1571's own CIA pull DATA/SRQ (i.e. it
            // flipped to TALK / armed fast) WHILE it should still be receiving the slow command?
            long atnEdgesDriveSerDir = 0, atnEdgesDriveFastData = 0, atnEdgesDriveFastSrq = 0;
            // Raw bus lines under ATN — catches the case where NEITHER fast path drives DATA but SRQ is
            // toggling on the wire (the IRQ-storm / slow-handshake-timing suspect).
            long atnEdgesBusData = 0, atnEdgesBusSrq = 0;
            bus.OnBusActivity += (prev, cur) =>
            {
                // Whole-run SRQ accounting (both ATN states).
                if (((prev ^ cur) & IECLine.Srq) != 0) { busSrqEdgesTotal++; }
                if ((host.FastSerialContribution & IECLine.Srq) != 0) { hostSrqDrivenTotal++; }
                atnNow = (cur & IECLine.Atn) != 0;
                if (!atnNow)
                {
                    return;
                }
                atnEdges++;
                if (host.FsDir) { atnEdgesFsdir++; }
                IECLine fast = host.FastSerialContribution;
                if ((fast & IECLine.Data) != 0) { atnEdgesFastData++; }
                if ((fast & IECLine.Srq) != 0) { atnEdgesFastSrq++; }
                if (lle.SerDir) { atnEdgesDriveSerDir++; }
                IECLine driveFast = lle.FastSerialContribution;
                if ((driveFast & IECLine.Data) != 0) { atnEdgesDriveFastData++; }
                if ((driveFast & IECLine.Srq) != 0) { atnEdgesDriveFastSrq++; }
                if ((cur & IECLine.Data) != 0) { atnEdgesBusData++; }
                if ((cur & IECLine.Srq) != 0) { atnEdgesBusSrq++; }
            };

            // Drive command-phase decision-point counts (same anchors as Diag_C128_LoadOverBus_TraceBurst,
            // so the two diagnostics are directly comparable). MAME reference: set-addr $8132 x5.
            long pcA7B3 = 0, pc80CE = 0, pc813B = 0, pc8132 = 0, pc9DF9 = 0, pc9D94 = 0, pc9DDE = 0;
            long driveInstr = 0;
            lle.OnDriveStep += pc =>
            {
                driveInstr++;
                probe.CurrentDriveInstr = driveInstr;   // share the drive clock with the host-side probe
                if (capturingPostByte && postByteOutPcs.Count < 120 && pc != lastCapPc)
                {
                    postByteOutPcs.Add(pc);
                    lastCapPc = pc;
                }
                if (pc == 0x80CE && !capturingAtn && firstAtnPcs.Count == 0) { capturingAtn = true; }
                if (capturingAtn && firstAtnPcs.Count < 300 && pc != lastAtnCapPc)
                {
                    firstAtnPcs.Add(pc);
                    lastAtnCapPc = pc;
                }
                switch (pc)
                {
                    case 0xA7B3: pcA7B3++; break; case 0x80CE: pc80CE++; break; case 0x813B: pc813B++; break;
                    case 0x8132: pc8132++; break; case 0x9DF9: pc9DF9++; break; case 0x9D94: pc9D94++; break;
                    case 0x9DDE: pc9DDE++; break;
                }
            };

            // NO keyboard typing. Run a fixed budget and let the reset-time auto-boot probe drive the
            // bus; note (informationally) whether READY is ever reached.
            byte[] readyCodes = { 18, 5, 1, 4, 25 };  // R E A D Y in screen codes
            bool reachedReady = false;
            int ranInstrK = 0;
            for (int i = 0; i < 100 && !reachedReady; i++)
            {
                host.Run(200_000);
                ranInstrK += 200;
                reachedReady = ScreenContains(host, 0x0400, readyCodes);
            }

            // If the editor reached READY, type LOAD"TEST",8,1 and see whether the sentinel PRG
            // (loads to $2000 = AA BB CC) actually lands in C128 RAM — i.e. a full LOAD COMPLETES.
            bool loaded = false;
            if (reachedReady)
            {
                IMatrixKeyboardMachine kb = host;
                const string command = "LOAD\"TEST\",8,1\r";
                for (int i = 0; i < command.Length; i++) { kb.QueueChar(command[i]); }
                for (int i = 0; i < 800 && !loaded; i++)
                {
                    host.Run(8_000);
                    loaded = host.Peek(0x2000) == 0xAA && host.Peek(0x2002) == 0xCC;
                }
            }

            bus.AttachMonitor(null);
            host.Cpu.Debugger = null;

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.AppendLine($"reachedReady={reachedReady} loaded={loaded} ranInstr~={ranInstrK}k hostPC=${host.ProgramCounter:X4} drivePC=${lle.ProgramCounter:X4} bus={bus.BusState}");
            sb.AppendLine($"drive command-phase PCs: $A7B3(service)={pcA7B3} $80CE(atn-reset)={pc80CE} $813B(LT-decode)={pc813B} $8132(set-addr)={pc8132}  [MAME set-addr x5]");
            sb.AppendLine($"drive dispatcher: $9DF9(ATN-seen)={pc9DF9} $9D94(SP/fast)={pc9D94} $9DDE(armed-hdlr)={pc9DDE}");
            sb.AppendLine($"drive turnaround state: $7c(ATN-seen)=${lle.Peek(0x7C):X2} $79(listen?)=${lle.Peek(0x79):X2} $7A(talk?)=${lle.Peek(0x7A):X2} $37(fast-armed)=${lle.Peek(0x37):X2}");
            sb.AppendLine($"DRIVE burst RESPONSE: bytesOut={driveBytesOut} cntOutEdges={driveCntOutEdges} spOutEdges={driveSpOutEdges}  (0 = drive never enters burst-output responder; >0 = it sends but host may not latch)");
            sb.AppendLine($"  first byte-out: value=${firstByteOutValue:X2} serDir={firstByteOutSerDir} hostPC=${firstByteOutHostPc:X4}  | cntOut talking(driven)={cntOutWhileTalking} listening(gated-off)={cntOutWhileListening}  (host should be in the $E414-$E421 detect loop, serDir MUST be 1 to reach the bus)");
            System.Text.StringBuilder pcb = new System.Text.StringBuilder();
            for (int i = 0; i < postByteOutPcs.Count; i++) { pcb.Append('$').Append(postByteOutPcs[i].ToString("X4")).Append(' '); }
            sb.AppendLine($"  post-first-byte drive PCs (distinct-consecutive, {postByteOutPcs.Count}): {pcb}");
            // ── STEP 1: the detection-window RACE, quantified ──
            // Host fast-serial DETECTION resolution + turnaround path counts. MAME: $E41D early-exit
            // (FAST) dominates and $E4F5 is NEVER hit; ours is expected to show $E423 timeouts (SLOW)
            // and $E4F5 spins. The window is ~$22 (34) tries of $E569 (~10 cyc each) ≈ 340 host cycles.
            sb.AppendLine($"STEP1 host detect: $E414(loop)={probe.E414} entries={probe.DetectEntries} $E41D(early-exit=FAST)={probe.E41D} $E423(timeout=SLOW)={probe.E423} | turnaround $E4D2(fast)={probe.E4D2} $E4F5(slow-wait)={probe.E4F5} $E3B6(burst-recv)={probe.E3B6}");
            // Latency: drive instructions from the host's FIRST detect entry to the drive's FIRST line
            // drive. If this is >> ~340 (the window), the drive responds too late → host times out → SLOW.
            long latency = (probe.FirstDetectDriveInstr >= 0 && firstResponseDriveInstr >= 0) ? firstResponseDriveInstr - probe.FirstDetectDriveInstr : -1;
            sb.AppendLine($"STEP1 race: firstDetect@driveInstr={probe.FirstDetectDriveInstr} firstResponse@driveInstr={firstResponseDriveInstr} LATENCY={latency} driveInstr (window≈340 host cyc; >>340 = too late)");
            // Empirical burst bit-rate: drive-instr delta between consecutive CNT edges = the CIA
            // Timer-A half-bit period actually in force. Real 1571 burst paces ~ a few cycles/half-bit.
            System.Text.StringBuilder edb = new System.Text.StringBuilder();
            for (int i = 1; i < cntEdgeDriveInstr.Count; i++) { edb.Append(cntEdgeDriveInstr[i] - cntEdgeDriveInstr[i - 1]).Append(' '); }
            sb.AppendLine($"STEP1 burst bit-rate (driveInstr deltas between {cntEdgeDriveInstr.Count} CNT edges): {edb}");
            System.Text.StringBuilder atnb = new System.Text.StringBuilder();
            for (int i = 0; i < firstAtnPcs.Count; i++) { atnb.Append('$').Append(firstAtnPcs[i].ToString("X4")).Append(' '); }
            sb.AppendLine($"STEP1 first-$80CE drive PCs (distinct-consecutive, {firstAtnPcs.Count}) — diff vs MAME rc_drive_boot.tr first $80CE:");
            sb.AppendLine($"  {atnb}");
            // VIA2 (disk-controller 6522) Timer-1 — the armed-mode fast pacing source ($1C05/$1C07=$40).
            // Latch $1C06/$1C07 (no side effects), ACR $1C0B (bit6 = T1 free-run), IER $1C0E. The IRQ
            // cadence = T1 period; if it fires far more often than MAME's ~16384 cyc it steals the
            // cycles the slow ATN bit-bang needs.
            long irqEvery = pc9DDE > 0 ? driveInstr / pc9DDE : 0;
            sb.AppendLine($"drive VIA2 T1: latch=${lle.Peek(0x1C07):X2}{lle.Peek(0x1C06):X2} ACR=${lle.Peek(0x1C0B):X2} IER=${lle.Peek(0x1C0E):X2}  | driveInstr={driveInstr} 9DDE-irqs={pc9DDE} ~instr/irq={irqEvery}");
            sb.AppendLine($"drive: currentTrack={lle.CurrentTrack}");
            sb.AppendLine($"ATN-phase edge correlation: atnEdges={atnEdges}");
            sb.AppendLine($"  HOST  fast: withFSDIR={atnEdgesFsdir} fastDATA={atnEdgesFastData} fastSRQ={atnEdgesFastSrq}");
            sb.AppendLine($"  DRIVE fast: withSERDIR={atnEdgesDriveSerDir} fastDATA={atnEdgesDriveFastData} fastSRQ={atnEdgesDriveFastSrq}  (>0 fastDATA = the drive pulls DATA while receiving the slow command -> self-corruption)");
            sb.AppendLine($"  BUS   under ATN: DATA={atnEdgesBusData} SRQ={atnEdgesBusSrq}  (SRQ>0 while ATN = fast clock toggling during the slow command phase)");
            sb.AppendLine($"  WHOLE RUN: busSrqEdges={busSrqEdgesTotal} hostDroveSrq(edges seen asserted)={hostSrqDrivenTotal}  (MAME: host drives SRQ only when FSDIR=1)");
            sb.AppendLine($"  DRIVE CIA shift-in: bitsUnderATN={driveBitsUnderAtn} bitsNoATN(boot/idle)={driveBitsNoAtn} bytesIn={driveBytesIn}  (>0 = the drive clocked fast bits -> can arm fast serial)");
            sb.AppendLine($"--- decoded IEC protocol on the wire ({proto.Count} events; expect e.g. CMD Listen a8 / CMD Open a0 / DAT 'T' 'E' 'S' 'T' / CMD Unlisten / CMD Talk a8 / turnaround) ---");
            for (int i = 0; i < proto.Count; i++)
            {
                sb.AppendLine("  " + proto[i]);
            }

            string report = Path.Combine(Path.GetTempPath(), $"lle1571-c128-bootprobe-sniffer-{(burst ? "burst" : "slow")}.txt");
            File.WriteAllText(report, sb.ToString());
            TestContext.Out.WriteLine($"C128 boot-probe sniffer decode (burst={burst}) → {report} (reachedReady={reachedReady}, protoEvents={proto.Count})");
        }

        /// <summary>
        /// ROUND-7 / Option-#1 validation: the VICE-style WHOLE-BYTE fast-serial (burst) path. The
        /// bit-level fast wiring (which collides with the slow ATN handshake on the shared DATA line) is
        /// turned OFF; instead the two 6526 SDR registers are cross-wired CIA-to-CIA exactly as VICE's
        /// <c>c128fastiec_fast_cpu_write</c> / <c>iec_fast_drive_write</c> do: a host SDR write (when
        /// FSDIR=1) hands the whole byte to the drive CIA; a drive SDR write hands it back to CIA1. The
        /// IEC DATA/SRQ wires carry only the SLOW protocol (ATN command + capability-detection DATA).
        /// PASS = the C128 reaches READY and a burst LOAD completes — i.e. CP/M's burst data path works.
        /// </summary>
        [Test]
        [Explicit("Validation harness for the whole-byte burst path; run on demand.")]
        public void Diag_C128_BootProbe_WholeByteFastSerial()
        {
            byte[]? driveRom = TryLoad1571Rom();
            C128Machine? host = TryBuildC128();
            if (driveRom == null || host == null)
            {
                Assert.Ignore("ROMs not present — whole-byte burst validation skipped.");
                return;
            }

            byte[] d64 = BuildD64WithPrg("TEST", new byte[] { 0x00, 0x20, 0xAA, 0xBB, 0xCC });
            CbmDiskImage image = new CbmDiskImage(d64);
            IECBus bus = host.IecBus;
            bus.RemoveDevice(host.Drive);
            Lle1571Drive lle = new Lle1571Drive(driveRom, 8);
            lle.MountD64(image);
            bus.AddDevice(lle);
            lle.Reset();
            host.KernalTrapEnabled = false;

            // HYBRID (refined design): bit-level SEND stays ON (talker drives bus DATA/SRQ, so the
            // KERNAL's slow-DATA capability detection still works) but the RECEIVE side is whole-byte
            // (the listener does NOT clock its CIA from the bus — that bit-level receive is the proven
            // collision with the slow ATN command). The whole byte arrives via DeliverFastSerialByte.
            lle.BurstWiringEnabled = true;
            lle.BurstReceiveWholeByte = true;
            host.BurstFastSerialInputsEnabled = true;
            host.BurstReceiveWholeByte = true;
            // The drive's 1/2 MHz is now driven by the ROM via VIA1 PA5 (Lle1571Drive.OnVia1PortAOutput);
            // the ROM raises it to 2 MHz for the C128 burst. No hardcoded multiplier here.

            // WHOLE-BYTE cross-wire (VICE c128fastiec): host SDR write (FSDIR=1 talker) -> drive CIA;
            // drive SDR write -> host CIA1. DeliverFastSerialByte accepts only when the peer is a
            // listener (serial port in input mode), exactly as VICE's ciacore_set_sdr guards.
            // Counts: SDR-write ATTEMPTS (the ROM queued a fast byte) vs ACCEPTED deliveries (peer was a
            // listener). Drops (attempt but not accepted) = the peer was in output mode at that instant —
            // a direction/timing mismatch. Stalled-after-1 with low attempts = the ROM stopped writing
            // SDR (protocol stall); high attempts but low accepted = an input-mode/timing drop problem.
            long hostSdrWrites = 0, driveSdrWrites = 0, hostToDrive = 0, driveToHost = 0;
            host.Cia1.OnSdrWrite += b => { hostSdrWrites++; if (host.FsDir && lle.Cia.DeliverFastSerialByte(b)) { hostToDrive++; } };
            lle.Cia.OnSdrWrite += b => { driveSdrWrites++; if (host.Cia1.DeliverFastSerialByte(b)) { driveToHost++; } };

            // VICE-style "assume fast": force the host's per-device fast flag to stay set so it commits to
            // burst (the bus-level detection can't see the whole-byte channel).
            ForceFastDetect forceFast = new ForceFastDetect(host);
            host.Cpu.Debugger = forceFast;

            // Trace the drive's command-loop decisions: $8155 (loop-back test "ATN still asserted?"),
            // $80FA (receive next byte), $815A (ATN released → process addressed action), $816E (LISTEN+
            // armed → send $00 ack), $8171 (→ dispatch $8342). Tells us whether the drive ever loops for
            // the secondary or bails to the addressed-action path after only LISTEN.
            long pc8155 = 0, pc80FA = 0, pc815A = 0, pc816E = 0, pc8171 = 0;
            // Bus ATN edge log with drive PC, to see exactly when ATN releases vs the command bytes.
            System.Collections.Generic.List<string> atnLog = new System.Collections.Generic.List<string>();
            bus.OnBusActivity += (prev, cur) =>
            {
                if (((prev ^ cur) & IECLine.Atn) != 0 && atnLog.Count < 30)
                {
                    bool atnNow = (cur & IECLine.Atn) != 0;
                    atnLog.Add($"ATN{(atnNow ? "↓asserted" : "↑released")}@hostPC=${host.ProgramCounter:X4},drivePC=${lle.ProgramCounter:X4}");
                }
            };
            lle.OnDriveStep += pc =>
            {
                switch (pc) { case 0x8155: pc8155++; break; case 0x80FA: pc80FA++; break; case 0x815A: pc815A++; break; case 0x816E: pc816E++; break; case 0x8171: pc8171++; break; }
            };

            // Drive command-phase counters — did whole-byte RECEIVE (no bus collision) reduce the
            // $80CE atn-reset storm that wipes the LISTEN/TALK latch? (bit-level burst showed $80CE x7.)
            long wb80CE = 0, wb8132 = 0, wb8126TalkSet = 0;
            // Capture the actual command bytes the drive RECEIVES under ATN: $80FD is the instruction
            // right after `jsr $82CA` returns the byte in A (cmp #$3F). This shows whether the TALK
            // command ($40..$5F) ever reaches the drive at all.
            System.Collections.Generic.List<byte> rxCmdBytes = new System.Collections.Generic.List<byte>();
            // Count bus CLK edges per received command byte: the slow receive expects 8 CLK edges/byte;
            // a corrupted (left-shifted) byte should show 9 (one spurious leading edge at the turnaround).
            long clkEdges = 0, dataEdges = 0;
            bus.OnBusActivity += (prev, cur) =>
            {
                if (((prev ^ cur) & IECLine.Clk) != 0) { clkEdges++; }
                if (((prev ^ cur) & IECLine.Data) != 0) { dataEdges++; }
            };
            System.Collections.Generic.List<long> clkAtByte = new System.Collections.Generic.List<long>();
            System.Collections.Generic.List<long> dataAtByte = new System.Collections.Generic.List<long>();
            lle.OnDriveStep += pc =>
            {
                switch (pc) { case 0x80CE: wb80CE++; break; case 0x8132: wb8132++; break; case 0x8126: wb8126TalkSet++; break; }
                if (pc == 0x80FD && rxCmdBytes.Count < 40)
                {
                    rxCmdBytes.Add(lle.Cpu.Registers.State.A);
                    clkAtByte.Add(clkEdges);
                    dataAtByte.Add(dataEdges);
                }
            };

            byte[] readyCodes = { 18, 5, 1, 4, 25 };
            bool reachedReady = false;
            int ranInstrK = 0;
            for (int i = 0; i < 100 && !reachedReady; i++)
            {
                host.Run(200_000);
                ranInstrK += 200;
                reachedReady = ScreenContains(host, 0x0400, readyCodes);
            }

            bool loaded = false;
            if (reachedReady)
            {
                IMatrixKeyboardMachine kb = host;
                const string command = "LOAD\"TEST\",8,1\r";
                for (int i = 0; i < command.Length; i++) { kb.QueueChar(command[i]); }
                for (int i = 0; i < 800 && !loaded; i++)
                {
                    host.Run(8_000);
                    loaded = host.Peek(0x2000) == 0xAA && host.Peek(0x2002) == 0xCC;
                }
            }

            host.Cpu.Debugger = null;

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.AppendLine($"WHOLE-BYTE burst: reachedReady={reachedReady} loaded={loaded} ranInstr~={ranInstrK}k hostPC=${host.ProgramCounter:X4} drivePC=${lle.ProgramCounter:X4} forcedFast={forceFast.Forced}");
            sb.AppendLine($"  SDR writes (attempts): host={hostSdrWrites} drive={driveSdrWrites}  | delivered (accepted): host->drive={hostToDrive} drive->host={driveToHost}  | drops: h2d={hostSdrWrites - hostToDrive} d2h={driveSdrWrites - driveToHost}");
            sb.AppendLine($"  final: hostFSDIR={host.FsDir} hostCia1inputMode={host.Cia1.SerialInputMode} driveSerDir={lle.SerDir} driveCiaInputMode={lle.Cia.SerialInputMode}");
            sb.AppendLine($"  drive command-phase: $80CE(atn-reset)={wb80CE} $8126(set-TALK)={wb8126TalkSet} $8132(set-LISTEN)={wb8132} | final $79(listen)=${lle.Peek(0x79):X2} $7A(talk)=${lle.Peek(0x7A):X2} $37(armed)=${lle.Peek(0x37):X2}  [bit-level burst was $80CE x7]");
            System.Text.StringBuilder rxb = new System.Text.StringBuilder();
            for (int i = 0; i < rxCmdBytes.Count; i++) { rxb.Append('$').Append(rxCmdBytes[i].ToString("X2")).Append(' '); }
            sb.AppendLine($"  drive RECEIVED command bytes under ATN ({rxCmdBytes.Count}): {rxb} (LISTEN=$2x $3F=UNLISTEN TALK=$4x $5F=UNTALK 2nd=$6x)");
            System.Text.StringBuilder ceb = new System.Text.StringBuilder();
            for (int i = 1; i < clkAtByte.Count; i++) { ceb.Append($"${rxCmdBytes[i]:X2}:clk={clkAtByte[i] - clkAtByte[i - 1]},data={dataAtByte[i] - dataAtByte[i - 1]} "); }
            sb.AppendLine($"  bus edges per received byte (8 CLK expected; 9 = spurious leading edge): {ceb}");
            sb.AppendLine($"  drive cmd-loop: $8155(loopback-test)={pc8155} $80FA(recv-next)={pc80FA} $815A(ATN-released)={pc815A} $816E(LISTEN+armed→ack)={pc816E} $8171(→dispatch)={pc8171}");
            sb.AppendLine($"  WHOLE-RUN bus edges: CLK={clkEdges} DATA={dataEdges}  (millions = a line is OSCILLATING → host $DD00 debounce never settles)");
            System.Text.StringBuilder al = new System.Text.StringBuilder();
            for (int i = 0; i < atnLog.Count; i++) { al.Append(atnLog[i]).Append("  "); }
            sb.AppendLine($"  ATN edges: {al}");
            string report = Path.Combine(Path.GetTempPath(), "lle1571-c128-wholebyte.txt");
            File.WriteAllText(report, sb.ToString());
            TestContext.Out.WriteLine($"WHOLE-BYTE burst → {report} (reachedReady={reachedReady}, loaded={loaded}, h2d={hostToDrive}, d2h={driveToHost})");
        }

        // Control-flow tracer for the CP/M boot diagnostic: records the 8502 PC stream collapsed to
        // distinct-consecutive values, skipping the editor input-wait spin so the captured list
        // naturally freezes on the boot routine's tail once the machine reaches that loop.
        private sealed class CpmBootPcFlow : RetroCore.CPU.Base.IDebuggerHost
        {
            public readonly System.Collections.Generic.List<ushort> Flow = new System.Collections.Generic.List<ushort>();
            public bool SawBootCode;       // PC entered $0B00-$0BFF (boot code began)
            public bool IoinitReturned;    // PC reached $0B0D (the boot code AFTER JSR $FF84 returned)
            public bool ReachedJmpFfd0;    // PC reached $0B21 (the boot's final JMP $FFD0)
            public bool ReachedFfd0;       // PC reached $FFD0 (the CP/M 8502->Z80 hand-off entry)
            public long IoinitInstrs;      // instructions spent inside IOINIT raster loops ($E142/$E147 bands)
            private bool _capturing;
            private const int Cap = 4000;

            // The 6502 calls ShouldBreak(pc) before every instruction fetch. Flag the key boot milestones
            // and capture the boot tail (skipping the IOINIT raster-sync polls) so we can see whether the
            // boot gets PAST IOINIT to the MMU setup + JMP $FFD0 + the Z80 hand-off.
            public bool ShouldBreak(uint pc)
            {
                ushort p = (ushort)pc;
                if (!_capturing && p >= 0x0B00 && p <= 0x0BFF) { _capturing = true; SawBootCode = true; }
                if (p == 0x0B0D) { IoinitReturned = true; }
                if (p == 0x0B21) { ReachedJmpFfd0 = true; }
                if (p == 0xFFD0) { ReachedFfd0 = true; }
                if (p >= 0xE142 && p <= 0xE153) { IoinitInstrs++; }
                if (_capturing && (p < 0xE142 || p > 0xE153) && Flow.Count < Cap)
                {
                    if (Flow.Count == 0 || Flow[Flow.Count - 1] != p) { Flow.Add(p); }
                }
                return false;
            }

            public void OnInstructionExecuted(uint pc, RetroCore.Debugger.Abstractions.InstructionFlags flags) { }
        }

        // ROUND 8c (2026-07-03): per-instruction Z80 PC histogram. The Z80 CP/M BIOS lives at
        // $0000-$0FFF; the CCP runs from the TPA ($0100 in the CP/M bank, i.e. PC >= $1000 in our flat
        // view is NOT it — CP/M's TPA is bank-1 $0100, but the BIOS jump to the CCP still shows as a PC
        // OUTSIDE the $0000-$0FFF BIOS band). TpaEntries counts any PC >= $1000; MaxPc is the highest PC
        // reached. If TpaEntries stays 0 the Z80 never left the BIOS — the cold boot never jumped to the
        // CCP. The histogram's hottest addresses pinpoint the BIOS cold-boot loop that re-requests sectors.
        private sealed class Z80PcHist : RetroCore.CPU.Base.IDebuggerHost
        {
            public readonly System.Collections.Generic.Dictionary<ushort, long> Hist = new System.Collections.Generic.Dictionary<ushort, long>();
            public long TpaEntries;
            public ushort MaxPc;
            // ROUND 8g: capture the RUNNING code bytes bank-aware. ShouldBreak fires with the LIVE bank, so
            // reading bytes at execution time yields the actual executing loader (regardless of C128 Z80
            // banking). Capture a 3-byte window at each executed PC in the $0000-$0FFF loader region so the
            // opcode + operands are recovered; offline-disassemble the reconstructed map to find the branch.
            public readonly System.Collections.Generic.Dictionary<ushort, byte> Code = new System.Collections.Generic.Dictionary<ushort, byte>();
            private readonly RetroCore.CPU.Base.CpuBase _z80;
            public Z80PcHist(RetroCore.CPU.Base.CpuBase z80) { _z80 = z80; }
            // ROUND 8h: bank-correct snapshot of the loader state $FD00-$FD08 taken AT the continue/restart
            // decision ($0464: LD A,($FD06)/OR A/JR NZ). Captured inside the hook so the ACTIVE bank is the
            // loader's. Records the values $FD06 takes there and the first/last full snapshot.
            public readonly System.Collections.Generic.Dictionary<byte, long> Fd06AtDecision = new System.Collections.Generic.Dictionary<byte, long>();
            public byte[]? FdFirst;
            public byte[]? FdLast;
            public long Hits0464;
            // ROUND 8d: a ring of the last N control-flow points (only NON-sequential PCs = jumps/calls/rets,
            // so the trace shows control flow, not straight-line runs). Reveals the repeating macro-cycle the
            // CP/M cold boot is stuck in so we can find the branch that should have exited to the CCP.
            public readonly ushort[] FlowRing = new ushort[8192];
            public int FlowPos;
            public long FlowLen;
            private ushort _prev;
            // ROUND 8i: capture the FIRST 16384 branch targets (the clean boot from the start) — the ring
            // only holds the last 8192 (deep in the stall). The top-level module-load loop + its loop-back
            // is visible here, before the re-read cycle muddies it.
            public readonly ushort[] FlowStart = new ushort[16384];
            public int FlowStartLen;
            public bool ShouldBreak(uint pc)
            {
                ushort p = (ushort)pc;
                if (p > MaxPc) { MaxPc = p; }
                if (p >= 0x1000) { TpaEntries++; }
                Hist.TryGetValue(p, out long c); Hist[p] = c + 1;
                // Bank-correct loader-state snapshot at the continue/restart decision.
                if (p == 0x0464)
                {
                    Hits0464++;
                    byte fd06 = _z80.ReadByteForDebugger(0xFD06);
                    Fd06AtDecision.TryGetValue(fd06, out long fc); Fd06AtDecision[fd06] = fc + 1;
                    byte[] snap = new byte[9];
                    for (int k = 0; k < 9; k++) { snap[k] = _z80.ReadByteForDebugger((ushort)(0xFD00 + k)); }
                    if (FdFirst == null) { FdFirst = snap; }
                    FdLast = snap;
                }
                // Capture the running code bytes (opcode + up to 2 operand bytes) in the loader region.
                if (p < 0x1000)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        ushort a = (ushort)(p + k);
                        if (a < 0x1000 && !Code.ContainsKey(a)) { Code[a] = _z80.ReadByteForDebugger(a); }
                    }
                }
                // Record only control-flow discontinuities (target != prev+1/2/3 → a jump/call/ret).
                int delta = p - _prev;
                if (delta < 0 || delta > 3)
                {
                    FlowRing[FlowPos] = p;
                    FlowPos = (FlowPos + 1) & 8191;
                    FlowLen++;
                    if (FlowStartLen < FlowStart.Length) { FlowStart[FlowStartLen++] = p; }
                }
                _prev = p;
                return false;
            }
            public void OnInstructionExecuted(uint pc, RetroCore.Debugger.Abstractions.InstructionFlags flags) { }
        }

        // VICE-style "assume fast" detection bridge: the C128 KERNAL's capability detection ($E414)
        // clears the per-device fast flag $0A1C bit7 on timeout (at $E430: `and #$7F / sta $0A1C`). When
        // the fast bytes travel the whole-byte channel (never the bus), that bus-level detection can't
        // see the drive, so we force the flag back ON right after the clear — exactly VICE's model where
        // fast serial is assumed to work and the bus-level detection is not simulated. Whole-byte-only.
        private sealed class ForceFastDetect : RetroCore.CPU.Base.IDebuggerHost
        {
            private readonly C128Machine _host;
            public long Forced;
            public ForceFastDetect(C128Machine host) { _host = host; }
            public bool ShouldBreak(uint pc)
            {
                // $E433 = the instruction right after `sta $0A1C` on the detection-timeout path. Re-set
                // bit7 so the device stays marked fast.
                if ((ushort)pc == 0xE433)
                {
                    byte v = _host.Peek(0x0A1C);
                    if ((v & 0x80) == 0) { _host.Poke(0x0A1C, (byte)(v | 0x80)); Forced++; }
                }
                return false;
            }
            public void OnInstructionExecuted(uint pc, RetroCore.Debugger.Abstractions.InstructionFlags flags) { }
        }

        // Step-1 burst race probe: attached to the 8502, it counts the fast-serial DETECTION anchors
        // ($E414 loop start, $E41D early-exit = drive responded = FAST, $E423 timeout = SLOW) and the
        // two turnaround paths ($E4D2 fast send vs $E4F5 slow wait). It also timestamps (in DRIVE
        // instructions) the moment the host first enters the detection loop, so the diagnostic can
        // measure how many drive cycles elapse before the drive first drives the bus in response —
        // i.e. whether the drive's response fits inside the host's ~$22-try window.
        private sealed class BurstDetectProbe : RetroCore.CPU.Base.IDebuggerHost
        {
            public long E414, E41D, E423, E4D2, E4F5, E3B6;   // anchor hit counts
            public long DetectEntries;                        // times the host entered $E414 fresh
            public long CurrentDriveInstr;                    // updated each drive step (shared clock)
            public long FirstDetectDriveInstr = -1;           // drive-instr when host first hit $E414
            private bool _inDetect;

            public bool ShouldBreak(uint pc)
            {
                ushort p = (ushort)pc;
                switch (p)
                {
                    case 0xE414:
                        E414++;
                        if (!_inDetect) { _inDetect = true; DetectEntries++; if (FirstDetectDriveInstr < 0) { FirstDetectDriveInstr = CurrentDriveInstr; } }
                        break;
                    case 0xE41D: E41D++; _inDetect = false; break;   // early exit = FAST detected
                    case 0xE423: E423++; _inDetect = false; break;   // timeout = SLOW (clears $0A1C bit7)
                    case 0xE4D2: E4D2++; break;                      // fast byte-send turnaround (MAME path)
                    case 0xE4F5: E4F5++; break;                      // slow wait-for-CLK turnaround (our hang)
                    case 0xE3B6: E3B6++; break;                      // burst data-receive loop
                }
                return false;
            }

            public void OnInstructionExecuted(uint pc, RetroCore.Debugger.Abstractions.InstructionFlags flags) { }
        }

        // Locate the real C128 CP/M Plus system disk (GCR .d64) shipped under the user's Documents.
        // The CP/M boot disk is GCR (1541 format) — it boots over the slow IEC path the LLE 1571 already
        // serves; the WD1770/MFM side is only for foreign disks, NOT the CP/M boot. Returns null if absent.
        private static string? FindCpmSystemDisk()
        {
            string docs = System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments);
            string[] candidates =
            {
                Path.Combine(docs, "RetroCore", "Machines", "C128", "Disks", "cpm.system.622-3282252.d64"),
                Path.Combine(docs, "RetroCore", "Machines", "C128", "Disks", "cpm.system.d64"),
            };
            for (int i = 0; i < candidates.Length; i++)
            {
                if (File.Exists(candidates[i]))
                {
                    return candidates[i];
                }
            }
            return null;
        }

        /// <summary>
        /// Diagnostic (CP/M boot path, step 1): mount the REAL C128 CP/M Plus system disk (GCR .d64) on
        /// the genuine-ROM LLE 1571, run the real C128 KERNAL from reset over the working slow IEC path,
        /// and observe how far the CP/M auto-boot gets — does the C128 read the boot sector (drive seeks),
        /// hand off to the Z80 (MMU $D505 bit 0 → IsZ80Active), and where does it end up? This maps what
        /// the CP/M-sign-on path still needs (boot-sector exec / Z80 I/O map / KERNAL↔Z80 hand-off).
        /// Self-skips when the C128/1571 ROMs or the CP/M disk are absent. NOT a pass/fail gate.
        /// </summary>
        [Test]
        [Explicit("Diagnostic: trace the real C128 CP/M auto-boot from the real cpm.system.d64 over the LLE 1571")]
        public void Diag_C128_CpmAutoBoot_RealDisk()
        {
            byte[]? driveRom = TryLoad1571Rom();
            C128Machine? host = TryBuildC128();
            if (driveRom == null || host == null)
            {
                Assert.Ignore("C128 or 1571 ROMs not present — skipping the CP/M auto-boot diagnostic.");
                return;
            }
            string? cpmPath = FindCpmSystemDisk();
            if (cpmPath == null)
            {
                Assert.Ignore("cpm.system.622-3282252.d64 not present under <Documents>\\RetroCore\\Machines\\C128\\Disks — skipping.");
                return;
            }

            CbmDiskImage image = new CbmDiskImage(File.ReadAllBytes(cpmPath));
            IECBus bus = host.IecBus;
            bus.RemoveDevice(host.Drive);
            Lle1571Drive lle = new Lle1571Drive(driveRom, 8);
            lle.MountD64(image);
            bus.AddDevice(lle);
            lle.Reset();
            host.KernalTrapEnabled = false;   // authentic IEC path
            // FINDING (2026-06-26): with burst WIRING off but the ROM-driven 2 MHz fix active, the CP/M boot
            // gets FURTHEST — reads the boot sector (CBM), runs the boot code, JMP $FFD0, starts the Z80, and
            // the 8502 CP/M loader runs ($CDxx/$F7xx + the $02Axx fast-serial vectors), drive reading. The
            // bit-level burst WIRING is counterproductive here: it keeps the drive armed at 2 MHz during the
            // GCR sector read (7.4M vs 0.3M steps@2MHz), corrupting it (boot sector → garbage, track-35 seek).
            // So leave the wiring OFF; the remaining piece is completing the CPM+.SYS fast-serial transfer
            // without the arming breaking the GCR read.
            // ROUND 7q: byte-ready is now clock-independent (VICE-aligned — no 2 MHz suppression). Burst on
            // to check whether the 2 MHz GCR data-block read now decodes (boot sector → CBM).
            lle.BurstWiringEnabled = true;
            lle.BurstReceiveWholeByte = true;
            host.BurstFastSerialInputsEnabled = true;
            host.BurstReceiveWholeByte = true;
            // ROUND 7s: trace the multi-sector CPM+.SYS load — count burst bytes the drive ships, the
            // tracks it visits, and the Z80↔8502 bounce (one switch per sector load via $D505).
            long driveBurstBytes = 0;
            System.Collections.Generic.List<int> tracksVisited = new System.Collections.Generic.List<int>();
            // ROUND 7u: capture the drive→host burst byte STREAM (bounded) so we can see the per-sector
            // framing and the STATUS byte that prefixes each block. The C128 fast-serial block read sends
            // a status byte then the sector payload; a non-zero status = a failed GCR read the loader will
            // reject. Capture the first ~8 KB (≈30 blocks) for offline framing analysis.
            System.Collections.Generic.List<byte> driveStream = new System.Collections.Generic.List<byte>(8192);
            // ROUND 7v: capture the HOST→DRIVE burst byte stream (the command channel) — the C128 sends
            // burst commands (track/sector to read) this way. If the host keeps asking for the boot
            // sector (track 1 / sector 0), the loader is stuck host-side; if it asks varied sectors but
            // the drive returns the boot sector, it's drive-side.
            System.Collections.Generic.List<byte> hostToDrive = new System.Collections.Generic.List<byte>(512);
            // ROUND 8a (2026-07-03): the stall is AFTER '58K TPA', tens of thousands of iterations past
            // the first 512 captured commands, so hostToDrive can't show what CP/M re-requests at the
            // stall. Keep a rolling TAIL of the last 160 host→drive command bytes so the report shows the
            // stuck-state commands. If the tail is a short repeating pattern the host is looping on ONE
            // request (host-side hand-back bug); if it is varied track/sector requests the drive is
            // returning stale/short data (drive-side). This is the binary the handoff asks to resolve.
            System.Collections.Generic.List<byte> hostToDriveTail = new System.Collections.Generic.List<byte>(160);
            // ROUND 7u: per-block, record (head track, drive PC) at the FIRST byte of each 260-byte block so
            // we can tell whether the drive seeks to a fresh track but ships a stale buffer (2 MHz GCR read
            // failing) vs. never leaving track 1 (seek/command issue). 260 = the observed block size.
            System.Collections.Generic.List<string> blockTags = new System.Collections.Generic.List<string>();
            // ROUND 8a: also capture the FULL host→drive command stream (it is tiny — a few bytes per
            // sector, ~2 KB total) so we can decode every "U0" burst read (55 30 00 TT SS) and detect the
            // first REPEATED (track,sector) — a repeat proves CP/M is re-reading the same data in a loop
            // (hand-back never happens); no repeat within the run = a long-but-progressing load.
            System.Collections.Generic.List<byte> hostToDriveAll = new System.Collections.Generic.List<byte>(8192);
            // ROUND 8b: correlate each "U0" read command (55 30 00 TT SS) with the drive→host burst payload
            // that follows, so we can compare the delivered bytes against the REAL .d64 sector. If the drive
            // ships the correct sector content, the re-read loop is host-side (CP/M loader / hand-back); if it
            // ships wrong/short bytes, the loop is drive-side (GCR read at 2 MHz). We keep the first 16 blocks.
            System.Collections.Generic.List<int> blkTrk = new System.Collections.Generic.List<int>(16);
            System.Collections.Generic.List<int> blkSec = new System.Collections.Generic.List<int>(16);
            System.Collections.Generic.List<byte[]> blkPayload = new System.Collections.Generic.List<byte[]>(16);
            int hcState = 0, hcTrk = 0;                          // host U0-command parser state (55 30 00 TT SS)
            int capTrk = -1, capSec = -1;                        // the (T,S) whose payload we are currently capturing
            System.Collections.Generic.List<byte>? capBuf = null; // the drive→host bytes for the current block
            host.Cia1.OnSdrWrite += b =>
            {
                if (!host.FsDir) { return; }
                if (hostToDrive.Count < 512) { hostToDrive.Add(b); }
                if (hostToDriveAll.Count < 65536) { hostToDriveAll.Add(b); }
                hostToDriveTail.Add(b);
                if (hostToDriveTail.Count > 160) { hostToDriveTail.RemoveAt(0); }
                // Recognize the 5-byte U0 read command spread across successive SDR writes.
                if (hcState == 3) { hcTrk = b; hcState = 4; }
                else if (hcState == 4)
                {
                    int sec = b; hcState = 0;
                    // A new command begins: flush the previous block's captured payload, then arm a fresh capture.
                    if (capBuf != null && blkPayload.Count < 16) { blkTrk.Add(capTrk); blkSec.Add(capSec); blkPayload.Add(capBuf.ToArray()); }
                    capTrk = hcTrk; capSec = sec; capBuf = blkPayload.Count < 16 ? new System.Collections.Generic.List<byte>(300) : null;
                }
                else if (hcState == 2 && b == 0x00) { hcState = 3; }
                else if (hcState == 1 && b == 0x30) { hcState = 2; }
                else { hcState = (b == 0x55) ? 1 : 0; }
                lle.Cia.DeliverFastSerialByte(b);
            };
            lle.Cia.OnSdrWrite += b =>
            {
                if (driveBurstBytes % 260 == 0 && blockTags.Count < 40)
                {
                    blockTags.Add($"#{blockTags.Count}@trk{lle.CurrentTrack}/pc${lle.ProgramCounter:X4}");
                }
                driveBurstBytes++;
                if (driveStream.Count < 8192) { driveStream.Add(b); }
                // ROUND 8b: accumulate the drive→host payload for the current U0 block (bounded to 300 bytes).
                if (capBuf != null && capBuf.Count < 300) { capBuf.Add(b); }
                host.Cia1.DeliverFastSerialByte(b);
            };
            // ROUND 7u: drive-PC histogram while the head is on track 18 — pinpoints the loop the read
            // job spins in (sync-find / header-read / header-compare-retry / data-block) when it keeps
            // rejecting valid headers and never completes the read.
            System.Collections.Generic.Dictionary<ushort, long> trk18Pc = new System.Collections.Generic.Dictionary<ushort, long>();
            long syncLoopMotorOn = 0, syncLoopMotorOff = 0, syncCaught = 0, syncTimeout = 0;
            lle.OnDriveStep += pc =>
            {
                int t = lle.CurrentTrack;
                if (tracksVisited.Count == 0 || tracksVisited[tracksVisited.Count - 1] != t)
                {
                    if (tracksVisited.Count < 80) { tracksVisited.Add(t); }
                }
                if (t == 18) { trk18Pc.TryGetValue(pc, out long c); trk18Pc[pc] = c + 1; }
                // The $9758-$9761 sync-wait loop: is the motor ON (head rotating, sync catchable) or
                // OFF (head frozen → guaranteed timeout → error 03)?
                if (pc >= 0x9758 && pc <= 0x9761) { if (lle.MotorOn) { syncLoopMotorOn++; } else { syncLoopMotorOff++; } }
                if (pc == 0x9768) { syncCaught++; }    // BPL taken: a sync was found → read byte
                if (pc == 0x9763) { syncTimeout++; }   // fell through 3840 iters: error 03 (no sync)
            };
            // ROUND 7u: bucket the GCR head-byte reads ($1C01) by track — does the read job actually
            // consume bytes off track 18 (→ find-sector/decode fails at 2 MHz) or ~none (→ never reads)?
            int[] headReadsByTrack = new int[42];
            // Also capture the raw GCR byte stream the ROM consumes while on track 18 (the directory
            // track CP/M must read). A valid GCR sector = a run of $FF sync, then header (08 ... ),
            // sync, data block (07 ...). If we see sync+headers in the stream, the bytes are fine and
            // the ROM's find/compare fails for another reason; if it's garbage, the 2 MHz decode is bad.
            System.Collections.Generic.List<byte> trk18Gcr = new System.Collections.Generic.List<byte>(512);
            lle.OnHeadByteRead += val =>
            {
                int t = lle.CurrentTrack;
                if (t < 42) { headReadsByTrack[t]++; }
                if (t == 18 && trk18Gcr.Count < 512) { trk18Gcr.Add((byte)val); }
            };
            // Authentic C128 power-on: Z80 runs first, stages the top-RAM CPU-switch stub, hands off to
            // the 8502 — the staging the CP/M boot's JMP $FFD0 relies on. Set BEFORE Reset() so it takes.
            host.Z80FirstBoot = true;
            host.Reset();

            // Attach a control-flow tracer to capture the KERNAL boot routine (8502 milestones).
            CpmBootPcFlow flow = new CpmBootPcFlow();
            // After a Z80-first reset the ACTIVE cpu is the Z80; attach to the 8502 so the boot-code
            // milestones ($0B09 etc.) are captured once control hands off to it. (ActiveCpu would be the
            // Z80 here, so use the dedicated 8502 accessor.)
            host.Cpu.Debugger = flow;
            // ROUND 8c: attach the Z80 PC histogram so we can see the BIOS cold-boot loop and whether the
            // Z80 ever leaves the $0000-$0FFF BIOS band (a jump to the CCP).
            Z80PcHist z80hist = new Z80PcHist(host.Z80);
            host.Z80.Debugger = z80hist;
            // ROUND 7x: validate what the Z80's IN A,($D600) VDC ready-poll actually reads. The Z80 BIOS
            // at $0945 waits for $D600 bit 7 (VDC ready). If our ReadMemory($D600) hits the VDC it returns
            // bit7=1 (0x80|version); if banking points $D600 at RAM/ROM it returns bit7=0 and the poll
            // spins. Capture distinct values + counts for reads of port $D600.
            System.Collections.Generic.Dictionary<byte, long> d600Reads = new System.Collections.Generic.Dictionary<byte, long>();
            long d600ReadCount = 0;
            // ROUND 8e: reconstruct the VDC CONOUT char stream. The VDC is programmed by writing a register
            // number to $D600 (select) then the datum to $D601. Register 31 ($1F) is the VRAM data port
            // (a written byte becomes a screen character at the current update address, regs 18/19). Capture
            // the reg-31 bytes CP/M writes = exactly what it is trying to PRINT, plus the update-address reg
            // writes so we can tell if the cursor advances. If CP/M is looping "printing" the CCP sign-on or
            // TYPEing a file, the char stream shows the text; if the same char/addr repeats, output is stuck.
            int vdcSelReg = -1, vdcAddrHi = 0, vdcAddrLo = 0;
            long vdcReg31Writes = 0, vdcAddrWrites = 0;
            System.Collections.Generic.List<byte> vdcChars = new System.Collections.Generic.List<byte>(4096);   // rolling tail of printed bytes
            System.Collections.Generic.List<int> vdcCharAddr = new System.Collections.Generic.List<int>(4096);  // matching update address
            host.Bus.IOAccessed += (port, value, isWrite, dev) =>
            {
                if (port == 0xD600 && !isWrite)
                {
                    d600ReadCount++;
                    d600Reads.TryGetValue(value, out long c); d600Reads[value] = c + 1;
                }
                else if (port == 0xD600 && isWrite) { vdcSelReg = value; }
                else if (port == 0xD601 && isWrite)
                {
                    if (vdcSelReg == 18) { vdcAddrHi = value; vdcAddrWrites++; }
                    else if (vdcSelReg == 19) { vdcAddrLo = value; vdcAddrWrites++; }
                    else if (vdcSelReg == 31)
                    {
                        vdcReg31Writes++;
                        int addr = (vdcAddrHi << 8) | vdcAddrLo;
                        vdcChars.Add(value); vdcCharAddr.Add(addr);
                        if (vdcChars.Count > 3000) { vdcChars.RemoveAt(0); vdcCharAddr.RemoveAt(0); }
                    }
                }
            };

            // Run from reset. Sample: Z80 activation (the CP/M hand-off), drive head travel (boot-sector
            // + system-file reads), and where each CPU ends up. The C128 auto-boots a bootable disk at
            // reset (reads track 1 sector 0; CP/M disks carry the CBM boot signature).
            bool z80Started = false;
            int z80FirstSeenK = -1;
            int maxTrack = lle.CurrentTrack;
            // Is the GCR disk READ happening at 2 MHz? Track the drive clock multiplier across all steps,
            // and count how many drive instructions ran while the head-read loop ($Fxxx GCR controller /
            // disk-job code) is active. If the read is at 2 MHz, the GCR decode is suspect; if 1 MHz, the
            // wrong data comes from elsewhere (seek/sector-target/transfer).
            int clkMulMax = 1; long stepsAt2 = 0, stepsAt1 = 0;
            lle.OnDriveStep += pc =>
            {
                int m = lle.ClockMultiplier;
                if (m > clkMulMax) { clkMulMax = m; }
                if (m == 2) { stepsAt2++; } else { stepsAt1++; }
            };
            System.Collections.Generic.HashSet<ushort> z80Pcs = new System.Collections.Generic.HashSet<ushort>();
            // Fine-grained boot-code detection: did the 8502 ever EXECUTE the boot sector code (copied to
            // the $0B00 buffer) and reach the $FFD0 8502->Z80 switch routine? Poll PC in small batches.
            bool ranBootCode = false;     // PC in $0B00-$0BFF (boot sector code)
            bool reachedSwitch = false;   // PC in $FFD0-$FFEF (the CP/M Z80 hand-off)
            ushort bootCodePc = 0, switchPc = 0;
            for (int i = 0; i < 8000 && !z80Started; i++)
            {
                host.Run(500);
                ushort pc = host.ProgramCounter;
                if (pc >= 0x0B00 && pc <= 0x0BFF) { if (!ranBootCode) { bootCodePc = pc; } ranBootCode = true; }
                if (pc >= 0xFFD0 && pc <= 0xFFEF) { if (!reachedSwitch) { switchPc = pc; } reachedSwitch = true; }
                if (lle.CurrentTrack > maxTrack) { maxTrack = lle.CurrentTrack; }
                if (host.IsZ80Active)
                {
                    if (!z80Started) { z80Started = true; z80FirstSeenK = i; }
                }
            }
            // Continue running so we can see where the Z80 (if started) or 8502 ends up. CPM+.SYS is large,
            // so allow plenty of burst-load time for the Z80 to take over and CP/M to sign on. Sample FINELY
            // and count Z80↔8502 transitions (the $D505 bounce that should drive each sector of the load).
            long z80ActiveBatches = 0, cpuSwitches = 0;
            bool prevZ80 = host.IsZ80Active;
            // MILESTONE CAPTURE: the CP/M Plus cold-boot loader renders "BOOTING CP/M PLUS" on the VDC
            // 80-col screen, then clears it before the CCP banner. Scan the VDC VRAM during the run so the
            // milestone is captured the instant it appears (not timing-fragile against the later clear).
            bool sawCpmPlusBoot = false;
            byte[] needle = System.Text.Encoding.ASCII.GetBytes("CP/M PLUS");
            for (int i = 0; i < 8000; i++)
            {
                host.Run(2_000);
                bool z80 = host.IsZ80Active;
                if (z80 != prevZ80) { cpuSwitches++; prevZ80 = z80; }
                if (z80) { z80ActiveBatches++; if (z80Pcs.Count < 64) { z80Pcs.Add((ushort)host.Z80.Registers.PC); } }
                if (!sawCpmPlusBoot && (i & 0x7F) == 0)
                {
                    System.ReadOnlySpan<byte> vr = host.Vdc.VideoRam;
                    for (int p = 0; p + needle.Length <= vr.Length && p < 4096; p++)
                    {
                        bool match = true;
                        for (int k = 0; k < needle.Length; k++) { if (vr[p + k] != needle[k]) { match = false; break; } }
                        if (match) { sawCpmPlusBoot = true; break; }
                    }
                }
            }

            byte[] readyCodes = { 18, 5, 1, 4, 25 };
            bool reachedReady = ScreenContains(host, 0x0400, readyCodes);

            // Is the 8502 spinning at one PC (stuck) or running (e.g. editor loop)? Sample across a few
            // more short batches and collect the distinct PCs.
            System.Collections.Generic.List<ushort> tailPcs = new System.Collections.Generic.List<ushort>();
            for (int i = 0; i < 20; i++)
            {
                host.Run(2_000);
                ushort p = host.ProgramCounter;
                if (!tailPcs.Contains(p)) { tailPcs.Add(p); }
            }
            System.Text.StringBuilder tailPcStr = new System.Text.StringBuilder();
            for (int i = 0; i < tailPcs.Count; i++) { tailPcStr.Append($"${tailPcs[i]:X4} "); }
            // Dump the top of the 40-col screen ($0400) as screen codes → rough ASCII (uppercase set).
            System.Text.StringBuilder scr = new System.Text.StringBuilder();
            for (uint a = 0x0400; a < 0x0400 + 40; a++)
            {
                byte c = host.Peek(a);
                char ch = c == 0x20 ? ' ' : (c >= 1 && c <= 26 ? (char)('A' + c - 1) : (c >= 0x30 && c <= 0x39 ? (char)c : '.'));
                scr.Append(ch);
            }

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.AppendLine($"CP/M disk: {cpmPath}");
            sb.AppendLine($"tail 8502 PCs ({tailPcs.Count} distinct = spin if 1-2): {tailPcStr}");
            sb.AppendLine($"screen row0: |{scr}|");
            sb.AppendLine($"reachedReady(BASIC)={reachedReady} z80Started={z80Started} z80FirstSeen~={z80FirstSeenK} z80PcsSeen={z80Pcs.Count} z80ActiveBatches={z80ActiveBatches} cpuSwitches={cpuSwitches}");
            System.Text.StringBuilder zpc = new System.Text.StringBuilder();
            foreach (ushort p in z80Pcs) { zpc.Append('$').Append(p.ToString("X4")).Append(' '); }
            sb.AppendLine($"Z80 PCs seen: {zpc}");
            // Full screen dump (both 40-col rows region) to spot a CP/M sign-on banner.
            System.Text.StringBuilder scr2 = new System.Text.StringBuilder();
            for (uint a = 0x0400; a < 0x0400 + 240; a++)
            {
                byte c = host.Peek(a);
                char ch = c == 0x20 ? ' ' : (c >= 1 && c <= 26 ? (char)('A' + c - 1) : (c >= 0x30 && c <= 0x39 ? (char)c : (c >= 0x21 && c <= 0x3F ? (char)c : '.')));
                scr2.Append(ch);
            }
            sb.AppendLine($"screen $0400+240: |{scr2}|");
            sb.AppendLine($"BOOT exec: ranBootCode($0Bxx)={ranBootCode}@${bootCodePc:X4}  reachedSwitch($FFD0-EF)={reachedSwitch}@${switchPc:X4}");
            // Did the KERNAL read track-1-sector-0 into the boot buffer? Dump $0B00..$0B1F — expect
            // "CBM" (43 42 4D) + the boot code if the boot-sector read succeeded.
            System.Text.StringBuilder boot = new System.Text.StringBuilder();
            for (uint a = 0x0B00; a < 0x0B20; a++) { boot.Append($"{host.Peek(a):X2} "); }
            sb.AppendLine($"boot buffer $0B00: {boot}");
            host.Cpu.Debugger = null;
            // Write the captured control-flow (boot tail) to a side file for grep analysis.
            System.Text.StringBuilder flowSb = new System.Text.StringBuilder();
            for (int i = 0; i < flow.Flow.Count; i++) { flowSb.Append($"{flow.Flow[i]:X4}\n"); }
            string flowFile = Path.Combine(Path.GetTempPath(), "lle1571-c128-cpm-pcflow.txt");
            File.WriteAllText(flowFile, flowSb.ToString());
            sb.AppendLine($"pcflow: {flow.Flow.Count} distinct-consecutive PCs (boot tail) → {flowFile}; ranBoot0B={flow.SawBootCode}");
            sb.AppendLine($"BOOT milestones: sawBootCode={flow.SawBootCode} ioinitReturned($0B0D)={flow.IoinitReturned} reachedJMP_FFD0($0B21)={flow.ReachedJmpFfd0} reachedFFD0={flow.ReachedFfd0} ioinitRasterInstrs={flow.IoinitInstrs}");
            sb.AppendLine($"8502 PC=${host.ProgramCounter:X4}  Z80 PC=${(ushort)host.Z80.Registers.PC:X4}  IsZ80Active={host.IsZ80Active} Z80BiosAvailable={host.Z80BiosAvailable}");
            sb.AppendLine($"drive: maxTrackReached={maxTrack} currentTrack={lle.CurrentTrack} drivePC=${lle.ProgramCounter:X4} motorOn? bus={bus.BusState}");
            sb.AppendLine($"drive clock: maxMultiplier={clkMulMax} stepsAt2MHz={stepsAt2} stepsAt1MHz={stepsAt1}  (GCR read at 2 MHz = decode suspect; mostly 1 MHz = read OK, look at seek/transfer)");
            System.Text.StringBuilder tv = new System.Text.StringBuilder();
            for (int i = 0; i < tracksVisited.Count; i++) { tv.Append(tracksVisited[i]).Append(' '); }
            sb.AppendLine($"CP/M load: driveBurstBytes={driveBurstBytes} (≈{driveBurstBytes / 256} sectors); tracks visited: {tv}");
            // Dump the captured drive→host burst stream to a side file (hex) for framing analysis. Also
            // print the first 64 bytes inline + the byte at +0/+257/+514 (candidate status positions if
            // the block is status+256-data) so a non-zero status (failed GCR read) stands out.
            string streamFile = Path.Combine(Path.GetTempPath(), "lle1571-c128-cpm-stream.bin");
            File.WriteAllBytes(streamFile, driveStream.ToArray());
            System.Text.StringBuilder head = new System.Text.StringBuilder();
            for (int i = 0; i < driveStream.Count && i < 64; i++) { head.Append($"{driveStream[i]:X2} "); }
            sb.AppendLine($"drive stream: {driveStream.Count} bytes → {streamFile}");
            sb.AppendLine($"  head[0..63]: {head}");
            System.Text.StringBuilder cand = new System.Text.StringBuilder();
            for (int p = 0; p < driveStream.Count; p += 257) { cand.Append($"@{p}={driveStream[p]:X2} "); if (cand.Length > 240) { break; } }
            sb.AppendLine($"  candidate status bytes (every 257, if block=1+256): {cand}");
            System.Text.StringBuilder bt = new System.Text.StringBuilder();
            for (int i = 0; i < blockTags.Count; i++) { bt.Append(blockTags[i]).Append(' '); }
            sb.AppendLine($"  per-block head track/PC (260-byte blocks): {bt}");
            System.Text.StringBuilder hr = new System.Text.StringBuilder();
            for (int t = 0; t < headReadsByTrack.Length; t++) { if (headReadsByTrack[t] > 0) { hr.Append($"trk{t}={headReadsByTrack[t]} "); } }
            sb.AppendLine($"  GCR head-byte reads ($1C01) by track: {hr}");
            System.Text.StringBuilder g18 = new System.Text.StringBuilder();
            for (int i = 0; i < trk18Gcr.Count && i < 256; i++) { g18.Append($"{trk18Gcr[i]:X2} "); }
            sb.AppendLine($"  track-18 GCR stream the ROM read (first {System.Math.Min(trk18Gcr.Count, 256)} of {trk18Gcr.Count}): {g18}");
            // Top drive PCs while on track 18 (where the read job spins).
            System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<ushort, long>> pcList =
                new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<ushort, long>>(trk18Pc);
            pcList.Sort((a, b) => b.Value.CompareTo(a.Value));
            System.Text.StringBuilder pcsb = new System.Text.StringBuilder();
            for (int i = 0; i < pcList.Count && i < 20; i++) { pcsb.Append($"${pcList[i].Key:X4}={pcList[i].Value} "); }
            sb.AppendLine($"  track-18 drive-PC histogram (top 20 of {trk18Pc.Count}): {pcsb}");
            sb.AppendLine($"  head-rotation diag: motorOn={lle.MotorOn} advanceCalls={lle.DiagAdvanceCalls} motorOffCalls={lle.DiagAdvanceCallsMotorOff} bitsAdvanced={lle.DiagBitsAdvanced} maxBitsPerCall={lle.DiagMaxBitsPerCall} syncPresentedCalls={lle.DiagSyncPresentedCalls}");
            sb.AppendLine($"  $9758 sync-wait loop motor state: motorOn={syncLoopMotorOn} motorOff={syncLoopMotorOff}");
            sb.AppendLine($"  $9758 sync outcomes: caught($9768)={syncCaught} timeout-err03($9763)={syncTimeout}");
            // Drive zero-page job state: wanted track/sector per buffer + expected vs last-read disk ID.
            // 1541/1571 layout: $00-$05 job codes (bit7=execute); $06-$11 track/sector pairs per buffer;
            // $12/$13 = expected disk ID (master); $16/$17 = ID read from the last header.
            System.Text.StringBuilder zp = new System.Text.StringBuilder();
            for (uint a = 0; a <= 0x1F; a++) { zp.Append($"{lle.DriveBus.ReadMemory(a):X2} "); }
            sb.AppendLine($"  drive ZP $00-$1F: {zp}");
            // ROUND 7x: dump the VDC 80-column screen (VDC VRAM) — CP/M renders to the VDC, NOT the
            // $0400 VIC screen. Screen RAM starts at VDC VRAM $0000 (display-start reg 12/13; default 0).
            // 80x25 = 2000 screen-code bytes. Convert to rough ASCII so a CP/M sign-on banner is visible.
            System.ReadOnlySpan<byte> vram = host.Vdc.VideoRam;
            System.Text.StringBuilder vdcScr = new System.Text.StringBuilder();
            for (int row = 0; row < 25; row++)
            {
                for (int col = 0; col < 80; col++)
                {
                    int idx = row * 80 + col;
                    byte c = idx < vram.Length ? vram[idx] : (byte)0x20;
                    char ch = (c >= 0x20 && c < 0x7F) ? (char)c : (c >= 1 && c <= 26 ? (char)('A' + c - 1) : '.');
                    vdcScr.Append(ch);
                }
                vdcScr.Append('|').Append('\n');
            }
            string vdcFile = Path.Combine(Path.GetTempPath(), "lle1571-c128-cpm-vdcscreen.txt");
            File.WriteAllText(vdcFile, vdcScr.ToString());
            sb.AppendLine($"VDC 80-col screen → {vdcFile}");
            // ROUND 8j: does the VDC actually RENDER pixels (what the SDL/Avalonia host blits), or only
            // hold text in VRAM? Count non-black pixels in the rendered framebuffer + report IsActive. If
            // nonBlack==0 the host paints a black window even though VRAM has the sign-on → a render/tick
            // problem, not a boot problem.
            host.Vdc.RenderFrame();
            uint[]? vfb = host.Vdc.GetDisplayBuffer();
            int vfbLen = vfb?.Length ?? 0;
            int vfbNon = 0;
            if (vfb != null) { for (int i = 0; i < vfb.Length; i++) { if ((vfb[i] & 0x00FFFFFF) != 0) { vfbNon++; } } }
            RetroCore.Abstractions.Chips.DisplayCapabilities vcaps = host.Vdc.Capabilities;
            sb.AppendLine($"VDC framebuffer: len={vfbLen} ({vcaps.Width}x{vcaps.Height}) nonBlackPixels={vfbNon} IsActive={vcaps.IsActive}");
            System.Text.StringBuilder d6 = new System.Text.StringBuilder();
            foreach (System.Collections.Generic.KeyValuePair<byte, long> kv in d600Reads) { d6.Append($"{kv.Key:X2}×{kv.Value} "); }
            sb.AppendLine($"  $D600 (VDC status) reads: total={d600ReadCount} distinct values: {d6}  (bit7 set = VDC hit & ready; bit7 clear = banking/RAM miss → poll spins)");
            System.Text.StringBuilder h2d = new System.Text.StringBuilder();
            for (int i = 0; i < hostToDrive.Count && i < 128; i++) { h2d.Append($"{hostToDrive[i]:X2} "); }
            sb.AppendLine($"  HOST→DRIVE burst cmd stream ({hostToDrive.Count} bytes, first 128): {h2d}");
            // The stall-time commands: the last 160 host→drive bytes. Repeating short pattern = host looping
            // on one request (hand-back never happens); varied = drive returning stale/short block.
            System.Text.StringBuilder h2dTail = new System.Text.StringBuilder();
            for (int i = 0; i < hostToDriveTail.Count; i++) { h2dTail.Append($"{hostToDriveTail[i]:X2} "); }
            sb.AppendLine($"  HOST→DRIVE burst cmd stream TAIL (last {hostToDriveTail.Count} at stall): {h2dTail}");
            // Decode every "U0" burst read (55 30 00 TT SS) and find the first (track,sector) that repeats.
            // firstRepeatAt = the command index where a (T,S) already seen recurs → CP/M looped back to
            // re-read data it already has. -1 = no repeat in the whole run (a genuinely progressing load).
            System.Collections.Generic.HashSet<int> seenTs = new System.Collections.Generic.HashSet<int>();
            int u0Count = 0, firstRepeatAt = -1, firstRepeatTrk = -1, firstRepeatSec = -1;
            for (int i = 0; i + 4 < hostToDriveAll.Count; i++)
            {
                if (hostToDriveAll[i] == 0x55 && hostToDriveAll[i + 1] == 0x30 && hostToDriveAll[i + 2] == 0x00)
                {
                    int trk = hostToDriveAll[i + 3];
                    int sec = hostToDriveAll[i + 4];
                    int key = (trk << 8) | sec;
                    u0Count++;
                    if (!seenTs.Add(key) && firstRepeatAt < 0)
                    {
                        firstRepeatAt = u0Count;
                        firstRepeatTrk = trk;
                        firstRepeatSec = sec;
                    }
                    i += 4;
                }
            }
            sb.AppendLine($"  U0 burst reads decoded: total={u0Count} distinctTS={seenTs.Count} firstRepeat@cmd#{firstRepeatAt} (trk {firstRepeatTrk}/sec {firstRepeatSec}); repeat => CP/M re-reads in a loop, no-repeat(-1) => progressing load needing more time");
            // Flush any block still capturing at run end, then compare each captured block's drive→host
            // payload against the REAL .d64 sector. "content found @N" = the drive shipped the correct 256
            // sector bytes (bug is host-side); "NO MATCH" = the drive shipped wrong bytes (bug is drive-side).
            if (capBuf != null && blkPayload.Count < 16) { blkTrk.Add(capTrk); blkSec.Add(capSec); blkPayload.Add(capBuf.ToArray()); }
            for (int i = 0; i < blkPayload.Count; i++)
            {
                int trk = blkTrk[i], sec = blkSec[i];
                byte[] payload = blkPayload[i];
                if (trk < 1 || trk > 35 || sec < 0 || sec >= SectorsPerTrack(trk))
                {
                    sb.AppendLine($"    block#{i} trk{trk}/sec{sec}: invalid (T,S) — {payload.Length} payload bytes captured");
                    continue;
                }
                byte[] real = new byte[256];
                image.ReadRawSector(trk, sec, new System.Span<byte>(real));
                // Slide the 256-byte real sector across the captured payload looking for an exact run.
                int foundAt = -1;
                for (int off = 0; off + 256 <= payload.Length && foundAt < 0; off++)
                {
                    bool eq = true;
                    for (int k = 0; k < 256; k++) { if (payload[off + k] != real[k]) { eq = false; break; } }
                    if (eq) { foundAt = off; }
                }
                // The C128 fast-serial block read prefixes a STATUS byte (0 = OK; non-zero = the loader
                // treats the sector as failed and re-reads). Data was found at offset 1, so payload[0] is
                // that status byte; show the framing bytes around the match to see what the loader inspects.
                System.Text.StringBuilder frame = new System.Text.StringBuilder();
                for (int f = 0; f < payload.Length && f < 4; f++) { frame.Append($"{payload[f]:X2} "); }
                string trailer = (foundAt >= 0 && foundAt + 256 < payload.Length) ? $" trailer@{foundAt + 256}={payload[foundAt + 256]:X2}" : "";
                sb.AppendLine($"    block#{i} trk{trk}/sec{sec}: payload={payload.Length}B frame[0..3]={frame}realSector[0..3]={real[0]:X2} {real[1]:X2} {real[2]:X2} {real[3]:X2}; contentMatch={(foundAt >= 0 ? "found@" + foundAt : "NO MATCH")}{trailer}");
            }
            sb.AppendLine($"  drive job: $00-05(codes)={lle.DriveBus.ReadMemory(0):X2} {lle.DriveBus.ReadMemory(1):X2} {lle.DriveBus.ReadMemory(2):X2} {lle.DriveBus.ReadMemory(3):X2} {lle.DriveBus.ReadMemory(4):X2} {lle.DriveBus.ReadMemory(5):X2}; expectedID $12/$13={lle.DriveBus.ReadMemory(0x12):X2} {lle.DriveBus.ReadMemory(0x13):X2}; lastHdrID $16/$17={lle.DriveBus.ReadMemory(0x16):X2} {lle.DriveBus.ReadMemory(0x17):X2}");
            // ROUND 8c: Z80 BIOS cold-boot loop. TpaEntries=0 => the Z80 never jumped to the CCP (the boot
            // never completes); the top PCs are the BIOS loop that keeps re-requesting the system sectors.
            host.Z80.Debugger = null;
            System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<ushort, long>> z80List =
                new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<ushort, long>>(z80hist.Hist);
            z80List.Sort((a, b) => b.Value.CompareTo(a.Value));
            System.Text.StringBuilder z80sb = new System.Text.StringBuilder();
            for (int i = 0; i < z80List.Count && i < 24; i++) { z80sb.Append($"${z80List[i].Key:X4}={z80List[i].Value} "); }
            sb.AppendLine($"Z80 BIOS: distinctPCs={z80hist.Hist.Count} maxPC=${z80hist.MaxPc:X4} tpaEntries(PC>=$1000)={z80hist.TpaEntries} (0 => CCP never executed)");
            sb.AppendLine($"  Z80 PC histogram (top 24): {z80sb}");
            // Dump the Z80 control-flow ring (jumps/calls/rets, in order) so the repeating cold-boot macro-
            // cycle is visible — the last up-to-8192 branch targets ending at the stall.
            int frCount = (int)System.Math.Min(z80hist.FlowLen, (long)z80hist.FlowRing.Length);
            int frStart = z80hist.FlowLen > z80hist.FlowRing.Length ? z80hist.FlowPos : 0;
            System.Text.StringBuilder fr = new System.Text.StringBuilder();
            for (int i = 0; i < frCount; i++) { fr.Append(z80hist.FlowRing[(frStart + i) & 8191].ToString("X4")).Append('\n'); }
            string z80FlowFile = Path.Combine(Path.GetTempPath(), "lle1571-c128-cpm-z80flow.txt");
            File.WriteAllText(z80FlowFile, fr.ToString());
            sb.AppendLine($"  Z80 control-flow ring ({frCount} branch targets, chronological) → {z80FlowFile}");
            System.Text.StringBuilder frs = new System.Text.StringBuilder();
            for (int i = 0; i < z80hist.FlowStartLen; i++) { frs.Append(z80hist.FlowStart[i].ToString("X4")).Append('\n'); }
            string z80StartFile = Path.Combine(Path.GetTempPath(), "lle1571-c128-cpm-z80flowstart.txt");
            File.WriteAllText(z80StartFile, frs.ToString());
            sb.AppendLine($"  Z80 control-flow START ({z80hist.FlowStartLen} branch targets from boot) → {z80StartFile}");
            // ROUND 8e: what CP/M is actually PRINTING (VDC reg-31 CONOUT bytes → rough ASCII from screen
            // codes) and whether the update address advances. A stuck address = every char overwrites one
            // cell (output invisible); an advancing address with repeating text = CP/M loops printing it.
            System.Text.StringBuilder conout = new System.Text.StringBuilder();
            int tailStart = vdcChars.Count > 400 ? vdcChars.Count - 400 : 0;
            for (int i = tailStart; i < vdcChars.Count; i++)
            {
                byte cc = vdcChars[i];
                char ch = (cc >= 0x20 && cc < 0x7F) ? (char)cc : (cc >= 1 && cc <= 26 ? (char)('A' + cc - 1) : '.');
                conout.Append(ch);
            }
            int addrLo = 0x10000, addrHi = -1;
            for (int i = 0; i < vdcCharAddr.Count; i++) { if (vdcCharAddr[i] < addrLo) { addrLo = vdcCharAddr[i]; } if (vdcCharAddr[i] > addrHi) { addrHi = vdcCharAddr[i]; } }
            sb.AppendLine($"VDC CONOUT: reg31Writes={vdcReg31Writes} addrRegWrites={vdcAddrWrites} updateAddrRange=${(addrLo == 0x10000 ? 0 : addrLo):X4}..${(addrHi < 0 ? 0 : addrHi):X4}");
            sb.AppendLine($"  last {vdcChars.Count - tailStart} printed chars (screen-code→ASCII): |{conout}|");
            System.Text.StringBuilder conHex = new System.Text.StringBuilder();
            for (int i = tailStart; i < vdcChars.Count && i < tailStart + 64; i++) { conHex.Append($"{vdcChars[i]:X2}@{vdcCharAddr[i]:X4} "); }
            sb.AppendLine($"  first 64 of tail (byte@addr): {conHex}");
            // ROUND 8f: verify the RUNTIME Z80 code at the loader main loop matches z80bios.bin (the loader
            // could be RAM loaded from disk that overwrites the ROM) and dump the loader state vars $FD00-08
            // that drive the read/restart loop. z80bios.bin at $0450 = 03 32 36 3C 3E 01 32 01 FD CD 8C 05
            // CD E0 FF ...; a mismatch means disassemble the RUNTIME bytes instead.
            System.Text.StringBuilder z80code = new System.Text.StringBuilder();
            for (uint a = 0x0450; a <= 0x0470; a++) { z80code.Append($"{host.Z80.ReadByteForDebugger(a):X2} "); }
            sb.AppendLine($"  Z80 runtime code $0450-$0470: {z80code}");
            System.Text.StringBuilder fdState = new System.Text.StringBuilder();
            for (uint a = 0xFD00; a <= 0xFD08; a++) { fdState.Append($"{host.Z80.ReadByteForDebugger(a):X2} "); }
            sb.AppendLine($"  Z80 loader state $FD00-$FD08 (track/sector/count/flags): {fdState}");
            System.Text.StringBuilder d3State = new System.Text.StringBuilder();
            for (uint a = 0x3C00; a <= 0x3C1F; a++) { d3State.Append($"{host.Z80.ReadByteForDebugger(a):X2} "); }
            sb.AppendLine($"  Z80 deblock/buffer state $3C00-$3C1F: {d3State}");
            // ROUND 8g: write the reconstructed RUNNING loader code (bank-aware, captured at execution) as a
            // flat $0000-$0FFF image (unexecuted gaps = FF) so it can be disassembled offline to find the
            // post-58K-TPA restart branch. Only executed addresses are real; the rest are FF fillers.
            byte[] runCode = new byte[0x1000];
            for (int a = 0; a < 0x1000; a++) { runCode[a] = z80hist.Code.TryGetValue((ushort)a, out byte bb) ? bb : (byte)0xFF; }
            string runCodeFile = Path.Combine(Path.GetTempPath(), "lle1571-c128-cpm-z80code.bin");
            File.WriteAllBytes(runCodeFile, runCode);
            sb.AppendLine($"  Z80 running loader code (bank-aware, {z80hist.Code.Count} bytes captured) → {runCodeFile}");
            // Bank-correct loader state at the $0464 continue/restart decision.
            System.Text.StringBuilder fd06d = new System.Text.StringBuilder();
            foreach (System.Collections.Generic.KeyValuePair<byte, long> kv in z80hist.Fd06AtDecision) { fd06d.Append($"{kv.Key:X2}×{kv.Value} "); }
            string fdFirstStr = z80hist.FdFirst == null ? "(none)" : System.BitConverter.ToString(z80hist.FdFirst);
            string fdLastStr = z80hist.FdLast == null ? "(none)" : System.BitConverter.ToString(z80hist.FdLast);
            sb.AppendLine($"  $0464 decision: hits={z80hist.Hits0464}; $FD06 values seen there: {fd06d}");
            sb.AppendLine($"    $FD00-08 first@decision: {fdFirstStr}");
            sb.AppendLine($"    $FD00-08 last@decision:  {fdLastStr}");
            sb.AppendLine($"MILESTONE sawCpmPlusBoot={sawCpmPlusBoot} (the genuine CP/M Plus cold-boot loader rendered 'CP/M PLUS' on the VDC over the LLE-1571 burst path)");
            string report = Path.Combine(Path.GetTempPath(), "lle1571-c128-cpm-autoboot.txt");
            File.WriteAllText(report, sb.ToString());
            TestContext.Out.WriteLine($"C128 CP/M auto-boot diag → {report} (z80Started={z80Started}, sawCpmPlusBoot={sawCpmPlusBoot}, maxTrack={maxTrack})");

            // Regression lock for the validated milestone: over the genuine 1571 ROM + burst fast-serial
            // path the C128 boots CP/M Plus far enough to run the Z80 BIOS cold-start, drive the VDC
            // 80-col screen, and render the "BOOTING CP/M PLUS" loader. (Reaching the CCP "A>" prompt is
            // still open — CP/M then enters continuous disk I/O without signing on; tracked in the HANDOFF.)
            Assert.That(z80Started, Is.True, "the Z80 must take over for the CP/M cold-start");
            Assert.That(sawCpmPlusBoot, Is.True, "the CP/M Plus boot loader must render 'CP/M PLUS' on the VDC over the burst path");
        }

        // ── DIAGNOSTIC (Explicit): the LIVE 40-column CP/M 3.0 sign-on → REBOOT loop ──

        /// <summary>
        /// Diagnostic (CP/M 40-column reboot, step 2): reproduce the LIVE Sdl2 symptom where CP/M 3.0
        /// signs on to the VIC-IIe 40-column screen ("CP/M 3.0 On the Commodore 128 … / 40 column
        /// display"), a small counter ticks down in the lower-right corner, and the WHOLE C128 reboots
        /// (the 8502 re-enters its KERNAL reset at $FF3D/$E000), looping forever. Instruments the 8502
        /// to catch the moment control reaches the reset entry, snapshots the PC ring + I/O-write ring
        /// leading up to it, and dumps the VIC 40-column screen (so the sign-on and the down-counter are
        /// visible). The 40/80 path is the DEFAULT — the MMU models the 40/80 DISPLAY key as $D505 bit 7
        /// and defaults to released = 40-column (VICE c128mmu.c mmu_read: bit 7 = 40/80 key), which is
        /// why the live host lands on the VIC 40-col console, not the VDC 80-col. Self-skips without ROMs.
        /// </summary>
        [Test]
        [Explicit("Diagnostic: catch the C128 CP/M 3.0 40-column sign-on then full reboot ($FF3D/$E000) and its trigger")]
        public void Diag_C128_Cpm40Col_RebootTrigger()
        {
            byte[]? driveRom = TryLoad1571Rom();
            C128Machine? host = TryBuildC128();
            if (driveRom == null || host == null)
            {
                Assert.Ignore("C128 or 1571 ROMs not present — skipping the CP/M 40-col reboot diagnostic.");
                return;
            }
            string? cpmPath = FindCpmSystemDisk();
            if (cpmPath == null)
            {
                Assert.Ignore("cpm.system.622-3282252.d64 not present — skipping.");
                return;
            }

            CbmDiskImage image = new CbmDiskImage(File.ReadAllBytes(cpmPath));
            IECBus bus = host.IecBus;
            bus.RemoveDevice(host.Drive);
            Lle1571Drive lle = new Lle1571Drive(driveRom, 8);
            lle.MountD64(image);
            bus.AddDevice(lle);
            lle.Reset();

            // Exact production burst wiring (mirrors C128Machine.WireLleBurst + the auto-boot diag).
            host.KernalTrapEnabled = false;
            lle.BurstWiringEnabled = true;
            lle.BurstReceiveWholeByte = true;
            host.BurstFastSerialInputsEnabled = true;
            host.BurstReceiveWholeByte = true;
            host.Cia1.OnSdrWrite += b => { if (host.FsDir) { lle.Cia.DeliverFastSerialByte(b); } };
            lle.Cia.OnSdrWrite += b => { host.Cia1.DeliverFastSerialByte(b); };
            host.Z80FirstBoot = true;
            host.Reset();

            // Confirm we are on the 40-column path: $D505 bit 7 (the 40/80 DISPLAY key) must read 1
            // (released = 40-col). This is the whole reason the live host uses the VIC-IIe console.
            byte mcrAtBoot = host.Mmu.ModeConfigurationRegister();
            bool key40Col = (mcrAtBoot & 0x80) != 0;

            // ── 8502 reboot watch ──
            // Ring of every 8502 PC; detect the KERNAL reset entry ($FF3D reset stub / $E000 reset
            // routine). The first reset AFTER boot progress = the reboot. Snapshot the ring at that
            // instant so we can see exactly what code jumped/vectored into the reset.
            RebootWatch watch = new RebootWatch();
            host.Cpu.Debugger = watch;

            // Snapshot CP/M RAM + 8502 registers at the exact instant the reset entry is fetched (before
            // it runs, so the CP/M banking + low RAM are still intact). Dumps the code that jumped to the
            // reset ($1100 region + the $FFD0 switch stubs) and the CP/M BIOS callers ($2600/$2800/$2A00).
            string regsAtReset = "(not captured)";
            System.Collections.Generic.List<string> dumps = new System.Collections.Generic.List<string>();
            byte[] stackAtReset = new byte[0];
            // Captured under the LIVE CP/M ($3E) banking at the $1100 stub fetch.
            string stub1100 = "(not captured)";
            watch.OnReset1100 = () =>
            {
                byte cfg = host.Peek(0xFF00);
                System.Text.StringBuilder d = new System.Text.StringBuilder($"config@1100=${cfg:X2}  $FFD0-$FFFF(live $3E bank): ");
                for (int a = 0xFFD0; a <= 0xFFFF; a++) { d.Append($"{host.Peek((uint)a):X2} "); }
                d.Append("  ||$0320-$0333(indirect vectors): ");
                for (int a = 0x0320; a <= 0x0333; a++) { d.Append($"{host.Peek((uint)a):X2} "); }
                stub1100 = d.ToString();
            };
            watch.OnFirstReset = () =>
            {
                var r = host.Cpu.Registers;
                regsAtReset = $"A=${r.A:X2} X=${r.X:X2} Y=${r.Y:X2} SP=${r.SP:X2} PC=${host.ProgramCounter:X4}";
                // Top of the 8502 stack ($0100+SP+1 .. $01FF) — the return addresses in flight.
                int sp = r.SP;
                System.Collections.Generic.List<byte> st = new System.Collections.Generic.List<byte>();
                for (int a = sp + 1; a <= 0xFF; a++) { st.Add(host.Peek((uint)(0x0100 + a))); }
                stackAtReset = st.ToArray();
                int[] regions = { 0x1100, 0x2600, 0x2800, 0x2A00, 0xFFD0, 0xFFE0, 0x0000 };
                for (int rgi = 0; rgi < regions.Length; rgi++)
                {
                    int baseA = regions[rgi];
                    int len = baseA == 0xFFD0 || baseA == 0xFFE0 ? 0x30 : (baseA == 0x0000 ? 0x10 : 0x40);
                    System.Text.StringBuilder d = new System.Text.StringBuilder($"${baseA:X4}: ");
                    for (int a = 0; a < len; a++) { d.Append($"{host.Peek((uint)(baseA + a)):X2} "); }
                    dumps.Add(d.ToString());
                }
            };

            // ── I/O write ring ── (last N writes to $D000-$DFFF, e.g. $D505 CPU-select / $D030 fast).
            const int IoRing = 256;
            ushort[] ioPort = new ushort[IoRing];
            byte[] ioVal = new byte[IoRing];
            int ioPos = 0; long ioCount = 0;
            long d505Writes = 0; byte lastD505 = 0xFF;
            ushort[]? ioPortAtReset = null; byte[]? ioValAtReset = null; int ioPosAtReset = 0; long ioCountAtReset = 0;
            host.Bus.IOAccessed += (port, value, isWrite, dev) =>
            {
                if (!isWrite) { return; }
                ioPort[ioPos] = (ushort)port; ioVal[ioPos] = (byte)value;
                ioPos = (ioPos + 1) % IoRing; ioCount++;
                if (port == 0xD505) { d505Writes++; lastD505 = (byte)value; }
            };

            // ── U0 burst-read decode (to correlate the reboot with the boot-sector re-read t1/s0) ──
            System.Collections.Generic.List<byte> h2dAll = new System.Collections.Generic.List<byte>(8192);
            host.Cia1.OnSdrWrite += b => { if (host.FsDir && h2dAll.Count < 65536) { h2dAll.Add(b); } };

            // ── VIC 40-col screen capture ──
            // Compute the VIC screen base from $D018 (video matrix) + $DD00 (VIC bank) and dump 1000
            // screen-code bytes. Keep the LAST screen that contained "CP/M" (screen codes 03 10 2F 0D),
            // and separately snapshot the screen at the moment of the reset. Also log the lower-right
            // corner (row 24, cols 30-39) each time a CP/M sign-on screen is seen — that is where the
            // live "06 05 → 06 00" counter appears.
            byte[] cpmVicScreen = new byte[1000];
            bool sawCpmOnVic = false;
            int cpmVicBase = 0;
            System.Collections.Generic.List<string> cornerLog = new System.Collections.Generic.List<string>();
            string lastSig = "";
            byte[] needleCpm = { 0x03, 0x10, 0x2F, 0x0D };   // "CP/M" in screen codes

            long firstResetInstr = -1;
            byte[] vicScreenAtReset = new byte[1000];
            int vicBaseAtReset = 0;
            bool resetCaptured = false;
            int secondResetCount = 0;

            // Run many small batches so the reset is caught within ~500 instructions of happening (before
            // the reset routine clears the screen). Cap the total to stay well under the long-run crash.
            const int Batches = 60000;   // 60000 * 500 = 30M instructions post-boot
            for (int i = 0; i < Batches; i++)
            {
                host.Run(500);

                // VIC scan for the CP/M sign-on + the down-counter. Scan every batch; when the sign-on
                // screen (base $2C00, contains "CP/M") is up, log the WHOLE screen as ASCII rows whenever
                // it CHANGES, so the '06 05→06 00' counter is captured tick-by-tick before the reboot.
                {
                    int vbase = VicScreenBase(host);
                    // The CP/M 40-col console lives at $2C00 (proven by vicBaseAtReset). Capture whenever the
                    // VIC points there, regardless of reverse-video screen codes, and log DISTINCT states so
                    // the '06 05→06 00' down-counter is captured tick-by-tick. Mask bit7 (reverse video).
                    if (vbase == 0x2C00)
                    {
                        sawCpmOnVic = true; cpmVicBase = vbase;
                        for (int a = 0; a < 1000; a++) { cpmVicScreen[a] = host.Peek((uint)(vbase + a)); }
                        System.Text.StringBuilder sig = new System.Text.StringBuilder();
                        for (int a = 0; a < 1000; a++)
                        {
                            byte c = (byte)(cpmVicScreen[a] & 0x7F);   // strip reverse-video
                            if (c != 0x20 && c != 0)
                            {
                                char ch = c >= 1 && c <= 26 ? (char)('A' + c - 1) : (c >= 0x30 && c <= 0x3F ? (char)c : '.');
                                sig.Append((char)('0' + (a / 40) % 10)).Append((char)('0' + a % 40 / 10)).Append(ch);
                            }
                        }
                        string s = sig.ToString();
                        if (s != lastSig)
                        {
                            lastSig = s;
                            if (cornerLog.Count < 60) { cornerLog.Add($"b{i}|{s}"); }
                        }
                    }
                }

                // React to the first reset: snapshot the current VIC screen + rings.
                if (watch.ResetHit && !resetCaptured)
                {
                    resetCaptured = true;
                    firstResetInstr = watch.FirstResetInstr;
                    ioPortAtReset = (ushort[])ioPort.Clone();
                    ioValAtReset = (byte[])ioVal.Clone();
                    ioPosAtReset = ioPos; ioCountAtReset = ioCount;
                    int vbase = VicScreenBase(host);
                    vicBaseAtReset = vbase;
                    if (vbase >= 0 && vbase < 0x8000)
                    {
                        for (int a = 0; a < 1000; a++) { vicScreenAtReset[a] = host.Peek((uint)(vbase + a)); }
                    }
                }
                else if (resetCaptured && watch.ResetCount > 1 && secondResetCount == 0)
                {
                    // Confirm it LOOPS (a second reset) then stop — no need to run the full budget.
                    secondResetCount = watch.ResetCount;
                    if (i > 4000) { break; }
                }
            }
            host.Cpu.Debugger = null;

            // ── Build the report ──
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.AppendLine($"CP/M disk: {cpmPath}");
            sb.AppendLine($"40/80 key: $D505 bit7 read = {(key40Col ? "1 (released → 40-col VIC console)" : "0 (pressed → 80-col VDC console)")}  (MCR@boot=${mcrAtBoot:X2})");
            sb.AppendLine($"reset watch: resetCount={watch.ResetCount} firstResetInstr={firstResetInstr} (E000hits={watch.E000Hits} FF3Dhits={watch.Ff3dHits})  reachedResetVia={watch.FirstResetVia}");
            sb.AppendLine($"8502 regs @ $FF3D fetch: {regsAtReset}");
            System.Text.StringBuilder stk = new System.Text.StringBuilder();
            for (int k = 0; k < stackAtReset.Length; k++) { stk.Append($"{stackAtReset[k]:X2} "); }
            sb.AppendLine($"8502 stack (low→high, [SP+1..$FF]): {stk}");
            sb.AppendLine($"$1100 stub context (live CP/M banking): {stub1100}");
            sb.AppendLine("--- CP/M RAM dumps @ the $FF3D fetch (bank-aware) ---");
            for (int k = 0; k < dumps.Count; k++) { sb.AppendLine(dumps[k]); }
            sb.AppendLine($"CPU at capture: 8502 PC=${host.ProgramCounter:X4} Z80 PC=${(ushort)host.Z80.Registers.PC:X4} IsZ80Active={host.IsZ80Active}");
            sb.AppendLine($"$D505 writes={d505Writes} lastValue=${lastD505:X2}");
            sb.AppendLine($"drive: currentTrack={lle.CurrentTrack} drivePC=${lle.ProgramCounter:X4} bus={bus.BusState}");

            // The PC ring leading into the FIRST reset (chronological, oldest → newest, control-flow only).
            sb.AppendLine("--- 8502 PC ring into the FIRST reset (control-flow discontinuities, oldest→newest) ---");
            ushort[] ring = watch.SavedRing;
            int rn = watch.SavedRingLen;
            System.Text.StringBuilder flow = new System.Text.StringBuilder();
            ushort prevP = 0xFFFF;
            for (int k = 0; k < rn; k++)
            {
                ushort p = ring[k];
                int d = p - prevP;
                if (prevP == 0xFFFF || d < 0 || d > 3) { flow.Append($"{p:X4} "); }
                prevP = p;
            }
            sb.AppendLine(flow.ToString());
            // Also the raw last 64 PCs (every instruction) right before the reset.
            sb.AppendLine("--- 8502 last 64 PCs before reset (every instruction) ---");
            System.Text.StringBuilder raw = new System.Text.StringBuilder();
            int rawStart = rn > 64 ? rn - 64 : 0;
            for (int k = rawStart; k < rn; k++) { raw.Append($"{ring[k]:X4} "); }
            sb.AppendLine(raw.ToString());

            // The last I/O writes before the reset.
            sb.AppendLine("--- last I/O writes ($D000-$DFFF) before reset (oldest→newest) [port=value] ---");
            if (ioPortAtReset != null)
            {
                System.Text.StringBuilder ios = new System.Text.StringBuilder();
                int shown = (int)(ioCountAtReset < IoRing ? ioCountAtReset : IoRing);
                int start = (int)(ioCountAtReset < IoRing ? 0 : ioPosAtReset);
                for (int k = 0; k < shown; k++)
                {
                    int idx = (start + k) % IoRing;
                    ios.Append($"{ioPortAtReset[idx]:X4}={ioValAtReset![idx]:X2} ");
                }
                sb.AppendLine(ios.ToString());
            }

            // U0 boot-sector re-read correlation.
            System.Collections.Generic.HashSet<int> seenTs = new System.Collections.Generic.HashSet<int>();
            int u0Count = 0, firstRepeatAt = -1, firstRepeatTrk = -1, firstRepeatSec = -1;
            for (int k = 0; k + 4 < h2dAll.Count; k++)
            {
                if (h2dAll[k] == 0x55 && h2dAll[k + 1] == 0x30 && h2dAll[k + 2] == 0x00)
                {
                    int trk = h2dAll[k + 3], sec = h2dAll[k + 4], key = (trk << 8) | sec;
                    u0Count++;
                    if (!seenTs.Add(key) && firstRepeatAt < 0) { firstRepeatAt = u0Count; firstRepeatTrk = trk; firstRepeatSec = sec; }
                    k += 4;
                }
            }
            sb.AppendLine($"U0 reads: total={u0Count} distinctTS={seenTs.Count} firstRepeat@cmd#{firstRepeatAt} (trk{firstRepeatTrk}/sec{firstRepeatSec}) = the reboot re-reading the boot sector");

            // VIC 40-col sign-on capture.
            sb.AppendLine($"sawCpmOnVic={sawCpmOnVic} cpmVicBase=${cpmVicBase:X4}  vicBaseAtReset=${vicBaseAtReset:X4}");
            AppendScreen(sb, "VIC 40-col screen with CP/M sign-on (last seen)", cpmVicScreen);
            AppendScreen(sb, "VIC 40-col screen AT the reset", vicScreenAtReset);
            sb.AppendLine("--- lower-right corner (row24 cols30-39) over time (the '06 05→06 00' counter) ---");
            for (int k = 0; k < cornerLog.Count; k++) { sb.AppendLine(cornerLog[k]); }

            string report = Path.Combine(Path.GetTempPath(), "lle1571-c128-cpm-40col-reboot.txt");
            File.WriteAllText(report, sb.ToString());
            TestContext.Out.WriteLine($"C128 CP/M 40-col reboot diag → {report} (resetCount={watch.ResetCount}, sawCpmOnVic={sawCpmOnVic})");
            Assert.Pass($"Diagnostic complete; report at {report}");
        }

        // ── DIAGNOSTIC (Explicit): 80-column CP/M — capture EVERY VDC ($D600/$D601) interaction ──

        /// <summary>
        /// Diagnostic (the user's VDC-reboot hypothesis): boot CP/M 3.0 with the 40/80 DISPLAY key
        /// forced to 80 (<c>--column=80</c> → the MMU 40/80 key released=false → $D505 bit 7 clear →
        /// CP/M should drive the VDC 80-column console), and capture EVERY VDC external-register
        /// interaction from the CPU I/O stream so we can decide whether the MOS8563 model is what makes
        /// CP/M reboot. The C128 Z80 reaches the VDC through 16-bit <c>IN/OUT (C)</c> port cycles, which
        /// on this machine route through <c>SystemBus.ReadIO/WriteIO</c> and therefore fire
        /// <c>host.Bus.IOAccessed</c> — so a single IOAccessed hook sees BOTH the 8502 (loader) and the
        /// Z80 (BIOS CONOUT / status poll) VDC traffic.
        /// <para>It records and correlates:</para>
        /// <list type="number">
        /// <item>every <c>$D600</c> STATUS read (distinct values + counts + the longest run of identical
        ///   status reads with no intervening $D601 access = a poll spin);</item>
        /// <item>every reg-select ($D600 write) and every <c>$D601</c> data WRITE decoded per selected
        ///   register — address regs 18/19, R28 (the 16K/64K memory-mode bit 4), reg-31 VRAM data, reg-30
        ///   block op — modelling the chip's update-address latch + auto-increment exactly (VICE vdc-mem.c);</item>
        /// <item>every <c>$D601</c> READ decoded — reg-31 VRAM read-after-write flags any address whose
        ///   readback DIFFERS from the last byte CP/M wrote there (the VRAM addressing/remap smoking gun),
        ///   and register read-backs (e.g. a memory-sizing verify);</item>
        /// <item>the full R0-R36 register file captured at the instant the KERNAL reset ($FF3D) is fetched;</item>
        /// <item>the last N VDC ops and status reads immediately before that reset.</item>
        /// </list>
        /// Answers, from GROUND TRUTH: (a) does --column=80 actually make CP/M write the console to the
        /// VDC; (b) does a status poll get a bad value / spin; (c) does a VRAM verify read back the WRONG
        /// byte, and does that mismatch immediately precede the reboot. Report:
        /// <c>%TEMP%\lle1571-c128-cpm-vdc-interaction.txt</c>. Self-skips without ROMs. NOT a pass/fail gate.
        /// </summary>
        [Test]
        [Explicit("Diagnostic: capture every VDC ($D600/$D601) interaction during 80-column CP/M boot + reboot")]
        public void Diag_C128_Cpm80Col_VdcInteraction()
        {
            byte[]? driveRom = TryLoad1571Rom();
            C128Machine? host = TryBuildC128();
            if (driveRom == null || host == null)
            {
                Assert.Ignore("C128 or 1571 ROMs not present — skipping the VDC-interaction diagnostic.");
                return;
            }
            string? cpmPath = FindCpmSystemDisk();
            if (cpmPath == null)
            {
                Assert.Ignore("cpm.system.622-3282252.d64 not present — skipping.");
                return;
            }

            CbmDiskImage image = new CbmDiskImage(File.ReadAllBytes(cpmPath));
            IECBus bus = host.IecBus;
            bus.RemoveDevice(host.Drive);
            Lle1571Drive lle = new Lle1571Drive(driveRom, 8);
            lle.MountD64(image);
            bus.AddDevice(lle);
            lle.Reset();

            // Exact production burst wiring (mirrors the 40-col reboot diag).
            host.KernalTrapEnabled = false;
            lle.BurstWiringEnabled = true;
            lle.BurstReceiveWholeByte = true;
            host.BurstFastSerialInputsEnabled = true;
            host.BurstReceiveWholeByte = true;
            host.Cia1.OnSdrWrite += b => { if (host.FsDir) { lle.Cia.DeliverFastSerialByte(b); } };
            lle.Cia.OnSdrWrite += b => { host.Cia1.DeliverFastSerialByte(b); };
            host.Z80FirstBoot = true;

            // FORCE the 80-column console. The 40/80 DISPLAY key is the MMU's _column4080Key: released
            // (true) = 40-col (bit 7 set on the $D505 bus read), pressed (false) = 80-col (bit 7 clear).
            // ConfigureFromArgs("--column=80") calls SetColumn4080Key(released:false). The key is NOT
            // cleared by MOS8722.Reset() (it models a physical toggle that persists across reset), so
            // setting it BEFORE host.Reset() sticks — exactly as the task requires.
            host.ConfigureFromArgs(new[] { "--column=80" });
            host.Reset();

            // Verify the console lever is actually on 80-col (read the KEY, not the stored MCR — the MCR
            // bit-7 merge happens only in the $D505 BUS read, and the reset forced MCR bit0=1/bit7=0).
            bool key80Col = !host.Mmu.GetColumn4080Key();

            // ── VDC interaction model (mirrors MOS8563 exactly, built purely from the I/O stream) ──
            int selReg = -1;                 // last register selected via a $D600 write
            int uaHi = 0, uaLo = 0;          // regs 18/19 (the VRAM update-address latch: R18=hi, R19=lo)
            byte r24 = 0, r28 = 0;           // R24 (copy/reverse), R28 (chargen base + bit4 = 64K addressing)
            byte lastR31Data = 0;            // last byte written to reg 31 (the block-fill source byte)

            // Read-after-write map: the last byte CP/M WROTE at each 16-bit VRAM update address. A reg-31
            // read whose value differs from this is the addressing/remap bug (aliasing or a desync the
            // real chip would not have). Keyed on the FULL 16-bit address CP/M uses (not masked), so an
            // access above $3FFF that our 16K chip aliases shows up as a mismatch.
            System.Collections.Generic.Dictionary<int, byte> writtenVram = new System.Collections.Generic.Dictionary<int, byte>();

            long d600StatusReads = 0;                                   // $D600 reads (status)
            System.Collections.Generic.Dictionary<byte, long> statusHist = new System.Collections.Generic.Dictionary<byte, long>();
            int statusRunLen = 0, statusRunMax = 0;                     // consecutive identical status reads (poll spin)
            byte statusRunVal = 0xFF;
            long selWrites = 0, dataWrites = 0, dataReads = 0;          // $D600-write, $D601-write, $D601-read counts
            long vramWrites = 0, vramReads = 0;                         // reg-31 traffic
            long addrRegWrites = 0;                                     // reg-18/19 writes
            long blockOps = 0;                                          // reg-30 writes
            long highAddrAccess = 0;                                    // reg-31 access to a >=$4000 address (CP/M thinks >16K)
            int minVramAddr = 0x10000, maxVramAddr = -1;
            long rawMismatches = 0;                                     // reg-31 readback != last written at that addr
            System.Collections.Generic.List<string> mismatchLog = new System.Collections.Generic.List<string>();
            bool sawR28Bit4Set = false; long firstR28Bit4Op = -1;      // did CP/M ever select 64K addressing?

            // Rolling op ring — the last 512 decoded VDC ops (chronological), snapshotted at the reboot.
            const int OpRing = 512;
            string[] ops = new string[OpRing];
            int opPos = 0; long opCount = 0;

            long ioSeq = 0;   // a monotonically-increasing VDC-op sequence number (for the mismatch log)

            System.Action<string> pushOp = s =>
            {
                ops[opPos] = s; opPos = (opPos + 1) % OpRing; opCount++;
            };

            host.Bus.IOAccessed += (port, value, isWrite, dev) =>
            {
                if (port != 0xD600 && port != 0xD601) { return; }
                ioSeq++;

                if (port == 0xD600 && !isWrite)
                {
                    // Status read. Track distinct values + the longest identical run with no $D601 access
                    // in between (a real poll spin). bit7=ready, bit6=lightpen, bit5=display-disable, bits0-2=ver.
                    d600StatusReads++;
                    statusHist.TryGetValue(value, out long c); statusHist[value] = c + 1;
                    if (value == statusRunVal) { statusRunLen++; } else { statusRunVal = value; statusRunLen = 1; }
                    if (statusRunLen > statusRunMax) { statusRunMax = statusRunLen; }
                    pushOp($"S={value:X2}");
                    return;
                }
                // Any $D601 access breaks a status-poll run.
                if (port == 0xD601) { statusRunVal = 0xFF; statusRunLen = 0; }

                if (port == 0xD600 && isWrite)
                {
                    selReg = value & 0x3F; selWrites++;
                    pushOp($"sel R{selReg}");
                    return;
                }

                // port == 0xD601
                int addr = (uaHi << 8) | uaLo;
                if (isWrite)
                {
                    dataWrites++;
                    switch (selReg)
                    {
                        case 18: uaHi = value; addrRegWrites++; pushOp($"R18(hi)={value:X2} addr=${(uaHi << 8) | uaLo:X4}"); break;
                        case 19: uaLo = value; addrRegWrites++; pushOp($"R19(lo)={value:X2} addr=${(uaHi << 8) | uaLo:X4}"); break;
                        case 24: r24 = value; pushOp($"R24={value:X2}"); break;
                        case 28:
                            r28 = value; pushOp($"R28={value:X2}");
                            if ((r28 & 0x10) != 0 && !sawR28Bit4Set) { sawR28Bit4Set = true; firstR28Bit4Op = ioSeq; }
                            break;
                        case 30:
                        {
                            // Block op: fill (R24 bit7 clear) or copy (set). Advance the model address by
                            // the count so the update-address latch stays synced, and reflect the fill into
                            // the write map (copies read from an unknown source → clear the map to avoid a
                            // false mismatch). count 0 = 256 (the documented full-page case).
                            blockOps++;
                            int n = value == 0 ? 256 : value;
                            bool copy = (r24 & 0x80) != 0;
                            if (copy) { writtenVram.Clear(); }
                            else { for (int k = 0; k < n; k++) { writtenVram[(addr + k) & 0xFFFF] = lastR31Data; } }
                            int endAddr = (addr + n) & 0xFFFF;
                            uaHi = (endAddr >> 8) & 0xFF; uaLo = endAddr & 0xFF;
                            pushOp($"WC={value:X2} {(copy ? "copy" : "fill")} n={n} @${addr:X4}->${endAddr:X4}");
                            break;
                        }
                        case 31:
                        {
                            // VRAM data write at the current update address, then auto-increment (16-bit wrap).
                            vramWrites++; lastR31Data = value;
                            writtenVram[addr] = value;
                            if (addr < minVramAddr) { minVramAddr = addr; }
                            if (addr > maxVramAddr) { maxVramAddr = addr; }
                            if (addr >= 0x4000) { highAddrAccess++; }
                            int inc = (addr + 1) & 0xFFFF; uaHi = (inc >> 8) & 0xFF; uaLo = inc & 0xFF;
                            break;
                        }
                        default: pushOp($"R{selReg}={value:X2}"); break;
                    }
                    return;
                }

                // $D601 READ.
                dataReads++;
                if (selReg == 31)
                {
                    // VRAM read-after-write at the current update address, then auto-increment.
                    vramReads++;
                    if (addr >= 0x4000) { highAddrAccess++; }
                    if (writtenVram.TryGetValue(addr, out byte wrote) && wrote != value)
                    {
                        rawMismatches++;
                        if (mismatchLog.Count < 40)
                        {
                            mismatchLog.Add($"seq{ioSeq}: addr=${addr:X4} wrote=${wrote:X2} readBack=${value:X2}  (R28=${r28:X2} bit4={( (r28 & 0x10) != 0 ? 1 : 0)})");
                        }
                    }
                    int inc = (addr + 1) & 0xFFFF; uaHi = (inc >> 8) & 0xFF; uaLo = inc & 0xFF;
                }
                else
                {
                    // Register read-back (status/version/memory-size verify reads land here for reg!=31).
                    pushOp($"rd R{selReg}=${value:X2}");
                }
            };

            // ── 8502 reboot watch (reuse the 40-col diag's watcher) ──
            RebootWatch watch = new RebootWatch();
            host.Cpu.Debugger = watch;

            // At the $FF3D reset fetch, snapshot the full R0-R36 VDC register file (CP/M's state, before
            // $E000 re-inits the chip). Reading a register is side-effect-free here (Write selects, PeekByte
            // reads without auto-increment); this runs once, right before the machine reboots.
            string vdcRegsAtReset = "(not captured)";
            long mismatchesAtReset = -1, statusReadsAtReset = -1, vramWritesAtReset = -1;
            string[] opsAtReset = new string[OpRing];
            long opCountAtReset = 0; int opPosAtReset = 0;
            bool resetCaptured = false;
            watch.OnFirstReset = () =>
            {
                System.Text.StringBuilder rf = new System.Text.StringBuilder();
                for (int r = 0; r <= 36; r++)
                {
                    host.Vdc.Write(0xD600, (byte)r);
                    rf.Append($"R{r}=${host.Vdc.PeekByte(0xD601):X2} ");
                }
                vdcRegsAtReset = rf.ToString();
                mismatchesAtReset = rawMismatches;
                statusReadsAtReset = d600StatusReads;
                vramWritesAtReset = vramWrites;
            };

            // ── Run: many small batches; catch the reboot within ~500 instructions and confirm it loops ──
            long firstResetInstr = -1;
            int secondResetCount = 0;
            const int Batches = 60000;   // 60000 * 500 = 30M instructions post-boot (matches the 40-col diag budget)
            for (int i = 0; i < Batches; i++)
            {
                host.Run(500);

                if (watch.ResetHit && !resetCaptured)
                {
                    resetCaptured = true;
                    firstResetInstr = watch.FirstResetInstr;
                    // Snapshot the VDC op ring at the reboot (chronological).
                    opCountAtReset = opCount; opPosAtReset = opPos;
                    System.Array.Copy(ops, opsAtReset, OpRing);
                }
                else if (resetCaptured && watch.ResetCount > 1 && secondResetCount == 0)
                {
                    secondResetCount = watch.ResetCount;
                    if (i > 4000) { break; }
                }
            }
            host.Cpu.Debugger = null;

            // ── Did the VDC VRAM actually receive the CP/M sign-on text? (proves --column=80 → VDC console) ──
            System.ReadOnlySpan<byte> vram = host.Vdc.VideoRam;
            bool vramHasCpm = false, vramHasBooting = false;
            byte[] nCpm = System.Text.Encoding.ASCII.GetBytes("CP/M");
            byte[] nBoot = System.Text.Encoding.ASCII.GetBytes("BOOTING");
            for (int p = 0; p + 7 < vram.Length; p++)
            {
                if (!vramHasCpm) { bool m = true; for (int k = 0; k < nCpm.Length; k++) { if (vram[p + k] != nCpm[k]) { m = false; break; } } if (m) { vramHasCpm = true; } }
                if (!vramHasBooting) { bool m = true; for (int k = 0; k < nBoot.Length; k++) { if (vram[p + k] != nBoot[k]) { m = false; break; } } if (m) { vramHasBooting = true; } }
                if (vramHasCpm && vramHasBooting) { break; }
            }

            // Full R0-R36 register file at end of run (POST-reboot VDC state, for contrast with the @reset dump).
            System.Text.StringBuilder rfEnd = new System.Text.StringBuilder();
            for (int r = 0; r <= 36; r++)
            {
                host.Vdc.Write(0xD600, (byte)r);
                rfEnd.Append($"R{r}=${host.Vdc.PeekByte(0xD601):X2} ");
            }

            // ── Build the report ──
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.AppendLine($"CP/M disk: {cpmPath}");
            sb.AppendLine($"40/80 key: GetColumn4080Key()={host.Mmu.GetColumn4080Key()} → console={(key80Col ? "80-col VDC" : "40-col VIC")}  (this diag FORCED --column=80)");
            // RENDER the VDC and measure the pixel output: clean 80-col text (mostly blank + a few text
            // rows) is only a few % non-black; a garbled full-screen render is ~40-60% non-black. This
            // distinguishes "VRAM clean but RENDER produces garbage" from "VRAM/render both fine".
            host.Vdc.RenderFrame();
            uint[]? rfb = host.Vdc.GetDisplayBuffer();
            int rfbLen = rfb?.Length ?? 0;
            int rfbNon = 0;
            if (rfb != null) { for (int i = 0; i < rfb.Length; i++) { if ((rfb[i] & 0x00FFFFFF) != 0) { rfbNon++; } } }
            int rfbPct = rfbLen > 0 ? rfbNon * 100 / rfbLen : 0;
            sb.AppendLine($"RENDERED VDC pixels: {rfbLen} px, nonBlack={rfbNon} ({rfbPct}%)  — a few % = clean text; ~40-60% = full-screen noise (render bug)");
            // Dump screen RAM ($0000) + attribute RAM ($0800) first 2 rows: if the screen is mostly $20
            // (space) but the ATTR RAM is garbage (random reverse/colour bits), the render paints reverse
            // blocks on blank cells = noise. That would pin the garble to CP/M leaving attr RAM uninit OR
            // our render mis-reading it. Also dump how many attr cells have the reverse bit ($40) set.
            System.ReadOnlySpan<byte> vr2 = host.Vdc.VideoRam;
            System.Text.StringBuilder scr0 = new System.Text.StringBuilder();
            System.Text.StringBuilder atr0 = new System.Text.StringBuilder();
            for (int i = 0; i < 160 && i < vr2.Length; i++) { scr0.Append($"{vr2[i]:X2} "); }
            for (int i = 0x0800; i < 0x0800 + 160 && i < vr2.Length; i++) { atr0.Append($"{vr2[i]:X2} "); }
            int attrRevSet = 0, attrNonZero = 0;
            for (int i = 0x0800; i < 0x0800 + 2000 && i < vr2.Length; i++) { if ((vr2[i] & 0x40) != 0) { attrRevSet++; } if (vr2[i] != 0) { attrNonZero++; } }
            sb.AppendLine($"  screen RAM $0000 (row0-1): {scr0}");
            sb.AppendLine($"  attr   RAM $0800 (row0-1): {atr0}");
            sb.AppendLine($"  attr RAM (2000 cells): reverse-bit($40) set in {attrRevSet}, non-zero in {attrNonZero}  (many reverse => noise from blank cells)");
            // Attr $8B has bit7 (alt charset) SET, so a space ($20) cell reads its glyph from the ALT
            // charset at charBase+$1000. Dump the space glyph from BOTH charsets: primary space (all $00
            // = blank = correct) vs alt space. If the alt space is non-zero/garbage, the alt charset was
            // never loaded (or our alt offset is wrong) — every cell then paints that garbage = the noise.
            System.Text.StringBuilder gPrim = new System.Text.StringBuilder();
            System.Text.StringBuilder gAlt = new System.Text.StringBuilder();
            for (int i = 0x2000 + 0x20 * 16; i < 0x2000 + 0x20 * 16 + 16 && i < vr2.Length; i++) { gPrim.Append($"{vr2[i]:X2} "); }
            for (int i = 0x3000 + 0x20 * 16; i < 0x3000 + 0x20 * 16 + 16 && i < vr2.Length; i++) { gAlt.Append($"{vr2[i]:X2} "); }
            sb.AppendLine($"  space glyph PRIMARY ($2200): {gPrim}");
            sb.AppendLine($"  space glyph ALT     ($3200): {gAlt}  (non-zero here + attr bit7 set => the noise source)");
            sb.AppendLine($"reset watch: resetCount={watch.ResetCount} firstResetInstr={firstResetInstr} (E000hits={watch.E000Hits} FF3Dhits={watch.Ff3dHits}) via={watch.FirstResetVia}");
            sb.AppendLine($"CPU at capture: 8502 PC=${host.ProgramCounter:X4} Z80 PC=${(ushort)host.Z80.Registers.PC:X4} IsZ80Active={host.IsZ80Active}");
            sb.AppendLine();
            sb.AppendLine("=== (a) DID --column=80 ROUTE THE CONSOLE TO THE VDC? ===");
            sb.AppendLine($"  reg-31 VRAM writes={vramWrites} reg-31 VRAM reads={vramReads}; VRAM contains 'CP/M'={vramHasCpm} 'BOOTING'={vramHasBooting}");
            sb.AppendLine($"  VRAM write address span: ${(minVramAddr == 0x10000 ? 0 : minVramAddr):X4}..${(maxVramAddr < 0 ? 0 : maxVramAddr):X4}  (>=$4000 accesses={highAddrAccess} → CP/M believes >16K if >0)");
            sb.AppendLine();
            sb.AppendLine("=== (b) STATUS-REGISTER POLL BEHAVIOUR ($D600 read) ===");
            System.Text.StringBuilder shb = new System.Text.StringBuilder();
            System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<byte, long>> shList =
                new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<byte, long>>(statusHist);
            for (int i = 0; i < shList.Count; i++) { shb.Append($"{shList[i].Key:X2}×{shList[i].Value} "); }
            sb.AppendLine($"  total status reads={d600StatusReads}; distinct values: {shb}");
            sb.AppendLine($"  longest identical status run (no $D601 between) = {statusRunMax}  (a huge run with no progress = a poll spin; our status bit7 is ALWAYS ready so a run should NOT hang)");
            sb.AppendLine($"  NOTE: our BuildStatus() reports version bits0-2 = 0 (early 8563). VICE default = revision 2. If CP/M branches on the version this is a candidate divergence.");
            sb.AppendLine();
            sb.AppendLine("=== (c) VRAM READ-AFTER-WRITE / MEMORY-SIZING VERIFY ===");
            sb.AppendLine($"  reg-31 readback MISMATCHES (readBack != last write at that addr) = {rawMismatches}");
            sb.AppendLine($"  R28 bit4 (64K addressing) ever selected by CP/M = {sawR28Bit4Set} (first at op seq {firstR28Bit4Op}); our MOS8563 IGNORES R28 bit4 (always addr & $3FFF)");
            for (int i = 0; i < mismatchLog.Count; i++) { sb.AppendLine($"    {mismatchLog[i]}"); }
            sb.AppendLine($"  block ops (reg-30)={blockOps} addr-reg writes (18/19)={addrRegWrites} selects={selWrites} data writes={dataWrites} data reads={dataReads}");
            sb.AppendLine();
            sb.AppendLine("=== (2) REBOOT CORRELATION ===");
            sb.AppendLine($"  captured at reset: mismatches so far={mismatchesAtReset} statusReads so far={statusReadsAtReset} vramWrites so far={vramWritesAtReset}");
            sb.AppendLine($"  → if mismatches@reset==0 AND the last ops are ordinary writes/prints, the VDC is NOT the trigger; if a mismatch/verify-read is the LAST op before reset, it IS the trigger.");
            sb.AppendLine("--- last VDC ops before the FIRST reset (oldest→newest) ---");
            if (resetCaptured)
            {
                int shown = (int)(opCountAtReset < OpRing ? opCountAtReset : OpRing);
                int start = (int)(opCountAtReset < OpRing ? 0 : opPosAtReset);
                System.Text.StringBuilder ol = new System.Text.StringBuilder();
                for (int k = 0; k < shown; k++) { ol.Append(opsAtReset[(start + k) % OpRing]).Append(" | "); }
                sb.AppendLine(ol.ToString());
            }
            else
            {
                sb.AppendLine("  (no reset captured in the run budget)");
            }
            sb.AppendLine();
            sb.AppendLine("=== VDC REGISTER FILE (R0-R36) ===");
            sb.AppendLine($"  @ $FF3D reset fetch (CP/M's programmed state): {vdcRegsAtReset}");
            sb.AppendLine($"  @ end of run (post-reboot re-init):            {rfEnd}");
            sb.AppendLine();
            // Dump the VDC 80-col text screen (VRAM as rough ASCII) so any sign-on is legible.
            System.Text.StringBuilder vdcScr = new System.Text.StringBuilder();
            for (int row = 0; row < 25; row++)
            {
                for (int col = 0; col < 80; col++)
                {
                    int idx = row * 80 + col;
                    byte c = idx < vram.Length ? vram[idx] : (byte)0x20;
                    char ch = (c >= 0x20 && c < 0x7F) ? (char)c : (c >= 1 && c <= 26 ? (char)('A' + c - 1) : '.');
                    vdcScr.Append(ch);
                }
                vdcScr.Append("|\n");
            }
            sb.AppendLine("=== VDC 80-col VRAM screen ($0000, rough ASCII) ===");
            sb.AppendLine(vdcScr.ToString());

            string report = Path.Combine(Path.GetTempPath(), "lle1571-c128-cpm-vdc-interaction.txt");
            File.WriteAllText(report, sb.ToString());
            TestContext.Out.WriteLine($"C128 CP/M 80-col VDC-interaction diag → {report} (key80Col={key80Col}, vramWrites={vramWrites}, mismatches={rawMismatches}, resetCount={watch.ResetCount})");
            Assert.Pass($"Diagnostic complete; report at {report}");
        }

        /// <summary>
        /// Font-load focused diagnostic. The interaction diag proved the reg-31 write span is only
        /// $0000..$0FCE (screen + attribute RAM) yet the character set at $2000/$3000 is corrupt with a
        /// 00 XX 00 XX interleave. reg-31 never touches the font region, so the font MUST be written by
        /// VDC block ops (reg-30 fill/copy) — whose target addresses the interaction diag did NOT track.
        /// This test shadow-models the EXACT MOS8563 VRAM write semantics (reg 18/19 update-address latch,
        /// reg 31 data + auto-increment, reg 24 copy/fill bit, reg 30 word-count block op, reg 32/33 block
        /// source) into a private 64K buffer, records every write that lands in the font region
        /// [$2000,$4000), and at the end compares the shadow to the REAL <c>host.Vdc.VideoRam</c>.
        /// <para>DECISION MATRIX:</para>
        /// <list type="bullet">
        /// <item>shadow == real VRAM AND both show 00 XX at $2200 → MOS8563 faithfully executes the guest's
        ///   write stream; the guest ITSELF wrote the interleave (the bug is what the guest expects of the
        ///   chip, e.g. a status/version branch or an increment/quirk the guest relies on), NOT our decode.</item>
        /// <item>shadow (faithful model) is CLEAN but real VRAM is 00 XX → MOS8563 has an implementation bug
        ///   vs. the documented semantics (its block op or auto-increment differs from the model).</item>
        /// </list>
        /// Report: <c>%TEMP%\lle1571-c128-cpm-vdc-fontload.txt</c>. Self-skips without ROMs. NOT a gate.
        /// </summary>
        [Test]
        [Explicit("Diagnostic: capture the VDC font-load (block-op) stream into $2000/$3000 during 80-col CP/M boot")]
        public void Diag_C128_Cpm80Col_VdcFontLoad()
        {
            byte[]? driveRom = TryLoad1571Rom();
            C128Machine? host = TryBuildC128();
            if (driveRom == null || host == null)
            {
                Assert.Ignore("C128 or 1571 ROMs not present — skipping the VDC font-load diagnostic.");
                return;
            }
            string? cpmPath = FindCpmSystemDisk();
            if (cpmPath == null)
            {
                Assert.Ignore("cpm.system.622-3282252.d64 not present — skipping.");
                return;
            }

            CbmDiskImage image = new CbmDiskImage(File.ReadAllBytes(cpmPath));
            IECBus bus = host.IecBus;
            bus.RemoveDevice(host.Drive);
            Lle1571Drive lle = new Lle1571Drive(driveRom, 8);
            lle.MountD64(image);
            bus.AddDevice(lle);
            lle.Reset();

            host.KernalTrapEnabled = false;
            lle.BurstWiringEnabled = true;
            lle.BurstReceiveWholeByte = true;
            host.BurstFastSerialInputsEnabled = true;
            host.BurstReceiveWholeByte = true;
            host.Cia1.OnSdrWrite += b => { if (host.FsDir) { lle.Cia.DeliverFastSerialByte(b); } };
            lle.Cia.OnSdrWrite += b => { host.Cia1.DeliverFastSerialByte(b); };
            host.Z80FirstBoot = true;

            host.ConfigureFromArgs(new[] { "--column=80" });
            host.Reset();

            // ── Shadow model of the MOS8563 VRAM write path (16K chip → 0x3FFF mask, matches host) ──
            // Starts all-zero exactly like MOS8563.Reset() zeroes VideoRam at host.Reset() above, so a
            // faithful replay of the same I/O stream must end byte-for-byte equal to the real VRAM.
            const int VMask = 0x3FFF;
            byte[] shadow = new byte[0x10000];        // model VRAM (full 64K addressable; masked on access)
            int mUa = 0;                              // model update address (regs 18/19)
            int mSrc = 0;                             // model block-copy source (regs 32/33)
            byte mR24 = 0, mR31 = 0;                  // model R24 (copy/fill), R31 (last data / fill byte)
            byte mR18 = 0, mR19 = 0, mR32 = 0, mR33 = 0;
            int selReg = -1;

            const int FontLo = 0x2000, FontHi = 0x4000;   // the character-set region we care about
            long fontRegionWrites = 0;                     // total model writes into [FontLo,FontHi)
            long blockOpsTotal = 0, blockOpsHittingFont = 0;
            System.Collections.Generic.List<string> fontBlockOps = new System.Collections.Generic.List<string>();
            System.Collections.Generic.List<string> firstFontWrites = new System.Collections.Generic.List<string>();
            long ioSeq = 0;
            System.Collections.Generic.List<string> r31ReadPcs = new System.Collections.Generic.List<string>();
            System.Collections.Generic.List<string> r31WritePcs = new System.Collections.Generic.List<string>();

            // Rolling ring of the last N decoded $D601 ops so we can dump the exact window in which the
            // real VRAM font region first turns non-zero.
            const int OpRing = 400;
            string[] opRing = new string[OpRing];
            int opPos = 0; long opCount = 0;
            System.Action<string> pushOp = s => { opRing[opPos] = s; opPos = (opPos + 1) % OpRing; opCount++; };

            System.Action<int, byte, string> modelWrite = (addr, val, via) =>
            {
                shadow[addr & VMask] = val;
                if (addr >= FontLo && addr < FontHi)
                {
                    fontRegionWrites++;
                    if (firstFontWrites.Count < 48)
                    {
                        firstFontWrites.Add($"seq{ioSeq} ${addr:X4}=${val:X2} via {via}");
                    }
                }
            };

            // Port-write histogram over the whole $D000-$DFFF I/O window, so we can SEE which port the
            // Z80 CP/M BIOS actually uses to reach the VDC (it may hit a $D600-$D7FF mod-2 mirror, which a
            // strict $D600/$D601 filter would miss — explaining an apparent opCount=0).
            System.Collections.Generic.Dictionary<ushort, long> portWriteHist = new System.Collections.Generic.Dictionary<ushort, long>();
            long vdcMirrorWrites = 0;   // writes to ANY $D600-$D7FF address (all VDC mirrors)

            // Shared VDC decode, driven by BOTH the Z80 port path (IOAccessed) and the 8502 memory-mapped
            // path (MemoryAccessed). oddAddr=false → $D600 (register select / status); oddAddr=true → $D601
            // (data register). Models MOS8563's update-address latch + reg-31 auto-increment + block op.
            System.Action<bool, byte, bool, string> feedVdc = (oddAddr, value, isWrite, src) =>
            {
                ioSeq++;
                if (!oddAddr)
                {
                    if (isWrite) { selReg = value & 0x3F; }
                    return;
                }
                if (!isWrite)
                {
                    if (selReg == 31)
                    {
                        if (mUa >= FontLo && mUa < FontHi && r31ReadPcs.Count < 4)
                        {
                            ushort pc = host.ProgramCounter;
                            System.Text.StringBuilder bts = new System.Text.StringBuilder();
                            for (int d = -8; d <= 2; d++) { uint a = (uint)((pc + d) & 0xFFFF); bts.Append($"{(d == 0 ? "[" : "")}{a:X4}:{host.Peek(a):X2}{(d == 0 ? "]" : "")} "); }
                            r31ReadPcs.Add($"rd @${mUa:X4} pc=${pc:X4} ctx: {bts}");
                        }
                        pushOp($"[{src}] rd R31 @${mUa:X4}");
                        mUa = (mUa + 1) & 0xFFFF; mR18 = (byte)(mUa >> 8); mR19 = (byte)(mUa & 0xFF);
                    }
                    return;
                }
                switch (selReg)
                {
                    case 18: mR18 = value; mUa = (mR18 << 8) | mR19; pushOp($"[{src}] R18={value:X2} ua=${mUa:X4}"); break;
                    case 19: mR19 = value; mUa = (mR18 << 8) | mR19; pushOp($"[{src}] R19={value:X2} ua=${mUa:X4}"); break;
                    case 24: mR24 = value; pushOp($"[{src}] R24={value:X2}"); break;
                    case 31:
                        if (mUa >= FontLo && mUa < FontHi && r31WritePcs.Count < 24) { r31WritePcs.Add($"wr @${mUa:X4}=${value:X2} pc=${host.ProgramCounter:X4}"); }
                        mR31 = value;
                        modelWrite(mUa, value, $"reg31/{src}");
                        pushOp($"[{src}] R31=${value:X2}->${mUa:X4}");
                        mUa = (mUa + 1) & 0xFFFF; mR18 = (byte)(mUa >> 8); mR19 = (byte)(mUa & 0xFF);
                        break;
                    case 32: mR32 = value; mSrc = (mR32 << 8) | mR33; pushOp($"[{src}] R32={value:X2} src=${mSrc:X4}"); break;
                    case 33: mR33 = value; mSrc = (mR32 << 8) | mR33; pushOp($"[{src}] R33={value:X2} src=${mSrc:X4}"); break;
                    case 30:
                    {
                        pushOp($"[{src}] R30(WC)={value:X2}");
                        blockOpsTotal++;
                        int n = value == 0 ? 256 : value;
                        bool copy = (mR24 & 0x80) != 0;
                        int startUa = mUa, startSrc = mSrc;
                        bool hitFont = false;
                        for (int i = 0; i < n; i++)
                        {
                            byte b = copy ? shadow[mSrc & VMask] : mR31;
                            if (mUa >= FontLo && mUa < FontHi) { hitFont = true; }
                            modelWrite(mUa, b, copy ? "blkCOPY" : "blkFILL");
                            mUa = (mUa + 1) & 0xFFFF;
                            if (copy) { mSrc = (mSrc + 1) & 0xFFFF; }
                        }
                        mR18 = (byte)(mUa >> 8); mR19 = (byte)(mUa & 0xFF);
                        mR32 = (byte)(mSrc >> 8); mR33 = (byte)(mSrc & 0xFF);
                        if (hitFont)
                        {
                            blockOpsHittingFont++;
                            if (fontBlockOps.Count < 48)
                            {
                                fontBlockOps.Add($"[{src}] seq{ioSeq} WC={value:X2} {(copy ? "COPY" : "FILL")} n={n} dest=${startUa:X4}..${(startUa + n) & 0xFFFF:X4} src=${startSrc:X4} fill=${mR31:X2} R24=${mR24:X2}");
                            }
                        }
                        break;
                    }
                    default: break;
                }
            };

            host.Bus.IOAccessed += (port, value, isWrite, dev) =>
            {
                if (isWrite && port >= 0xD000 && port <= 0xDFFF)
                {
                    portWriteHist.TryGetValue(port, out long pc); portWriteHist[port] = pc + 1;
                }
                // Treat the ENTIRE $D600-$D7FF VDC mirror as the VDC (offset = address mod 2), exactly like
                // C128IoBlock routes it, so a mirror access is decoded the same as $D600/$D601.
                if (port < 0xD600 || port > 0xD7FF) { return; }
                if (port >= 0xD600 && port <= 0xD7FF) { vdcMirrorWrites += isWrite ? 1 : 0; }
                feedVdc((port & 1) != 0, value, isWrite, "IO");
            };

            // The 8502 reaches the VDC as MEMORY-MAPPED I/O (STA $D601), which the SystemBus dispatches
            // via WriteMemory→device and reports on MemoryAccessed (NOT IOAccessed). Capture that path too,
            // for the $D600-$D7FF VDC window, so the 8502 KERNAL's own VDC programming (incl. any font copy)
            // is modelled. deviceName distinguishes it in the op ring.
            host.Bus.MemoryAccessed += (address, space, value, isWrite, dev, accessType) =>
            {
                if (address < 0xD600 || address > 0xD7FF) { return; }
                if (isWrite && address >= 0xD000 && address <= 0xDFFF)
                {
                    portWriteHist.TryGetValue((ushort)address, out long pc); portWriteHist[(ushort)address] = pc + 1;
                    vdcMirrorWrites++;
                }
                feedVdc((address & 1) != 0, value, isWrite, "MEM");
            };

            // Snapshot the font region content the INSTANT after host.Reset() (before any guest code runs).
            // MOS8563.Reset() zeroes VideoRam, so a non-zero here would be a construction/reset defect.
            string fontAtReset;
            {
                System.ReadOnlySpan<byte> vr0 = host.Vdc.VideoRam;
                int nz0 = 0;
                for (int a = FontLo; a < FontHi && a < vr0.Length; a++) { if (vr0[a] != 0) { nz0++; } }
                System.Text.StringBuilder f0 = new System.Text.StringBuilder();
                for (int k = 0; k < 16 && (0x2200 + k) < vr0.Length; k++) { f0.Append($"{vr0[0x2200 + k]:X2} "); }
                fontAtReset = $"nonZeroInFontRegion={nz0}, $2200: {f0}";
            }

            // Poll the real VRAM font region each batch; capture the batch + op window at the FIRST moment it
            // becomes non-zero (the exact instant the corruption is written into $2000..$3FFF).
            long fontDirtyBatch = -1;
            string fontDirtyOps = "(font region never became non-zero during the run)";
            string fontDirtyFirst = "";
            const int Batches = 60000;
            for (int i = 0; i < Batches; i++)
            {
                host.Run(500);
                if (fontDirtyBatch < 0)
                {
                    System.ReadOnlySpan<byte> vrn = host.Vdc.VideoRam;
                    int firstNz = -1;
                    for (int a = FontLo; a < FontHi && a < vrn.Length; a++) { if (vrn[a] != 0) { firstNz = a; break; } }
                    if (firstNz >= 0)
                    {
                        fontDirtyBatch = i;
                        System.Text.StringBuilder fb = new System.Text.StringBuilder();
                        for (int k = 0; k < 32 && (firstNz + k) < vrn.Length; k++) { fb.Append($"{vrn[firstNz + k]:X2} "); }
                        fontDirtyFirst = $"first non-zero font byte @ ${firstNz:X4}: {fb}";
                        int shown = (int)(opCount < OpRing ? opCount : OpRing);
                        int start = (int)(opCount < OpRing ? 0 : opPos);
                        System.Text.StringBuilder ol = new System.Text.StringBuilder();
                        for (int k = 0; k < shown; k++) { ol.Append(opRing[(start + k) % OpRing]).Append(" | "); }
                        fontDirtyOps = ol.ToString();

                        // Extract the ODD-address data stream from VDC $2000.. (even bytes are 00). If this
                        // contiguous stream matches a run of 8502-visible memory, that memory region is the
                        // true source bleeding into VDC VRAM (an aliasing / mis-decode), NOT a VDC op.
                        int oddBase = (firstNz | 1);              // first odd address at/after firstNz
                        byte[] odd = new byte[24];
                        for (int k = 0; k < odd.Length; k++) { int a = oddBase + k * 2; odd[k] = a < vrn.Length ? vrn[a] : (byte)0; }
                        System.Text.StringBuilder os = new System.Text.StringBuilder();
                        for (int k = 0; k < odd.Length; k++) { os.Append($"{odd[k]:X2} "); }
                        // Search the whole 8502 address space (via Peek) for that 24-byte stream.
                        int foundAt = -1;
                        for (int a = 0; a <= 0xFFFF - odd.Length; a++)
                        {
                            bool m = true;
                            for (int k = 0; k < odd.Length; k++) { if (host.Peek((uint)(a + k)) != odd[k]) { m = false; break; } }
                            if (m) { foundAt = a; break; }
                        }
                        fontDirtyFirst += $"\n  odd-address data stream (VDC even bytes are 00): {os}"
                            + $"\n  opCount@dirty={opCount} blockOps@dirty={blockOpsTotal} modelFontWrites@dirty={fontRegionWrites}"
                            + $"\n  odd-stream located in 8502 memory at ${(foundAt < 0 ? -1 : foundAt):X4} ( -1 = not found in 8502 space; may be Z80/other )";
                    }
                }
            }

            // ── Compare the faithful shadow to the real chip's VRAM, over the whole 16K and the font region ──
            byte[] real = host.Vdc.VideoRam.ToArray();
            int realLen = real.Length;
            int firstDiff = -1, totalDiff = 0, fontDiff = 0;
            for (int a = 0; a < realLen && a <= VMask; a++)
            {
                if (shadow[a] != real[a])
                {
                    totalDiff++;
                    if (firstDiff < 0) { firstDiff = a; }
                    if (a >= FontLo && a < FontHi) { fontDiff++; }
                }
            }

            System.Func<int, string> dump16 = start =>
            {
                System.Text.StringBuilder d = new System.Text.StringBuilder();
                for (int k = 0; k < 16; k++)
                {
                    int a = start + k;
                    d.Append($"{(a < realLen ? real[a] : (byte)0):X2}");
                    d.Append('/');
                    d.Append($"{shadow[a & VMask]:X2} ");
                }
                return d.ToString();
            };

            // ── ALIASING PROBE ──
            // Definitive test of whether MOS8563._vram shares storage with system RAM. Write a unique
            // sentinel into VDC VRAM $2000 THROUGH the VDC register interface, then read the 8502-visible
            // memory at $2000 across every RAM bank. If any system read returns the sentinel, the VDC VRAM
            // array is aliased onto that RAM (which is how Z80/8502 code bled into the "font").
            byte beforeSys2000 = host.Peek(0x2000);
            host.Vdc.Write(0xD600, 18); host.Vdc.Write(0xD601, 0x20);   // R18 = $20 (update addr hi)
            host.Vdc.Write(0xD600, 19); host.Vdc.Write(0xD601, 0x00);   // R19 = $00 (update addr lo → $2000)
            host.Vdc.Write(0xD600, 31); host.Vdc.Write(0xD601, 0x5A);   // reg-31 data = $5A → VRAM[$2000]
            byte vramAfter = host.Vdc.VideoRam.Length > 0x2000 ? host.Vdc.VideoRam[0x2000] : (byte)0;
            byte afterSys2000 = host.Peek(0x2000);
            bool aliasProven = afterSys2000 == 0x5A && beforeSys2000 != 0x5A;

            // Byte-for-byte, how similar is VDC VRAM $2000..$3FFF to the 8502-visible RAM at the same
            // linear addresses right now? A high match strongly corroborates same-array aliasing.
            int sameAsSys = 0, cmpCount = 0;
            for (int a = 0x2000; a < 0x4000; a++)
            {
                cmpCount++;
                byte vv = a < realLen ? real[a] : (byte)0;
                if (vv == host.Peek((uint)a)) { sameAsSys++; }
            }

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.AppendLine($"CP/M disk: {cpmPath}");
            sb.AppendLine($"40/80 key: GetColumn4080Key()={host.Mmu.GetColumn4080Key()} (FORCED --column=80)");
            sb.AppendLine();
            sb.AppendLine("=== ALIASING PROBE (is MOS8563._vram shared with system RAM?) ===");
            sb.AppendLine($"  wrote $5A to VDC VRAM $2000 via the VDC data register; VDC VRAM[$2000] now=${vramAfter:X2}");
            sb.AppendLine($"  8502-visible mem $2000 before={beforeSys2000:X2} after={afterSys2000:X2}  → aliasProven={aliasProven}");
            sb.AppendLine($"  VDC VRAM $2000..$3FFF equals 8502-visible RAM at the same address in {sameAsSys}/{cmpCount} bytes");
            sb.AppendLine();
            sb.AppendLine($"=== I/O PORT-WRITE HISTOGRAM (Z80 IN/OUT + 8502) over $D000-$DFFF ===");
            sb.AppendLine($"  total writes to the VDC mirror range $D600-$D7FF = {vdcMirrorWrites}");
            System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<ushort, long>> ph =
                new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<ushort, long>>(portWriteHist);
            ph.Sort((a, b) => b.Value.CompareTo(a.Value));
            System.Text.StringBuilder phs = new System.Text.StringBuilder();
            for (int i = 0; i < ph.Count && i < 24; i++) { phs.Append($"${ph[i].Key:X4}×{ph[i].Value} "); }
            sb.AppendLine($"  top ports written: {phs}");
            sb.AppendLine();
            sb.AppendLine($"=== FONT REGION AT RESET (before any guest code) ===");
            sb.AppendLine($"  {fontAtReset}");
            sb.AppendLine($"  → non-zero here = MOS8563 construction/Reset left garbage in VRAM (a defect in the chip init).");
            sb.AppendLine();
            sb.AppendLine($"=== WHEN DID THE FONT REGION FIRST TURN NON-ZERO DURING THE RUN? ===");
            sb.AppendLine($"  fontDirtyBatch={fontDirtyBatch} (each batch = host.Run(500)); {fontDirtyFirst}");
            sb.AppendLine($"  op window (last {OpRing} $D601 ops) leading up to that instant:");
            sb.AppendLine($"  {fontDirtyOps}");
            sb.AppendLine();
            sb.AppendLine("=== 8502 INSTRUCTION PCs DRIVING THE reg-31 READ vs WRITE (font region) ===");
            sb.AppendLine("  If read-PC == write-PC → ONE instruction (a 6502 RMW or an indexed-store dummy read");
            sb.AppendLine("  that also fires a bus read of $D601). If they differ → two separate guest instructions.");
            System.Text.StringBuilder rpc = new System.Text.StringBuilder();
            for (int i = 0; i < r31ReadPcs.Count; i++) { rpc.Append(r31ReadPcs[i]).Append(" | "); }
            System.Text.StringBuilder wpc = new System.Text.StringBuilder();
            for (int i = 0; i < r31WritePcs.Count; i++) { wpc.Append(r31WritePcs[i]).Append(" | "); }
            sb.AppendLine($"  reg-31 READS : {rpc}");
            sb.AppendLine($"  reg-31 WRITES: {wpc}");
            sb.AppendLine();
            sb.AppendLine("=== FONT-REGION WRITE ACCOUNTING (model of MOS8563 VRAM semantics) ===");
            sb.AppendLine($"  block ops total = {blockOpsTotal}; block ops writing into $2000..$3FFF = {blockOpsHittingFont}");
            sb.AppendLine($"  total model writes into $2000..$3FFF = {fontRegionWrites}");
            sb.AppendLine($"  (if BOTH are 0, the font region is NEVER written by any VDC op → the glyphs are");
            sb.AppendLine($"   whatever MOS8563.Reset left there; if only block ops hit it, the loader uses fill/copy)");
            sb.AppendLine();
            sb.AppendLine("--- first block ops that hit the font region (dest/src/count/mode) ---");
            if (fontBlockOps.Count == 0) { sb.AppendLine("  (none)"); }
            for (int i = 0; i < fontBlockOps.Count; i++) { sb.AppendLine($"  {fontBlockOps[i]}"); }
            sb.AppendLine();
            sb.AppendLine("--- first writes landing in the font region (any path) ---");
            if (firstFontWrites.Count == 0) { sb.AppendLine("  (none)"); }
            for (int i = 0; i < firstFontWrites.Count; i++) { sb.AppendLine($"  {firstFontWrites[i]}"); }
            sb.AppendLine();
            sb.AppendLine("=== SHADOW vs REAL VRAM (faithful model vs MOS8563 output) ===");
            sb.AppendLine($"  bytes differing over $0000..$3FFF = {totalDiff} (first diff @ ${(firstDiff < 0 ? 0 : firstDiff):X4}); differing inside font region = {fontDiff}");
            sb.AppendLine($"  → 0 diffs = MOS8563 executes the guest stream faithfully (the guest wrote the interleave);");
            sb.AppendLine($"    non-zero = MOS8563 diverges from the documented write semantics (an emulation bug).");
            sb.AppendLine();
            sb.AppendLine("  space glyph $2200 (REAL/shadow per byte):");
            sb.AppendLine($"    PRIMARY $2200: {dump16(0x2200)}");
            sb.AppendLine($"    ALT     $3200: {dump16(0x3200)}");
            sb.AppendLine("  a non-space glyph 'A'=$41 $2410 (REAL/shadow):");
            sb.AppendLine($"    PRIMARY $2410: {dump16(0x2000 + 0x41 * 16)}");

            string report = Path.Combine(Path.GetTempPath(), "lle1571-c128-cpm-vdc-fontload.txt");
            File.WriteAllText(report, sb.ToString());
            TestContext.Out.WriteLine($"C128 CP/M 80-col VDC font-load diag → {report} (fontWrites={fontRegionWrites}, blockOpsToFont={blockOpsHittingFont}, vramDiffs={totalDiff})");
            Assert.Pass($"Diagnostic complete; report at {report}");
        }

        // Compute the VIC-IIe text screen base: video-matrix nibble from $D018 bits 4-7, plus the VIC
        // 16 KB bank from CIA2 $DD00 bits 0-1 (inverted). Reads via Peek (I/O visible in the default bank).
        private static int VicScreenBase(C128Machine host)
        {
            byte d018 = host.Peek(0xD018);
            byte dd00 = host.Peek(0xDD00);
            int bank = (~dd00 & 0x03) << 14;
            int matrix = (d018 & 0xF0) << 6;
            return bank + matrix;
        }

        // Scan `len` screen-code bytes from `base` (via Peek) for a needle; return the offset or -1.
        private static int ScanScreenCodes(C128Machine host, int screenBase, int len, byte[] needle)
        {
            for (int a = 0; a + needle.Length <= len; a++)
            {
                bool m = true;
                for (int j = 0; j < needle.Length; j++)
                {
                    if (host.Peek((uint)(screenBase + a + j)) != needle[j]) { m = false; break; }
                }
                if (m) { return a; }
            }
            return -1;
        }

        // Render a 25×40 screen-code buffer to rough ASCII (uppercase set) so a sign-on banner is legible.
        private static void AppendScreen(System.Text.StringBuilder sb, string title, byte[] screen)
        {
            sb.AppendLine($"--- {title} ---");
            for (int row = 0; row < 25; row++)
            {
                System.Text.StringBuilder line = new System.Text.StringBuilder();
                for (int col = 0; col < 40; col++)
                {
                    int idx = row * 40 + col;
                    byte c = (byte)((idx < screen.Length ? screen[idx] : (byte)0x20) & 0x7F);  // strip reverse-video
                    // Screen-code → ASCII: 0x01-0x1A = A-Z; 0x30-0x39 = 0-9; 0x20 = space; else '.'.
                    char ch = c == 0x20 ? ' '
                        : (c >= 1 && c <= 26 ? (char)('A' + c - 1)
                        : (c >= 0x30 && c <= 0x3F ? (char)c
                        : '.'));
                    line.Append(ch);
                }
                sb.Append('|').Append(line).Append("|\n");
            }
        }

        // 8502 reboot watch: a per-instruction ring of every PC, plus detection of the KERNAL reset entry
        // ($FF3D reset stub → JMP $E000). The FIRST reset after boot progress is the reboot; we snapshot
        // the ring at that instant so the exact path into $E000 is visible.
        private sealed class RebootWatch : RetroCore.CPU.Base.IDebuggerHost
        {
            private const int RingSize = 4096;
            private readonly ushort[] _ring = new ushort[RingSize];
            private int _pos;
            private long _instr;
            private ushort _prev = 0xFFFF;

            public long E000Hits;
            public long Ff3dHits;
            public int ResetCount;
            public bool ResetHit;
            public long FirstResetInstr = -1;
            public string FirstResetVia = "(none)";
            public ushort[] SavedRing = new ushort[RingSize];
            public int SavedRingLen;

            // Fired ONCE, the instant the reset entry ($FF3D/$E000) is first fetched — before it runs,
            // so the caller can snapshot CP/M RAM + registers in the still-intact CP/M banking.
            public System.Action? OnFirstReset;

            // Fired ONCE, the instant the $1100 reset stub is first fetched — BEFORE it runs
            // STA $FF00 (which flips banking back to KERNAL ROM), so the caller can read the CP/M
            // switch stub at $FF05-$FFFF under the live CP/M ($3E) banking.
            public System.Action? OnReset1100;
            private bool _got1100;

            public bool ShouldBreak(uint pc)
            {
                ushort p = (ushort)pc;
                _ring[_pos] = p;
                _pos = (_pos + 1) % RingSize;
                _instr++;

                if (p == 0x1100 && !_got1100 && _instr > 200000) { _got1100 = true; OnReset1100?.Invoke(); }

                // Only treat a reset as a REBOOT after real boot progress (skip the power-on reset that
                // runs in the first ~200k instructions before CP/M has even started loading).
                bool isReset = (p == 0xE000) || (p == 0xFF3D);
                if (p == 0xE000) { E000Hits++; }
                if (p == 0xFF3D) { Ff3dHits++; }
                if (isReset && _instr > 200000)
                {
                    ResetCount++;
                    if (!ResetHit)
                    {
                        ResetHit = true;
                        FirstResetInstr = _instr;
                        FirstResetVia = (p == 0xFF3D) ? "$FF3D reset stub" : "$E000 reset routine (direct JMP)";
                        // Snapshot the ring in chronological order (oldest → newest).
                        int start = _pos;
                        for (int k = 0; k < RingSize; k++) { SavedRing[k] = _ring[(start + k) % RingSize]; }
                        SavedRingLen = RingSize;
                        OnFirstReset?.Invoke();
                    }
                }
                _prev = p;
                return false;
            }

            public void OnInstructionExecuted(uint pc, RetroCore.Debugger.Abstractions.InstructionFlags flags) { }
        }
    }
}
