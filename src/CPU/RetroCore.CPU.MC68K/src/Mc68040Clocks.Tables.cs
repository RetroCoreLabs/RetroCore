//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.MC68K
{
    // The tables of section 10 of the M68040 User's Manual, one string for each column pair of a page.
    //
    // Each string has one entry for each address mode, in the order of the manual's tables:
    //   Dn  An  (An)  (An)+  -(An)  (d16,An)  (d16,PC)  (xxx).W or (xxx).L  #<xxx>  (d8,An,Xn)  (d8,PC,Xn)
    //   (BR,Xn)  (bd,BR,Xn)  ([bd,BR,Xn])  ([bd,BR,Xn],od)  ([bd,BR],Xn)  ([bd,BR],Xn,od)
    // An entry is "<ea> calculate,execute" as the manual writes it: "3,2L+1" is 3 clocks in the first stage, and a lead
    // time of 2 and 1 clock in the last. "a/b" are the two cases that the table's note tells. "-" is not there.
    internal static partial class Mc68040Clocks
    {
        // MOVE by its destination, pages 10-9 and 10-10.
        private static readonly Entry[][] s_moveTo =
        {
            Read("1,1 1,1 1,1 1,1 1,1 1,1 3,2L+1 1,1 1,1 3,3 5,1L+4 7,1L+6 7,1L+6 10,1L+9 11,1L+10 11,3L+8 12,3L+9"),   // Dn
            Read("1,1 1,1 1,1 2,1L+1 2,1L+1 2,1L+1 3,2L+1 1,1 1,1 4,4 5,1L+4 7,1L+6 7,1L+6 10,1L+9 11,1L+10 11,3L+8 12,3L+9"),   // (An)
            Read("1,1 1,1 2,1L+1 2,1L+1 2,1L+1 2,1L+1 3,2L+1 2,1L+1 2,1L+1 5,5 6,1L+5 8,1L+7 8,1L+7 11,1L+10 12,1L+11 12,3L+9 13,3L+10"),   // (An)+
            Read("1,1 1,1 2,1L+1 2,1L+1 2,1L+1 2,1L+1 3,2L+1 2,1L+1 2,1L+1 5,5 6,1L+5 8,1L+7 8,1L+7 11,1L+10 12,1L+11 12,3L+9 13,3L+10"),   // -(An)
            Read("1,1 1,1 2,1L+1 2,1L+1 2,1L+1 2,1L+1 4,3L+1 2,1L+1 2,1L+1 5,5 6,1L+5 8,1L+7 8,1L+7 11,1L+10 12,1L+11 12,3L+9 13,3L+10"),   // (d16,An)
            Read("1,1 1,1 1,1 2,1L+1 2,1L+1 2,1L+1 4,3L+1 2,1L+1 2,1L+1 5,5 6,1L+5 8,1L+7 8,1L+7 11,1L+10 12,1L+11 12,3L+9 13,3L+10"),   // (xxx).W and (xxx).L
            Read("3,3 3,3 4,4 4,4 4,4 4,4 8,4L+4 4,4 3,3 8,8 9,1L+8 11,1L+10 11,1L+10 14,1L+13 15,1L+14 15,3L+12 16,3L+13"),   // (d8,An,Xn)
            Read("7,1L+6 7,1L+6 7,1L+6 7,1L+6 7,1L+6 7,1L+6 10,4L+6 7,1L+6 7,1L+6 10,10 11,1L+10 13,1L+12 13,1L+12 16,1L+15 17,1L+16 17,3L+14 18,3L+15"),   // (b16,An,Xn)
            Read("10,1L+9 10,1L+9 10,1L+9 10,1L+9 10,1L+9 10,1L+9 13,4L+9 10,1L+9 10,1L+9 13,13 14,1L+13 16,1L+15 16,1L+15 19,1L+18 20,1L+19 20,3L+17 21,3L+18"),   // ([bd,An,Xn])
            Read("11,1L+10 11,1L+10 11,1L+10 11,1L+10 11,1L+10 11,1L+10 14,4L+10 11,1L+10 11,1L+10 14,14 15,1L+14 17,1L+16 17,1L+16 20,1L+19 21,1L+20 21,3L+18 22,3L+19"),   // ([bd,An,Xn],od)
            Read("11,3L+8 11,3L+8 11,3L+8 11,3L+8 11,3L+8 11,3L+8 14,6L+8 11,3L+8 11,3L+8 14,14 15,1L+14 17,1L+16 17,1L+16 20,1L+19 21,1L+20 21,3L+18 22,3L+19"),   // ([bd,An],Xn)
            Read("12,3L+9 12,3L+9 12,3L+9 12,3L+9 12,3L+9 12,3L+9 15,6L+9 12,3L+9 12,3L+9 15,15 16,1L+15 18,1L+17 18,1L+17 21,1L+20 22,1L+21 22,3L+19 23,3L+20"),   // ([bd,An],Xn,od)
        };

        // Page 10-13.
        private static readonly Entry[] s_add =
            Read("1,1 1,1 1,1 1,1 1,1 1,1 3,2L+1 1,1 1,1 3,3 5,1L+4 6,1L+5 7,1L+6 10,1L+9 11,1L+11 11,3L+8 12,3L+10");
        private static readonly Entry[] s_addAddress =
            Read("1,2 1,1 1,2 2,1L+2 2,1L+2 2,1L+2 3,2L+2 1,2 1,1 4,5 5,1L+5 6,1L+6 7,1L+7 10,1L+10 11,1L+12 11,3L+9 12,3L+11");
        private static readonly Entry[] s_addImmediate =
            Read("1,1 - 1,1 2,1L+1 2,1L+1 2,1L+1 - 2,1L+1 - 3,3 - 7,1L+6 8,1L+7 10,1L+10 11,1L+11 11,3L+9 12,3L+10");

        // Page 10-14.
        private static readonly Entry[] s_addQuick =
            Read("1,1 1,1 1,1 2,1L+1 2,1L+1 2,1L+1 - 1,1 - 3,3 - 7,1L+6 8,1L+7 10,1L+9 11,1L+11 11,3L+8 12,3L+10");
        private static readonly Entry[] s_arithmeticLeft =
            Read("1,3/4 - 1,3 1,3 1,3 1,3 - 1,3 - 3,5 - 7,1L+8 8,1L+9 10,1L+11 11,1L+12 11,3L+10 12,3L+11");
        private static readonly Entry[] s_shiftRight =
            Read("1,2/3 - 1,2 1,2 1,2 1,2 - 1,2 - 3,4 - 7,1L+7 8,1L+8 10,1L+10 11,1L+11 11,3L+9 12,3L+10");

        // Page 10-15.
        private static readonly Entry[] s_changeBit =
            Read("1,3/4 - 1,3/4 1,3/4 1,3/4 2/1,1L+3/4 - 2/1,1L+3/4 - 3,5/6 - 7,1L+8/1L+9 8,1L+9/1L+10 10,1L+11/1L+12 11,1L+12/1L+13 11,3L+10/3L+11 12,3L+11/3L+12");
        private static readonly Entry[] s_changeField =
            Read("3/4,6/7 - 9,2L+8 - - 9,2L+8 - 9,2L+8 - 10,11 - 13,1L+13 14,1L+14 16,1L+16 17,1L+17 17,3L+15 18,3L+16");
        private static readonly Entry[] s_extractField =
            Read("1/2,4/5 - 9,2L+7 - - 9,2L+7 10,3L+7 9,2L+7 - 10,10 11,1L+10 13,1L+12 14,1L+13 16,1L+15 17,1L+16 17,3L+14 18,3L+15");

        // Page 10-16.
        private static readonly Entry[] s_findFirstOne =
            Read("3/4,6/7 - 9,2L+9 - - 9,2L+9 10,3L+9 9,2L+9 - 10,12 11,1L+12 13,1L+14 14,1L+15 16,1L+17 17,1L+18 17,3L+16 18,3L+17");
        private static readonly Entry[] s_insertField =
            Read("2/3,5/6 - 9,2L+7 - - 9,2L+7 - 9,2L+7 - 10,10 - 13,1L+12 14,1L+13 16,1L+15 17,1L+16 17,3L+14 18,3L+15");
        private static readonly Entry[] s_testField =
            Read("1/2,3/4 - 9,2L+7 - - 9,2L+7 10,3L+7 9,2L+7 - 10,10 11,1L+10 13,1L+12 14,1L+13 16,1L+15 17,1L+16 17,3L+14 18,3L+15");

        // Page 10-17.
        private static readonly Entry[] s_testBit =
            Read("1,1/2 - 1,1/2 1,1/2 1,1/2 2/1,1L+1/2 3,2L+1/2L+2 2/1,1L+1/2 - 3,3/4 5,1L+4/1L+5 7/6,1L+6/1L+7 8/7,1L+7/1L+8 10/9,1L+9/1L+10 11/10,1L+10/1L+11 11/10,3L+8/3L+9 12/11,3L+9/3L+10");
        private static readonly Entry[] s_compareAndSwap =
            Read("- - 36,6L+31 37,5L+31 37,5L+31 37,5L+31 - 36,5L+31 - 36,36 - 36,1L+35 37,1L+36 42,40 42,1L+41 42,3L+38 42,3L+39");
        private static readonly Entry[] s_checkBounds =
            Read("8,1L+7 - 9,2L+7 9,2L+7 9,2L+7 9,2L+7 10,3L+7 9,2L+7 8,1L+7 10,10 11,1L+10 12,1L+11 13,1L+12 16,1L+15 17,1L+16 17,3L+14 18,3L+15");

        // Page 10-18.
        private static readonly Entry[] s_checkTwoBounds =
            Read("- - 11,2L+9 - - 11,2L+9 12,3L+9 11,2L+9 - 13,1L+12 14,2L+12 15,2L+13 16,2L+14 19,2L+17 20,2L+18 20,4L+16 21,4L+17");
        private static readonly Entry[] s_clear =
            Read("1,1 - 1,1 1,1 1,1 1,1 - 1,1 - 3,3 - 6,1L+5 7,1L+6 9,1L+8 10,1L+9 10,3L+7 11,3L+8");
        private static readonly Entry[] s_compare =
            Read("1,1 1,1 1,1 1,1 1,1 1,1 3,2L+1 1,1 1,1 3,3 5,1L+4 6,1L+5 7,1L+6 9,1L+8 10,1L+9 10,3L+7 11,3L+8");

        // Page 10-19.
        private static readonly Entry[] s_compareAddress =
            Read("1,1 1,1 1,1 2,1L+1 2,1L+1 2,1L+1 3,2L+1 1,1 1,1 3,3 5,1L+4 6,1L+5 7,1L+6 9,1L+8 10,1L+9 10,3L+7 11,3L+8");
        private static readonly Entry[] s_compareImmediate =
            Read("1,1 - 1,1 2,1L+1 2,1L+1 2,1L+1 3,2L+1 2,1L+1 - 3,3 5,2L+4 6,2L+5 7,2L+6 9,2L+8 10,2L+9 10,4L+7 11,4L+8");
        private static readonly Entry[] s_compareTwoBounds =
            Read("- - 13,2L+11 - - 13,2L+11 14,3L+11 13,2L+11 - 15,1L+14 16,2L+14 17,2L+15 18,2L+16 21,2L+19 22,2L+20 22,4L+18 23,4L+19");

        // Page 10-20.
        private static readonly Entry[] s_divideWord =
            Read("8,27 - 8,27 8,27 8,27 8,27 11,3L+27 8,27 8,27 11,30 12,1L+30 13,1L+31 14,1L+32 17,1L+35 18,1L+36 18,3L+34 19,3L+35");
        private static readonly Entry[] s_divideLong =
            Read("9,44 - 9,44 9,44 9,44 11,2L+44 12,3L+44 11,2L+44 10,1L+44 12,47 13,1L+47 14,1L+48 15,1L+49 18,1L+52 19,1L+53 19,3L+51 20,3L+52");
        private static readonly Entry[] s_jump =
            Read("- - 3,2L+1 - - 4,3L+1 6,5L+1 3,2L+1 - 6,6 7,1L+6 8,1L+7 9,1L+8 12,1L+11 12,1L+11 13,3L+10 14,3L+11");

        // Page 10-21.
        private static readonly Entry[] s_jumpToSubroutine =
            Read("- - 3,2L+1 - - 4,3L+1 6,5L+1 3,2L+1 - 6,6 7,1L+6 8,1L+7 9,1L+8 12,1L+11 13,1L+12 13,3L+10 14,3L+11");
        private static readonly Entry[] s_loadAddress =
            Read("- - 1,1 - - 2,1L+1 4,3L+1 1,1 - 4,4 5,1L+4 6,1L+5 7,1L+6 9,1L+8 10,1L+9 10,3L+7 11,3L+8");
        private static readonly Entry[] s_fromConditionCodes =
            Read("1,2 - 1,2 1,2 1,2 1,2 - 1,2 - 3,4 - 6,1L+6 7,1L+7 10,1L+10 11,1L+11 11,3L+9 12,3L+10");

        // Page 10-22.
        private static readonly Entry[] s_toConditionCodes =
            Read("1,2 - 1,2 1,2 1,2 1,2 3,2L+2 1,2 1,2 3,4 4,1L+4 6,1L+6 7,1L+7 10,1L+10 11,1L+11 11,3L+9 12,3L+10");
        private static readonly Entry[] s_fromStatus =
            Read("2,1L+2 - 2,1L+2 2,1L+2 2,1L+2 2,1L+2 - 2,1L+2 - 4,5 - 6,1L+6 7,1L+7 10,1L+10 11,1L+11 11,3L+9 12,3L+10");
        private static readonly Entry[] s_toStatus =
            Read("9,1L+8 - 10,2L+8 10,2L+8 10,2L+8 10,2L+8 11,3L+8 10,2L+8 9,1L+8 11,11 12,1L+11 - 14,1L+13 17,1L+16 18,1L+17 18,3L+15 19,3L+16");

        // Page 10-23.
        private static readonly Entry[] s_moveAddress =
            Read("1,1 1,1 1,1 1,1 1,1 1,1 3,2L+1 1,1 1,1 4,4 5,1L+4 6,1L+5 7,1L+6 10,1L+9 11,1L+10 11,3L+8 12,3L+9");
        private static readonly Entry[] s_manyToMemory =
            Read("- - 2,1L+1 - 2,1L+1 2,1L+1 - 2,1L+1 - 9,2L+7 - 11,3L+8 12,3L+9 15,3L+12 16,3L+13 16,5L+11 17,5L+12");
        private static readonly Entry[] s_manyFromMemory =
            Read("- - 3,1L+2 3,1L+2 - 3,1L+2 4,2L+2 3,1L+2 - 10,2L+8 11,3L+8 12,3L+9 13,3L+10 16,3L+13 17,3L+14 17,5L+12 18,5L+13");

        // Page 10-24.
        private static readonly Entry[] s_spaceToAddress =
            Read("- - 28,4L+24 28,4L+24 17,2L+15 29,4L+24 - 17,2L+15 - 29,1L+27 - 21,2L+19 22,2L+20 35,2L+32 31,2L+29 36,4L+31 32,4L+28");
        private static readonly Entry[] s_spaceToData =
            Read("- - 20,4L+19 20,4L+19 11,12 21,4L+19 - 11,4L+10 - 21,1L+22 - 15,2L+14 16,2L+15 26,2L+27 23,2L+24 27,4L+26 24,4L+23");
        private static readonly Entry[] s_toSpace =
            Read("- - 13,4L+9 13,4L+9 11,2L+9 14,4L+9 - 11,2L+9 - 14,1L+12 - 15,2L+13 16,2L+14 21,2L+17 20,2L+18 21,4L+16 21,4L+17");

        // Page 10-25.
        private static readonly Entry[] s_multiplySigned =
            Read("1,16/20 - 1,16/20 1,16/20 1,16/20 1/2,16/20 3,2L+16/2L+20 1/2,16/20 1,16/20 3,18/22 5,1L+19/1L+23 6,1L+20/1L+24 7,1L+21/1L+25 9,1L+23/1L+27 10,1L+24/1L+28 10,3L+22/3L+26 11,3L+23/3L+27");
        private static readonly Entry[] s_multiplyUnsigned =
            Read("1,14/20 - 1,14/20 1,14/20 1,14/20 1/2,14/20 3,14/20 1/2,14/20 1,14/20 3,16/22 5,1L+17/1L+23 6,1L+18/1L+24 7,1L+19/1L+25 9,1L+21/1L+27 10,1L+22/1L+28 10,3L+20/3L+26 11,3L+21/3L+27");
        private static readonly Entry[] s_negateDecimal =
            Read("1,3 - 1,2 1,2 1,2 1,2 - 1,2 - 3,4 - 6,1L+6 7,1L+7 9,1L+9 10,1L+10 10,3L+8 11,3L+9");

        // Page 10-26.
        private static readonly Entry[] s_negate =
            Read("1,1 - 1,1 1,1 1,1 1,1 - 1,1 - 3,3 - 6,1L+5 7,1L+6 9,1L+8 10,1L+9 10,3L+7 11,3L+8");
        private static readonly Entry[] s_pushAddress =
            Read("- - 2,1L+1 - - 2,1L+1 4,3L+1 2,1L+1 - 4,1L+3 6,2L+4 7,2L+5 8,2L+6 10,2L+8 11,2L+9 11,4L+7 12,4L+8");
        private static readonly Entry[] s_rotate =
            Read("1,3/4 - 1,3 1,3 1,3 1,3 - 1,3 - 3,5 - 6,1L+7 7,1L+8 9,1L+10 10,1L+11 10,3L+9 11,3L+10");

        // Page 10-27.
        private static readonly Entry[] s_rotateWithExtend =
            Read("1,5/6 - 1,2 1,2 1,2 1,2 - 1,2 - 3,4 - 6,1L+6 7,1L+7 9,1L+9 10,1L+10 10,3L+8 11,3L+9");
        private static readonly Entry[] s_setOnCondition =
            Read("1,2 - 1,2 1,2 1,2 1,2 - 1,2 - 4,5 - 6,1L+6 7,1L+7 10,1L+10 11,1L+11 11,3L+9 12,3L+10");
        private static readonly Entry[] s_subtractAddress =
            Read("1,1 1,2 1,2 2,1L+2 2,1L+2 2,1L+2 3,2L+2 1,2 1,2 4,5 5,1L+5 6,1L+6 7,1L+7 9,1L+9 10,1L+10 10,3L+8 11,3L+9");

        // Page 10-28.
        private static readonly Entry[] s_testAndSet =
            Read("1,2 - 26,2L+24 26,2L+24 26,2L+24 26,2L+24 - 26,2L+24 - 27,27 - 30,1L+28 31,1L+29 33,33 35,34 34,3L+31 36,3L+32");

        // Page 10-30.
        private static readonly Entry[] s_floatFromWord =
            Read("2,1L+2 - 2,2 2,2 2,2 2,2 4,2L+2 3,1L+2 5,3L+2 5,5 6,1L+5 7,1L+6 8,1L+7 11,1L+10 12,1L+11 12,3L+9 13,3L+10");
        private static readonly Entry[] s_floatFromSingle =
            Read("2,1L+2 - 2,2 2,2 2,2 2,2 4,2L+2 3,1L+2 3,1L+2 5,5 6,1L+5 7,1L+6 8,1L+7 11,1L+10 12,1L+11 12,3L+9 13,3L+10");
        private static readonly Entry[] s_floatFromDouble =
            Read("- - 2,2 2,2 2,2 2,2 4,1L+3 3,1L+2 4,2L+2 5,5 6,6 7,1L+6 8,1L+7 11,1L+10 12,1L+11 12,3L+9 13,3L+10");
        private static readonly Entry[] s_floatFromExtended =
            Read("- - 3,3 3,3 3,3 3,3 5,1L+4 4,1L+3 5,2L+3 6,6 7,7 8,1L+7 9,1L+8 12,1L+11 13,1L+12 13,3L+10 14,3L+11");

        // Page 10-31.
        private static readonly Entry[] s_floatToInteger =
            Read("9,9L+3 - 8,9L+2 8,9L+2 8,9L+2 8,9L+2 - 8,9L+2 - 8,6L+5 - 7,4L+6 8,4L+7 11,1L+10 12,1L+11 12,3L+9 13,3L+10");
        private static readonly Entry[] s_floatToSingle =
            Read("2,1L+3 - 2,1L+2 2,1L+2 2,1L+2 2,1L+2 - 3,1L+2 - 5,5 - 7,1L+6 8,1L+7 11,1L+10 12,1L+11 12,3L+9 13,3L+10");
        private static readonly Entry[] s_floatToExtended =
            Read("- - 4,1L+3 4,1L+3 4,1L+3 4,1L+3 - 4,1L+3 - 6,6 - 8,1L+7 9,1L+8 12,1L+11 13,1L+12 13,3L+10 14,3L+11");

        // Page 10-32.
        private static readonly Entry[] s_floatControl =
            Read("2,1L+2 2,1L+2 4,2L+3 4,2L+3 5,3L+3 4,2L+3 5,4L+3 4,2L+3 4,2L+3 5,6 6,1L+6 7,1L+7 8,1L+8 11,1L+11 12,1L+13 12,3L+10 13,3L+12");
        private static readonly Entry[] s_floatMany =
            Read("- - 17,2L+15 17,2L+15 16,1L+15 17,2L+15 - 19,3L+15 19,1L+17 19,18 20,1L+18 20,1L+19 21,1L+20 25,1L+23 25,1L+24 26,3L+22 26,3L+23");
        private static readonly Entry[] s_floatSetOnCondition =
            Read("5,6 - 4,5 6,2L+5 6,2L+5 4,5 - 4,5 - 7,8 - 9,1L+9 10,1L+10 13,1L+13 14,1L+14 14,3L+12 15,3L+13");

        // Page 10-33.
        private static readonly Entry[] s_floatSaveIdle =
            Read("- - 12,1L+11 - 11,11 12,1L+11 - 13,1L+11 - 13,13 - 16,1L+14 17,1L+15 19,1L+18 21,1L+19 20,3L+17 22,3L+18");
        private static readonly Entry[] s_floatSaveShort =
            Read("- - 33,1L+32 - 32,32 33,1L+32 - 34,1L+32 - 34,34 - 37,1L+35 38,1L+36 40,1L+39 42,1L+40 41,3L+38 46,3L+42");
        private static readonly Entry[] s_floatSaveLong =
            Read("- - 50,1L+49 - 49,49 50,1L+49 - 51,1L+49 - 51,51 - 54,1L+52 55,1L+53 57,1L+56 59,1L+57 58,3L+55 65,3L+61");

        // Page 10-34.
        private static readonly Entry[] s_floatRestoreIdle =
            Read("- - 13,1L+12 13,1L+12 - 13,1L+12 - 14,1L+12 - 14,14 - 16,1L+14 17,1L+15 20,1L+19 21,1L+19 21,3L+18 22,3L+19");
        private static readonly Entry[] s_floatRestoreShort =
            Read("- - 26,1L+25 26,1L+25 - 26,1L+25 - 27,1L+25 - 27,27 - 29,1L+27 30,1L+28 33,1L+32 34,1L+32 34,3L+31 35,3L+31");
        private static readonly Entry[] s_floatRestoreLong =
            Read("- - 40,1L+39 40,1L+39 - 40,1L+39 - 41,1L+39 - 41,41 - 43,1L+41 44,1L+42 47,1L+46 48,1L+46 48,3L+45 49,3L+45");
    }
}
