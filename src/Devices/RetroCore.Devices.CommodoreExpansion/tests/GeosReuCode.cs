//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Devices.CommodoreExpansion.Tests
{
    /// <summary>Which GEOS the code is built for: the two differ in how they bank the I/O chips in.</summary>
    internal enum GeosTarget
    {
        /// <summary>GEOS 64 (the plain build of the GEOS source).</summary>
        C64,

        /// <summary>GEOS 128 (the <c>bsw128</c> build of the GEOS source).</summary>
        C128,
    }

    /// <summary>
    /// The REU code of GEOS as 6502 bytes, for the machine tests: the RAM routines of the GEOS
    /// KERNAL and the code that starts GEOS again out of the unit.
    /// </summary>
    /// <remarks>
    /// Source: the GEOS source (reverse engineered by Maciej Witkowiak and Michael Steil),
    /// <c>kernal/reu/reu.s</c> (the path that is neither <c>wheels</c> nor <c>wheels_size</c>)
    /// and <c>kernal/header/header.s</c>, with the macros of <c>inc/geosmac.inc</c> written
    /// out. Labels in the comments are the source's. The same RAM routine bytes are in the file
    /// GEOBOOT128 on the GEOS 128 2.0 system disk (checked by disassembly, not copied from it).
    /// </remarks>
    internal static class GeosReuCode
    {
        // GEOS zero page and variables (inc/geossym.inc, inc/kernal.inc, inc/c64.inc, inc/const.inc).
        public const byte CpuData = 0x01;           // CPU_DATA
        public const byte R0L = 0x02;
        public const byte R0H = 0x03;
        public const byte R1L = 0x04;
        public const byte R1H = 0x05;
        public const byte R2L = 0x06;
        public const byte R2H = 0x07;
        public const byte R3L = 0x08;
        public const ushort RamExpSize = 0x88C3;    // ramExpSize: the number of 64 KB banks found
        public const ushort ClkReg = 0xD030;        // clkreg: the C128's 2 MHz switch
        public const ushort ExpBase = 0xDF00;       // EXP_BASE
        public const byte IoIn = 0x35;              // IO_IN: "60K RAM, 4K I/O space in"
        public const byte Ram64K = 0x30;            // RAM_64K
        public const byte CIoIn = 0x7E;             // CIOIN: the C128 configuration GEOS 128 runs in
        public const byte DevNotFound = 13;         // DEV_NOT_FOUND

        /// <summary>
        /// Adds <c>_VerifyRAM</c>, <c>_StashRAM</c>, <c>_SwapRAM</c>, <c>_FetchRAM</c> and
        /// <c>_DoRAMOp</c> (kernal/reu/reu.s lines 23-103) under those names without the
        /// underscore.
        /// </summary>
        /// <param name="p">The program to add to.</param>
        /// <param name="target">GEOS 64 or GEOS 128.</param>
        public static void EmitRamRoutines(Mos6502Program p, GeosTarget target)
        {
            p.Label("VerifyRAM");
            p.Op(0xA0, 0x93);                       //      ldy #$93
            p.Branch(0xD0, "DoRAMOp");              //      bne _DoRAMOp
            p.Label("StashRAM");
            p.Op(0xA0, 0x90);                       //      ldy #$90
            p.Branch(0xD0, "DoRAMOp");              //      bne _DoRAMOp
            p.Label("SwapRAM");
            p.Op(0xA0, 0x92);                       //      ldy #$92
            p.Branch(0xD0, "DoRAMOp");              //      bne _DoRAMOp
            p.Label("FetchRAM");
            p.Op(0xA0, 0x91);                       //      ldy #$91
            p.Label("DoRAMOp");
            p.Op(0xA2, DevNotFound);                //      ldx #DEV_NOT_FOUND
            p.Op(0xA5, R3L);                        //      lda r3L
            p.Abs(0xCD, RamExpSize);                //      cmp ramExpSize
            p.Branch(0xB0, "DoRAMOp@3");            //      bcs @3 ; beyond end of REU
            if (target == GeosTarget.C128)
            {
                p.Abs(0xAE, ClkReg);                //      ldx clkreg            (.ifdef bsw128)
                p.Op(0xA9, 0x00);                   //      LoadB clkreg, 0
                p.Abs(0x8D, ClkReg);
                                                    //      START_IO_X: empty in the bsw128 build
            }
            else
            {
                p.Op(0xA6, CpuData);                //      START_IO_X: ldx CPU_DATA
                p.Op(0xA9, IoIn);                   //                  LoadB CPU_DATA, IO_IN
                p.Op(0x85, CpuData);
            }
            p.Op(0xA5, R0H);                        //      MoveW r0, EXP_BASE+2
            p.Abs(0x8D, ExpBase + 3);
            p.Op(0xA5, R0L);
            p.Abs(0x8D, ExpBase + 2);
            p.Op(0xA5, R1H);                        //      MoveW r1, EXP_BASE+4
            p.Abs(0x8D, ExpBase + 5);
            p.Op(0xA5, R1L);
            p.Abs(0x8D, ExpBase + 4);
            p.Op(0xA5, R3L);                        //      MoveB r3L, EXP_BASE+6
            p.Abs(0x8D, ExpBase + 6);
            p.Op(0xA5, R2H);                        //      MoveW r2, EXP_BASE+7
            p.Abs(0x8D, ExpBase + 8);
            p.Op(0xA5, R2L);
            p.Abs(0x8D, ExpBase + 7);
            p.Op(0xA9, 0x00);                       //      lda #0
            p.Abs(0x8D, ExpBase + 9);               //      sta EXP_BASE+9
            p.Abs(0x8D, ExpBase + 10);              //      sta EXP_BASE+10
            p.Abs(0x8C, ExpBase + 1);               //      sty EXP_BASE+1
            p.Label("DoRAMOp@1");
            p.Abs(0xAD, ExpBase);                   // @1:  lda EXP_BASE
            p.Op(0x29, 0x60);                       //      and #%01100000
            p.Branch(0xF0, "DoRAMOp@1");            //      beq @1
            if (target == GeosTarget.C128)
            {
                p.Abs(0x8E, ClkReg);                //      stx clkreg            (.ifdef bsw128)
                                                    //      END_IO_X: empty in the bsw128 build
            }
            else
            {
                p.Op(0x86, CpuData);                //      END_IO_X: stx CPU_DATA
            }
            p.Op(0xA2, 0x00);                       //      ldx #0
            p.Label("DoRAMOp@3");
            p.Op(0x60);                             // @3:  rts
        }

        /// <summary>
        /// Adds the code GEOS runs to start itself again out of the unit
        /// (kernal/header/header.s, labels <c>@1</c>, <c>@2</c> and <c>BootREUTab</c>): it
        /// copies nine bytes to <c>EXP_BASE+1..+9</c>, the command register last, which fetches
        /// <c>$0500</c> bytes from the unit's address <c>$007E00</c> to <c>$6000</c>. It then
        /// jumps to <paramref name="doneLabel"/> (the source goes on to <c>RunREU</c>).
        /// </summary>
        /// <remarks>
        /// The code never writes the address control register <c>$DF0A</c>: it counts on both
        /// addresses counting up after a reset. The source's delay loop (<c>@3: dey / bne @3</c>)
        /// is kept.
        /// </remarks>
        /// <param name="p">The program to add to.</param>
        /// <param name="doneLabel">Where to go afterwards.</param>
        public static void EmitBootFromReu(Mos6502Program p, string doneLabel)
        {
            p.Label("BootFromReu");
            p.Op(0xA0, 0x08);                       // @1:  ldy #8
            p.Label("BootFromReu@2");
            p.Abs(0xB9, "BootREUTab");              // @2:  lda BootREUTab,Y
            p.Abs(0x99, ExpBase + 1);               //      sta EXP_BASE+1,Y
            p.Op(0x88);                             //      dey
            p.Branch(0x10, "BootFromReu@2");        //      bpl @2
            p.Label("BootFromReu@3");
            p.Op(0x88);                             // @3:  dey
            p.Branch(0xD0, "BootFromReu@3");        //      bne @3
            p.Abs(0x4C, doneLabel);                 //      jmp RunREU
            p.Label("BootREUTab");
            p.Data(new byte[]
            {
                0x91, 0x00,                         //      .word $0091   command: fetch, at once; computer address low
                0x60, 0x00,                         //      .word $0060   computer address high = $60; unit address low
                0x7E, 0x00,                         //      .word $007e   unit address high = $7E; bank 0
                0x00, 0x05,                         //      .word $0500   length $0500
                0x00, 0x00,                         //      .word $0000   interrupt mask 0 (the tenth byte is not copied)
            });
        }
    }
}
