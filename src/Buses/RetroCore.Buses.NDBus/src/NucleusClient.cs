//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// SCSI DIOC-side view of the SINTRAN NUCLEUS structures in shared MPM
    /// (phase S2 scaffold): typed accessors over a descriptor's PHYSICAL byte
    /// address, plus the TSET port lock at the real NUCLEUS value.
    /// </summary>
    /// <remarks>
    /// What is IMPLEMENTED here is only what the carve pins byte-for-byte
    /// (<see cref="NucleusStructures"/>): given a descriptor's physical byte
    /// address in the window you can read its TYPE / OWNER, read a port's KICK
    /// DEST / message head, read a message buffer's SIZE / LENGTH / data pointer,
    /// and take/release the port lock.
    ///
    /// What is DELIBERATELY NOT implemented (still [OPEN], to be closed by the S4-2
    /// live trace - see NDInsight domino-nucleus-io/BDIO-ADDRESS-MODEL-FINDINGS):
    ///  - descriptor-ID -> physical-address resolution (needs the runtime master
    ///    block base, set by NKINI);
    ///  - the MON-347 provisioning answers (create-port / open-port-by-name) and
    ///    the connect-answer fields (DIPOO / OPAIX / ARESZ);
    ///  - the inbound-message walk that hands the DIOC a BDIO record base.
    /// Those are marked so nobody mistakes the scaffold for a finished client.
    /// </remarks>
    public sealed class NucleusClient
    {
        private readonly MpmWindow _mpm;

        /// <summary>
        /// Create a NUCLEUS client over the given shared MPM window.
        /// </summary>
        /// <param name="mpm">
        /// The MPM window the NUCLEUS structures live in.
        /// </param>
        public NucleusClient(MpmWindow mpm)
        {
            _mpm = mpm;
        }

        /// <summary>
        /// Read a descriptor's TYPE word (2 message / 3 port / 4 sendref).
        /// </summary>
        /// <param name="descriptorByteBase">
        /// Physical byte address of the descriptor's word 0.
        /// </param>
        /// <returns>
        /// The TYPE word.
        /// </returns>
        public ushort ReadType(uint descriptorByteBase)
            => _mpm.ReadWord(descriptorByteBase + (uint)(NucleusStructures.DescType * 2));

        /// <summary>
        /// Read a descriptor's OWNER id (double, high word first).
        /// </summary>
        /// <param name="descriptorByteBase">
        /// Physical byte address of the descriptor's word 0.
        /// </param>
        /// <returns>
        /// The 32-bit OWNER id.
        /// </returns>
        public uint ReadOwner(uint descriptorByteBase)
            => _mpm.ReadDouble(descriptorByteBase + (uint)(NucleusStructures.DescOwner * 2));

        /// <summary>
        /// Read a port record's KICK DEST (octobus station number).
        /// </summary>
        /// <param name="portByteBase">
        /// Physical byte address of the port descriptor's word 0.
        /// </param>
        /// <returns>
        /// The KICK DEST station number.
        /// </returns>
        public ushort ReadPortKickDest(uint portByteBase)
            => _mpm.ReadWord(portByteBase + (uint)(NucleusStructures.PortKickDest * 2));

        /// <summary>
        /// Read a port record's MESS HEAD (ID of the first queued message).
        /// </summary>
        /// <param name="portByteBase">
        /// Physical byte address of the port descriptor's word 0.
        /// </param>
        /// <returns>
        /// The 32-bit MESS HEAD id.
        /// </returns>
        public uint ReadPortMessHead(uint portByteBase)
            => _mpm.ReadDouble(portByteBase + (uint)(NucleusStructures.PortMessHead * 2));

        /// <summary>
        /// Read a message buffer's SIZE (bytes).
        /// </summary>
        /// <param name="bufferByteBase">
        /// Physical byte address of the message buffer's word 0.
        /// </param>
        /// <returns>
        /// The buffer SIZE in bytes.
        /// </returns>
        public ushort ReadBufferSize(uint bufferByteBase)
            => _mpm.ReadWord(bufferByteBase + (uint)(NucleusStructures.BufferSize * 2));

        /// <summary>
        /// Read a message buffer's LENGTH (bytes used).
        /// </summary>
        /// <param name="bufferByteBase">
        /// Physical byte address of the message buffer's word 0.
        /// </param>
        /// <returns>
        /// The buffer LENGTH in bytes.
        /// </returns>
        public ushort ReadBufferLength(uint bufferByteBase)
            => _mpm.ReadWord(bufferByteBase + (uint)(NucleusStructures.BufferLength * 2));

        /// <summary>
        /// Byte address of a message buffer's data area (word +26).
        /// </summary>
        /// <param name="bufferByteBase">
        /// Physical byte address of the message buffer's word 0.
        /// </param>
        /// <returns>
        /// The byte address of the first data word.
        /// </returns>
        public uint BufferDataByteAddress(uint bufferByteBase)
            => bufferByteBase + (uint)(NucleusStructures.BufferData * 2);

        /// <summary>
        /// Take a descriptor's TSET port lock (word +0) at the real NUCLEUS value
        /// 070000B. Succeeds only when the lock word was 0.
        /// </summary>
        /// <param name="descriptorByteBase">
        /// Physical byte address of the descriptor's word 0.
        /// </param>
        /// <returns>
        /// True if the lock was free and is now held.
        /// </returns>
        public bool TryLock(uint descriptorByteBase)
            => _mpm.TryTakeSemaphore(descriptorByteBase + (uint)(NucleusStructures.DescLock * 2),
                                     NucleusStructures.TsetLockValue);

        /// <summary>
        /// Release a descriptor's TSET port lock (store 0).
        /// </summary>
        /// <param name="descriptorByteBase">
        /// Physical byte address of the descriptor's word 0.
        /// </param>
        public void Unlock(uint descriptorByteBase)
            => _mpm.ReleaseSemaphore(descriptorByteBase + (uint)(NucleusStructures.DescLock * 2));
    }
}
