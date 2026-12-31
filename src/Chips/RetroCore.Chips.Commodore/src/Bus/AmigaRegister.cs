//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Commodore.Bus
{
    // Offsets from $DFF000 of the custom chip registers this package uses. The chips see only
    // address lines 1 to 8, so these nine bits are all there is. Names and addresses: Amiga
    // Hardware Reference Manual, appendix B.
    internal static class AmigaRegister
    {
        public const int DMACONR = 0x002;
        public const int VPOSR = 0x004;
        public const int VHPOSR = 0x006;
        public const int DSKDATR = 0x008;
        public const int JOY0DAT = 0x00A;
        public const int JOY1DAT = 0x00C;
        public const int CLXDAT = 0x00E;
        public const int ADKCONR = 0x010;
        public const int POT0DAT = 0x012;
        public const int POT1DAT = 0x014;
        public const int POTGOR = 0x016;
        public const int SERDATR = 0x018;
        public const int DSKBYTR = 0x01A;
        public const int INTENAR = 0x01C;
        public const int INTREQR = 0x01E;
        public const int DSKPTH = 0x020;
        public const int DSKPTL = 0x022;
        public const int DSKLEN = 0x024;
        public const int DSKDAT = 0x026;
        public const int VPOSW = 0x02A;
        public const int VHPOSW = 0x02C;
        public const int COPCON = 0x02E;
        public const int SERDAT = 0x030;
        public const int SERPER = 0x032;
        public const int POTGO = 0x034;
        public const int JOYTEST = 0x036;
        public const int STREQU = 0x038;
        public const int STRVBL = 0x03A;
        public const int STRHOR = 0x03C;
        public const int STRLONG = 0x03E;
        public const int BLTCON0 = 0x040;
        public const int BLTCON1 = 0x042;
        public const int BLTAFWM = 0x044;
        public const int BLTALWM = 0x046;
        public const int BLTCPTH = 0x048;
        public const int BLTCPTL = 0x04A;
        public const int BLTBPTH = 0x04C;
        public const int BLTBPTL = 0x04E;
        public const int BLTAPTH = 0x050;
        public const int BLTAPTL = 0x052;
        public const int BLTDPTH = 0x054;
        public const int BLTDPTL = 0x056;
        public const int BLTSIZE = 0x058;
        public const int BLTCON0L = 0x05A;
        public const int BLTSIZV = 0x05C;
        public const int BLTSIZH = 0x05E;
        public const int BLTCMOD = 0x060;
        public const int BLTBMOD = 0x062;
        public const int BLTAMOD = 0x064;
        public const int BLTDMOD = 0x066;
        public const int BLTCDAT = 0x070;
        public const int BLTBDAT = 0x072;
        public const int BLTADAT = 0x074;
        public const int LISAID = 0x07C;
        public const int DSKSYNC = 0x07E;
        public const int COP1LCH = 0x080;
        public const int COP1LCL = 0x082;
        public const int COP2LCH = 0x084;
        public const int COP2LCL = 0x086;
        public const int COPJMP1 = 0x088;
        public const int COPJMP2 = 0x08A;
        public const int DIWSTRT = 0x08E;
        public const int DIWSTOP = 0x090;
        public const int DDFSTRT = 0x092;
        public const int DDFSTOP = 0x094;
        public const int DMACON = 0x096;
        public const int CLXCON = 0x098;
        public const int INTENA = 0x09A;
        public const int INTREQ = 0x09C;
        public const int ADKCON = 0x09E;
        public const int AUD0LCH = 0x0A0;
        public const int AUD3DAT = 0x0DA;
        public const int BPL1PTH = 0x0E0;
        public const int BPL6PTL = 0x0F6;
        public const int BPL8PTL = 0x0FE;
        public const int BPLCON0 = 0x100;
        public const int BPLCON1 = 0x102;
        public const int BPLCON2 = 0x104;
        public const int BPLCON3 = 0x106;
        public const int BPL1MOD = 0x108;
        public const int BPL2MOD = 0x10A;
        public const int BPLCON4 = 0x10C;
        public const int CLXCON2 = 0x10E;
        public const int BPL1DAT = 0x110;
        public const int BPL6DAT = 0x11A;
        public const int BPL8DAT = 0x11E;
        public const int SPR0PTH = 0x120;
        public const int SPR7PTL = 0x13E;
        public const int SPR0POS = 0x140;
        public const int SPR7DATB = 0x17E;
        public const int COLOR00 = 0x180;
        public const int COLOR31 = 0x1BE;
        public const int HTOTAL = 0x1C0;
        public const int HBSTRT = 0x1C4;
        public const int HBSTOP = 0x1C6;
        public const int VTOTAL = 0x1C8;
        public const int VBSTRT = 0x1CC;
        public const int VBSTOP = 0x1CE;
        public const int BEAMCON0 = 0x1DC;
        public const int DIWHIGH = 0x1E4;
        public const int FMODE = 0x1FC;
    }
}
