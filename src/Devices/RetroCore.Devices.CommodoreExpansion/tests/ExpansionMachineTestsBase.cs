//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Machines.Base.Expansion;

namespace RetroCore.Devices.CommodoreExpansion.Tests
{
    /// <summary>
    /// The two devices in a whole machine: small 6502 programs, poked into RAM and run by the
    /// machine's own processor, do what GEOS does with a RAM Expansion Unit and a geoRAM. The
    /// tests are written once here and run on the Commodore 64 and the Commodore 128 through
    /// the two classes built on this one, which only say how each machine is made and banked.
    /// </summary>
    /// <remarks>
    /// The machines are built with empty ROMs (no ROM file needed): only RAM, the I/O area and
    /// the test's own code are used. The banking is the one GEOS runs in: on the C64 all RAM
    /// (<c>CPU_DATA = RAM_64K</c>), on the C128 configuration <c>CIOIN</c> (<c>$7E</c>: RAM
    /// block 1 with the I/O chips in) and <c>$D506 = $40</c>, which the GEOS 128 start code
    /// sets (kernal/header/header.s: <c>LoadB config, CIOIN</c> / <c>LoadB rcr, $40</c>).
    /// </remarks>
    public abstract class ExpansionMachineTestsBase
    {
        /// <summary>Where the test programs are put.</summary>
        protected const ushort ProgramAddress = 0x3000;

        // Where a test program leaves the A and X registers a GEOS routine came back with.
        private const ushort ResultA = 0x3F00;
        private const ushort ResultX = 0x3F01;

        // The block of computer memory the transfers use, and its length.
        private const ushort Buffer = 0x4000;
        private const int BufferLength = 0x0300;

        // How many instructions a test program gets before the test gives up on it.
        private const int InstructionBudget = 200000;

        // ── What the two machines differ in ──

        /// <summary>GEOS 64 or GEOS 128.</summary>
        internal abstract GeosTarget Target { get; }

        /// <summary>Builds the machine, takes its reset and sets the banking GEOS runs in.</summary>
        protected abstract void NewMachine();

        /// <summary>Plugs a device into the machine's expansion port (<see langword="null"/> = pull it out).</summary>
        /// <param name="device">The device.</param>
        protected abstract void Attach(ICommodoreExpansionDevice? device);

        /// <summary>The device in the machine's port.</summary>
        protected abstract ICommodoreExpansionDevice? PluggedDevice { get; }

        /// <summary>Reads a byte as the processor sees it now.</summary>
        /// <param name="address">The address.</param>
        /// <returns>The byte.</returns>
        protected abstract byte Peek(uint address);

        /// <summary>Writes a byte as the processor would now.</summary>
        /// <param name="address">The address.</param>
        /// <param name="value">The byte.</param>
        protected abstract void Poke(uint address, byte value);

        /// <summary>The processor's program counter.</summary>
        protected abstract ushort ProgramCounter { get; set; }

        /// <summary>Runs a number of instructions.</summary>
        /// <param name="instructions">How many.</param>
        protected abstract void Run(int instructions);

        /// <summary>Resets the machine (the reset button), then takes the reset and sets the GEOS banking again.</summary>
        protected abstract void ResetMachine();

        /// <summary>Banks the I/O chips in, so the test can reach a device register with <see cref="Poke"/>.</summary>
        protected abstract void BankIoIn();

        /// <summary>Puts the banking back to the one GEOS runs in.</summary>
        protected abstract void BankAsGeos();

        /// <summary>
        /// Writes a byte into the RAM under the I/O chips at <c>$D000-$DFFF</c>, in the RAM
        /// block the unit's transfers reach.
        /// </summary>
        /// <param name="address">The address, <c>$D000-$DFFF</c>.</param>
        /// <param name="value">The byte.</param>
        protected abstract void PokeRamUnderIo(uint address, byte value);

        /// <summary>
        /// Reads a byte of the RAM under the I/O chips at <c>$D000-$DFFF</c>, in the RAM block
        /// GEOS runs in, and leaves the banking as <see cref="BankIoIn"/> does.
        /// </summary>
        /// <param name="address">The address, <c>$D000-$DFFF</c>.</param>
        /// <returns>The byte in the RAM.</returns>
        protected abstract byte PeekRamUnderIo(uint address);

        /// <summary>
        /// What a read of <c>$DE00-$DFFF</c> gives on this machine with nothing in the port.
        /// </summary>
        protected virtual byte EmptyPortByte => 0xFF;

        /// <summary>
        /// Adds the instructions that bank the I/O chips out, write <c>$FF00</c> and bank them
        /// in again: what a program does to start a transfer that waits for <c>$FF00</c>.
        /// </summary>
        /// <param name="p">The program to add to.</param>
        internal abstract void EmitWriteFF00WithIoBankedOut(Mos6502Program p);

        /// <summary>A fresh machine for each test.</summary>
        [SetUp]
        public void SetUp()
        {
            NewMachine();
        }

        // ── GEOS RAM routines (kernal/reu/reu.s) ──

        /// <summary>
        /// GEOS <c>StashRAM</c>, <c>FetchRAM</c>, <c>SwapRAM</c> and <c>VerifyRAM</c>, run as
        /// GEOS code, move and compare the block and come back with what GEOS expects: X = 0
        /// and in A the status bits <c>$40</c> (end of block), or with the fault bit
        /// <c>$20</c> after a compare that found a difference.
        /// </summary>
        [Test]
        public void GeosRamRoutines_StashFetchSwapVerify_GiveTheStatusGeosExpects()
        {
            CommodoreReu reu = new CommodoreReu(CommodoreReuModel.Reu1750);
            Attach(reu);
            Mos6502Program p = BuildRamRoutineCalls();
            Load(p);
            Poke(GeosReuCode.RamExpSize, 8);                 // ramExpSize: GEOS found eight banks
            FillBuffer(seed: 1);
            int inReu = (5 << 16) | 0x1200;                  // bank 5, address $1200

            // StashRAM: r0 = computer address, r1 = unit address, r2 = length, r3L = bank.
            SetGeosRegisters(Buffer, 0x1200, BufferLength, bank: 5);
            Call(p, "callStash");
            Assert.That(Peek(ResultA) & 0x60, Is.EqualTo(0x40), "StashRAM: end of block, no fault");
            Assert.That(Peek(ResultX), Is.EqualTo(0), "StashRAM: X = 0, no error");
            for (int i = 0; i < BufferLength; i++)
            {
                Assert.That(reu.Memory[inReu + i], Is.EqualTo(Pattern(i, 1)), "unit byte " + i + " after StashRAM");
            }

            // VerifyRAM on equal blocks.
            Call(p, "callVerify");
            Assert.That(Peek(ResultA) & 0x60, Is.EqualTo(0x40), "VerifyRAM of equal blocks: end of block, no fault");

            // FetchRAM into a cleared block.
            for (int i = 0; i < BufferLength; i++)
            {
                Poke((uint)(Buffer + i), 0x00);
            }
            Call(p, "callFetch");
            Assert.That(Peek(ResultA) & 0x60, Is.EqualTo(0x40), "FetchRAM: end of block");
            for (int i = 0; i < BufferLength; i++)
            {
                Assert.That(Peek((uint)(Buffer + i)), Is.EqualTo(Pattern(i, 1)), "computer byte " + i + " after FetchRAM");
            }

            // SwapRAM: new content in the computer goes out, the old comes back.
            FillBuffer(seed: 2);
            Call(p, "callSwap");
            Assert.That(Peek(ResultA) & 0x60, Is.EqualTo(0x40), "SwapRAM: end of block");
            for (int i = 0; i < BufferLength; i++)
            {
                Assert.That(Peek((uint)(Buffer + i)), Is.EqualTo(Pattern(i, 1)), "computer byte " + i + " after SwapRAM");
                Assert.That(reu.Memory[inReu + i], Is.EqualTo(Pattern(i, 2)), "unit byte " + i + " after SwapRAM");
            }

            // VerifyRAM on blocks that differ (after the swap they do, from the first byte).
            Call(p, "callVerify");
            Assert.That(Peek(ResultA) & 0x60, Is.EqualTo(0x20), "VerifyRAM of different blocks: fault, no end of block");
            Assert.That(Peek(ResultX), Is.EqualTo(0));

            AssertBankingIsGeos();
        }

        /// <summary>
        /// GEOS <c>DoRAMOp</c> refuses a bank at or past <c>ramExpSize</c> with X =
        /// <c>DEV_NOT_FOUND</c> and touches nothing (reu.s: <c>cmp ramExpSize / bcs @3</c>).
        /// </summary>
        [Test]
        public void GeosRamRoutines_BankPastTheEnd_ComesBackWithDevNotFound()
        {
            CommodoreReu reu = new CommodoreReu(CommodoreReuModel.Reu1750);
            Attach(reu);
            Mos6502Program p = BuildRamRoutineCalls();
            Load(p);
            Poke(GeosReuCode.RamExpSize, 8);
            FillBuffer(seed: 1);

            SetGeosRegisters(Buffer, 0x0000, BufferLength, bank: 8);
            Call(p, "callStash");
            Assert.That(Peek(ResultX), Is.EqualTo(GeosReuCode.DevNotFound));
            Assert.That(reu.Memory.IndexOfAnyExcept((byte)0), Is.EqualTo(-1), "nothing was written to the unit");
        }

        // ── The search for a unit GEOS does at start (128 CONFIGURE) ──

        /// <summary>
        /// The search of GEOS 128's CONFIGURE finds each unit with its number of 64 KB banks:
        /// 2 for the 1700, 4 for the 1764, 8 for the 1750. It leaves the unit's memory as it
        /// found it.
        /// </summary>
        [TestCase(CommodoreReuModel.Reu1700, 2)]
        [TestCase(CommodoreReuModel.Reu1764, 4)]
        [TestCase(CommodoreReuModel.Reu1750, 8)]
        public void GeosSearch_FindsTheUnit_AndItsSize(CommodoreReuModel model, int banks)
        {
            CommodoreReu reu = new CommodoreReu(model);
            for (int bank = 0; bank < reu.MemorySize / 0x10000; bank++)
            {
                for (int i = 0; i < 8; i++)
                {
                    reu.Memory[(bank << 16) + i] = (byte)(0xA0 + bank + i);
                }
            }
            Attach(reu);

            Assert.That(RunGeosSearch(), Is.EqualTo(banks), "ramExpSize");
            for (int bank = 0; bank < reu.MemorySize / 0x10000; bank++)
            {
                for (int i = 0; i < 8; i++)
                {
                    Assert.That(reu.Memory[(bank << 16) + i], Is.EqualTo(0xA0 + bank + i), "bank " + bank + " byte " + i + " was put back");
                }
            }
        }

        /// <summary>With nothing in the port CONFIGURE's search finds no unit (ramExpSize = 0).</summary>
        [Test]
        public void GeosSearch_WithNothingPluggedIn_FindsNoUnit()
        {
            Assert.That(PluggedDevice, Is.Null);
            Assert.That(RunGeosSearch(), Is.EqualTo(0));
        }

        /// <summary>A geoRAM is not taken for a RAM Expansion Unit.</summary>
        [Test]
        public void GeosSearch_WithAGeoRamPluggedIn_FindsNoUnit()
        {
            Attach(new GeoRam());
            Assert.That(RunGeosSearch(), Is.EqualTo(0));
        }

        // ── Starting GEOS again out of the unit (kernal/header/header.s) ──

        /// <summary>
        /// The code GEOS uses to start itself again out of the unit copies a table into the
        /// registers, the command last, and gets <c>$0500</c> bytes from the unit's address
        /// <c>$007E00</c> at <c>$6000</c>. It never writes <c>$DF0A</c>, so it only works when
        /// a reset leaves both addresses counting.
        /// </summary>
        [Test]
        public void GeosBootFromReu_FetchesTheKeptCodeTo6000()
        {
            CommodoreReu reu = new CommodoreReu(CommodoreReuModel.Reu1750);
            for (int i = 0; i < 0x500; i++)
            {
                reu.Memory[0x7E00 + i] = Pattern(i, 6);
            }
            Attach(reu);

            Mos6502Program p = new Mos6502Program(ProgramAddress);
            EmitBankIoIn(p);
            GeosReuCode.EmitBootFromReu(p, "done");
            p.Halt("done");
            Load(p);
            ProgramCounter = ProgramAddress;
            RunTo(p.AddressOf("done"));

            for (int i = 0; i < 0x500; i++)
            {
                Assert.That(Peek((uint)(0x6000 + i)), Is.EqualTo(Pattern(i, 6)), "computer byte " + i);
            }
            Assert.That(Peek(0x5FFF), Is.Not.EqualTo(Pattern(0, 6)), "nothing before $6000");
            Assert.That(reu.ReadIo(0xDF00) & 0x60, Is.EqualTo(0x40), "end of block");
        }

        // ── The $FF00 start ──

        /// <summary>
        /// A stash with bit 4 of the command clear waits for the write to <c>$FF00</c>; the
        /// program banks the I/O chips out first, so the RAM under them at <c>$D000</c> is what
        /// goes to the unit (the use the user's guide gives for the option).
        /// </summary>
        [Test]
        public void TransferThatWaitsForFF00_StartsOnTheWrite_AndTakesTheRamUnderIo()
        {
            CommodoreReu reu = new CommodoreReu(CommodoreReuModel.Reu1750);
            Attach(reu);
            for (int i = 0; i < 0x100; i++)
            {
                PokeRamUnderIo((uint)(0xD000 + i), Pattern(i, 7));
            }

            Mos6502Program p = new Mos6502Program(ProgramAddress);
            EmitBankIoIn(p);
            EmitLoadReuRegisters(p, computer: 0xD000, reu: 0x0000, bank: 1, length: 0x100);
            p.Op(0xA9, 0x80);                       // lda #%10000000 ; computer -> unit, wait for $FF00
            p.Abs(0x8D, 0xDF01);                    // sta $DF01
            p.Halt("armed");
            p.Label("go");
            EmitWriteFF00WithIoBankedOut(p);
            p.Halt("done");
            Load(p);

            ProgramCounter = ProgramAddress;
            RunTo(p.AddressOf("armed"));
            Assert.That(reu.Memory.Slice(0x10000, 0x100).IndexOfAnyExcept((byte)0), Is.EqualTo(-1), "nothing moved before the write to $FF00");

            ProgramCounter = p.AddressOf("go");
            RunTo(p.AddressOf("done"));
            for (int i = 0; i < 0x100; i++)
            {
                Assert.That(reu.Memory[0x10000 + i], Is.EqualTo(Pattern(i, 7)), "unit byte " + i);
            }
            Assert.That(reu.ReadIo(0xDF00) & 0x60, Is.EqualTo(0x40), "end of block");
        }

        // ── What a transfer reaches at $D000-$DFFF: the I/O chips or the RAM ──

        /// <summary>
        /// A fetch into <c>$D020</c> with the I/O chips banked in writes the VIC chip's border
        /// colour register and leaves the RAM under it alone. Source: the user's guide,
        /// "without the FF00 option, I/O space would be enabled when DMA was initiated".
        /// </summary>
        [Test]
        public void FetchIntoD020_WithIoBankedIn_ChangesTheBorderColourRegister()
        {
            CommodoreReu reu = new CommodoreReu(CommodoreReuModel.Reu1750);
            reu.Memory[0x10000] = 0x0A;
            Attach(reu);
            PokeRamUnderIo(0xD020, 0x33);
            BankIoIn();
            Poke(0xD020, 0x05);

            Mos6502Program p = new Mos6502Program(ProgramAddress);
            EmitBankIoIn(p);
            EmitLoadReuRegisters(p, computer: 0xD020, reu: 0x0000, bank: 1, length: 1);
            p.Op(0xA9, 0x91);                       // lda #%10010001 ; unit -> computer, at once
            p.Abs(0x8D, 0xDF01);                    // sta $DF01
            p.Halt("done");
            Load(p);
            ProgramCounter = ProgramAddress;
            RunTo(p.AddressOf("done"));

            Assert.That(reu.ReadIo(0xDF00) & 0x60, Is.EqualTo(0x40), "end of block");
            BankIoIn();
            Assert.That(Peek(0xD020) & 0x0F, Is.EqualTo(0x0A), "the border colour register took the byte");
            Assert.That(PeekRamUnderIo(0xD020), Is.EqualTo(0x33), "the RAM under the register is as it was");
        }

        /// <summary>
        /// The same fetch started by the write to <c>$FF00</c> with the I/O chips banked out
        /// writes the RAM and leaves the border colour register alone.
        /// </summary>
        [Test]
        public void FetchIntoD020_WithIoBankedOut_ChangesTheRam()
        {
            CommodoreReu reu = new CommodoreReu(CommodoreReuModel.Reu1750);
            reu.Memory[0x10000] = 0x0A;
            Attach(reu);
            PokeRamUnderIo(0xD020, 0x33);
            BankIoIn();
            Poke(0xD020, 0x05);

            Mos6502Program p = new Mos6502Program(ProgramAddress);
            EmitBankIoIn(p);
            EmitLoadReuRegisters(p, computer: 0xD020, reu: 0x0000, bank: 1, length: 1);
            p.Op(0xA9, 0x81);                       // lda #%10000001 ; unit -> computer, wait for $FF00
            p.Abs(0x8D, 0xDF01);                    // sta $DF01
            EmitWriteFF00WithIoBankedOut(p);
            p.Halt("done");
            Load(p);
            ProgramCounter = ProgramAddress;
            RunTo(p.AddressOf("done"));

            Assert.That(reu.ReadIo(0xDF00) & 0x60, Is.EqualTo(0x40), "end of block");
            Assert.That(PeekRamUnderIo(0xD020), Is.EqualTo(0x0A), "the RAM took the byte");
            BankIoIn();
            Assert.That(Peek(0xD020) & 0x0F, Is.EqualTo(0x05), "the border colour register is untouched");
        }

        /// <summary>
        /// A stash from <c>$D020</c> with the I/O chips banked in takes the register's value,
        /// not the RAM under it.
        /// </summary>
        [Test]
        public void StashFromD020_WithIoBankedIn_TakesTheRegister()
        {
            CommodoreReu reu = new CommodoreReu(CommodoreReuModel.Reu1750);
            Attach(reu);
            PokeRamUnderIo(0xD020, 0x33);
            BankIoIn();
            Poke(0xD020, 0x05);

            Mos6502Program p = new Mos6502Program(ProgramAddress);
            EmitBankIoIn(p);
            EmitLoadReuRegisters(p, computer: 0xD020, reu: 0x0000, bank: 1, length: 1);
            p.Op(0xA9, 0x90);                       // lda #%10010000 ; computer -> unit, at once
            p.Abs(0x8D, 0xDF01);                    // sta $DF01
            p.Halt("done");
            Load(p);
            ProgramCounter = ProgramAddress;
            RunTo(p.AddressOf("done"));

            Assert.That(reu.Memory[0x10000] & 0x0F, Is.EqualTo(0x05), "the unit holds the border colour");
            Assert.That(reu.Memory[0x10000], Is.Not.EqualTo(0x33), "not the RAM under the register");
        }

        // ── Interrupt, reset, one device at a time ──

        /// <summary>
        /// With the end-of-block interrupt switched on the unit interrupts the processor once
        /// per transfer; the handler's read of <c>$DF00</c> sees the pending bit and lets the
        /// line go.
        /// </summary>
        [Test]
        public void EndOfBlockInterrupt_ReachesTheProcessor_AndTheStatusReadEndsIt()
        {
            const ushort handler = 0x3200;
            const ushort count = 0x3F10;
            const ushort statusSeen = 0x3F11;
            CommodoreReu reu = new CommodoreReu(CommodoreReuModel.Reu1750);
            Attach(reu);

            Mos6502Program h = new Mos6502Program(handler);
            h.Abs(0xEE, count);                     // inc count
            h.Abs(0xAD, 0xDF00);                    // lda $DF00   ; clears the interrupt
            h.Abs(0x8D, statusSeen);                // sta statusSeen
            h.Op(0x40);                             // rti
            Load(h);

            Mos6502Program p = new Mos6502Program(ProgramAddress);
            EmitBankIoIn(p);
            EmitLoadReuRegisters(p, computer: Buffer, reu: 0x0000, bank: 0, length: 0x10);
            p.Abs(0xAD, 0xDF00);                    // lda $DF00   ; clear the old status first (user's guide)
            p.Op(0xA9, 0xC0);                       // lda #%11000000 ; interrupts on, at end of block
            p.Abs(0x8D, 0xDF09);                    // sta $DF09
            p.Op(0x58);                             // cli
            p.Halt("idle");
            p.Label("go");
            p.Op(0xA9, 0x90);                       // lda #%10010000 ; computer -> unit, at once
            p.Abs(0x8D, 0xDF01);                    // sta $DF01
            p.Halt("done");
            Load(p);
            BankIoIn();                             // the IRQ vector is RAM in this banking on both machines
            Poke(0xFFFE, (byte)(handler & 0xFF));
            Poke(0xFFFF, (byte)(handler >> 8));
            Poke(count, 0);
            BankAsGeos();

            ProgramCounter = ProgramAddress;
            RunTo(p.AddressOf("idle"));
            Run(200);
            Assert.That(Peek(count), Is.EqualTo(0), "no interrupt before a transfer");

            ProgramCounter = p.AddressOf("go");
            RunTo(p.AddressOf("done"));
            Run(200);
            Assert.That(Peek(count), Is.EqualTo(1), "one interrupt for the one transfer");
            Assert.That(Peek(statusSeen) & 0xE0, Is.EqualTo(0xC0), "the handler saw pending + end of block");
        }

        /// <summary>
        /// A machine reset puts the unit's registers back and keeps its RAM; the unit stays in
        /// the port.
        /// </summary>
        [Test]
        public void MachineReset_KeepsTheUnitsRam_AndResetsItsRegisters()
        {
            CommodoreReu reu = new CommodoreReu(CommodoreReuModel.Reu1750);
            Attach(reu);
            Mos6502Program p = BuildRamRoutineCalls();
            Load(p);
            Poke(GeosReuCode.RamExpSize, 8);
            FillBuffer(seed: 4);
            SetGeosRegisters(Buffer, 0x0000, BufferLength, bank: 2);
            Call(p, "callStash");

            ResetMachine();

            Assert.That(PluggedDevice, Is.SameAs(reu));
            Assert.That(reu.Memory[0x20000 + 5], Is.EqualTo(Pattern(5, 4)), "the RAM kept its content");
            Assert.That(reu.ReadIo(0xDF07), Is.EqualTo(0xFF), "length register back at its start value");
            Assert.That(reu.ReadIo(0xDF08), Is.EqualTo(0xFF));
            Assert.That(reu.ReadIo(0xDF02), Is.EqualTo(0x00), "computer address back at 0");
        }

        /// <summary>The port holds one device: plugging the geoRAM in takes the unit out, and its registers are gone.</summary>
        [Test]
        public void PluggingASecondDeviceIn_TakesTheFirstOut()
        {
            CommodoreReu reu = new CommodoreReu(CommodoreReuModel.Reu1750);
            GeoRam geo = new GeoRam();
            Attach(reu);
            BankIoIn();
            Poke(0xDF02, 0x5A);
            Assert.That(Peek(0xDF02), Is.EqualTo(0x5A), "the unit answers");

            Attach(geo);
            Assert.That(PluggedDevice, Is.SameAs(geo));
            Assert.That(Peek(0xDF02), Is.EqualTo(0xFF), "the unit's register is gone");
            Poke(0xDE10, 0x33);
            Assert.That(Peek(0xDE10), Is.EqualTo(0x33), "the geoRAM window answers");

            Attach(null);
            Assert.That(PluggedDevice, Is.Null);
            Assert.That(Peek(0xDE10), Is.EqualTo(EmptyPortByte), "empty port");
        }

        // ── geoRAM ──

        /// <summary>
        /// A program writes a byte into four pages in different blocks through the window and
        /// reads them back in the other order: each page kept its own byte.
        /// </summary>
        [Test]
        public void GeoRam_PagesWrittenThroughTheWindow_ReadBackAcrossPageAndBlockChanges()
        {
            const ushort results = 0x3F20;
            byte[] blocks = { 0, 0, 7, 31 };
            byte[] pages = { 0, 63, 5, 63 };
            byte[] values = { 0x11, 0x22, 0x33, 0x44 };
            GeoRam geo = new GeoRam();
            Attach(geo);

            Mos6502Program p = new Mos6502Program(ProgramAddress);
            EmitBankIoIn(p);
            for (int i = 0; i < values.Length; i++)
            {
                p.Op(0xA9, blocks[i]);              // lda #block
                p.Abs(0x8D, 0xDFFF);                // sta $DFFF
                p.Op(0xA9, pages[i]);               // lda #page
                p.Abs(0x8D, 0xDFFE);                // sta $DFFE
                p.Op(0xA9, values[i]);              // lda #value
                p.Abs(0x8D, 0xDE80);                // sta $DE80
            }
            for (int i = values.Length - 1; i >= 0; i--)
            {
                p.Op(0xA9, pages[i]);               // lda #page
                p.Abs(0x8D, 0xDFFE);                // sta $DFFE
                p.Op(0xA9, blocks[i]);              // lda #block
                p.Abs(0x8D, 0xDFFF);                // sta $DFFF
                p.Abs(0xAD, 0xDE80);                // lda $DE80
                p.Abs(0x8D, (ushort)(results + i)); // sta results+i
            }
            p.Halt("done");
            Load(p);

            ProgramCounter = ProgramAddress;
            RunTo(p.AddressOf("done"));

            for (int i = 0; i < values.Length; i++)
            {
                Assert.That(Peek((uint)(results + i)), Is.EqualTo(values[i]), "read back block " + blocks[i] + " page " + pages[i]);
                int address = (blocks[i] * GeoRam.BlockBytes) + (pages[i] * GeoRam.PageBytes) + 0x80;
                Assert.That(geo.Memory[address], Is.EqualTo(values[i]), "geoRAM byte at block " + blocks[i] + " page " + pages[i]);
            }
        }

        // ── Helpers for the classes built on this one ──

        /// <summary>The pattern byte the tests fill memory with; never 0, so a byte that was not moved shows.</summary>
        /// <param name="index">The byte's place in the block.</param>
        /// <param name="seed">Which pattern.</param>
        /// <returns>The byte.</returns>
        protected static byte Pattern(int index, int seed) => (byte)(((index * 7) + (seed * 31)) | 0x01);

        /// <summary>Pokes a program into memory at its address.</summary>
        /// <param name="program">The program.</param>
        internal void Load(Mos6502Program program)
        {
            byte[] bytes = program.Build();
            for (int i = 0; i < bytes.Length; i++)
            {
                Poke((uint)(program.Origin + i), bytes[i]);
            }
        }

        /// <summary>Runs until the program counter is at <paramref name="address"/>; fails when it does not get there.</summary>
        /// <param name="address">The address of a jump to itself.</param>
        protected void RunTo(ushort address)
        {
            int left = InstructionBudget;
            while (ProgramCounter != address && left > 0)
            {
                Run(1);
                left--;
            }
            Assert.That(ProgramCounter, Is.EqualTo(address),
                "the program did not reach $" + address.ToString("X4") + " within " + InstructionBudget + " instructions");
        }

        /// <summary>
        /// Adds the instructions that load the unit's address and length registers and clear
        /// the address control register, in the order GEOS writes them.
        /// </summary>
        /// <param name="p">The program to add to.</param>
        /// <param name="computer">The computer address.</param>
        /// <param name="reu">The unit's address inside the bank.</param>
        /// <param name="bank">The unit's bank.</param>
        /// <param name="length">The number of bytes.</param>
        internal static void EmitLoadReuRegisters(Mos6502Program p, ushort computer, ushort reu, byte bank, ushort length)
        {
            p.Op(0xA9, (byte)(computer >> 8));      // lda #>computer
            p.Abs(0x8D, 0xDF03);                    // sta $DF03
            p.Op(0xA9, (byte)computer);             // lda #<computer
            p.Abs(0x8D, 0xDF02);                    // sta $DF02
            p.Op(0xA9, (byte)(reu >> 8));           // lda #>reu
            p.Abs(0x8D, 0xDF05);                    // sta $DF05
            p.Op(0xA9, (byte)reu);                  // lda #<reu
            p.Abs(0x8D, 0xDF04);                    // sta $DF04
            p.Op(0xA9, bank);                       // lda #bank
            p.Abs(0x8D, 0xDF06);                    // sta $DF06
            p.Op(0xA9, (byte)(length >> 8));        // lda #>length
            p.Abs(0x8D, 0xDF08);                    // sta $DF08
            p.Op(0xA9, (byte)length);               // lda #<length
            p.Abs(0x8D, 0xDF07);                    // sta $DF07
            p.Op(0xA9, 0x00);                       // lda #0
            p.Abs(0x8D, 0xDF0A);                    // sta $DF0A
        }

        /// <summary>Adds the instructions that bank the I/O chips in, as GEOS's START_IO does.</summary>
        /// <param name="p">The program to add to.</param>
        internal void EmitBankIoIn(Mos6502Program p)
        {
            if (Target == GeosTarget.C64)
            {
                p.Op(0xA9, GeosReuCode.IoIn);       // LoadB CPU_DATA, IO_IN
                p.Op(0x85, GeosReuCode.CpuData);
            }
            // GEOS 128 runs with the I/O chips in (CIOIN) all the time.
        }

        /// <summary>Fails unless the machine's banking is the one GEOS runs in.</summary>
        protected abstract void AssertBankingIsGeos();

        // ── Private helpers ──

        // The RAM routines of GEOS and one small caller per routine, which keeps A and X.
        private Mos6502Program BuildRamRoutineCalls()
        {
            Mos6502Program p = new Mos6502Program(ProgramAddress);
            GeosReuCode.EmitRamRoutines(p, Target);
            EmitCall(p, "callStash", "StashRAM");
            EmitCall(p, "callFetch", "FetchRAM");
            EmitCall(p, "callSwap", "SwapRAM");
            EmitCall(p, "callVerify", "VerifyRAM");
            p.Halt("done");
            return p;
        }

        private static void EmitCall(Mos6502Program p, string name, string routine)
        {
            p.Label(name);
            p.Abs(0x20, routine);                   // jsr routine
            p.Abs(0x8D, ResultA);                   // sta ResultA
            p.Abs(0x8E, ResultX);                   // stx ResultX
            p.Abs(0x4C, "done");                    // jmp done
        }

        private void Call(Mos6502Program p, string name)
        {
            Poke(ResultA, 0xEE);
            Poke(ResultX, 0xEE);
            ProgramCounter = p.AddressOf(name);
            RunTo(p.AddressOf("done"));
        }

        private void SetGeosRegisters(ushort computer, ushort reu, int length, byte bank)
        {
            Poke(GeosReuCode.R0L, (byte)computer);
            Poke(GeosReuCode.R0H, (byte)(computer >> 8));
            Poke(GeosReuCode.R1L, (byte)reu);
            Poke(GeosReuCode.R1H, (byte)(reu >> 8));
            Poke(GeosReuCode.R2L, (byte)length);
            Poke(GeosReuCode.R2H, (byte)(length >> 8));
            Poke(GeosReuCode.R3L, bank);
        }

        private void FillBuffer(int seed)
        {
            for (int i = 0; i < BufferLength; i++)
            {
                Poke((uint)(Buffer + i), Pattern(i, seed));
            }
        }

        // Where the search keeps the unit's eight bytes during a probe, where it reads them
        // back to, and the eight bytes it writes (any eight do; these are the test's own).
        private const ushort SavedBytes = 0x2055;
        private const ushort ReadBack = 0x204D;
        private const ushort ProbeText = 0x2040;
        private static readonly byte[] s_probeText = { 0x52, 0x65, 0x74, 0x72, 0x6F, 0x43, 0x6F, 0x72 };

        // The search for a unit that "128 CONFIGURE" on the GEOS 128 2.0 system disk does
        // (record 0, file addresses $0CD1-$0D75, read by disassembly), step by step in the same
        // order. The file's own code is NOT in the repository: the register reads and writes
        // are done here through the processor's bus, and each bank is probed by GEOS's own
        // FetchRAM and StashRAM (kernal/reu/reu.s) run by the machine's processor. The search
        // of GEOS 64's CONFIGURE was not read; the tests run this one on the C64 too.
        // Gives ramExpSize: the number of 64 KB banks, 0 = no unit.
        private int RunGeosSearch()
        {
            Mos6502Program p = BuildRamRoutineCalls();
            Load(p);
            for (int i = 0; i < s_probeText.Length; i++)
            {
                Poke((uint)(ProbeText + i), s_probeText[i]);
            }
            BankIoIn();                                       // $0CCE: jsr InitForIO

            int maxBanks = 2;                                 // $0CD6
            if ((Peek(0xDF00) & 0x10) != 0)                   // $0CDB: size bit set
            {
                maxBanks = 8;
            }
            if ((Peek(0xDF00) & 0xE0) != 0)                   // $0CE7: the second read must show bits 7-5 clear
            {
                return 0;
            }
            Poke(0xDF02, 0x55);                               // $0CEE: $DF02 must hold what is written
            if (Peek(0xDF02) != 0x55)
            {
                return 0;
            }
            Poke(0xDF02, 0xAA);                               // $0CF8
            Run(512);                                         // $0CFD: a delay loop of 256 x (dey / bne)
            if (Peek(0xDF02) != 0xAA)
            {
                return 0;
            }

            int ramExpSize = 1;                               // $0D07
            byte bank = 0;
            while (true)
            {
                Poke(GeosReuCode.RamExpSize, (byte)ramExpSize);
                if (!BankAnswers(p, bank))                    // $0D10: jsr $0D2B / bcc
                {
                    ramExpSize--;                             // $0D25
                    break;
                }
                if (ramExpSize == maxBanks)                   // $0D15
                {
                    break;
                }
                ramExpSize++;                                 // $0D1D
                bank++;
            }
            return ramExpSize;
        }

        // $0D2B: keep the bank's first eight bytes, write the probe text there, read it back,
        // put the kept bytes back; the bank is there when the text came back.
        private bool BankAnswers(Mos6502Program p, byte bank)
        {
            SetGeosRegisters(SavedBytes, 0x0000, 8, bank);
            Call(p, "callFetch");                             // $0D41
            SetGeosRegisters(ProbeText, 0x0000, 8, bank);
            Call(p, "callStash");                             // $0D4C
            SetGeosRegisters(ReadBack, 0x0000, 8, bank);
            Call(p, "callFetch");                             // $0D57
            SetGeosRegisters(SavedBytes, 0x0000, 8, bank);
            Call(p, "callStash");                             // $0D62
            for (int i = 0; i < 8; i++)                       // $0D65
            {
                if (Peek((uint)(ReadBack + i)) != s_probeText[i])
                {
                    return false;
                }
            }
            return true;
        }
    }
}
