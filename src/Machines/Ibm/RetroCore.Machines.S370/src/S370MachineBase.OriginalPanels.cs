//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using RetroCore.Abstractions.Machines.OperatorPanel;

namespace RetroCore.Machines.S370
{
    /// <summary>
    /// The System/360 Model 50 and Model 65 panels drawn as their originals, in the proportions of
    /// the figures in the manuals.
    /// </summary>
    /// <remarks>
    /// <para>Model 50: every section from A22-6898-1 figure 3 (page 13), the panel letters A-N as
    /// there; roller legends from that figure and A22-6908-0 Appendix E (pages 36-41); key colours
    /// from a photograph of the panel in the Museum fuer Kommunikation, Bern.</para>
    /// <para>Model 65: every section from GA22-6884-3 figure 5 (page 15); roller legends from
    /// Y25-0501-2 pages 17-18; colours from a photograph of a panel (corestore).</para>
    /// <para>The unit is one pixel of the figure at 1500 (Model 50) and 1600 (Model 65) across.
    /// A part with no function in an emulator (voltage margins, fault-location tests, meters) is
    /// drawn and does nothing (<see cref="OperatorPanelShape"/>). Inferred: the lit colour of the
    /// lamps, and the text of the roller card where the photograph is not sharp (taken from
    /// A22-6908-0 page 11).</para>
    /// </remarks>
    public abstract partial class S370MachineBase
    {
        /// <summary>Lamp diameter on the two originals.</summary>
        private const int OriginalLamp = 22;

        /// <summary>The selector channel the Model 50's SELECTOR CHANNEL DISPLAY switch shows: 0 = SC1.</summary>
        private int _selectorDisplay;

        /// <summary>The printed and inert parts of the Model 50 panel: kind, x, y, width, height, text size, text ('/' is a new line).</summary>
        private const string Shapes50 = """
            Line 20 22 1438 0 8
            Line 850 22 0 510 5
            Line 852 236 626 0 4
            Line 1264 22 0 214 5
            Line 20 535 1458 0 4
            Line 288 537 0 928 4
            Line 25 855 263 0 4
            Line 30 1161 258 0 4
            Line 292 1038 1186 0 4
            Line 35 1465 1443 0 5
            Line 1074 1467 0 428 5
            Text 52 60 30 0 30 A
            Text 868 45 30 0 30 B
            Text 1285 38 30 0 30 C
            Text 870 258 30 0 30 D
            Text 40 560 30 0 30 F
            Text 322 562 30 0 30 G
            Text 46 875 30 0 30 H
            Text 50 1178 30 0 30 J
            Text 1322 552 30 0 30 K
            Text 312 1052 30 0 30 L
            Text 50 1480 30 0 30 M
            Text 1102 1486 30 0 30 N
            BlackBox 115 127 258 48
            Strip 115 127 100 13 10 THERMAL
            Strip 216 127 157 13 10
            Text 126 141 28 0 8 CPU
            Text 152 141 28 0 8 STOR
            Text 179 141 28 0 8 PDU
            Text 276 141 46 0 8 OPEN CB
            Text 326 137 50 0 8 POWER/CHECK
            DarkLamp 129 151 20 20
            DarkLamp 156 151 20 20
            DarkLamp 182 151 20 20
            DarkLamp 288 151 20 20
            DarkLamp 340 151 20 20
            Meter 118 198 260 148
            Lever 139 390 12 60
            Text 120 455 46 0 8 DC OFF
            DarkLamp 134 471 22 22
            Line 194 393 0 102 3
            Text 224 391 150 0 10 MONITOR VOLTAGE SELECT
            Knob 273 424 46 46
            Text 520 218 215 0 10 MARGIN VOLTAGE SELECT
            Knob 601 267 46 46
            Text 595 232 60 0 8 MONITOR/SELECT
            Text 595 332 60 0 8 ECS/VOLTAGE/SELECT
            WhiteBox 436 90 94 92
            DarkLamp 472 97 21 21
            Knob 463 138 38 38 8 -6 TC
            WhiteBox 436 193 94 92
            DarkLamp 472 200 21 21
            Knob 463 241 38 38 8 +6 VAR
            WhiteBox 436 296 94 92
            DarkLamp 472 303 21 21
            Knob 463 344 38 38 8 +6 M2
            WhiteBox 436 399 94 92
            DarkLamp 472 406 21 21
            Knob 463 447 38 38 8 +6 M1
            WhiteBox 582 90 92 92
            DarkLamp 616 97 21 21
            Knob 607 138 38 38 8 -12 ROS 2
            WhiteBox 582 399 92 92
            DarkLamp 616 406 21 21
            Knob 607 447 38 38 8 -12 ROS 1
            WhiteBox 726 90 94 92
            DarkLamp 761 97 21 21
            Knob 752 138 38 38 8 -56 XY1
            WhiteBox 726 193 94 92
            DarkLamp 761 200 21 21
            Knob 752 241 38 38 8 -60 Z1
            WhiteBox 726 296 94 92
            DarkLamp 761 303 21 21
            Knob 752 344 38 38 8 -56 XY2
            WhiteBox 726 399 94 92
            DarkLamp 761 406 21 21
            Knob 752 447 38 38 8 -60 Z2
            BlackBox 875 92 360 124
            Text 875 94 360 0 10 STORAGE TEST
            Line 875 108 360 0 2
            Line 1022 108 0 108 2
            Line 1075 108 0 108 2
            Line 1129 108 0 108 2
            Line 1182 108 0 108 2
            Line 875 194 360 0 2
            Knob 922 138 42 42
            Text 918 112 50 0 8 PROCESS
            Text 880 132 34 0 8 ONES
            Text 880 174 34 0 8 ZEROS
            Text 976 132 44 0 8 WORST
            Text 976 172 44 0 8 REVERSE/WORST
            Lever 1044 130 12 56
            Lever 1096 130 12 56
            Lever 1150 130 12 56
            Lever 1203 130 12 56
            Text 1023 197 52 0 8 WRITE
            Text 1076 196 52 0 8 STOP ON/CHECK
            Text 1130 196 52 0 8 INVERT SAR/BIT 16
            Text 1183 197 52 0 8 ISOLATE
            Pull 1349 93 64 64 9 EMERGENCY/PULL
            Strip 993 289 22 9 7 J
            Strip 1034 289 22 9 7 LSAR
            Text 1088 284 44 0 7 LOCAL STORE
            BlackBox 1088 284 44 14
            Strip 944 333 30 9 7 IAR
            Strip 994 333 32 9 7 SAR
            Strip 1058 333 42 9 7 L
            Strip 1118 333 44 9 7 R
            Strip 1184 333 34 9 7 MD F Q
            Strip 1232 333 44 9 7 M
            Strip 1302 333 42 9 7 H
            Strip 944 364 32 9 7 COUNTER
            Strip 944 390 30 9 7 LATCH
            BlackBox 985 358 50 40
            Text 985 368 50 0 7 MAIN/STORAGE
            Strip 1058 363 42 9 7 T~C
            Strip 986 433 50 9 7 SDR
            Line 1062 379 100 0 2
            Line 1080 425 64 0 2
            Text 1080 396 64 0 7 ADDER
            Line 1216 379 56 0 2
            Line 1235 425 20 0 2
            Text 1216 396 56 0 7 MOVER
            Strip 1086 437 56 9 7 SHIFTER
            Strip 1086 471 56 9 7 LATCH
            Strip 1234 439 22 9 7 LATCH
            Strip 1214 466 64 9 7 U V L R
            BlackBox 1310 360 66 66
            Text 1310 350 66 0 7 MPX CHAN
            Strip 1318 384 24 9 7 BFR 1
            Strip 1346 384 24 9 7 BFR 2
            BlackBox 1310 436 66 70
            Text 1310 427 66 0 7 SEL CHAN
            Strip 1324 460 34 9 7 B
            Strip 1324 482 34 9 7 C
            Text 1380 372 46 0 7 BUS IN
            Text 1380 415 46 0 7 BUS OUT
            Text 1380 468 46 0 7 BUS IN
            Text 1380 495 46 0 7 BUS OUT
            Line 932 310 0 196 1
            Line 932 506 400 0 1
            Line 959 310 0 23 1
            Line 932 310 412 0 1
            Line 1010 298 0 35 1
            Line 1110 298 0 12 1
            Line 1080 310 0 23 1
            Line 1140 310 0 23 1
            Line 1323 310 0 23 1
            Line 1080 342 0 37 1
            Line 1140 342 0 37 1
            Line 1254 342 0 37 1
            Line 1010 398 0 35 1
            Line 1112 425 0 12 1
            Line 1112 446 0 25 1
            Line 1112 480 0 26 1
            WhiteBox 57 604 178 96
            Text 57 606 178 0 9 CHANNEL CONTROL
            Lever 192 620 12 70
            Text 210 617 34 0 8 MPX
            Text 210 650 34 0 8 OFF
            Text 210 682 34 0 8 SEL
            Text 160 689 80 0 8 MANUAL OP
            Text 50 742 66 0 9 SELECTOR/CHANNEL/DISPLAY
            BlackBox 45 1266 220 130
            Text 45 1270 220 0 9 LOCAL STORE
            Line 45 1282 220 0 1
            Text 48 1284 34 0 6 SECTOR/22-23
            Text 84 1287 180 0 8 REGISTER 24-27
            Line 45 1300 220 0 1
            Line 82 1282 0 114 1
            Text 48 1304 34 0 7 00/CHAN
            Line 45 1324 220 0 1
            Text 46 1325 36 0 6 01/WORKING/STORAGE
            Line 45 1348 220 0 1
            Text 48 1352 34 0 7 10/FP
            Line 45 1372 220 0 1
            Text 48 1374 34 0 6 11/GEN/REGS
            Text 298 542 30 0 8 10
            Text 430 542 30 0 8 15
            Text 562 542 30 0 8 20
            Text 694 542 30 0 8 25
            Text 826 542 30 0 8 30
            Text 958 542 30 0 8 35
            Text 1090 542 30 0 8 40
            Text 1222 542 30 0 8 45
            Text 1354 542 30 0 8 50
            Card 1380 562 104 436
            Text 1382 571 100 0 8 COMMON CHANNEL
            Text 1382 617 100 0 8 MULTIPLEX CHANNEL
            Text 1382 676 100 0 8 SELECTOR CHANNEL
            Text 1382 778 100 0 8 CPU 1
            Text 1382 880 100 0 8 CPU 2
            BlackBox 345 1064 1020 54
            Strip 345 1064 1020 12 9
            Strip 479 1064 148 12 9 FLT OP REG
            Strip 633 1064 78 12 9 SEQ CNTR
            Strip 713 1064 100 12 9 SEQ STAT
            Strip 1000 1064 100 12 9 MODE
            Strip 1158 1064 100 12 9 CLOCK
            Line 477 1064 0 54 2
            Line 633 1064 0 54 2
            Line 711 1064 0 54 2
            Line 816 1064 0 54 2
            Line 1156 1064 0 54 2
            Text 370 1083 28 0 7 PASS
            Text 396 1083 28 0 7 FAIL
            Text 420 1078 34 0 7 BINARY/TGR
            Text 447 1077 32 0 6 TEST/CNTR/=0
            Text 480 1083 28 0 7 0
            Text 506 1083 28 0 7 1
            Text 532 1083 28 0 7 2
            Text 558 1083 28 0 7 3
            Text 584 1083 28 0 7 4
            Text 610 1083 24 0 7 5
            Text 636 1083 28 0 7 4
            Text 662 1083 28 0 7 2
            Text 686 1083 26 0 7 1
            Text 714 1083 28 0 7 1
            Text 740 1083 28 0 7 2
            Text 766 1083 28 0 7 3
            Text 790 1083 26 0 7 4
            Text 816 1077 28 0 6 FLT/LOAD/CHK
            Text 866 1078 28 0 7 SUPV/STAT
            Text 890 1077 34 0 6 PROGM/SCAN/STAT
            Text 918 1077 30 0 6 SUPV/ENBL/STOR
            Text 946 1078 26 0 7 SEQ/CNTR
            Text 972 1078 26 0 7 MAIN/STOR
            Text 998 1083 26 0 7 ROS
            Text 1024 1077 26 0 6 FLT/PRE-/FIX
            Text 1050 1078 26 0 7 HARD/STOP
            Text 1076 1078 26 0 7 LOG/TGR
            Text 1100 1078 30 0 7 BLOCK/INDIC
            Text 1126 1078 30 0 7 SINGLE/CYCLE
            Text 1156 1083 26 0 7 CPU
            Text 1182 1083 26 0 7 CHAN
            Text 1208 1083 26 0 7 ROS
            Text 1234 1078 26 0 7 MAIN/STOR
            Text 1260 1077 28 0 6 CHK/IRPT/ENBLD
            Text 1286 1077 28 0 6 CHK/REG/GATED
            Text 1312 1078 30 0 7 CHK/PEND
            DarkLamp 371 1096 22 22
            DarkLamp 397 1096 22 22
            DarkLamp 423 1096 22 22
            DarkLamp 450 1096 22 22
            DarkLamp 476 1096 22 22
            DarkLamp 502 1096 22 22
            DarkLamp 528 1096 22 22
            DarkLamp 555 1096 22 22
            DarkLamp 581 1096 22 22
            DarkLamp 607 1096 22 22
            DarkLamp 633 1096 22 22
            DarkLamp 659 1096 22 22
            DarkLamp 686 1096 22 22
            DarkLamp 712 1096 22 22
            DarkLamp 738 1096 22 22
            DarkLamp 764 1096 22 22
            DarkLamp 817 1096 22 22
            DarkLamp 869 1096 22 22
            DarkLamp 895 1096 22 22
            DarkLamp 922 1096 22 22
            DarkLamp 948 1096 22 22
            DarkLamp 974 1096 22 22
            DarkLamp 1001 1096 22 22
            DarkLamp 1027 1096 22 22
            DarkLamp 1053 1096 22 22
            DarkLamp 1080 1096 22 22
            DarkLamp 1106 1096 22 22
            DarkLamp 1132 1096 22 22
            DarkLamp 1159 1096 22 22
            DarkLamp 1185 1096 22 22
            DarkLamp 1212 1096 22 22
            DarkLamp 1238 1096 22 22
            DarkLamp 1264 1096 22 22
            DarkLamp 1290 1096 22 22
            DarkLamp 1317 1096 22 22
            BlackBox 1377 1064 56 54
            Strip 1377 1064 56 12 8 MASTER CHK
            DarkLamp 1394 1092 23 23
            BlackBox 345 1127 1020 130
            Strip 345 1127 1020 12 10 STORAGE DATA REGISTER
            Text 372 1165 26 0 7 0-7
            Text 607 1165 30 0 7 8-15
            Text 865 1165 30 0 7 16-23
            Text 1102 1165 30 0 7 24-31
            Text 440 1172 80 0 8 BYTE 0
            Text 690 1172 80 0 8 BYTE 1
            Text 946 1172 80 0 8 BYTE 2
            Text 1196 1172 80 0 8 BYTE 3
            Text 372 1184 26 0 7 P
            Text 608 1184 26 0 7 P
            Text 866 1184 26 0 7 P
            Text 1104 1184 26 0 7 P
            Lever 352 1192 12 48
            Text 346 1247 60 0 7 REV DATA PTY
            Text 848 1213 44 0 9 DATA
            Text 840 1228 60 0 7 SAR COMPARE
            BlackBox 345 1265 1020 128
            Strip 345 1265 1020 12 10 INSTRUCTION ADDRESS REGISTER
            Text 608 1303 26 0 7 8-15
            Text 866 1303 30 0 7 16-23
            Text 1102 1303 30 0 7 24-31
            Text 608 1325 26 0 7 P
            Text 866 1325 26 0 7 P
            Text 1104 1325 26 0 7 P
            Text 425 1296 80 0 9 STORAGE SELECT
            Text 845 1343 50 0 9 ADDRESS
            Text 840 1378 60 0 7 STOR PROTECT
            Text 1060 1382 180 0 7 MPX CHAN   WORD UCW   LOCAL   SECT  REG
            Card 634 1397 102 36 7 INIT /CHAN OP
            Card 1180 1400 165 33 7 ADR  STATUS  SVC  SEL  OP/IN/CHANNEL MANUAL OP
            BlackBox 1377 1265 56 132
            Text 1380 1269 50 0 7 0  0000/1  0001/2  0010/3  0011/4  0100/5  0101/6  0110/7  0111/8  1000/9  1001/A  1010/B  1011/C  1100/D  1101/E  1110/F  1111
            BlackBox 40 1506 524 112
            Line 40 1520 524 0 1
            Line 40 1597 524 0 1
            Line 145 1506 0 112 1
            Line 249 1506 0 112 1
            Line 92 1520 0 98 1
            Line 197 1520 0 98 1
            Line 302 1506 0 112 1
            Line 355 1506 0 112 1
            Line 407 1506 0 112 1
            Line 459 1506 0 112 1
            Line 512 1506 0 112 1
            Text 40 1508 105 0 8 IAR
            Text 145 1508 104 0 8 ROS
            Text 78 1522 26 0 6 SYNC
            Text 76 1549 26 0 6 PROC
            Text 76 1586 28 0 6 STOP
            Text 42 1600 48 0 7 ADDRESS/COMPARE
            Text 94 1600 50 0 7 REPEAT/INSN
            Text 147 1600 48 0 7 ADDRESS/COMPARE
            Text 199 1600 48 0 7 REPEAT/INSN
            Text 304 1600 50 0 7 SAR/COMPARE
            Text 357 1598 50 0 6 DISABLE/INTERVAL/TIMER
            Text 409 1600 48 0 7 LAMP/TEST
            Text 461 1600 50 0 7 FORCE/INDICATOR
            Text 514 1600 50 0 7 FLT/MODE
            Text 540 1522 24 0 6 ON/PROC
            Text 540 1550 24 0 6 OFF
            Text 535 1586 28 0 6 LOAD
            Lever 112 1526 12 60
            Lever 164 1526 12 60
            Lever 216 1526 12 60
            Lever 268 1526 12 60
            Lever 322 1526 12 60
            Lever 424 1526 12 60
            Lever 476 1526 12 60
            Lever 529 1526 12 60
            Text 630 1492 100 0 10 FLT CONTROL
            Knob 658 1540 42 42
            Text 650 1508 60 0 8 PROCESS
            Text 612 1532 40 0 8 REPEAT
            Text 616 1572 36 0 8 STOP
            Text 708 1530 44 0 8 AUTO/REREAD
            Text 708 1570 44 0 8 HALT/AFTER/LOAD
            Text 836 1492 100 0 10 CHECK CONTROL
            Knob 865 1540 42 42
            Text 856 1508 60 0 8 PROCESS
            Text 820 1570 40 0 8 CHAN/STOP
            Text 914 1532 46 0 8 DISABLE
            Text 914 1572 44 0 8 STOP
            WhiteBox 607 1615 139 230
            WhiteBox 770 1615 235 230
            Text 640 1630 80 0 9 RATE
            Line 706 1803 84 0 2
            Key 862 1780 54 46 8 white
            Card 220 1690 96 16 8 2050
            HourMeter 220 1714 100 30 16 000563
            KeyLock 378 1715 26 26
            HourMeter 462 1714 100 30 16 000435
            BlackBox 30 1648 152 194
            Text 30 1652 152 0 8 PERMANENT STORAGE ASSIGNMENT
            Line 30 1662 152 0 1
            Text 34 1664 54 0 7 ADDRESS/HEX   DEC
            Text 92 1668 90 0 8 PURPOSE
            Line 30 1682 152 0 1
            Line 90 1662 0 180 1
            Text 34 1684 22 0 7 00/08/10/18/20/28/30/38/40/48/4C/50/54/58/60/68/70/78/80
            Text 62 1684 26 0 7 0/8/16/24/32/40/48/56/64/72/76/80/84/88/96/104/112/120/128
            Text 92 1684 90 0 7 IPL PSW/IPL CCW1/IPL CCW2/EXT OLD PSW/SVC OLD PSW/PROGRAM OLD PSW/MACH CHK OLD PSW/I/O OLD PSW/CSW/CAW/UNUSED/TIMER/UNUSED/EXT NEW PSW/SVC NEW PSW/PROGRAM NEW PSW/MACH CHK NEW PSW/I/O NEW PSW/DIAG SCAN OUT
            WhiteBox 1112 1520 350 80
            Text 1220 1612 110 0 10 LOAD UNIT
            BlackBox 1118 1765 332 80
            Text 1212 1783 40 0 7 SYSTEM
            Text 1238 1783 40 0 7 MANUAL
            Text 1264 1783 40 0 7 WAIT
            Text 1290 1783 40 0 7 TEST
            Text 1316 1783 40 0 7 LOAD
            """;

        /// <summary>The printed and inert parts of the Model 65 panel.</summary>
        private const string Shapes65 = """
            BlackBox 22 12 805 356
            BlackBox 834 10 452 358
            BlackBox 1293 10 215 358
            BlackBox 22 375 252 1130
            BlackBox 281 375 1225 1130
            BlackBox 22 1512 1062 412
            BlackBox 1090 1512 416 412
            Text 30 330 34 0 32 A
            Text 842 330 34 0 32 B
            Text 1300 330 34 0 32 C
            Text 30 842 34 0 32 D
            Text 850 404 34 0 32 E
            Text 26 1884 34 0 32 F
            Text 1094 1884 34 0 32 G
            Meter 66 130 220 104
            BlackBox 349 50 424 94
            Strip 349 50 116 24 11 MARGIN
            Strip 466 50 307 24 11 POWER CHECK
            Line 466 50 0 94 2
            Text 350 93 50 0 10 ACTIVE
            Text 412 93 54 0 10 LOCATE
            Text 478 93 40 0 10 CPU
            Text 548 78 100 0 10 STOR FRAME
            Text 668 78 100 0 10 CHAN FRAME
            Text 546 93 24 0 9 1
            Text 573 93 24 0 9 2
            Text 599 93 24 0 9 3
            Text 625 93 24 0 9 4
            Text 681 93 24 0 9 1
            Text 707 93 24 0 9 2
            Text 734 93 24 0 9 3
            DarkLamp 362 106 20 20
            DarkLamp 430 106 20 20
            DarkLamp 488 105 20 20
            DarkLamp 548 107 20 20
            DarkLamp 575 107 20 20
            DarkLamp 601 107 20 20
            DarkLamp 627 107 20 20
            DarkLamp 682 107 20 20
            DarkLamp 709 107 20 20
            DarkLamp 736 107 20 20
            Text 350 156 170 0 10 MARGIN/METER SEL
            Text 560 156 180 0 10 MARGIN CHANNEL/STOR
            Knob 415 228 38 38
            Text 300 222 54 0 9 STORE/FRAME
            Text 360 203 20 0 9 1/2/3
            Text 360 254 20 0 9 4
            Text 360 276 20 0 9 A/B
            Text 487 203 20 0 9 1/2/3
            Text 510 210 50 0 9 CHAN/FRAME
            Text 488 253 86 0 9 ROS LOCATE
            Text 486 275 20 0 9 E/C
            Text 410 316 46 0 9 CPU
            Text 598 244 54 0 9 LOWER
            Text 682 244 46 0 9 RAISE
            Lever 659 225 12 48
            WhiteBox 1172 74 104 76
            Knob 1203 100 44 44 9 ROS
            WhiteBox 848 188 100 84
            Knob 880 220 44 44 9 +6M A GT
            WhiteBox 955 188 102 84
            Knob 987 220 44 44 9 +6M B GT
            WhiteBox 1065 188 102 84
            Knob 1095 220 44 44 9 +6M C GT
            WhiteBox 1173 188 102 84
            Knob 1204 220 44 44 9 +6M E GT
            Pull 1362 152 78 78 10 EMERGENCY/PULL
            Text 284 384 30 0 10 10
            Text 408 384 30 0 10 15
            Text 545 384 30 0 10 20
            Text 680 384 30 0 10 25
            Text 818 384 30 0 10 30
            Text 952 384 30 0 10 35
            Text 1086 384 30 0 10 40
            Text 1222 384 30 0 10 45
            Text 1358 384 30 0 10 50
            Text 284 1484 30 0 10 10
            Text 408 1484 30 0 10 15
            Text 545 1484 30 0 10 20
            Text 680 1484 30 0 10 25
            Text 818 1484 30 0 10 30
            Text 952 1484 30 0 10 35
            Text 1086 1484 30 0 10 40
            Text 1222 1484 30 0 10 45
            Text 1358 1484 30 0 10 50
            Text 290 496 22 0 10 D
            Text 290 586 22 0 10 E
            Text 290 677 22 0 10 F
            Text 290 768 22 0 10 G
            Text 290 860 22 0 10 H
            Text 290 950 22 0 10 J
            Text 290 1072 22 0 10 K
            Text 290 1204 22 0 10 L
            Text 290 1331 22 0 10 M
            BlackBox 333 1009 1058 243
            Strip 333 1009 1058 15 10 DATA 0-31
            Text 450 1027 100 0 9 BYTE 0
            Text 685 1027 100 0 9 BYTE 1
            Text 957 1027 100 0 9 BYTE 2
            Text 1197 1027 100 0 9 BYTE 3
            Strip 333 1139 1058 15 10 DATA 32-63
            Text 450 1157 100 0 9 BYTE 4
            Text 685 1157 100 0 9 BYTE 5
            Text 957 1157 100 0 9 BYTE 6
            Text 1197 1157 100 0 9 BYTE 7
            Text 1032 1256 330 0 9 1024  512  256    128   64   32   16    8    4    2    1
            BlackBox 333 1280 1058 98
            Strip 333 1280 1058 15 10 ADDRESS
            WhiteBox 384 1264 350 16
            Text 470 1265 200 0 9 ROS ADDRESS COMPARE
            WhiteBox 436 1380 596 16
            Text 620 1382 220 0 9 MAIN STOR ADDRESS COMPARE
            WhiteBox 1153 1312 212 58
            Text 1240 1314 120 0 8 19 20    21-23
            Text 1156 1328 206 0 8 LOCAL STORE     0       REGISTERS 0-15
            Text 1156 1342 206 0 8 FP    1  0   REGISTERS 16-23
            Text 1156 1356 206 0 8 WORKING REGISTER   1  1   REGISTER 24
            BlackBox 1409 1018 66 108
            Strip 1409 1018 66 16 9 STOR CHK
            DarkLamp 1430 1069 23 23
            BlackBox 1409 1270 66 108
            Strip 1409 1270 66 16 9 PROC CHK
            DarkLamp 1430 1320 23 23
            Card 1400 378 136 614
            BlackBox 31 1524 736 132
            Line 31 1554 736 0 1
            Line 31 1625 736 0 1
            Line 127 1524 0 132 1
            Line 181 1524 0 132 1
            Line 235 1524 0 132 1
            Line 289 1524 0 132 1
            Line 343 1524 0 132 1
            Line 397 1524 0 132 1
            Line 451 1524 0 132 1
            Line 505 1524 0 132 1
            Line 559 1524 0 132 1
            Line 613 1524 0 132 1
            Line 667 1524 0 132 1
            Line 721 1524 0 132 1
            Text 33 1532 94 0 9 TEST MODE
            Text 235 1530 54 0 8 DEFEAT/INTERLEAVING
            Text 397 1530 54 0 8 STORAGE/SELECT
            Text 505 1530 54 0 8 CPU/CHECK
            Text 559 1530 54 0 8 PULSE/MODE
            Text 613 1530 54 0 8 REPEAT/INSN
            Text 32 1636 44 0 8 REPEAT
            Text 127 1630 54 0 8 STORAGE/INDICATE
            Text 181 1630 54 0 8 FREQUENCY/ALTERATION
            Text 289 1628 54 0 7 STOP ON/STORAGE/CHECK
            Text 343 1628 54 0 7 DISABLE/INTERVAL/TIMER
            Text 451 1628 54 0 7 ADDRESS/COMPARE/STOP
            Text 667 1628 54 0 7 REPEAT/ROS/ADDRESS
            Text 106 1556 26 0 6 ROS
            Text 106 1586 26 0 6 PROC
            Text 106 1616 26 0 6 FLT
            Text 162 1578 22 0 6 STOR/1-4
            Text 162 1606 22 0 6 STOR/5-8
            Text 269 1554 22 0 6 NO/REV
            Text 269 1586 24 0 6 PROC
            Text 269 1616 22 0 6 REV
            Text 432 1556 22 0 6 MAIN/BYTE
            Text 432 1586 22 0 6 MAIN
            Text 430 1616 24 0 6 LOCAL
            Text 538 1557 24 0 6 STOP
            Text 538 1586 24 0 6 PROC
            Text 538 1616 24 0 6 DSBL
            Text 592 1557 24 0 6 TIME
            Text 592 1586 24 0 6 PROC
            Text 592 1616 24 0 6 COUNT
            Text 646 1557 24 0 6 MPLE
            Text 646 1586 24 0 6 PROC
            Text 644 1616 26 0 6 SINGLE
            Lever 40 1562 12 56
            Lever 95 1562 12 56
            Lever 148 1562 12 56
            Lever 203 1562 12 56
            Lever 257 1562 12 56
            Lever 312 1562 12 56
            Lever 527 1562 12 56
            Lever 581 1562 12 56
            Lever 635 1562 12 56
            Lever 689 1562 12 56
            Lever 743 1562 12 56
            WhiteBox 601 1663 167 212
            WhiteBox 775 1582 247 293
            Text 650 1670 72 0 10 RATE
            Line 712 1829 78 0 2
            Key 868 1601 58 46 8 cream
            Key 868 1670 58 46 8 cream
            BlackBox 513 1707 80 168
            Text 515 1709 76 0 8 0   0 0 0 0/1   0 0 0 1/2   0 0 1 0/3   0 0 1 1/4   0 1 0 0/5   0 1 0 1/6   0 1 1 0/7   0 1 1 1/8   1 0 0 0/9   1 0 0 1/A   1 0 1 0/B   1 0 1 1/C   1 1 0 0/D   1 1 0 1/E   1 1 1 0/F   1 1 1 1
            HourMeter 27 1763 160 34 20 005474
            KeyLock 231 1760 40 40
            HourMeter 313 1763 162 34 20 000532
            WhiteBox 1128 1552 340 84
            Text 1238 1641 120 0 11 LOAD UNIT
            BlackBox 1128 1794 340 84
            Text 1205 1806 48 0 8 SYSTEM
            Text 1247 1806 48 0 8 MANUAL
            Text 1286 1806 46 0 8 WAIT
            Text 1320 1806 46 0 8 TEST
            Text 1350 1806 46 0 8 LOAD
            """;

        /// <summary>The System/360 Model 50 panel as the original (the sources are in the remarks of this part).</summary>
        /// <param name="list">Receives the elements.</param>
        /// <returns>The layout.</returns>
        private OperatorPanelLayout Layout50(List<OperatorPanelElement> list)
        {
            const string G = "Section G";
            const string L = "Section L";
            const string M = "Section M";
            const string N = "Section N";
            string[][] legends =
            {
                new[] { "1 I/O INSTRUCTION", "2 I/O ROUTINE", "3 CONTROL REGISTERS", "4 DATA BUFFERS", "5 INTERFACE & CONTROL", "6 CONTROL TRIGGERS" },
                new[] { "1 B REGISTER", "2 C REGISTER", "3 BYTE CNTR, CHECKS", "4 POS & REQ REGS, CC", "5 A CLOCK, SP REG", "6 GP & FLAG REGS, MP" },
                new[] { "1 L REGISTER", "2 R REGISTER", "3 M REGISTER", "4 H REGISTER", "5 SAR, BYTE STATS", "6 ROS 56-89" },
                new[] { "1 ROS 0-30", "2 ROS 31-55, MOVER FUNC", "3 EXT IRPT, ROAR, PSW", "4 BYTE CNTR, F REG, GP STATS", "5 LSAR, J REG, MD, G1, G2", "6 CHECKS", "7 CURRENT ROS ADDR", "8 PREVIOUS ROS ADDR" },
            };
            string[] names = { "COMMON CHANNEL / MPX", "SELECTOR CHANNEL", "CPU 1", "CPU 2" };
            OperatorRollerLegend[][] printed = { Legends50Common(), Legends50Selector(), Legends50Cpu1(), Legends50Cpu2() };
            int[] columns = Columns(36, 371, 869, 26.2, 26.35);
            int[] lampY = { 668, 770, 873, 975 };
            int[] cardY = { 583, 688, 790, 892 };
            for (int r = 0; r < 4; r++)
            {
                string n = (r + 1).ToString(CultureInfo.InvariantCulture);
                list.Add(Roller(r, names[r], legends[r], G, 1490, lampY[r] - 46, 1386, cardY[r], r == 0 ? 3 : 0));
                list.Add(new OperatorLampRow("roller" + n, names[r], RollerHelp50(r), SourceRoller + r, RollerBits(36))
                {
                    Group = G,
                    GroupSize = 9,
                    Roller = "roller-select" + n,
                    Legends = legends[r],
                    RollerLegends = printed[r],
                    Offsets = columns,
                    X = 0,
                    Y = lampY[r],
                    Width = 1366,
                    Height = OriginalLamp,
                });
            }

            list.Add(new OperatorLampRow("storage-data", "STORAGE DATA REGISTER", "The storage data register (A22-6908-0 page 15): the word of the last STORE or DISPLAY in main storage; while running the word at the sampled storage reference. The parity lamps stay dark: parity is not modelled.", SourceStorageData, ParityBits(32))
            { Group = L, GroupSize = 9, Offsets = columns, X = 0, Y = 1143, Width = 1366, Height = OriginalLamp });
            list.Add(new OperatorLampRow("instruction-address", "INSTRUCTION ADDRESS REGISTER", "The instruction counter (A22-6908-0 page 15). True when stopped or waiting; while running only when the panel-running-address setting is show and a drawn panel is visible. The parity lamps stay dark: parity is not modelled.", SourceInstructionAddress, ParityBits(24))
            { Group = L, GroupSize = 9, Offsets = Slice(columns, 9, 27), X = 0, Y = 1281, Width = 1366, Height = OriginalLamp });
            OperatorToggleRow data = DataRow(32, L, 0, 1192, SwitchColumns(columns, 4, 0), null);
            data.PlaceAt(0, 1192, 12, 48);
            list.Add(data);
            OperatorToggleRow address = AddressRow(24, 8, L, 0, 1332, SwitchColumns(columns, 3, 1));
            address.PlaceAt(0, 1332, 12, 48);
            list.Add(address);
            list.Add(StorageSelect(new[]
            {
                new OperatorRotaryPosition("main", "MAIN", "Main storage: the word at the address (A22-6898-1 page 18); shown in the storage data register.") { FaceText = "8-29 MAIN\nSDR", Angle = -40 },
                new OperatorRotaryPosition("protect", "PROTECT", "The storage key of the block holding the address; shown in the F register, roller CPU 2 position 4.") { FaceText = "PROTECT 8-20\nF REG", Angle = 40 },
                new OperatorRotaryPosition("local", "LOCAL", "Local storage: address switches 22-23 the sector, 24-27 the word; the general registers (sector 11) and, for DISPLAY, the first PSW half (local 170). Result in the L register, roller CPU 1 position 1.") { FaceText = "22-27 LOCAL\nL REG", Angle = -80 },
                new OperatorRotaryPosition("mpx", "MPX", "Multiplexor channel storage.") { FaceText = "MPX 22-31\nSDR", Angle = 80, Refusal = "The MPX position shows the multiplexor channel's own storage, which is channel hardware state this emulator does not have. The switch stays where it was." },
            }, L, 440, 1350));
            list.Add(RateSwitch(false, M, 0, 0));
            list.Add(AddressCompare(new[]
            {
                new OperatorRotaryPosition("process", "PROCESS", "No address compare."),
                new OperatorRotaryPosition("stop", "STOP", "Stop after the instruction at the address switches (A22-6898-1 page 16).") { Refusal = NeedsAddressCompare },
                new OperatorRotaryPosition("sync", "SYNC", "Scope pulse for the customer engineer.") { Refusal = "SYNC gives a scope pulse on the real machine's circuits; there is nothing to send it to here. The switch stays where it was." },
            }, M, 59, 1526, new[] { 2, 0, 1 }));
            list.Add(IntervalTimerSwitch(M, 374, 1526));
            string[] channels = { "SC1", "SC2", "SC3" };
            list.Add(new OperatorRotary("selector-display", "SELECTOR CHANNEL DISPLAY", "Selector channel display: the channel the second roller row shows (A22-6898-1 panel F).", new[]
            {
                new OperatorRotaryPosition("sc1", channels[0], "Selector channel 1.") { Angle = 40 },
                new OperatorRotaryPosition("sc2", channels[1], "Selector channel 2.") { Angle = 90 },
                new OperatorRotaryPosition("sc3", channels[2], "Selector channel 3.") { Angle = 135 },
            }, () => (ulong)_selectorDisplay, v =>
            {
                _selectorDisplay = (int)v;
                return "s370: selector channel display " + channels[(int)v] + ".";
            })
            { Group = "Section F", X = 120, Y = 744, Width = 38, Height = 38 });
            AddInterventionKeys(list, M, 0, 0, false, OperatorKeyColour.Blue, OperatorKeyColour.Blue);
            AddMaintenanceKeys(list, M, false);
            AddOperatorControl(list, N, 0, 0, OperatorKeyColour.Blue);
            PlaceMany(list, "rate 656 1680 42 42|system-reset 790 1638 54 46|psw-restart 860 1638 54 46|check-reset 930 1638 54 46|set-ic 790 1708 54 46|store 860 1708 54 46|display 930 1708 54 46|start 652 1780 54 46|stop 790 1780 54 46|log-out 930 1780 54 46|enter 76 634 50 40"
                + "|power-on 1138 1540 52 40|power-off 1360 1540 52 40|load-unit1 1116 1634 108 108|load-unit2 1230 1634 108 108|load-unit3 1340 1634 108 108|interrupt 1142 1784 56 44|load 1368 1784 56 44"
                + "|system 1219 1795 22 22|manual 1246 1795 22 22|wait 1272 1795 22 22|test 1299 1795 22 22|load-light 1325 1795 22 22");
            return new OperatorPanelLayout("IBM System/360 Model 50", 1560, 1910, Array.Empty<OperatorPanelSection>()) { IsOriginal = true, Shapes = ParseShapes(Shapes50) };
        }

        /// <summary>The System/360 Model 65 panel as the original (the sources are in the remarks of this part).</summary>
        /// <param name="list">Receives the elements.</param>
        /// <returns>The layout.</returns>
        private OperatorPanelLayout Layout65(List<OperatorPanelElement> list)
        {
            const string E = "Section E";
            const string F = "Section F";
            const string G = "Section G";
            string[][] legends =
            {
                new[] { "1 FEATURES, G REG, LCS CHECK SUMMARY", "2 D REG, F REG", "3 S REGISTER 0-31", "4 ROSAR, ROSPAR A & B", "5 STOR 1 OR 5 SUMMARY, STORAGE PROTECT", "6 (BLANK)" },
                new[] { "1 TIME CLOCK, FEATURES", "2 PROCESSOR CHECKS", "3 T REGISTER 32-63", "4 ROSDR 0-35", "5 STOR 2 OR 6 SUMMARY, STORAGE PROTECT", "6 FEATURES" },
                new[] { "1 STOR REQ, MAN CTRLS, FLT CONTROLS", "2 Q REGISTER 0-31", "3 A REGISTER 0-31", "4 ROSDR 36-68", "5 EMULATOR", "6 EMULATOR" },
                new[] { "1 PSW", "2 Q REGISTER 32-63", "3 B REGISTER 32-63", "4 ROSDR 69-99, EDIT", "5 STATUS, INSN FETCH, INTERRUPT", "6 (BLANK)" },
                new[] { "1 FEATURES", "2 MCW & FLT CONTROL", "3 R REG, E REG", "4 GATE CONTROL TGRS", "5 STOR 3 OR 7 SUMMARY, STORAGE PROTECT", "6 (BLANK)" },
                new[] { "1 PADDL 32-63", "2 MARK, LAR, B REG, ABC, PADDL, STC", "3 IC, SADDL", "4 STORAGE CHECKS", "5 STOR 4 OR 8 SUMMARY, STORAGE PROTECT", "6 LAMP TEST" },
            };
            int[] columns = Columns(36, 361, 874, 27.06, 27.06);
            int[] lampY = { 493, 583, 674, 765, 857, 947 };
            int[] cardY = { 384, 486, 580, 676, 778, 882 };
            for (int r = 0; r < 6; r++)
            {
                string n = (r + 1).ToString(CultureInfo.InvariantCulture);
                list.Add(new OperatorLampRow("roller" + n, "ROLLER " + n, RollerHelp65(r), SourceRoller + r, RollerBits(36))
                {
                    Group = E,
                    GroupSize = 18,
                    Roller = "roller-select" + n,
                    Legends = legends[r],
                    RollerLegends = Legends65(r),
                    Offsets = columns,
                    X = 0,
                    Y = lampY[r],
                    Width = 1390,
                    Height = OriginalLamp,
                });
                list.Add(Roller(r, "ROLLER " + n, legends[r], E, 1540, cardY[r] + 24, 1406, cardY[r]));
            }

            int[] four = SwitchColumns(columns, 4, 0);
            int[] eight = new int[64];
            int[] down = new int[64];
            for (int i = 0; i < 64; i++)
            {
                eight[i] = four[i & 31];
                down[i] = i < 32 ? 0 : 129;
            }

            OperatorToggleRow data = DataRow(64, F, 0, 1058, eight, down);
            data.PlaceAt(0, 1058, 12, 50);
            list.Add(data);
            OperatorToggleRow address = AddressRow(24, 0, F, 0, 1313, SwitchColumns(columns, 3, 0));
            address.PlaceAt(0, 1313, 12, 50);
            list.Add(address);
            list.Add(StorageSelect(new[]
            {
                new OperatorRotaryPosition("main", "MAIN", "Main storage: the doubleword at the address (GA22-6884-3 page 17). Shown in S and T (rollers 1-2 position 3) and A and B (rollers 3-4 position 3)."),
                new OperatorRotaryPosition("local", "LOCAL", "Local storage: address switch 19 off and the low switches a general register; shown in T (roller 2 position 3)."),
                new OperatorRotaryPosition("main-byte", "MAIN BYTE", "Main storage, one byte."),
            }, F, 418, 1562, new[] { 2, 0, 1 }));
            list.Add(RateSwitch(true, F, 0, 0));
            list.Add(AddressCompare(new[]
            {
                new OperatorRotaryPosition("process", "PROCESS", "No address compare."),
                new OperatorRotaryPosition("sync", "SYNC", "Scope pulse on an address match.") { Refusal = "SYNC gives a scope pulse on the real machine's circuits; there is nothing to send it to here. The switch stays where it was." },
                new OperatorRotaryPosition("stop", "STOP", "Stop at the end of the instruction on a storage-address match (GA22-6884-3 page 17).") { Refusal = NeedsAddressCompare },
            }, F, 473, 1562, new[] { 1, 0, 2 }));
            list.Add(IntervalTimerSwitch(F, 364, 1562));
            AddInterventionKeys(list, F, 0, 0, false, OperatorKeyColour.Blue, OperatorKeyColour.BlueGreen);
            AddMaintenanceKeys(list, F, true);
            AddOperatorControl(list, G, 0, 0, OperatorKeyColour.BlueGreen);
            PlaceMany(list, "rate 664 1715 42 42|system-reset 790 1601 60 46|check-reset 945 1601 60 46|psw-restart 790 1670 60 46|ros-transfer 945 1670 60 46|set-ic 790 1741 60 46|store 868 1741 60 46|display 945 1741 60 46|stop 790 1809 60 46|restart-flt-io 868 1809 60 46|log-out 945 1809 60 46|start 653 1809 60 46"
                + "|power-on 1147 1570 62 46|power-off 1386 1570 62 46|load-unit1 1128 1663 104 104|load-unit2 1246 1663 104 104|load-unit3 1362 1663 104 104|interrupt 1147 1814 54 46|load 1396 1814 54 46"
                + "|system 1217 1824 22 22|manual 1260 1824 22 22|wait 1298 1824 22 22|test 1332 1824 22 22|load-light 1361 1824 22 22");
            return new OperatorPanelLayout("IBM System/360 Model 65", 1600, 1936, Array.Empty<OperatorPanelSection>()) { IsOriginal = true, Shapes = ParseShapes(Shapes65) };
        }

        /// <summary>
        /// The maintenance keys of the two originals that have a name: PSW RESTART works, the others
        /// have no effect and say why.
        /// </summary>
        /// <param name="list">Receives them.</param>
        /// <param name="group">The group.</param>
        /// <param name="model65">True for the Model 65 keys.</param>
        private void AddMaintenanceKeys(List<OperatorPanelElement> list, string group, bool model65)
        {
            OperatorKeyColour other = model65 ? OperatorKeyColour.BlueGreen : OperatorKeyColour.Blue;
            list.Add(new OperatorKey("psw-restart", "PSW RESTART", model65
                ? "PSW restart: in the stopped state a new PSW comes from locations 0-7 and the CPU goes on under it (GA22-6884-3 page 18)."
                : "PSW restart: a system reset, then the PSW comes from location 0 and the CPU operates (A22-6898-1 page 17).", _ => PressPswRestartKey(!model65))
            { OnStrip = false, Group = group, Colour = other, Inactive = model65 ? WhyNotStopped : null });
            list.Add(Inert("check-reset", "CHECK RESET", "Check reset: turns off the check indicators.", "This emulator models no hardware errors, so there are no check indicators to reset.", group, other));
            list.Add(Inert("log-out", "LOG OUT", "Log out: the hardware status triggers go to storage.", "The log-out stores the state of circuits this emulator does not have.", group, other));
            if (model65)
            {
                list.Add(Inert("ros-transfer", "ROS TRANSFER", "ROS transfer: goes to a read-only-storage address.", "The machine's microcode is not run here, so there is no read-only-storage address to go to.", group, OperatorKeyColour.Blue));
                list.Add(Inert("restart-flt-io", "RESTART FLT I/O", "Restart FLT I/O: reads the next fault-location test.", "Fault-location tests test circuits this emulator does not have.", group, OperatorKeyColour.Blue));
            }
            else
            {
                list.Add(Inert("enter", "ENTER", "Channel control enter: a manual channel operation.", "A manual channel operation drives channel circuits this emulator does not have.", "Section F", other));
            }
        }

        /// <summary>A key that has no effect here.</summary>
        /// <param name="name">Its name.</param>
        /// <param name="label">Its label.</param>
        /// <param name="help">What it does on the real machine.</param>
        /// <param name="why">Why it has no effect.</param>
        /// <param name="group">The group.</param>
        /// <param name="colour">Its colour.</param>
        /// <returns>The key.</returns>
        private static OperatorKey Inert(string name, string label, string help, string why, string group, OperatorKeyColour colour) =>
            new OperatorKey(name, label, help, _ => "s370: " + label + " has no effect: " + why) { OnStrip = false, Group = group, Colour = colour, Inactive = () => why };

        /// <summary>The PSW RESTART key: the PSW comes from absolute location 0. Call on the machine thread.</summary>
        /// <param name="reset">True when the key resets the system first (Model 50).</param>
        /// <returns>What happened.</returns>
        private string PressPswRestartKey(bool reset)
        {
            if (reset) PressSystemResetKey();
            else RequireStopped("PSW RESTART");
            ulong psw = 0;
            for (int n = 0; n < 8; n++) psw = (psw << 8) | _storage[n];
            return _cpu.LoadIplPsw(psw)
                ? "s370: PSW " + psw.ToString("X16", CultureInfo.InvariantCulture) + " loaded from location 0."
                : "s370: the PSW at location 0 (" + psw.ToString("X16", CultureInfo.InvariantCulture) + ") has a format error; the CPU stays stopped.";
        }

        /// <summary>A roller select knob with its card.</summary>
        /// <param name="roller">Which roller.</param>
        /// <param name="name">Its name.</param>
        /// <param name="legends">The card's lines.</param>
        /// <param name="group">The group.</param>
        /// <param name="x">Knob left.</param>
        /// <param name="y">Knob top.</param>
        /// <param name="cardX">Card lines left.</param>
        /// <param name="cardY">Card lines top.</param>
        /// <param name="cardBreak">The line before which the card has a heading; 0 for none.</param>
        /// <returns>The switch.</returns>
        private OperatorRotary Roller(int roller, string name, string[] legends, string group, int x, int y, int cardX, int cardY, int cardBreak = 0)
        {
            OperatorRotaryPosition[] p = new OperatorRotaryPosition[legends.Length];
            for (int i = 0; i < p.Length; i++) p[i] = new OperatorRotaryPosition((i + 1).ToString(CultureInfo.InvariantCulture), (i + 1).ToString(CultureInfo.InvariantCulture), legends[i]) { FaceText = legends[i] };
            return new OperatorRotary("roller-select" + (roller + 1).ToString(CultureInfo.InvariantCulture), name, "Roller knob: chooses what the 36 lamps of this row show.", p, () => (ulong)_rollers[roller], v =>
            {
                _rollers[roller] = (int)v;
                return "s370: " + name + " roller " + legends[(int)v] + ".";
            })
            { Group = group, X = x, Y = y, Width = 50, Height = 44, CardX = cardX, CardY = cardY, CardBreak = cardBreak };
        }

        /// <summary>Put named elements at their places.</summary>
        /// <param name="list">The elements.</param>
        /// <param name="places">"name x y width height", separated by '|'.</param>
        private static void PlaceMany(List<OperatorPanelElement> list, string places)
        {
            string[] each = places.Split('|');
            for (int i = 0; i < each.Length; i++)
            {
                string[] f = each[i].Split(' ');
                bool found = false;
                for (int k = 0; k < list.Count; k++)
                {
                    if (list[k].Name != f[0]) continue;
                    list[k].PlaceAt(Number(f[1]), Number(f[2]), Number(f[3]), Number(f[4]));
                    found = true;
                }

                if (!found) throw new InvalidOperationException("No panel element " + f[0] + ".");
            }
        }

        /// <summary>A decimal number.</summary>
        /// <param name="text">The text.</param>
        /// <returns>The number.</returns>
        private static int Number(string text) => int.Parse(text, CultureInfo.InvariantCulture);

        /// <summary>Read the printed parts of a panel.</summary>
        /// <param name="text">One part per line.</param>
        /// <returns>The parts.</returns>
        private static OperatorPanelShape[] ParseShapes(string text)
        {
            string[] lines = text.Split('\n');
            OperatorPanelShape[] shapes = new OperatorPanelShape[lines.Length];
            for (int i = 0; i < lines.Length; i++)
            {
                string[] f = lines[i].TrimEnd('\r').Split(' ', 7);
                shapes[i] = new OperatorPanelShape(
                    Enum.Parse<OperatorPanelShapeKind>(f[0]), Number(f[1]), Number(f[2]), Number(f[3]), Number(f[4]),
                    f.Length > 6 ? ShapeText(f[6]) : string.Empty, f.Length > 5 ? Number(f[5]) : 0);
            }

            return shapes;
        }

        /// <summary>The text of a part: '/' is a new line, except in I/O and the two names that have one; '~' is a '/'.</summary>
        /// <param name="text">As written in the list.</param>
        /// <returns>The text.</returns>
        private static string ShapeText(string text) => text.Replace("I/O", "I\u0001O", StringComparison.Ordinal).Replace("T/C", "T\u0001C", StringComparison.Ordinal).Replace("CHANNEL/STOR", "CHANNEL\u0001STOR", StringComparison.Ordinal).Replace("MARGIN/METER", "MARGIN\u0001METER", StringComparison.Ordinal).Replace('/', '\n').Replace('\u0001', '/');

        /// <summary>The left edges of the 36 lamps of a row.</summary>
        /// <param name="count">How many.</param>
        /// <param name="left">The first of the left half.</param>
        /// <param name="right">The first of the right half.</param>
        /// <param name="leftPitch">Pitch in the left half.</param>
        /// <param name="rightPitch">Pitch in the right half.</param>
        /// <returns>The edges.</returns>
        private static int[] Columns(int count, int left, int right, double leftPitch, double rightPitch)
        {
            int[] c = new int[count];
            for (int i = 0; i < count; i++) c[i] = (int)Math.Round(i < 18 ? left + (i * leftPitch) : right + ((i - 18) * rightPitch));
            return c;
        }

        /// <summary>A part of a row of places.</summary>
        /// <param name="all">The row.</param>
        /// <param name="from">First.</param>
        /// <param name="count">How many.</param>
        /// <returns>The part.</returns>
        private static int[] Slice(int[] all, int from, int count)
        {
            int[] c = new int[count];
            Array.Copy(all, from, c, 0, count);
            return c;
        }

        /// <summary>The switches stand under the data lamps of each byte (the lamp before a byte is its parity).</summary>
        /// <param name="lamps">The lamp edges.</param>
        /// <param name="bytes">How many bytes.</param>
        /// <param name="firstByte">The first byte.</param>
        /// <returns>The switch edges.</returns>
        private static int[] SwitchColumns(int[] lamps, int bytes, int firstByte)
        {
            int[] c = new int[bytes * 8];
            for (int i = 0; i < c.Length; i++) c[i] = lamps[(((i / 8) + firstByte) * 9) + 1 + (i & 7)] + 5;
            return c;
        }

        /// <summary>Lamp bits of a register with a parity lamp, always dark, before each byte.</summary>
        /// <param name="bits">Register bits.</param>
        /// <returns>The lamp bits.</returns>
        private static int[] ParityBits(int bits)
        {
            int[] b = new int[bits / 8 * 9];
            for (int i = 0; i < b.Length; i++) b[i] = i % 9 == 0 ? -1 : bits - 1 - (((i / 9) * 8) + (i % 9) - 1);
            return b;
        }
    }
}
