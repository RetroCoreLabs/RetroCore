//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Amiga.Folders
{
    // The 68000 program on the folder drive's card, as the words of its ROM. It only passes requests on: RetroCore answers
    // them (FolderDriveHandler). It was put together by hand from Commodore's own descriptions: Amiga ROM Kernel Reference Manual:
    // Libraries, chapter 32 (cards with a driver in ROM), and the include files resident, configregs, dosextens and filehandler.
    internal static class FolderDriveRom
    {
        // Where the program starts on the card, and the places in it that the card needs.
        public const int Start = 0x1000;
        public const int SegmentList = 0x98;

        // Registers of the card, seen from its start. A long word each.
        public const int PacketRegister = 0x80;
        public const int PortRegister = 0x84;
        public const int VolumeRegister = 0x88;

        // Memory of the card, from here to its end.
        public const int Memory = 0x4000;

        public static readonly ushort[] Words =
        {
            0x9000, 0x015C, 0x0030, 0x0060, 0x0126, 0x0000, 0x0000,  // DiagArea: read by words, used when the cards are set up; size, set-up, boot, name
            0x4AFC, 0x0000, 0x0000, 0x0000, 0x0000, 0x0125, 0x0014, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000, 0x0000,  // Resident: start with the system modules, version 37, priority 20
            0x0000, 0x0000,  // the address of the card
            0x0000, 0x0000,  // the card's ConfigDev

            // Set-up, called in the copy in memory: a0 = card, a2 = the copy, a3 = ConfigDev
            0x2548, 0x0028,  // move.l a0,board(a2)
            0x254B, 0x002C,  // move.l a3,config(a2)
            0x43EA, 0x000E,  // lea tag(a2),a1
            0x2349, 0x0002,  // move.l a1,2(a1)           rt_MatchTag
            0x41EA, 0x015C,  // lea end(a2),a0
            0x2348, 0x0006,  // move.l a0,6(a1)           rt_EndSkip
            0x41EA, 0x0126,  // lea name(a2),a0
            0x2348, 0x000E,  // move.l a0,14(a1)          rt_Name
            0x2348, 0x0012,  // move.l a0,18(a1)          rt_IdString
            0x41EA, 0x0064,  // lea init(a2),a0
            0x2348, 0x0016,  // move.l a0,22(a1)          rt_Init
            0x7001,  // moveq #1,d0               keep the copy
            0x4E75,  // rts

            // The card starts no machine, but without a boot routine Kickstart makes no copy.
            0x7000,  // moveq #0,d0
            0x4E75,  // rts

            // Called with the system modules: a6 = exec.library
            0x2F0E,  // move.l a6,-(sp)
            0x207A, 0xFFC4,  // movea.l config(pc),a0
            0x08A8, 0x0001, 0x000E,  // bclr #1,14(a0)            cd_Flags: the card has its driver
            0x43FA, 0x00CC,  // lea expansion(pc),a1
            0x7024,  // moveq #36,d0
            0x4EAE, 0xFDD8,  // jsr OpenLibrary(a6)
            0x4A80,  // tst.l d0
            0x6714,  // beq.s done
            0x2C40,  // movea.l d0,a6
            0x207A, 0xFFA6,  // movea.l board(pc),a0
            0x41E8, 0x4000,  // lea DeviceNode(a0),a0
            0x93C9,  // suba.l a1,a1              no ConfigDev: a drive that does not boot
            0x7080,  // moveq #-128,d0
            0x7201,  // moveq #1,d1               ADNF_STARTPROC
            0x4EAE, 0xFFDC,  // jsr AddBootNode(a6)
            0x2C5F,  // movea.l (sp)+,a6
            0x7000,  // moveq #0,d0
            0x4E75,  // rts

            // The handler, run by its own process from the card itself. The two words before it are a segment list's "no more".
            0x0000, 0x0000,  // dc.l 0
            0x2C78, 0x0004,  // movea.l 4.w,a6
            0x93C9,  // suba.l a1,a1
            0x4EAE, 0xFEDA,  // jsr FindTask(a6)
            0x2640,  // movea.l d0,a3
            0x47EB, 0x005C,  // lea 92(a3),a3             pr_MsgPort
            0x49FA, 0xEF52,  // lea card(pc),a4
            0x294B, 0x0084,  // move.l a3,Port(a4)
            0x43FA, 0x009A,  // lea dos(pc),a1
            0x7024,  // moveq #36,d0
            0x4EAE, 0xFDD8,  // jsr OpenLibrary(a6)
            0x2A40,  // movea.l d0,a5
            0x204B,  // movea.l a3,a0
            0x4EAE, 0xFE80,  // jsr WaitPort(a6)          the packet that starts the handler

            // AddDosEntry(): a handler must not wait for the list, so it tries, and answers requests in between.
            0x6136,  // bsr.s poll
            0x2C4D,  // movea.l a5,a6
            0x720A,  // moveq #10,d1              LDF_VOLUMES|LDF_WRITE
            0x4EAE, 0xFD66,  // jsr AttemptLockDosList(a6)
            0x7201,  // moveq #1,d1               dos.library before 39.24 says 1 for "in use" too
            0xB081,  // cmp.l d1,d0
            0x620C,  // bhi.s add
            0x7205,  // moveq #5,d1
            0x4EAE, 0xFF3A,  // jsr Delay(a6)
            0x2C78, 0x0004,  // movea.l 4.w,a6
            0x60E4,  // bra.s try
            0x222C, 0x0088,  // move.l Volume(a4),d1
            0x4EAE, 0xFD5A,  // jsr AddDosEntry(a6)
            0x720A,  // moveq #10,d1
            0x4EAE, 0xFD6C,  // jsr UnLockDosList(a6)
            0x2C78, 0x0004,  // movea.l 4.w,a6
            0x6108,  // bsr.s poll
            0x204B,  // movea.l a3,a0
            0x4EAE, 0xFE80,  // jsr WaitPort(a6)
            0x60F6,  // bra.s loop

            // Answers every request that is waiting: RetroCore fills in the packet when its address is written to the card.
            0x204B,  // movea.l a3,a0
            0x4EAE, 0xFE8C,  // jsr GetMsg(a6)
            0x4A80,  // tst.l d0
            0x671C,  // beq.s none
            0x2240,  // movea.l d0,a1
            0x2029, 0x000A,  // move.l 10(a1),d0          ln_Name: the DosPacket
            0x2940, 0x0080,  // move.l d0,Packet(a4)
            0x2440,  // movea.l d0,a2
            0x206A, 0x0004,  // movea.l 4(a2),a0          dp_Port: who asked
            0x254B, 0x0004,  // move.l a3,4(a2)           dp_Port: who answers
            0x2252,  // movea.l (a2),a1           dp_Link
            0x4EAE, 0xFE92,  // jsr PutMsg(a6)
            0x60DA,  // bra.s poll
            0x4E75,  // rts
            0x5265, 0x7472, 0x6F43, 0x6F72, 0x6520, 0x666F, 0x6C64, 0x6572, 0x2064, 0x7269, 0x7665, 0x0000,  // the name
            0x6578, 0x7061, 0x6E73, 0x696F, 0x6E2E, 0x6C69, 0x6272, 0x6172, 0x7900,  // the libraries
            0x646F, 0x732E, 0x6C69, 0x6272, 0x6172, 0x7900,
        };
    }
}
