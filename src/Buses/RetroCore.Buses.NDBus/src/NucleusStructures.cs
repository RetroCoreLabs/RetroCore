//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// Byte-verified layout of the SINTRAN NUCLEUS kernel structures the DIOC
    /// touches over shared MPM: master block, descriptor records (message / port /
    /// sendref), the message buffer, and the kick table.
    /// </summary>
    /// <remarks>
    /// All offsets are WORD offsets (the ND unit; the carve tables list them in
    /// octal). Every constant below is tagged [V] byte-verified in NDInsight
    /// domino-nucleus-io/NUCLEUS-PRIMITIVES-CARVE.md sections 4.1-4.4, with the
    /// exception of the few [MANUAL/I] fields the fast paths do not exercise
    /// (those are intentionally omitted here rather than guessed).
    ///
    /// Descriptor records are 40B words (0o40 = 32 words = 64 bytes) each; the
    /// table is indexed by descriptor number (ACONV: ID = number*64 bytes +
    /// master[+2..3]). The ID-to-physical resolution and the master-block runtime
    /// base are NOT encoded here - they are runtime values the NucleusClient must
    /// be given (still [OPEN] for the SINTRAN path).
    /// </remarks>
    public static class NucleusStructures
    {
        // ---- Descriptor type codes (word +1) [V] ----

        /// <summary>Descriptor TYPE = message record.</summary>
        public const ushort TypeMessage = 2;

        /// <summary>Descriptor TYPE = port record.</summary>
        public const ushort TypePort = 3;

        /// <summary>Descriptor TYPE = sendref record.</summary>
        public const ushort TypeSendref = 4;

        /// <summary>The NUCLEUS TSET port-lock value NKLOC writes (070000B). [V]</summary>
        public const ushort TsetLockValue = 0x7000; // 070000 octal (bit pattern, not an index)

        // Word offsets below are DECIMAL (the base the accessors compute *2 in);
        // the "0NNN" in each comment is the carve's octal for cross-reference.

        /// <summary>Descriptor record size in words (32). [V]</summary>
        public const int DescriptorWords = 32; // 040 octal

        // ---- Descriptor common head (all types) [V] ----

        /// <summary>+0: LOCK (TSET word). [V]</summary>
        public const int DescLock = 0; // 000 octal

        /// <summary>+1: TYPE (2 message / 3 port / 4 sendref). [V]</summary>
        public const int DescType = 1; // 001 octal

        /// <summary>+2..3: OWNER id (double). [V]</summary>
        public const int DescOwner = 2; // 002 octal

        // ---- Master block [V] ----

        /// <summary>+2..3: descriptor-table base ID (double). [V]</summary>
        public const int MasterDescTableBaseId = 2; // 002 octal

        /// <summary>+7: number of descriptors. [V]</summary>
        public const int MasterNumDescriptors = 7; // 007 octal

        /// <summary>+20..21: kick-table base ID (double). [V]</summary>
        public const int MasterKickTableBaseId = 16; // 020 octal

        // ---- Port record (TYPE=3) [V offsets] ----

        /// <summary>+10..11: MESS HEAD (ID of first queued message). [V]</summary>
        public const int PortMessHead = 8; // 010 octal

        /// <summary>+12..13: MESS TAIL. [V]</summary>
        public const int PortMessTail = 10; // 012 octal

        /// <summary>+14..15: KICKLINK (next kicked port). [V]</summary>
        public const int PortKickLink = 12; // 014 octal

        /// <summary>+16..17: KICK HEAD (ID into kick table). [V]</summary>
        public const int PortKickHead = 14; // 016 octal

        /// <summary>+20: KICK DEST (octobus station number). [V]</summary>
        public const int PortKickDest = 16; // 020 octal

        /// <summary>+21: INQUEUE (0 = not in kick queue). [V]</summary>
        public const int PortInQueue = 17; // 021 octal

        /// <summary>+22..23: KICK PROC + EVENTS (activation descriptor double). [V]</summary>
        public const int PortKickProc = 18; // 022 octal

        /// <summary>+30..33: OWNID (4-word port identity). [V offsets]</summary>
        public const int PortOwnId = 24; // 030 octal

        // ---- Message record (TYPE=2) [V offsets] ----

        /// <summary>+10..11: LINK (message queue link). [V]</summary>
        public const int MessageLink = 8; // 010 octal

        /// <summary>+12..13: BUFFERPOINTER (ID of the buffer). [V]</summary>
        public const int MessageBufferPointer = 10; // 012 octal

        /// <summary>+14..15: HOMEPORT (ID). [V]</summary>
        public const int MessageHomePort = 12; // 014 octal

        /// <summary>+21: OWNINDEX (descriptor number). [V]</summary>
        public const int MessageOwnIndex = 17; // 021 octal

        // ---- Message buffer (addressed by BUFFERPOINTER) [V] ----

        /// <summary>+23: SIZE (bytes). [V]</summary>
        public const int BufferSize = 19; // 023 octal

        /// <summary>+25: LENGTH (bytes used). [V]</summary>
        public const int BufferLength = 21; // 025 octal

        /// <summary>+26: start of data. [V]</summary>
        public const int BufferData = 22; // 026 octal

        // ---- Kick table [V] ----

        /// <summary>Kick-table entry stride in words (12), indexed by octobus station. [V]</summary>
        public const int KickEntryWords = 12; // 014 octal
    }
}
